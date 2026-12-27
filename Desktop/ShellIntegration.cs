using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace HarmonyWin.Desktop;

/// <summary>Per-user Explorer verb and single-instance activation. Never initiates a transfer.</summary>
internal sealed class ShellIntegration : IDisposable
{
    private const string Verb = @"Software\Classes\*\shell\HarmonyWin.Desktop.Send";
    private const string Owner = "HarmonyWin.Desktop.Send.v1";
    private static string Command => $"\"{Environment.ProcessPath}\" --send \"%1\"";

    public static bool MenuEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Verb);
            using var command = key?.OpenSubKey("command");
            return key?.GetValue("Owner") as string == Owner &&
                string.Equals(command?.GetValue(null) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Verb))
            {
                if (key == null && !value) return;
                if (key != null && key.GetValue("Owner") as string != Owner)
                    throw new InvalidOperationException("同名菜单项已被其他程序使用。");
            }

            if (value)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe) || string.Equals(Path.GetFileName(exe), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请用桌面版 EXE 启动后再启用右键发送。");
                using var key = Registry.CurrentUser.CreateSubKey(Verb);
                key.SetValue("Owner", Owner);
                key.SetValue("MUIVerb", "通过鸿传发送");
                key.SetValue("Icon", $"\"{exe}\",0");
                // Explorer starts one process per selected file. All requests append to the same window.
                key.SetValue("MultiSelectModel", "Document");
                using var command = key.CreateSubKey("command");
                command.SetValue("", Command);
            }
            else
            {
                Registry.CurrentUser.DeleteSubKeyTree(Verb, throwOnMissingSubKey: false);
            }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED
        }
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

    public static string[] ParseFiles(string[] args)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var arg in args)
        {
            // Accept ordinary absolute local files only. No UNC, device namespaces,
            // drive-relative names, alternate data streams or links through junctions.
            if (string.IsNullOrWhiteSpace(arg) || arg.Length < 4 || arg.Length > 32767 ||
                !char.IsAsciiLetter(arg[0]) || arg[1] != ':' || (arg[2] != '\\' && arg[2] != '/') ||
                arg.IndexOf(':', 2) >= 0) continue;
            try
            {
                var path = Path.GetFullPath(arg);
                if (new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram or DriveType.CDRom)) continue;
                var linked = false;
                for (var i = path.IndexOf('\\', 3); i > 0; i = path.IndexOf('\\', i + 1))
                {
                    if ((File.GetAttributes(path[..i]) & FileAttributes.ReparsePoint) == 0) continue;
                    linked = true;
                    break;
                }
                if (!linked && File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 && seen.Add(path))
                    result.Add(path);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
            {
                // An inaccessible item must not prevent the rest of the selection from opening.
            }
        }
        return result.ToArray();
    }

    private const int MaxMessage = 256 * 1024;
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private readonly CancellationTokenSource _stop = new();
    private NamedPipeServerStream? _pipe;
    private Task? _listener;

    public bool TryAcquire(string[] files)
    {
        using var user = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        var name = $"HarmonyWin.Desktop.v1.{user.User!.Value}.{process.SessionId}";
        try
        {
            // Keep this handle open between messages. MaxInstances=1 also arbitrates
            // simultaneous cold starts without a separate mutex and startup race.
            _pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, Options);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ForwardAsync(name, files).GetAwaiter().GetResult();
            return false;
        }
    }

    private static async Task ForwardAsync(string name, string[] files)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(files);
        if (data.Length > MaxMessage) throw new ArgumentException("文件路径过长，请分批添加。");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct = timeout.Token;
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, Options, TokenImpersonationLevel.Identification);
        await client.ConnectAsync(ct).ConfigureAwait(false);
        await client.WriteAsync(BitConverter.GetBytes(data.Length), ct).ConfigureAwait(false);
        await client.WriteAsync(data, ct).ConfigureAwait(false);
        var ack = new byte[1];
        await client.ReadExactlyAsync(ack, ct).ConfigureAwait(false);
        if (ack[0] != 1) throw new IOException("主窗口未收到请求。");
    }

    /// <summary>The callback runs off the UI thread. Use BeginInvoke on an existing window handle.</summary>
    public void Listen(Action<string[]> onFiles)
    {
        var pipe = _pipe ?? throw new InvalidOperationException("尚未建立接收通道。");
        if (_listener != null) throw new InvalidOperationException("已在监听。");
        var ct = _stop.Token;
        _listener = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(ct);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    var header = new byte[4];
                    await pipe.ReadExactlyAsync(header, timeout.Token);
                    int size = BitConverter.ToInt32(header);
                    if (size <= 0 || size > MaxMessage) continue;
                    var message = new byte[size];
                    await pipe.ReadExactlyAsync(message, timeout.Token);
                    var files = JsonSerializer.Deserialize<string[]>(message);
                    if (files == null || files.Length > 1024) continue;
                    onFiles(ParseFiles(files));
                    await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
                    // Disconnect discards unread data. Wait until the sender got its ACK.
                    if(await pipe.ReadAsync(header, timeout.Token)!=0) throw new IOException("命令尾部有额外数据");
                }
                catch (Exception ex) when (ex is IOException or JsonException or OperationCanceledException or InvalidOperationException)
                {
                    if (ct.IsCancellationRequested) return;
                    Debug.WriteLine(ex.Message);
                }
                finally
                {
                    try { pipe.Disconnect(); }
                    catch (Exception e) when (e is IOException or InvalidOperationException) { }
                }
            }
        });
    }

    public void Dispose()
    {
        _stop.Cancel();
        _pipe?.Dispose();
        _stop.Dispose();
    }
}
