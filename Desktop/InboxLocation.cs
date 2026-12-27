using System;
using System.IO;
using System.Runtime.InteropServices;

public static class InboxLocation
{
    // FOLDERID_Downloads follows the location the user selected in Explorer.
    static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");

    [DllImport("shell32.dll", ExactSpelling = true)]
    static extern int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr token,
        [MarshalAs(UnmanagedType.LPWStr)] out string path);

    public static string DefaultPath() => UnderDownloads(DownloadsPath());

    public static string UnderDownloads(string directory) =>
        Path.Combine(directory, "harmony-win-received");

    static string DownloadsPath()
    {
        const uint dontVerify = 0x4000; // Resolve the configured path even before the folder exists.
        if (SHGetKnownFolderPath(in Downloads, dontVerify, IntPtr.Zero, out var path) >= 0 &&
            !string.IsNullOrWhiteSpace(path))
            return path;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(profile)) throw new IOException("无法定位系统下载目录。");
        return Path.Combine(profile, "Downloads");
    }
}
