using System.Net.Sockets;
using System.Security.Cryptography;
using HarmonyWin.Desktop;
using LumiShare.Core.Protocol;

internal static class CompletionTest
{
    static readonly TaskCompletionSource ackRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
    static readonly TaskCompletionSource<TransferEvent> rx = new(TaskCreationOptions.RunContinuationsAsynchronously);
    static readonly TaskCompletionSource<TransferEvent> tx = new(TaskCreationOptions.RunContinuationsAsynchronously);
    static string scenario = "";
    static int doneWrites, abortWrites, ackWrites, faults;

    // Change the fixture before the normal protocol encoder frames it.
    internal static byte[] DonePacket(ushort transaction, byte[] ids)
    {
        switch (scenario)
        {
            case "WrongTransaction": transaction++; break;
            case "Partial": ids = ids[..2]; break;
            case "Duplicate": ids.AsSpan(0, 2).CopyTo(ids.AsSpan(ids.Length - 2)); break;
            case "Foreign": ids[^2] = ids[^1] = 0xff; break;
            case "Abort": return Wire.DfilePacket(9, 0, 0, transaction, []);
        }
        return Wire.DfilePacket(6, 0, 0, transaction, ids);
    }

    internal static void ReadFrame(byte[] frame)
    {
        if (Wire.ParseDfileHeader(frame).Kind == 7) ackRead.TrySetResult();
    }

    internal static async Task<bool> SkipWrite(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        var kind = Wire.ParseDfileHeader(data.Span).Kind;
        if (kind == 6)
        {
            Interlocked.Increment(ref doneWrites);
            return scenario == "LostDone";
        }
        if (kind == 9) Interlocked.Increment(ref abortWrites);
        if (kind != 7) return false;
        int attempt = Interlocked.Increment(ref ackWrites);
        if (scenario == "AfterAck" && attempt > 1)
            await ackRead.Task.WaitAsync(TimeSpan.FromSeconds(8), ct);
        else if (scenario == "FirstAck" && attempt == 1)
            await rx.Task.WaitAsync(TimeSpan.FromSeconds(8), ct);
        else return false;
        Interlocked.Increment(ref faults);
        throw new SocketException((int)SocketError.ConnectionAborted);
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static async Task Main(string[] args)
    {
        var root = args[0];
        scenario = args[1];
        Directory.CreateDirectory(root);
        var files = Enumerable.Range(1, 7).Select(i => Path.Combine(root, $"test-{i}.bin")).ToArray();
        for (int i = 0; i < files.Length; i++)
            File.WriteAllBytes(files[i], RandomNumberGenerator.GetBytes(65537 + i));
        long total = files.Sum(f => new FileInfo(f).Length);
        TransferService Endpoint(string name) => new(Path.Combine(root, name),
            (offer, _) => Task.FromResult(offer.PeerIp == "127.0.0.1" &&
                offer.FileCount == files.Length && offer.TotalBytes == total), Path.Combine(root, name, "downloads"));
        await using var sender = Endpoint("sender");
        await using var receiver = Endpoint("receiver");
        sender.StartLoopback();
        var peer = receiver.StartLoopback();
        bool waiting = false;
        sender.Changed += e =>
        {
            if (e.Incoming) return;
            if (e.Done) tx.TrySetResult(e);
            else if (e.Bytes == total && e.Status == "等待设备确认") waiting = true;
        };
        receiver.Changed += e => { if (e.Done && e.Incoming) rx.TrySetResult(e); };
        sender.Enqueue(peer, files);
        await Task.WhenAll(tx.Task, rx.Task).WaitAsync(TimeSpan.FromSeconds(25));
        var sent = await tx.Task;
        var received = await rx.Task;
        Console.WriteLine($"{scenario}: tx={sent.Status} {sent.Bytes}/{sent.Total}, rx={received.Status} {received.Bytes}/{received.Total}, DONE={doneWrites}, ABORT={abortWrites}, ACK attempts={ackWrites}, faults={faults}");
        Check(sent.Bytes == total && received.Bytes == total && sent.Total == total && received.Total == total,
            "expected full byte counts");
        Check(scenario == "Abort" ? abortWrites == 1 && doneWrites == 0 && !received.Success
            : abortWrites == 0 && doneWrites == 1 && received.Success, "wrong receiver outcome");
        foreach (var file in files)
        {
            var saved = Path.Combine(receiver.Inbox, Path.GetFileName(file));
            Check(SHA256.HashData(File.ReadAllBytes(file)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(saved))),
                "saved file mismatch");
        }
        Check(!Directory.EnumerateFiles(receiver.Inbox, "*.part", SearchOption.AllDirectories).Any(), "orphaned partial file");
#if BASELINE
        Check(!waiting && !sent.Success && sent.Status.Contains("ConnectionAborted") &&
            ackRead.Task.IsCompletedSuccessfully && ackWrites == 2 && faults == 1,
            "v0.1.17 did not reproduce the redundant ACK failure");
        Console.WriteLine("REPRODUCED v0.1.17 false failure after first ACK and verified receipt.");
#else
        Check(waiting, "full bytes should show a wait for device confirmation before completion");
        var expected = scenario switch
        {
            "AfterAck" or "FirstAck" => files.Length,
            "Partial" => 1,
            "Duplicate" or "Foreign" => files.Length - 1,
            _ => 0
        };
        Check(sent.ConfirmedFiles == expected && ackWrites == (expected > 0 ? 1 : 0),
            $"expected {expected} confirmed files, got {sent.ConfirmedFiles}");
        if (scenario == "Abort")
            Check(!sent.Success && !sent.Unconfirmed && sent.Status == "接收端中止了本次传输",
                "explicit receiver abort must report failure even with full bytes");
        else if (scenario is "AfterAck" or "FirstAck")
            Check(sent.Success && !sent.Unconfirmed &&
                (scenario == "AfterAck" ? ackRead.Task.IsCompletedSuccessfully && faults == 0 : faults == 1),
                "expected success after valid DONE and one ACK attempt");
        else
            Check(!sent.Success && sent.Unconfirmed && sent.Status == "已发出，未收到确认",
                "missing or invalid confirmation must not report success");
        Console.WriteLine($"PASS {scenario}, confirmed {sent.ConfirmedFiles}/{files.Length}, all SHA-256 checks matched.");
#endif
    }
}
