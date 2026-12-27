using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using LumiShare.Core.Network;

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

    static async Task<string[]> Send(TransferService sender, TransferService receiver, Peer peer,
        string[] files, long total, string destination)
    {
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
        try
        {
            sender.Enqueue(peer, files);
            await Task.WhenAll(tx.Task, rx.Task).WaitAsync(TimeSpan.FromMinutes(4));
        }
        finally
        {
            sender.Changed -= Changed;
            receiver.Changed -= Changed;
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
