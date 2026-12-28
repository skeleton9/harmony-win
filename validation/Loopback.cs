using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using LumiShare.Core.Network;
using LumiShare.Core.Transfer;

namespace HarmonyWin.Desktop;

public static class Loopback
{
    public static async Task Run(string root)
    {
        var files = Directory.GetFiles(Path.Combine(Path.GetFullPath(root), "validation", "files"))
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".mp4" or ".zip")
            .OrderBy(f => f).ToArray();
        if (files.Length != 3 || files.Max(f => new FileInfo(f).Length) < 128L * 1024 * 1024)
            throw new InvalidOperationException("缺少 JPG、MP4 或 128 MiB ZIP 样例");
        var sandbox = Path.Combine(Path.GetFullPath(root), "state", "loop-" + Guid.NewGuid().ToString("N"));
        var total = files.Sum(f => new FileInfo(f).Length);
        var downloadsA = Directory.CreateDirectory(Path.Combine(sandbox, "下载 A")).FullName;
        var downloadsB = Directory.CreateDirectory(Path.Combine(sandbox, "下载 B")).FullName;
        var redirected = Directory.CreateDirectory(Path.Combine(sandbox, "重定向 下载")).FullName;
        var defaultA = Path.Combine(downloadsA, "harmony-win-received");
        var defaultB = Path.Combine(downloadsB, "harmony-win-received");
        var redirectedInbox = Path.Combine(redirected, "harmony-win-received");
        var legacy = Directory.CreateDirectory(Path.Combine(sandbox, "B", "Received")).FullName;
        var chosen = Directory.CreateDirectory(Path.Combine(sandbox, "自选接收 1")).FullName;
        var next = Directory.CreateDirectory(Path.Combine(sandbox, "自选接收 2")).FullName;
        var oldFile = Path.Combine(legacy, "原有文件.txt");
        File.WriteAllText(oldFile, "保留内容");
        TransferService Endpoint(string name, string downloads, Action? confirming = null) => new(Path.Combine(sandbox, name),
            (o, _) => {
                if (o.PeerIp != "127.0.0.1" || o.FileCount != files.Length || o.TotalBytes != total)
                    return Task.FromResult(false);
                confirming?.Invoke();
                return Task.FromResult(true);
            }, downloads);

        await using (var setup = Endpoint("B", downloadsB))
        {
            Check(setup.DefaultInbox == defaultB && setup.Inbox == defaultB,
                "default inbox is under Downloads even when a legacy Received folder exists");
            setup.SetInbox(chosen);
            Check(setup.Inbox == chosen, "custom inbox with spaces and Unicode");
            foreach (var invalid in new[] { oldFile, Path.Combine(sandbox, "missing") })
            {
                bool rejected = false;
                try { setup.SetInbox(invalid); }
                catch (Exception ex) when (ex is ArgumentException or IOException or InvalidOperationException) { rejected = true; }
                Check(rejected && setup.Inbox == chosen, "invalid inbox rejected without changing selection");
            }
        }
        await using (var setup = Endpoint("A", downloadsA))
        {
            Check(setup.DefaultInbox == defaultA, "A uses only its simulated Downloads");
            setup.SetInbox(next);
            setup.ResetInbox();
            Check(setup.Inbox == defaultA, "reset restores Downloads inbox");
        }

        Action? change = null;
        await using (var a = Endpoint("A", redirected))
        await using (var b = Endpoint("B", downloadsB, () => change!()))
        {
            Check(a.DefaultInbox == redirectedInbox && a.Inbox == redirectedInbox,
                "reset follows redirected Downloads on restart");
            Check(b.DefaultInbox == defaultB && b.Inbox == chosen, "saved custom inbox survives restart");
            change = () => b.SetInbox(next);
            var endpointA = a.StartLoopback();
            var endpointB = b.StartLoopback();
            // Exercise a computer target and a mobile target in opposing directions.
            endpointB.Kind = PeerKind.Computer;
            await CheckEarlyClose(b, endpointB, false);
            await CheckEarlyClose(b, endpointB, true);
            // Exercise both real upstream encoders without advertising on the LAN.
            var testIdentity = LumiShare.Core.DeviceIdentity.LoadOrCreate(Path.Combine(sandbox,"A","state","pc.pem"));
            await using (var codec = new DiscoveryService(testIdentity, endpointA.Port, TransferService.DeviceName))
            {
                const string address = "192.168.1.10";
                var source = System.Net.IPAddress.Parse(address);
                byte[] Mobile(int type, string service, int capabilities)
                {
                    var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        type, serviceData = service, capabilityBitmap = new[] { capabilities },
                        devicename = "Sample", deviceId = "sample-id", wlanIp = address
                    });
                    return [0x50, 2, 0, 1, 0xbd, 2, .. "device_discover"u8, 0xff, .. json, 0];
                }
                Check(LanDiscovery.Parse(Mobile(14, "port:12345,", 448), source)
                    is { Kind:PeerKind.Phone, Port:12345, Accepts:true }, "phone advertising a receiver");
                Check(LanDiscovery.Parse(Mobile(17, "port:12346,", 448), source)
                    is { Kind:PeerKind.Tablet, Port:12346, Accepts:true }, "tablet advertising a receiver");
                Check(LanDiscovery.Parse(Mobile(14, "port:12345,", 192), source)
                    is { Accepts:false }, "receiver disabled on phone");
                Check(LanDiscovery.Parse(Mobile(17, "", 448), source) == null &&
                    LanDiscovery.Parse(Mobile(14, "port:0,", 448), source) == null,
                    "ignore announcements without a transfer port");
                foreach (byte[] packet in new[] { codec.BuildBeacon(address, true), codec.BuildBeacon(address, false), codec.BuildQuery(address) })
                {
                    var peer = LanDiscovery.Parse(packet, source);
                    Check(peer is { Accepts:true, Kind:PeerKind.Computer } && peer.Port == endpointA.Port &&
                        peer.Id == testIdentity.Identity && peer.Name == TransferService.DeviceName,
                        "standard discovery preserves endpoint, identity and display name");
                    Check(LanDiscovery.Parse(packet, System.Net.IPAddress.Loopback) == null &&
                        LanDiscovery.Parse(packet, System.Net.IPAddress.Parse("192.0.2.10")) == null,
                        "discovery ignores loopback and non-private sources");
                }
            }
            var received = await Send(a, b, endpointB, files, total, chosen);
            Check(b.Inbox == next && !Directory.EnumerateFiles(next).Any(),
                "change during confirmation only affects future batches");
            await Send(b, a, endpointA, received, total, redirectedInbox);
        }
        await using (var reopened = Endpoint("B", downloadsA))
        {
            Check(reopened.DefaultInbox == defaultA && reopened.Inbox == next,
                "in-flight custom selection takes priority even after Downloads changes");
            reopened.ResetInbox();
            Check(reopened.Inbox == defaultA, "reset uses current Downloads after receiving");
        }
        await using (var restored = Endpoint("B", downloadsB))
            Check(restored.Inbox == defaultB, "reset persisted after receiving");
        Check(File.ReadAllText(oldFile) == "保留内容" && Directory.GetFiles(legacy).Length == 1 &&
            files.All(f => File.Exists(Path.Combine(chosen, Path.GetFileName(f)))),
            "old files and custom inbox contents were not moved");
        Console.WriteLine($"PASS two-way loopback, {total} bytes per direction. {sandbox}");
    }

    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidDataException("FAIL " + label);
        Console.WriteLine("PASS " + label);
    }

    static ShareReceiver Listener(TransferService service) =>
        (ShareReceiver)typeof(TransferService).GetField("receiver",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(service)!;

    static async Task CheckEarlyClose(TransferService service, Peer endpoint, bool partial)
    {
        var receiver = Listener(service);
        var ended = new TaskCompletionSource<ReceiverStage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var observed = new System.Collections.Concurrent.ConcurrentQueue<ReceiverStage>();
        void OnStage(string ip, ReceiverStage stage)
        {
            if (ip != "127.0.0.1") return;
            observed.Enqueue(stage);
            if (stage is ReceiverStage.ClosedEmpty or ReceiverStage.ClosedWithData) ended.TrySetResult(stage);
        }
        receiver.StageReached += OnStage;
        try
        {
            using var socket = new System.Net.Sockets.TcpClient();
            await socket.ConnectAsync(System.Net.IPAddress.Loopback, endpoint.Port);
            if (partial) await socket.GetStream().WriteAsync(new byte[] { 0 });
            socket.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);
            var result = await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Check(result == (partial ? ReceiverStage.ClosedWithData : ReceiverStage.ClosedEmpty) &&
                observed.SequenceEqual([ReceiverStage.TcpAccepted, result]),
                partial ? "incomplete first message is distinct from a share opening" :
                    "zero-byte connection is distinct from a share opening");
        }
        finally { receiver.StageReached -= OnStage; }
    }

    static async Task<string[]> Send(TransferService sender, TransferService receiver, Peer peer,
        string[] files, long total, string destination)
    {
        var inbound = Listener(receiver);
        var traceMode = Environment.GetEnvironmentVariable("HARMONYWIN_TEST_TRACE");
        if (traceMode is "1" or "unmarked")
            inbound.TracePath = Path.Combine(destination, "session.log");
        var stages = new System.Collections.Concurrent.ConcurrentQueue<ReceiverStage>();
        void OnStage(string ip, ReceiverStage stage) { if (ip == "127.0.0.1") stages.Enqueue(stage); }
        var tx = new TaskCompletionSource<TransferEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rx = new TaskCompletionSource<TransferEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(TransferEvent e)
        {
            if (!e.Done) return;
            Console.WriteLine($"{e.Status} {e.Bytes}/{e.Total}");
            if (!e.Success || e.Total != total || e.Bytes != total)
            {
                var error = new IOException(e.Status);
                tx.TrySetException(error);
                rx.TrySetException(error);
                return;
            }
            (e.Incoming ? rx : tx).TrySetResult(e);
        }
        sender.Changed += Changed;
        receiver.Changed += Changed;
        inbound.StageReached += OnStage;
        try
        {
            sender.Enqueue(peer, files);
            await Task.WhenAll(tx.Task, rx.Task).WaitAsync(TimeSpan.FromMinutes(4));
        }
        finally
        {
            sender.Changed -= Changed;
            receiver.Changed -= Changed;
            inbound.StageReached -= OnStage;
        }
        Check(stages.Take(4).SequenceEqual([ReceiverStage.TcpAccepted, ReceiverStage.FirstFrame,
            ReceiverStage.ShareOpening, ReceiverStage.FileOffer]) && !stages.Contains(ReceiverStage.ClosedEmpty),
            "receiver reported TCP, complete frame, share opening and file offer in order");
        if (inbound.TracePath is { } tracePath)
        {
            var log = File.ReadAllLines(tracePath);
            var tags = log.Select(line => line.Split(' ')[1]).ToArray();
            bool unmarked = traceMode == "unmarked";
            int approved = Array.FindIndex(log, line => line.Contains(unmarked ? " Approved 0 " : " Approved 1 "));
            int fallback = Array.IndexOf(tags, "Fallback");
            int initiate = Array.IndexOf(tags, "Initiate");
            if (unmarked)
            {
                Check(tags.Count(t => t == "PreviewListen") == 1 && tags.Contains("PreviewRepeat"),
                    "duplicate preview request reuses the original listening port");
                Check(approved >= 0 && fallback > approved && fallback < initiate &&
                    tags.Count(t => t == "Fallback") == 1 &&
                    log.Where(line => line.Contains(" Tag ")).Take(3).Select(line => line.Split(' ')[2])
                        .SequenceEqual(["4", "10", "1"]),
                    "unmarked sender announces network, address and command before receiver fallback");
            }
            else Check(fallback == -1, "marked Apple sender needs no fallback");
            Check(approved >= 0 && approved < initiate &&
                tags.Count(t => t == "Initiate") == 1 &&
                initiate < Array.IndexOf(tags, "PreviewListen") &&
                tags.Contains("PreviewConnected") && tags.Contains("FileConnected") &&
                tags.Contains("FileReady") && tags.Contains("Manifest") && !tags.Contains("Timeout"),
                "simulated Apple sender waits for the receiver and both data channels open");
            Check(log.All(line => System.Text.RegularExpressions.Regex.IsMatch(line,
                @"^\d\d:\d\d:\d\d\.\d{3} [A-Za-z]+ -?\d+ -?\d+ -?\d+$")),
                "diagnostics contain only time, step and numeric control fields");
        }
        var saved = files.Select(f => Path.Combine(destination, Path.GetFileName(f))).ToArray();
        var sentEvent = await tx.Task;
        var receivedEvent = await rx.Task;
        Check(sentEvent.Path == Path.GetDirectoryName(files[0]) && sentEvent.Paths != null &&
            sentEvent.Paths.OrderBy(p => p).SequenceEqual(files.OrderBy(p => p)), "send history paths match originals");
        Check(receivedEvent.Path == destination && receivedEvent.Paths != null &&
            receivedEvent.Paths.OrderBy(p => p).SequenceEqual(saved.OrderBy(p => p)), "receive history paths match locked destination");
        for (int i = 0; i < files.Length; i++)
        {
            using var src = File.OpenRead(files[i]);
            using var dst = File.OpenRead(saved[i]);
            var hash = await SHA256.HashDataAsync(dst);
            var expected = await SHA256.HashDataAsync(src);
            if (src.Length != dst.Length || !hash.SequenceEqual(expected))
                throw new InvalidDataException($"文件校验失败 {saved[i]}");
            Console.WriteLine($"MATCH {Path.GetFileName(saved[i])} {dst.Length} {Convert.ToHexString(hash)}");
        }
        return saved;
    }
}
