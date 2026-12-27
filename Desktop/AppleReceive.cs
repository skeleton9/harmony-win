using System;
using System.IO;
using System.Buffers.Binary;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LumiShare.Core.Protocol;

namespace HarmonyWin.Desktop;

internal static class AppleReceive
{
    internal static bool IsApple(string opening) => HasField(opening, "PKG_NAME", true);
    internal static bool IsOpening(string opening) => HasField(opening, "CODE", false);

    // Only classify known control commands. Never persist the received string.
    internal static int CommandType(string? value) => value switch
    {
        null => 0, "senderCancel" or "user_reject" or "receiverCancel" => 1,
        "heartBeat" or "heartbeat" or "keepAlive" => 2, "previewOK" => 3,
        "user_confirm" => 4, _ => 5
    };

    static bool HasField(string text, string key, bool package)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            bool found = false;
            foreach (var field in doc.RootElement.EnumerateObject())
            {
                if (!field.NameEquals(key)) continue;
                if (found) return false;
                var value = field.Value;
                if (package ? value.ValueKind != JsonValueKind.String || !value.ValueEquals("com.huawei.nearby")
                            : value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int code) || code != 4)
                    return false;
                found = true;
            }
            return found;
        }
        catch (JsonException) { return false; }
    }
}

// Owned by one approved session. Only the control reader can advance it.
internal sealed class AppleMetadataExchange
{
    bool sent;
    bool addressReplied;
    // Some clients use an ordinary opening and send network information, then
    // their logical address and a periodic control message, in either timing order.
    // This is a compatibility hint after approval, not device authentication.
    enum Progress { Initial, Network, Address, Negotiating }
    bool commandSeen;
    Progress progress;
    internal void ObserveTag(ulong tag)
    {
        if (tag == 1) commandSeen = true;
        progress = (progress, tag) switch
        {
            (Progress.Initial, 4) => Progress.Network,
            (Progress.Network, 10) => Progress.Address,
            _ => progress
        };
    }
    internal void ObserveChannel() => progress = Progress.Negotiating;
    internal bool NeedsFallback => progress == Progress.Address && commandSeen && !sent;

    // Peers can echo our logical address reply using the same tag as their request.
    internal bool ShouldReplyToAddress()
    {
        if (addressReplied) return false;
        addressReplied = true;
        return true;
    }

    internal bool Started => sent;
    // Starting an exchange is not an acknowledgement of a remote message.
    // Reply only when the remote META arrives, using that message's sequence.
    internal (bool SendInfo, bool SendAck, ulong Seq) Start(ulong localSeq)
    {
        if (sent) return (false, false, localSeq);
        sent = true;
        return (true, false, localSeq);
    }

    internal (bool SendInfo, bool SendAck, ulong Seq) Reply(ulong peerSeq)
    {
        bool first = !sent;
        sent = true;
        return (first, true, peerSeq);
    }

    internal static async Task WriteAsync((bool SendInfo, bool SendAck, ulong Seq) plan,
        string name, string nodeId, Func<ChannelHeader, byte[], Task> send)
    {
        if (plan.SendInfo)
            await send(new ChannelHeader(Wire.PeerMetaFrame, 5, plan.Seq, 0, 0),
                Wire.BuildMetaInfo(name, nodeId, true)).ConfigureAwait(false);
        if (plan.SendAck)
            await send(new ChannelHeader(Wire.PeerMetaAckFrame, 5, plan.Seq, 0, 0),
                Wire.PeerMetaAck).ConfigureAwait(false);
    }
}

// Explicitly opt in for a single diagnostic run. No raw messages, network addresses,
// credentials, file information, peer IDs, or exception text go to this file.
internal sealed class ReceiveTrace
{
    internal enum Point
    {
        Approved, Control, Tag, Command, Fallback, Initiate, Reply, Ack, Channel, PreviewListen, PreviewConnected,
        PreviewConfirmed, FileListen, FileConnected, ControlClosed, ControlError, PreviewError,
        FileError, FileReady, Manifest, Complete, Timeout, Shape, PreviewRepeat, PreviewFrame, PreviewReady
    }

    readonly string? path;
    int remaining = 120;
    internal ReceiveTrace(string? path) => this.path = path;
    internal void Mark(Point stage, long a = 0, long b = 0, long c = 0)
    {
        if (path == null || Interlocked.Decrement(ref remaining) < 0) return;
        try
        {
            lock (this)
            {
                if (File.Exists(path) && new FileInfo(path).Length > 262144) return;
                File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {stage} {a} {b} {c}\n");
            }
        }
        catch (Exception) { /* An optional trace can never stop a transfer. */ }
    }
    internal void FrameShape(byte[] frame)
    {
        if (path == null) return;
        var body = frame.AsSpan(Wire.FrameHeaderSize);
        if (body.Length < Wire.FrameHeaderSize) { Mark(Point.Shape, -1); return; }
        uint type = BinaryPrimitives.ReadUInt32LittleEndian(body);
        uint sub = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(4));
        bool sized = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(20)) == body.Length - Wire.FrameHeaderSize;
        var known = type is Wire.PeerMetaFrame or Wire.PeerMetaAckFrame or Wire.ChannelBytes or Wire.FrameMagic;
        Mark(Point.Shape, known ? (long)type : 0, known && sub < 256 ? (long)sub : -1, sized ? 1 : 0);
    }
    internal void Error(Point stage, Exception e) => Mark(stage, e switch
    {
        JsonException => 1, InvalidOperationException => 2, FormatException => 3,
        System.Net.Sockets.SocketException => 4, TimeoutException => 5,
        EndOfStreamException => 9, InvalidDataException => 10, System.Security.Cryptography.CryptographicException => 11,
        LumiShare.Core.Transfer.ProtocolException => 12, ArgumentException => 13,
        IOException => 6, OperationCanceledException => 7, _ => 8
    });
}
