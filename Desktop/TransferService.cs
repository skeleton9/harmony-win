using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using LumiShare.Core;
using LumiShare.Core.Network;
using LumiShare.Core.Protocol;
using LumiShare.Core.Transfer;

namespace HarmonyWin.Desktop;

public sealed record TransferEvent(bool Incoming, string PeerName, string FileName,
    string Status, long Bytes, long Total, bool Done = false, bool Success = false, string? Path = null, string[]? Paths = null,
    bool Unconfirmed = false, int? ConfirmedFiles = null);

internal enum SendState { None, Queued, Sending }

// Each Enqueue is one confirmation. Changed and confirm may run on worker threads.
public sealed class TransferService : IAsyncDisposable
{
    public const string DeviceName = "HarmonyWin-Lenovo";
    readonly string identityPath;
    readonly string inboxPath;
    volatile string inbox;
    readonly Func<IncomingOffer, CancellationToken, Task<bool>> confirm;
    readonly object gate = new();
    readonly Queue<Batch> queue = new();
    readonly CancellationTokenSource lifetime = new();
    DeviceIdentity? identity;
    LanDiscovery? discovery;
    ShareReceiver? receiver;
    CancellationTokenSource? sending;
    Batch? active;
    Task? worker;
    bool stopped;
    bool testing;
    sealed record Batch(Peer Peer, string[] Files);

    public string DefaultInbox { get; }
    public string Inbox => inbox;
    public event Action<TransferEvent>? Changed;

    public TransferService(string projectRoot, Func<IncomingOffer, CancellationToken, Task<bool>> confirm,
        string? downloadsDirectory = null)
    {
        var root = Path.GetFullPath(projectRoot);
        identityPath = Path.Combine(root, "state", "pc.pem");
        inboxPath = Path.Combine(root, "state", "inbox.txt");
        DefaultInbox = downloadsDirectory == null
            ? InboxLocation.DefaultPath() : InboxLocation.UnderDownloads(downloadsDirectory);
        inbox = ReadInbox();
        this.confirm = confirm;
    }

    string ReadInbox()
    {
        try
        {
            var saved = File.ReadAllText(inboxPath).Trim();
            // Keep a disconnected drive selected. Never redirect a transfer silently.
            return saved.Length == 0 ? DefaultInbox : LocalPath(saved);
        }
        catch (FileNotFoundException) { return DefaultInbox; }
        catch (DirectoryNotFoundException) { return DefaultInbox; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return ""; // Ask for a fresh selection before receiving.
        }
    }

    static string LocalPath(string path)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path[2] is not ('\\' or '/') || path.IndexOf(':', 2) >= 0)
            throw new ArgumentException("请选择本地磁盘上的文件夹。");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    static DriveInfo CheckDirectory(string path)
    {
        if (path.Length == 0 || !Directory.Exists(path))
            throw new IOException("接收文件夹不可用，请连接磁盘或重新选择文件夹。");
        var drive = new DriveInfo(Path.GetPathRoot(path)!);
        if (drive.DriveType == DriveType.Network)
            throw new IOException("请选择本地磁盘上的文件夹。");
        return drive;
    }

    static void CheckWritable(string path)
    {
        try
        {
            using var probe = new FileStream(Path.Combine(path, Path.GetRandomFileName()), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException("无法写入接收文件夹，请检查权限或更换文件夹。", ex);
        }
    }

    public void SetInbox(string directory)
    {
        var path = LocalPath(directory.Trim());
        CheckDirectory(path);
        CheckWritable(path);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(stopped, this);
            Directory.CreateDirectory(Path.GetDirectoryName(inboxPath)!);
            var temp = inboxPath + ".tmp";
            File.WriteAllText(temp, path.Equals(DefaultInbox, StringComparison.OrdinalIgnoreCase) ? "" : path);
            File.Move(temp, inboxPath, true);
            inbox = path;
        }
    }

    public void ResetInbox()
    {
        Directory.CreateDirectory(DefaultInbox);
        SetInbox(DefaultInbox);
    }

    public void Start() => StartCore(false);
    public Peer StartLoopback() => StartCore(true);

    Peer StartCore(bool loopback)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(stopped, this);
            if (receiver != null) throw new InvalidOperationException("收发服务已启动");
            testing = loopback;
            identity = DeviceIdentity.LoadOrCreate(identityPath);
            receiver = new ShareReceiver(identity, DeviceName, new ShareReceiverOptions
            {
                // The listener creates this folder on startup. Do not create a second inbox for custom users.
                ReceiveDirectory = ListenerDirectory(), AllowAll = false, AutoAcceptTrusted = false,
                ConsentTimeout = TimeSpan.FromSeconds(30),
                IdleTimeout = TimeSpan.FromSeconds(45)
            }, RequestAsync, progress: Progress);
            if (!loopback && Environment.GetEnvironmentVariable("HARMONYWIN_RECEIVE_TRACE") == "1")
                receiver.TracePath = Path.Combine(Path.GetDirectoryName(identityPath)!, "receive-stages.log");
            receiver.Completed += Completed;
            receiver.Start(loopback ? (ushort)0 : (ushort)5684);
            if (!loopback)
            {
                discovery = new LanDiscovery(identity, receiver.Port, DeviceName);
                discovery.Start();
            }
            return new Peer { Id = identity.Identity, Name = DeviceName, Ip = "127.0.0.1",
                Port = receiver.Port, Kind = PeerKind.Phone, Accepts = true };
        }
    }

    string ListenerDirectory()
    {
        // Keep the listener available even if a redirected drive is offline.
        // Every accepted request supplies its own verified destination in RequestAsync.
        var selected = Inbox;
        if (selected == DefaultInbox)
        {
            try { Directory.CreateDirectory(selected); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Path.GetTempPath(); }
        }
        return Directory.Exists(selected) ? selected : Path.GetTempPath();
    }

    public void Scan() => discovery?.ScanNow();

    // Keep each selection tied to the endpoint that the user saw.
    static Peer Copy(Peer p) => new()
    {
        Id = p.Id, Ip = p.Ip, Port = p.Port, Name = p.Name, Kind = p.Kind,
        Brand = p.Brand, Model = p.Model, Transport = p.Transport, Accepts = p.Accepts, LastSeen = p.LastSeen,
        FirstSeen = p.FirstSeen, LastEndpointChange = p.LastEndpointChange
    };

    public Peer[] Peers
    {
        get
        {
            var d = discovery;
            return d == null ? [] : SelectPeers(d.Peers, d.Nics);
        }
    }

    internal static Peer[] SelectPeers(IEnumerable<Peer> peers, IReadOnlyList<LocalNic> nics) =>
        peers.Where(p => p.IsVisible && p.Port != 0 && !string.IsNullOrWhiteSpace(p.Id) &&
            p.Kind is PeerKind.Phone or PeerKind.Tablet or PeerKind.Pad or PeerKind.Computer &&
            Wire.IsPrivateIpv4(p.Ip) && IPAddress.TryParse(p.Ip, out var ip) &&
            !nics.Any(n => n.Address.Equals(ip)) && nics.Any(n => n.Contains(ip)))
            .Select(Copy).OrderByDescending(p => p.Accepts).ThenBy(p => p.Name).ThenBy(p => p.Ip).ToArray();

    internal static bool SameTarget(Peer p, Peer target) =>
        p.Id == target.Id && p.Kind == target.Kind && p.Name == target.Name && p.Endpoint == target.Endpoint;

    internal bool HasPendingSends
    {
        get { lock (gate) return active != null || queue.Count != 0; }
    }

    internal SendState GetSendState(Peer peer, string[] paths)
    {
        lock (gate) return FindBatch(peer, paths);
    }

    // Both the picker and Enqueue supply unique, absolute paths. Reordering
    // them doesn't make a new batch, but choosing a different device does.
    SendState FindBatch(Peer peer, string[] paths)
    {
        HashSet<string>? selected = null;
        bool Matches(Batch batch) => batch.Files.Length == paths.Length && SameTarget(batch.Peer, peer) &&
            (selected ??= new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase)).SetEquals(batch.Files);
        if (active != null && Matches(active)) return SendState.Sending;
        return queue.Any(Matches) ? SendState.Queued : SendState.None;
    }

    public void Enqueue(Peer peer, IEnumerable<string> files)
    {
        var paths = files.Select(ValidateFile).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (paths.Length == 0) throw new ArgumentException("请先选择文件");
        if (paths.Length > Wire.MaxManifestEntries)
            throw new ArgumentException($"一次最多发送 {Wire.MaxManifestEntries} 个文件");
        var batch = new Batch(Copy(peer), paths);
        CheckPeer(batch.Peer);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(stopped, this);
            if (FindBatch(batch.Peer, paths) != SendState.None) return;
            queue.Enqueue(batch);
            worker ??= Task.Run(DrainAsync);
        }
    }

    void CheckPeer(Peer target)
    {
        if (target.Port == 0 || !target.Accepts)
            throw new InvalidOperationException("设备未提供可用的接收端口。");
        if (testing && target.Ip == "127.0.0.1") return;
        if (!Peers.Any(p => p.Accepts && SameTarget(p, target)))
            throw new InvalidOperationException("设备已离线或地址已改变，请刷新并重新选择");
    }

    string ValidateFile(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//"))
            throw new ArgumentException("请选择本地文件");
        var full = Path.GetFullPath(path);
        if (full.Equals(identityPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("不能发送本机身份密钥");
        if (!File.Exists(full)) throw new IOException($"文件不存在或无法读取：{Path.GetFileName(path)}");
        return full;
    }

    public void Cancel()
    {
        lock (gate)
        {
            queue.Clear();
            sending?.Cancel();
        }
    }

    async Task DrainAsync()
    {
        while (true)
        {
            Batch batch;
            using var cancel = new CancellationTokenSource();
            lock (gate)
            {
                if (stopped || queue.Count == 0) { worker = null; return; }
                active = batch = queue.Dequeue();
                sending = cancel;
            }
            TransferEvent result;
            try { result = await SendAsync(batch, cancel.Token).ConfigureAwait(false); }
            finally { lock (gate) { active = null; sending = null; } }
            // A completion handler may retry immediately, even if no progress was reported.
            Publish(result);
        }
    }

    async Task<TransferEvent> SendAsync(Batch batch, CancellationToken ct)
    {
        var (peer, files) = batch;
        var label = files.Length == 1 ? Path.GetFileName(files[0]) : $"{files.Length} 个文件";
        var open = new List<FileStream>();
        long total = 0, sent = 0, next = 0;
        SendPhase? previous = null;
        void Report(SendProgress p)
        {
            if (p.Phase is SendPhase.Completed or SendPhase.Failed or SendPhase.Cancelled) return;
            bool awaiting = p.Phase == SendPhase.Transferring && total > 0 && p.Bytes == total;
            bool justWritten = awaiting && sent < total;
            sent = p.Bytes;
            if (!justWritten && previous == p.Phase && Environment.TickCount64 < next) return;
            next = Environment.TickCount64 + 100;
            previous = p.Phase;
            var status = p.Phase switch
            {
                SendPhase.Connecting => "连接设备",
                SendPhase.Handshaking => "建立连接",
                SendPhase.WaitingApproval => "等待对方接收",
                SendPhase.PreparingChannels => "准备发送",
                SendPhase.Transferring when awaiting => "等待设备确认",
                _ => "正在发送"
            };
            Publish(new(false, peer.Name, awaiting ? label : p.CurrentFile ?? label, status, p.Bytes, total));
        }
        try
        {
            // Hold read handles while the other device is asking for approval.
            foreach (var path in files)
            {
                ct.ThrowIfCancellationRequested();
                var stream = File.OpenRead(ValidateFile(path));
                open.Add(stream);
                total = checked(total + stream.Length);
            }
            CheckPeer(peer);
            var sender = new ShareSender(identity!, DeviceName, new ShareSenderOptions
            {
                FileChannels = 1, AutoRetry = false,
                // Upstream counts only the final block of each flushed batch.
                // Flush per protocol block to keep byte counts exact.
                BatchBytes = 1
            });
            var result = await sender.SendAsync(peer, files, Report, ct).ConfigureAwait(false);
            var ok = result.Success && sender.ConfirmedFiles == files.Length && result.Files == files.Length && result.Bytes == total;
            var status = ok ? "发送完成" : result.Error ?? "对方未完整接收";
            return new(false, peer.Name, label, status, result.Bytes, total, true, ok,
                files.Length == 1 ? files[0] : Path.GetDirectoryName(files[0]), files,
                sender.Unconfirmed, sender.ConfirmedFiles);
        }
        catch (Exception ex)
        {
            return new(false, peer.Name, label, ct.IsCancellationRequested ? "已取消" : ex.Message,
                sent, total, true);
        }
        finally { foreach (var file in open) file.Dispose(); }
    }

    // ReceiveProgress lacks a session id. Keep one incoming transfer active and
    // never reuse a previous confirmation, even if the phone retries immediately.
    IncomingOffer? incoming;
    long nextProgress;
    bool receivedData;

    async Task<ReceiveDecision> RequestAsync(IncomingOffer offer, CancellationToken ct)
    {
        if (testing && offer.PeerIp != "127.0.0.1") return new(false);
        var name = Peers.FirstOrDefault(p => p.Ip == offer.PeerIp)?.Name ?? offer.PeerIp;
        offer = offer with { KnownName = name };
        var label = $"{offer.FileCount} 个文件";
        var destination = Inbox;
        lock (gate)
        {
            if (stopped || incoming != null) return new(false);
            incoming = offer;
            receivedData = false;
            nextProgress = 0;
        }
        bool accepted = false;
        try
        {
            if (offer.FileCount is <= 0 or > Wire.MaxManifestEntries || offer.TotalBytes < 0 || offer.Folders != 0)
                throw new IOException("请选择文件直接分享，不支持文件夹");
            if (CheckDirectory(destination).AvailableFreeSpace < offer.TotalBytes)
                throw new IOException("接收磁盘空间不足");
            if (!await confirm(offer, ct).WaitAsync(ct).ConfigureAwait(false))
                return new(false);
            CheckWritable(destination);
            ct.ThrowIfCancellationRequested();
            accepted = true;
            Publish(new(true, name, label, "准备接收", 0, offer.TotalBytes));
            _ = WatchOpeningAsync(offer);
            return new(true, destination);
        }
        catch (OperationCanceledException) { return new(false); }
        catch (Exception ex)
        {
            Publish(new(true, name, label, ex.Message, 0, offer.TotalBytes, true));
            return new(false);
        }
        finally
        {
            if (!accepted) lock (gate) incoming = null;
        }
    }

    // A disconnect just before user_confirm may not raise Completed in the core.
    async Task WatchOpeningAsync(IncomingOffer offer)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(60), lifetime.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        lock (gate)
        {
            if (!ReferenceEquals(incoming, offer) || receivedData) return;
            incoming = null;
        }
        Publish(new(true, offer.KnownName!, $"{offer.FileCount} 个文件", "连接已中断，请重新分享",
            0, offer.TotalBytes, true));
    }

    void Progress(ReceiveProgress p)
    {
        IncomingOffer? session;
        lock (gate)
        {
            session = incoming;
            if (session == null || Environment.TickCount64 < nextProgress) return;
            receivedData = true;
            nextProgress = Environment.TickCount64 + 100;
        }
        Publish(new(true, session.KnownName!, p.CurrentFile ?? $"{session.FileCount} 个文件",
            "正在接收", p.Bytes, session.TotalBytes));
    }

    void Completed(ReceiveOutcome result)
    {
        IncomingOffer? session;
        lock (gate)
        {
            session = incoming;
            if (session == null || session.PeerIp != result.PeerIp ||
                session.PublicFingerprint != result.Fingerprint) return;
            incoming = null;
        }
        var saved = result.Saved.ToArray();
        var valid = result.Success && saved.Length == session.FileCount && result.Bytes == session.TotalBytes &&
                    saved.All(File.Exists);
        var label = saved.Length == 1 ? Path.GetFileName(saved[0]) : $"{session.FileCount} 个文件";
        Publish(new(true, session.KnownName!, label, valid ? "接收完成" : result.Error ?? "接收未完成",
            result.Bytes, session.TotalBytes, true, valid, saved.Length == 1 ? saved[0] : result.Destination, saved));
    }

    void Publish(TransferEvent e)
    {
        if (lifetime.IsCancellationRequested) return;
        try { Changed?.Invoke(e); }
        catch (InvalidOperationException) when (lifetime.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        Task? pending;
        lock (gate)
        {
            if (stopped) return;
            stopped = true;
            lifetime.Cancel();
            Cancel();
            pending = worker;
        }
        if (discovery != null) await discovery.DisposeAsync().ConfigureAwait(false);
        if (receiver != null) await receiver.DisposeAsync().ConfigureAwait(false);
        if (pending != null) await pending.ConfigureAwait(false);
        lifetime.Dispose();
    }
}
