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
        var sandbox = Path.Combine(root, "state", "loop-" + Guid.NewGuid().ToString("N"));
        var total = files.Sum(f => new FileInfo(f).Length);
        TransferService Endpoint(string name) => new(Path.Combine(sandbox, name),
            (o, _) => Task.FromResult(o.PeerIp == "127.0.0.1" && o.FileCount == files.Length && o.TotalBytes == total));
        await using var a = Endpoint("A");
        await using var b = Endpoint("B");
        var endpointA = a.StartLoopback();
        var endpointB = b.StartLoopback();
        var received = await Send(a, b, endpointB, files, total);
        await Send(b, a, endpointA, received, total);
        Console.WriteLine($"PASS two-way loopback, {total} bytes per direction. {sandbox}");
    }

    static async Task<string[]> Send(TransferService sender, TransferService receiver, Peer peer,
        string[] files, long total)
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
        var saved = files.Select(f => Path.Combine(receiver.Inbox, Path.GetFileName(f))).ToArray();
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
