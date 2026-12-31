using System.Reflection;
using HarmonyWin.Desktop;
using LumiShare.Core.Network;

// Deliberately never invoke DesktopProgram.Main, Show, OnShown or Application.Run.
internal static class UiSmoke
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("FAIL " + label);
        Console.WriteLine("PASS " + label);
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--loopback", var root])
        {
            PendingLoopback.Run(root).GetAwaiter().GetResult();
            Loopback.Run(root).GetAwaiter().GetResult();
            return 0;
        }
        AppleReceiveTests.Run();
        var computers = ComputerDiscoveryTests.Run(Check);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        DpiTests.Run(Check);
        string[] paths = Directory.GetFiles(args[0], "HarmonyWin-*").Order().ToArray();
        Check(paths.Select(Path.GetExtension).SequenceEqual([".jpg", ".mp4", ".zip"]), "fixture types");
        Type type = typeof(MainWindow);
        using var form = new MainWindow();
        T Get<T>(string field) => (T)type.GetField(field, Private)!.GetValue(form)!;
        void Set(string field, object value) => type.GetField(field, Private)!.SetValue(form, value);
        var tray = Get<NotifyIcon>("tray");
        var files = Get<Rows>("files");
        var peers = Get<Rows>("peers");
        var send = Get<Control>("send");
        var drop = Get<Control>("drop");
        var service = Get<TransferService>("service");
        bool NeverStarted() => !form.Visible && !Get<System.Windows.Forms.Timer>("pulse").Enabled &&
            new[]{"receiver","discovery"}.All(n=>typeof(TransferService).GetField(n,Private)!.GetValue(service)==null);
        Check(NeverStarted(), "no window, timer or network startup");
        Check(tray.Visible && tray.Icon != null && tray.ContextMenuStrip?.Items.Count >= 3, "tray icon and context menu initialized");
        Check(new[] { Get<Popup>("menu"), tray.ContextMenuStrip! }.All(m =>
            m.Items.OfType<ToolStripMenuItem>().Count(i => i.Text == "更改接收文件夹") == 1),
            "settings and tray each offer the inbox command");
        Check(Get<ToolTip>("tips").GetToolTip(Get<Control>("folder"))?.Contains(service.Inbox) == true,
            "folder tooltip includes the current inbox");
        Check(!send.Enabled && files.Items.Count == 0, "empty list cannot send");
        DpiTests.CheckLayout(form,Check);

        // Pretend the service is ready, to test selection independently of startup.
        Set("ready", true);
        Check(ShellIntegration.ParseFiles([@"\\?\" + paths[0],paths[0]]).SequenceEqual(paths[..1]),
            "extended local drive path accepted and deduplicated");
        Check(ShellIntegration.ParseFiles([@"\\?\UNC\host\share\a.txt", @"\\host\share\a.txt",
            @"\\.\C:\a.txt", paths[0]+":stream"]).Length == 0, "reject network, device and stream paths");
        Check(ShellIntegration.ParseFiles([Path.GetDirectoryName(paths[0])!,paths[0]],out var issue)
            .SequenceEqual(paths[..1]) && issue?.Contains("文件夹")==true, "mixed drop retains local file and reports directory");
        void Drop(Control target, IDataObject data)
        {
            Check(target.AllowDrop, $"{target.GetType().Name} accepts drops");
            var e = new DragEventArgs(data, 1, 1, 1, DragDropEffects.Copy, DragDropEffects.None);
            typeof(Control).GetMethod("OnDragEnter", Private)!.Invoke(target, [e]);
            Check(e.Effect == DragDropEffects.Copy, "DragEnter negotiated copy");
            typeof(Control).GetMethod("OnDragDrop", Private)!.Invoke(target, [e]);
        }
        var first = paths[0];
        if (args.Length == 2)
        {
            first = Path.Combine(args[1], Path.GetFileName(first));
            Check(ShellIntegration.ParseFiles([first,paths[0]]).SequenceEqual(paths[..1]),
                "junction and direct path resolve to a single local file");
        }
        Drop(drop, ShellDrop.Create([first]));
        string[] Listed() => files.Items.Cast<Pick>().Select(f=>f.Path).ToArray();
        Check(Listed().SequenceEqual(paths[..1]), "Windows shell drop onto empty selection");
        Drop(files, ShellDrop.Create(paths[1..]));
        Check(Listed().SequenceEqual(paths), "Windows shell drop appends video and archive in order");
        Drop(files, new DataObject(DataFormats.FileDrop, paths));
        Drop(form, ShellDrop.Create(paths));
        Check(Listed().SequenceEqual(paths), "duplicate drops did not duplicate files");
        Check(peers.SelectedIndex == -1 && !send.Enabled, "no device selected, send disabled");
        peers.Items.Add(new Peer{Id="local-test",Name="fixture",Ip="127.0.0.1",Kind=PeerKind.Phone,Accepts=true,Port=12345});
        peers.SelectedIndex=0;
        Check(send.Enabled, "send enabled after explicit device selection");
        peers.SelectedIndex=-1;
        Check(!send.Enabled, "send disabled after deselection");
        peers.Items.Add(new Peer{Id="inactive",Name="fixture",Ip="127.0.0.1",Kind=PeerKind.Phone,Accepts=false,Port=12346});
        peers.SelectedIndex=1;
        Check(!send.Enabled && Listed().SequenceEqual(paths), "unavailable receiver retains all pending files");
        peers.SelectedIndex=0;
        Check(send.Enabled && send.Text.Contains("发送"), "regular phone still supports sending");
        peers.Items.Add(computers.Ready);
        peers.Items.Add(computers.Idle);
        peers.SelectedIndex=2;
        Check(send.Enabled && send.Text.Contains("发送") && Listed().SequenceEqual(paths),
            "selecting a ready computer enables sending the staged files");
        peers.SelectedIndex=3;
        Check(!send.Enabled && Listed().SequenceEqual(paths) && NeverStarted(),
            "a visible computer with receiving off cannot send or discard staged files");

        // Hold the worker idle so the real button handler can enqueue a loopback
        // batch without starting a listener, sending packets or showing a prompt.
        var testing = typeof(TransferService).GetField("testing", Private)!;
        var worker = typeof(TransferService).GetField("worker", Private)!;
        void Click(Control button) => typeof(Control).GetMethod("OnClick", Private)!.Invoke(button, [EventArgs.Empty]);
        worker.SetValue(service, Task.CompletedTask);
        testing.SetValue(service, true);
        try
        {
            peers.SelectedIndex=0;
            var target=(Peer)peers.SelectedItem!;
            Click(send);
            Check(Listed().SequenceEqual(paths) && !send.Enabled && send.Text.Contains("排队") &&
                service.GetSendState(target, paths)==SendState.Queued, "submit retains the entire list and blocks a duplicate");
            peers.SelectedIndex=2;
            Check(send.Enabled && Listed().SequenceEqual(paths), "same selection available for another device");
            peers.SelectedIndex=0;
            ClickDelete(files,0);
            Check(send.Enabled && Listed().SequenceEqual(paths.Skip(1)) &&
                service.GetSendState(target,paths)==SendState.Queued, "editing the selection leaves the submitted snapshot alone");
            form.AddFiles([paths[0]]);
            Check(!send.Enabled, "re-adding the same file in a different order does not enable duplicate submission");
            Click(Get<Control>("cancel"));
            Check(!service.HasPendingSends && send.Enabled && Listed().SequenceEqual(paths.Skip(1).Append(paths[0])),
                "cancel keeps the edited list and immediately enables retry");
            Click(send);
            Click(Get<Control>("clear"));
            Check(files.Items.Count==0 && !send.Enabled && paths.All(File.Exists) &&
                service.GetSendState(target,paths)==SendState.Queued, "manual clear affects only the selection");
        }
        finally
        {
            service.Cancel();
            testing.SetValue(service,false);
            worker.SetValue(service,null);
        }
        peers.SelectedIndex=-1;

        CheckHistory(form);

        Set("askedAboutTray", true); // suppress first-close balloon on user's desktop
        var closing = new FormClosingEventArgs(CloseReason.UserClosing, false);
        type.GetMethod("OnFormClosing", Private)!.Invoke(form, [closing]);
        Check(closing.Cancel && !form.Visible && !form.IsDisposed && tray.Visible, "user close cancelled, tray retained");
        Check(NeverStarted(), "no service started during test");
        service.DisposeAsync().AsTask().GetAwaiter().GetResult();
        form.Dispose();
        Check(!tray.Visible, "test tray icon removed on dispose");
        return 0;
    }

    static void CheckInbox(DirectoryInfo temp)
    {
        static IEnumerable<Control> Children(Control parent) =>
            parent.Controls.Cast<Control>().SelectMany(c => Children(c).Prepend(c));
        static TextBox PathBox(InboxWindow dialog) => Children(dialog).OfType<TextBox>().Single();
        static void Click(InboxWindow dialog, string title)
        {
            var button = dialog.Controls.OfType<Button>().Single(b => b.Text == title);
            typeof(Control).GetMethod("OnClick", Private)!.Invoke(button, [EventArgs.Empty]);
        }
        var downloads = temp.CreateSubdirectory("模拟 下载").FullName;
        var expected = Path.Combine(downloads, "harmony-win-received");
        var service = new TransferService(temp.FullName, (_, _) => Task.FromResult(false), downloads);
        try
        {
            Check(service.DefaultInbox == expected && service.Inbox == expected,
                "inbox dialog uses only simulated Downloads");
            var selected = temp.CreateSubdirectory("测试 收件箱").FullName;
            using (var edit = new InboxWindow(service))
            {
                var box = PathBox(edit);
                Check(!edit.Visible && box.Text == service.DefaultInbox &&
                    edit.Controls.OfType<Button>().Any(b => b.Text == "浏览"), "inbox dialog starts with default path and browse button");
                box.Text = selected;
                Click(edit, "保存");
                Check(edit.DialogResult == DialogResult.OK && service.Inbox == selected, "save custom inbox");
            }
            using (var edit = new InboxWindow(service))
            {
                var box = PathBox(edit);
                Check(box.Text == selected, "reopening displays saved inbox");
                box.Text = Path.Combine(temp.FullName, "missing");
                var labels = Children(edit).OfType<Label>().ToDictionary(l => l, l => l.Text);
                Click(edit, "保存");
                Check(edit.DialogResult == DialogResult.None && service.Inbox == selected &&
                    labels.Any(p => p.Key.Text != p.Value && p.Key.Text.Length > 0),
                    "invalid inbox shows an inline error and keeps saved path");
                Click(edit, "恢复默认");
                Check(box.Text == service.DefaultInbox && service.Inbox == selected, "reset edits the draft only");
                Click(edit, "取消");
                Check(edit.DialogResult != DialogResult.OK && service.Inbox == selected, "cancel discards draft");
            }
            using var reset = new InboxWindow(service);
            Click(reset, "恢复默认");
            Click(reset, "保存");
            Check(reset.DialogResult == DialogResult.OK && service.Inbox == expected && Directory.Exists(expected),
                "save commits default inbox under simulated Downloads");
        }
        finally { service.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        var redirected = temp.CreateSubdirectory("重定向 下载").FullName;
        var reopened = new TransferService(temp.FullName, (_, _) => Task.FromResult(false), redirected);
        try
        {
            using var edit = new InboxWindow(reopened);
            Check(PathBox(edit).Text == Path.Combine(redirected, "harmony-win-received"),
                "dialog follows redirected Downloads after reset and restart");
        }
        finally { reopened.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }

    static void ClickDelete(Rows list, int index)
    {
        var bounds = list.GetItemRectangle(index);
        var point = new Point(list.ClientSize.Width - list.Px(27), bounds.Top + bounds.Height / 2);
        Check(list.ClientRectangle.Contains(point) && list.IndexFromPoint(point) == index &&
            list.IsDeleteColumn(point.X), "delete hit-test matches the intended visible row");
        typeof(Control).GetMethod("OnMouseClick", Private)!.Invoke(list, [
            new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)
        ]);
    }

    static void CheckScrolling(Rows list, string file, Action clear)
    {
        // Hidden controls scroll synchronously. No DoEvents, cursor movement or real desktop input.
        var items = list.Items;
        list.Height = list.ItemHeight * 4;
        var rows = Enumerable.Range(0, 60).Select(i => new Entry(
            new TransferEvent(false, "test", $"fixture {i}", "完成", 3, 3, true, true, file, [file]),
            DateTime.Now)).ToArray();
        items.AddRange(rows);
        Check(list.TopIndex == 0 && list.GetItemRectangle(0).Top == 0, "long history starts at top");
        Check(!list.IsDeleteColumn(list.ClientSize.Width - list.Px(6)) &&
              !list.IsDeleteColumn(list.ClientSize.Width - list.Px(52)),
            "scrollbar and row body are outside the delete button");

        void Wheel(int delta) => typeof(Control).GetMethod("OnMouseWheel", Private)!.Invoke(list, [
            new HandledMouseEventArgs(MouseButtons.None, 0, list.Px(32), list.ItemHeight, delta)
        ]);
        int Offset() => -list.GetItemRectangle(0).Top;
        for (int i=0; i<4; i++) Wheel(-30);
        int fine = Offset();
        Check(fine > 0, "small wheel deltas accumulate into visible movement");
        Wheel(-120);
        Check(Offset() > fine, "normal wheel input advances the viewport");
        int down = Offset();
        Wheel(120);
        Check(Offset() < down, "reverse wheel input scrolls back");
        using(var canvas=new Bitmap(list.Width,list.Height)){
            var samples=new List<double>();
            var timer=new System.Diagnostics.Stopwatch();
            for(int i=0;i<130;i++){
                Wheel(i%60<30?-11:11);
                timer.Restart();
                list.DrawToBitmap(canvas,list.ClientRectangle);
                timer.Stop();
                if(i>=10)samples.Add(timer.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            Console.WriteLine($"120 offscreen frames: median {samples[60]:F2} ms, p95 {samples[113]:F2} ms");
            Check(samples.Count==120 && list.TopIndex<items.Count,"120 offscreen list draws under fine scrolling");
        }
        Wheel(-120);
        Wheel(-120);
        int top = list.TopIndex;
        int index = top + 1;
        Check(top > 0 && index + 1 < items.Count, "viewport moved away from first row");
        var rect = list.GetItemRectangle(index);
        Check(rect.Height == list.ItemHeight && list.IndexFromPoint(new Point(10, rect.Top)) == index &&
            list.IndexFromPoint(new Point(10, rect.Bottom - 1)) == index &&
            list.IndexFromPoint(new Point(10, rect.Bottom)) == index + 1,
            "scrolled hit-test and painted row boundaries agree");
        ClickDelete(list, index);
        Check(items.Count == rows.Length - 1 && !items.Contains(rows[index]) &&
            ReferenceEquals(items[index], rows[index + 1]), "scrolled delete removed exactly the clicked item");
        Check(list.TopIndex == top && list.TopIndex > 0, "deleting in the middle preserves the viewport");

        void Key(Keys key) => typeof(Control).GetMethod("OnKeyDown", Private)!.Invoke(list, [new KeyEventArgs(key)]);
        list.SelectedIndex = index;
        Key(Keys.Down);
        Check(list.SelectedIndex == index + 1, "down arrow selects the next visible item");
        var selected = items[list.SelectedIndex];
        Key(Keys.Delete);
        Check(items.Count == rows.Length - 2 && !items.Contains(selected) && list.TopIndex > 0,
            "keyboard delete removes the selected item without jumping to the top");
        clear();
        Check(items.Count == 0 && list.TopIndex == 0 && list.SelectedIndex == -1,
            "clear resets scroll and selection");
        items.Add(rows[0]);
        Check(list.GetItemRectangle(0).Top == 0 && list.IndexFromPoint(new Point(10, 1)) == 0 &&
            list.IndexFromPoint(new Point(10, list.ItemHeight + 1)) == -1,
            "first item after clear starts at origin and blank space hits nothing");
        items.Clear();
    }

    static void CheckHistory(MainWindow form)
    {
        var type = form.GetType();
        var root = type.GetField("root", Private)!;
        var original = root.GetValue(form);
        var temp = Directory.CreateTempSubdirectory("HarmonyWin-UiSmoke-");
        try
        {
            root.SetValue(form, temp.FullName);
            var state = temp.CreateSubdirectory("state");
            CheckInbox(temp.CreateSubdirectory("inbox-dialog"));
            var journal = (string)type.GetProperty("Journal", Private)!.GetValue(form)!;
            Check(journal == Path.Combine(state.FullName, "history.json"), "history confined to fresh temporary directory");
            var list=(Rows)type.GetField("history", Private)!.GetValue(form)!;
            var clear=(Button)type.GetField("clearHistory", Private)!.GetValue(form)!;
            var history = list.Items;
            Check(history.Count == 0, "test history starts empty");
            var sent = Path.Combine(temp.CreateSubdirectory("outbox").FullName, "发件.txt");
            var received = Path.Combine(temp.CreateSubdirectory("Received").FullName, "收件.txt");
            byte[] a = [1, 0, 2], b = [4, 3, 0, 7];
            File.WriteAllBytes(sent, a);
            File.WriteAllBytes(received, b);
            bool Intact() => File.ReadAllBytes(sent).SequenceEqual(a) && File.ReadAllBytes(received).SequenceEqual(b);
            Check(Intact(), "sent and received fixtures match original bytes before edits");

            Entry Completed(string file, bool incoming, long size) =>
                new(new TransferEvent(incoming, "test", Path.GetFileName(file), "完成", size, size, true, true, file, [file]), DateTime.Now);
            var outgoing = Completed(sent, false, a.Length);
            var incoming = Completed(received, true, b.Length);
            var active = new Entry(new TransferEvent(false, "test", "active", "传输中", 1, 10), DateTime.Now);
            void Remove(Entry? target) => type.GetMethod("RemoveHistory", Private)!.Invoke(form, [target]);
            void Reload()
            {
                history.Clear(); // simulate a fresh list before restoring the on-disk journal
                type.GetMethod("RestoreHistory", Private)!.Invoke(form, null);
            }
            var uncertain = new Entry(new TransferEvent(false, "test", "7 个文件", "已发出，未收到确认",
                100, 100, Done:true, Path:sent, Unconfirmed:true, ConfirmedFiles:6), DateTime.Now);
            history.Add(uncertain);
            Check(type.GetMethod("SaveHistory", Private)!.Invoke(form, [new[] { uncertain }]) is true,
                "save history with a full-byte transfer missing a receipt");
            Reload();
            Check(history.Count == 0, "unconfirmed transfer never restored as successful");
            history.AddRange([outgoing, incoming, active]);
            var rows = history.Cast<Entry>().ToArray();
            Check(type.GetMethod("SaveHistory", Private)!.Invoke(form, [rows]) is true && File.Exists(journal),
                "history persisted in the isolated state directory");
            Remove(active);
            Check(history.Count == 3 && history.Contains(active), "cannot remove an active transfer");
            ClickDelete(list, 0);
            Check(history.Count == 2 && history.Contains(incoming) && history.Contains(active), "remove only the selected completed row");
            Check(Intact(), "single deletion left both files unchanged");
            Reload();
            Check(clear.Enabled, "header clear action enabled for restored rows");
            Check(history.Count == 1 &&
                history[0] is Entry { Transfer: { Incoming: true, Done: true } restored } &&
                restored.Path == received, "restore keeps only the remaining completed transfer");
            history.Add(active);
            history.Add(new Entry(new TransferEvent(false, "test", "failed", "失败", 0, 10, Done:true), DateTime.Now));
            Entry[] snapshot = [(Entry)history[0], (Entry)history[2]];
            var later=Completed(sent,false,a.Length);
            history.Add(later);
            type.GetMethod("RemoveEntries", Private)!.Invoke(form,[snapshot]);
            Check(history.Count==2 && history.Contains(later) && history.Contains(active), "confirmation leaves newer transfers alone");
            Remove(null);
            Check(!clear.Enabled,"header clear disabled while only active transfers remain");
            Check(history.Count == 1 && history.Contains(active), "clear removes finished and failed rows, retains active row");
            Reload();
            Check(history.Count == 0, "cleared history stays empty after restore");
            CheckScrolling(list, sent, () => Remove(null));
            Reload();
            Check(history.Count == 0, "clearing scrolled rows persists across restore");
            Check(Intact(), "clear and restore left both files unchanged");
        }
        finally
        {
            root.SetValue(form, original);
            temp.Delete(recursive:true); // only the newly created random test directory
        }
    }

}
