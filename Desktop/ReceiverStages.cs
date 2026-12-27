namespace HarmonyWin.Desktop;

// Only inbound milestones. Keep diagnostics independent of payloads and logs.
internal enum ReceiverStage
{
    TcpAccepted,
    FirstFrame,
    ShareOpening,
    FileOffer,
    ClosedEmpty,
    ClosedWithData
}
