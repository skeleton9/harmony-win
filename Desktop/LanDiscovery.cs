using System.Net;
using System.Net.Sockets;
using LumiShare.Core;
using LumiShare.Core.Network;
using LumiShare.Core.Protocol;

namespace HarmonyWin.Desktop;

// Use the standard discovery codec with a single receive loop. Limit broadcasts
// to local networks and discard cached endpoints when their route changes.
internal sealed class LanDiscovery(DeviceIdentity identity, int tcpPort, string displayName) : IAsyncDisposable
{
    const int Port = 5684;
    readonly DiscoveryService codec = new(identity, tcpPort, displayName);
    readonly CancellationTokenSource stop = new();
    readonly object gate = new();
    readonly Dictionary<IPAddress, Peer> seen = new();
    readonly Dictionary<IPAddress, long> replies = new();
    readonly Dictionary<IPAddress, UdpClient> senders = new();
    volatile LocalNic[] nics = [];
    int scan = 1;
    Task? loop;

    internal IReadOnlyList<LocalNic> Nics => nics;
    internal Peer[] Peers
    {
        get { lock (gate) return seen.Values.Where(p => p.IsVisible).ToArray(); }
    }

    internal void ScanNow() => Interlocked.Exchange(ref scan, 1);

    public void Start()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(stop.IsCancellationRequested, this);
            if (loop != null) return;
            var udp = new UdpClient(AddressFamily.InterNetwork);
            try
            {
                udp.EnableBroadcast = true;
                udp.Client.ReceiveBufferSize = 1 << 20;
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
                loop = Task.Run(() => RunAsync(udp, stop.Token));
            }
            catch { udp.Dispose(); throw; }
        }
    }

    internal static bool SameRoute(LocalNic[] previous, LocalNic[] current, IPAddress address)
    {
        var before = previous.FirstOrDefault(n => n.Contains(address));
        var after = current.FirstOrDefault(n => n.Contains(address));
        return before != null && after != null && before.Id == after.Id &&
               before.Address.Equals(after.Address) && before.Mask.Equals(after.Mask) &&
               Equals(before.Gateway, after.Gateway);
    }

    void Refresh()
    {
        var current = NetworkInterfaces.Snapshot()
            .Where(n => Wire.IsPrivateIpv4(n.Address.ToString()) && (!n.IsVirtual || n.Gateway != null ||
                n.Description.Contains("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) ||
                n.Address.ToString().StartsWith("192.168.137.", StringComparison.Ordinal)))
            .Take(8).ToArray();
        lock (gate)
        {
            foreach (var (key, peer) in seen.ToArray())
                if (!peer.IsVisible || !SameRoute(nics, current, key)) seen.Remove(key);
            nics = current;
        }
        foreach (var (ip, tick) in replies.ToArray())
            if (Environment.TickCount64 - tick >= 2000) replies.Remove(ip);
        foreach (var (address, socket) in senders.ToArray())
            if (!current.Any(n => n.Address.Equals(address))) { socket.Dispose(); senders.Remove(address); }
        foreach (var nic in current)
        {
            if (senders.ContainsKey(nic.Address)) continue;
            try { senders[nic.Address] = new UdpClient(new IPEndPoint(nic.Address, 0)) { EnableBroadcast = true }; }
            catch (SocketException) { } // A NIC may disappear while enumerating.
        }
    }

    static async Task<bool> SendAsync(UdpClient udp, byte[] data, IPEndPoint to, CancellationToken ct)
    {
        try { return await udp.SendAsync(data, to, ct).ConfigureAwait(false) == data.Length; }
        catch (SocketException) { return false; } // A route can disappear while switching networks.
    }

    internal static Peer? Parse(ReadOnlySpan<byte> data, IPAddress source)
    {
        if (!Wire.IsPrivateIpv4(source.ToString()) || IPAddress.IsLoopback(source) ||
            !DiscoveryService.IsDiscoveryPacket(data)) return null;
        try
        {
            var peer = DiscoveryService.ParseBeacon(data, source)?.Peer;
            return peer is { Port: > 0 } && !string.IsNullOrWhiteSpace(peer.Id) ? peer : null;
        }
        catch (IndexOutOfRangeException) { return null; } // Truncated extended CoAP option.
    }

    async Task HandleAsync(UdpClient udp, UdpReceiveResult packet, CancellationToken ct)
    {
        var src = packet.RemoteEndPoint.Address;
        var nic = nics.FirstOrDefault(n => n.Contains(src));
        if (nic == null || nics.Any(n => n.Address.Equals(src))) return;
        var data = packet.Buffer;
        var peer = Parse(data, src);
        if (peer == null || peer.Id.Equals(identity.Identity, StringComparison.OrdinalIgnoreCase)) return;
        lock (gate)
        {
            // Replace an earlier address for a mobile device without mutating
            // a peer that the user might already have selected.
            foreach (var (address, old) in seen)
                if (!address.Equals(src) && old.Id.Equals(peer.Id, StringComparison.OrdinalIgnoreCase))
                    seen.Remove(address);
            seen[src] = peer;
        }

        if ((data[0] & 0x30) == 0)
            await SendAsync(udp, [0x60, 0, data[2], data[3]], packet.RemoteEndPoint, ct).ConfigureAwait(false);
        var now = Environment.TickCount64;
        if (replies.TryGetValue(src, out var previous) && now - previous < 2000) return;
        var sender = senders.GetValueOrDefault(nic.Address) ?? udp;
        var answer = codec.BuildBeacon(nic.Address.ToString(), false);
        if (await SendAsync(sender, answer, new(src, Port), ct).ConfigureAwait(false)) replies[src] = now;
    }

    async Task RunAsync(UdpClient udp, CancellationToken ct)
    {
        using var socket = udp;
        long refreshAt = 0, queryAt = 0;
        Task tick = Task.CompletedTask;
        Task<UdpReceiveResult>? receive = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Keep one pending read across ticks and one timer across packets.
                if (tick.IsCompleted)
                {
                    tick = Task.Delay(900, ct);
                    var now = Environment.TickCount64;
                    var forced = Interlocked.Exchange(ref scan, 0) != 0;
                    if (forced || now >= refreshAt) { Refresh(); refreshAt = now + 3000; }
                    var query = forced || now >= queryAt;
                    foreach (var nic in nics)
                    {
                        if (!senders.TryGetValue(nic.Address, out var sender)) continue;
                        var ip = nic.Address.ToString();
                        var to = new IPEndPoint(nic.Broadcast, Port);
                        var beacon = codec.BuildBeacon(ip, true);
                        await SendAsync(sender, beacon, to, ct).ConfigureAwait(false);
                        if (nic == nics[0] && !nic.Broadcast.Equals(IPAddress.Broadcast))
                            await SendAsync(sender, beacon, new(IPAddress.Broadcast, Port), ct).ConfigureAwait(false);
                        if (query) await SendAsync(sender, codec.BuildQuery(ip), to, ct).ConfigureAwait(false);
                    }
                    if (query) queryAt = now + (Peers.Any(p => p.IsOnline) ? 10000 : 1500);
                }

                receive ??= udp.ReceiveAsync(ct).AsTask();
                if (await Task.WhenAny(tick, receive).ConfigureAwait(false) != receive) continue;
                var completed = receive;
                receive = null;
                await HandleAsync(udp, await completed.ConfigureAwait(false), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (SocketException)
            {
                await Task.Delay(150).ConfigureAwait(false);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task? pending;
        lock (gate)
        {
            if (stop.IsCancellationRequested) return;
            stop.Cancel();
            pending = loop;
        }
        if (pending != null) await pending.ConfigureAwait(false);
        foreach (var sender in senders.Values) sender.Dispose();
        await codec.DisposeAsync().ConfigureAwait(false);
        stop.Dispose();
    }
}
