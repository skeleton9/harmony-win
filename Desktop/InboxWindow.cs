using static HarmonyWin.Desktop.Style;

namespace HarmonyWin.Desktop;

internal sealed partial class MainWindow
{
    void UpdateInboxTip() => tips.SetToolTip(folder,
        service.Inbox.Length > 0 ? service.Inbox : "请重新选择接收文件夹");

    void OpenInbox()
    {
        if (Directory.Exists(service.Inbox)) OpenDir(service.Inbox);
        else ChangeInbox();
    }

    void ChangeInbox()
    {
        if (!Enabled) return;
        ActivateWithFiles([]);
        using var window = new InboxWindow(service) { Icon = Icon };
        if (window.ShowDialog(this) == DialogResult.OK) UpdateInboxTip();
    }
}

internal sealed class InboxWindow : Form
{
    const string Hint = "仅对新的接收请求生效，已有文件不会移动。";

    internal InboxWindow(TransferService service)
    {
        Text = "更改接收文件夹";
        Font = Face();
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new(this.Px(532), this.Px(204));

        var title = MainWindow.LabelOf("文件保存位置", 12, true);
        var frame = new Card();
        var path = new TextBox {
            Text = service.Inbox, AccessibleName = "接收文件夹", PlaceholderText = "输入或浏览本地文件夹",
            BorderStyle = BorderStyle.None, ForeColor = Ink, Font = Face()
        };
        var browse = new ActionButton("浏览", FolderIcon);
        var hint = MainWindow.LabelOf(Hint, 9.5f, false, Grey);
        var reset = new ActionButton("恢复默认", "\uE7A7", quiet: true);
        var cancel = new ActionButton("取消") { DialogResult = DialogResult.Cancel };
        var save = new ActionButton("保存", primary: true);
        Controls.AddRange([title, frame, browse, hint, reset, cancel, save]);
        frame.Controls.Add(path);
        title.Box(24, 14, 484, 32);
        frame.Box(22, 54, 386, 42);
        path.Box(13, 11, 360, 22);
        browse.Box(416, 54, 94, 42);
        hint.Box(25, 99, 482, 29);
        reset.Box(12, 142, 112, 40);
        cancel.Box(304, 142, 96, 40);
        save.Box(410, 142, 100, 40);
        AcceptButton = save;
        CancelButton = cancel;
        ActiveControl = path;
        frame.Click += (_, _) => path.Focus();
        void Describe(string text, bool error = false)
        {
            hint.Text = text;
            hint.ForeColor = error ? Style.Error : Grey;
        }
        if (!Directory.Exists(service.Inbox))
            Describe("当前文件夹不可用，请连接磁盘或重新选择文件夹。", true);
        path.TextChanged += (_, _) => Describe(Hint);
        browse.Click += (_, _) => {
            using var picker = new FolderBrowserDialog {
                Description = "选择接收文件夹", UseDescriptionForTitle = true,
                InitialDirectory = Directory.Exists(service.Inbox) ? service.Inbox : service.DefaultInbox,
                ShowNewFolderButton = true
            };
            if (picker.ShowDialog(this) == DialogResult.OK) path.Text = picker.SelectedPath;
        };
        reset.Click += (_, _) => path.Text = service.DefaultInbox;
        save.Click += (_, _) => {
            try {
                var selected = path.Text.Trim().Trim('"');
                if (selected.Equals(service.DefaultInbox, StringComparison.OrdinalIgnoreCase))
                    service.ResetInbox();
                else
                    service.SetInbox(selected);
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
                Describe(ex.Message, true);
                path.Focus();
            }
        };
    }
}
