using System.Threading.Channels;
using HarmonyWin.Desktop;

internal static class PendingLoopback
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidDataException("FAIL pending sends: " + label);
    }

    internal static async Task Run(string root)
    {
        var temp = Directory.CreateTempSubdirectory("HarmonyWin-Pending-");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
            var ct = timeout.Token;
            string Local(string name) => Path.Combine(temp.FullName, name);
            string[] pair = [Local("a.jpg"), Local("b.jpg")];
            foreach (var path in pair)
                File.Copy(Path.Combine(root, "validation", "files", "HarmonyWin-01-Photo.jpg"), path);
            string[] reversed = [pair[1], pair[0]], single = [pair[0]];

            var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var received = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            int offersB = 0, offersC = 0;
            await using var b = new TransferService(Local("B"), (offer, _) =>
            {
                Interlocked.Increment(ref offersB);
                if (offer.FileCount == 1) return Task.FromResult(true);
                waiting.TrySetResult();
                return decision.Task;
            }, Local("downloads-B"));
            await using var c = new TransferService(Local("C"), (_, _) =>
            {
                Interlocked.Increment(ref offersC);
                return Task.FromResult(false);
            }, Local("downloads-C"));
            await using var sender = new TransferService(Local("A"), (_, _) => Task.FromResult(false), Local("downloads-A"));
            var first = b.StartLoopback();
            var second = c.StartLoopback();
            sender.StartLoopback();
            b.Changed += e => { if (e.Incoming && e.Done) received.TrySetResult(e.Success); };

            // Snapshot inside the terminal callback, before the worker starts the next batch.
            var results = Channel.CreateUnbounded<(bool Success, bool Pending, SendState B, SendState C)>();
            int cancelOnce = 1;
            sender.Changed += e =>
            {
                if (e.Done)
                    results.Writer.TryWrite((e.Success, sender.HasPendingSends,
                        sender.GetSendState(first, pair), sender.GetSendState(second, pair)));
                // Cancel the first single-file attempt at connection start, before another consent dialog.
                else if (sender.GetSendState(first, single) == SendState.Sending &&
                         Interlocked.Exchange(ref cancelOnce, 0) == 1)
                    sender.Cancel();
            };

            sender.Enqueue(first, pair);
            await waiting.Task.WaitAsync(ct);
            Check(sender.HasPendingSends && sender.GetSendState(first, reversed) == SendState.Sending,
                "reordering retains the active batch");
            sender.Enqueue(first, pair);
            sender.Enqueue(first, reversed);
            sender.Enqueue(second, pair);
            sender.Enqueue(second, reversed);
            sender.Enqueue(first, single);
            sender.Enqueue(second, single);
            Check(sender.GetSendState(second, pair) == SendState.Queued &&
                  sender.GetSendState(second, reversed) == SendState.Queued &&
                  sender.GetSendState(first, single) == SendState.Queued &&
                  sender.GetSendState(second, single) == SendState.Queued, "independent batches queue");

            decision.SetResult(false);
            Check(await results.Reader.ReadAsync(ct) == (false, true, SendState.None, SendState.Queued),
                "rejection releases first batch with no duplicate");
            Check(await results.Reader.ReadAsync(ct) == (false, true, SendState.None, SendState.None),
                "second device receives only one offer");
            Check(await results.Reader.ReadAsync(ct) == (false, false, SendState.None, SendState.None) &&
                  cancelOnce == 0 && sender.GetSendState(first, single) == SendState.None &&
                  sender.GetSendState(second, single) == SendState.None, "cancel clears active and queued sends");

            sender.Enqueue(first, single);
            Check(await results.Reader.ReadAsync(ct) == (true, false, SendState.None, SendState.None) &&
                  await received.Task.WaitAsync(ct) && sender.GetSendState(first, single) == SendState.None &&
                  offersB == 2 && offersC == 1, "retry succeeds once and releases the batch");
            Console.WriteLine("PASS pending sends, reordered duplicates, rejection, cancellation and retry");
        }
        finally { temp.Delete(recursive: true); }
    }
}
