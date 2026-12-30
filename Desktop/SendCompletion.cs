using System.Net.Sockets;
using LumiShare.Core.Protocol;

namespace LumiShare.Core.Transfer;

// The pinned ShareSender is made partial by build/SenderCompletion.targets.
public sealed partial class ShareSender
{
    internal int ConfirmedFiles { get; private set; }
    internal bool Unconfirmed { get; private set; }
    bool awaitingReceipt;

    void ResetReceipt()
    {
        ConfirmedFiles = 0;
        awaitingReceipt = Unconfirmed = false;
    }

    bool IsFinalDisconnect(Exception ex, CancellationToken ct) =>
        awaitingReceipt && !_peerCancelled && !ct.IsCancellationRequested &&
        ex is SocketException or IOException or TimeoutException or OperationCanceledException;

    SendResult MissingReceipt(TimeSpan elapsed)
    {
        Unconfirmed = true;
        return new SendResult(false, _currentSent, ConfirmedFiles, elapsed, "已发出，未收到确认", false);
    }

    async Task<byte[]?> ReadReplyAsync(TcpChannel file, bool allWritten, CancellationToken ct)
    {
        awaitingReceipt = allWritten;
        // Control and file sockets can finish in either order. Give the last
        // file receipt a chance to arrive even after a control-channel EOF.
        if (_controlClosed && !allWritten) throw new ProtocolException("对方关闭了控制通道");
        var frame = await file.TryReadDfileAsync(TimeSpan.FromMilliseconds(allWritten ? 1000 : 20), ct)
            .ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (_peerCancelled) throw new OperationCanceledException("对方取消");
        if (frame == null && _controlClosed) throw new EndOfStreamException("对方关闭了控制通道");
        return frame;
    }

    async Task<bool> ConfirmAsync(TcpChannel file, DfileCipher cipher, ushort transaction, byte[] inner,
        OutgoingFile[] batch, HashSet<ushort> sent, HashSet<ushort> done, CancellationToken ct)
    {
        // A DONE can be split or repeated. Count only IDs from this manifest
        // whose data was written. Empty files need no data packet.
        foreach (var id in ReadIds(inner))
        {
            if (batch.Any(f => f.Id == id && (f.Size == 0 || sent.Contains(id))) && done.Add(id))
                ConfirmedFiles++;
        }
        bool complete = done.Count == batch.Length;
        var ack = Wire.DfilePacket(7, 0, 0, transaction, Array.Empty<byte>());
        var packet = Wire.DfileSealControl(_fileKey, ack, cipher, UnixMicros());
        try
        {
            // One ACK per DONE. Some devices close immediately after the first.
            await file.WriteAsync(packet, TimeSpan.FromSeconds(8), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (complete && IsFinalDisconnect(ex, ct))
        {
            // The peer already confirmed every file in the last transaction.
            // Failure to echo that receipt cannot undo it.
            _log?.Invoke("[发送] 已收到全部文件确认，最后的应答未送达");
        }
        return complete;
    }
}
