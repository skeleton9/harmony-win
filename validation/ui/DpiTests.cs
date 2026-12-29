using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using HarmonyWin.Desktop;
using LumiShare.Core.Network;

// Exercise the same paint methods as the controls without showing a window or
// relying on the host monitor's resolution. Compare silhouettes, not exact pixels.
internal static class DpiTests
{
    // Move a hidden test form, never the installed application's window. PMv2
    // updates native handles as the form crosses a physical monitor boundary.
    internal static void CheckLayout(MainWindow form,Action<bool,string> check)
    {
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        T Get<T>(string field) => (T)typeof(MainWindow).GetField(field,fields)!.GetValue(form)!;
        var buttons = new[]{"settings","folder","add","refresh","clearHistory","cancel","send"}.Select(Get<ActionButton>).ToArray();
        var peers = Get<Rows>("peers");
        var tip = Get<ShareTips>("shareTip");
        check(tip.AccessibleName is string instructions &&
            instructions.Contains("请开启华为分享，且与电脑连接同一WiFi") &&
            instructions.Contains("苹果设备请打开 鸿蒙星河互联APP"),
            "both complete share tips are accessible without waiting for rotation");
        var history = Get<Rows>("history");
        var menu = Get<Popup>("menu");
        form.StartPosition = FormStartPosition.Manual;
        _ = form.Handle;
        foreach(var button in buttons)_ = button.Handle;
        _ = peers.Handle;
        _ = tip.Handle;
        _ = history.Handle;
        var original = form.Bounds;
        try
        {
            var sample = new Peer { Id="fixture", Ip="10.10.10.2", Kind=PeerKind.Computer,
                Name="Sample 的 MacBook Air", Accepts=true, Port=3456 };
            peers.Items.Add(sample);
            peers.SelectedIndex=0;
            foreach(var screen in Screen.AllScreens.Append(Screen.FromRectangle(original)))
            {
                var area=screen.WorkingArea;
                form.Location=new Point(area.Left+8,area.Top+8);
                Application.DoEvents();
                int dpi=form.DeviceDpi;
                var ui=new Style.Metrics(dpi);
                foreach(int width in new[]{730,852,1120})
                {
                    form.ClientSize=new Size(ui.Px(width),ui.Px(width==730?512:608));
                    var caption=$"{dpi} dpi at {width} logical px";
                    check(buttons.All(b=>b.Width>=b.PreferredFor(dpi).Width && b.Height>=b.PreferredFor(dpi).Height &&
                        b.Parent!.ClientRectangle.Contains(b.Bounds)),caption+" buttons fit content and container");
                    check(buttons.All(b=>buttons.All(other=>b==other || b.Parent!=other.Parent || !b.Bounds.IntersectsWith(other.Bounds))),
                        caption+" button hit areas are separate");
                    check(history.Height%history.ItemHeight==0 && history.ItemHeight==ui.Px(54),
                        caption+" history uses complete rows");
                    var textSize=tip.GetPreferredSize(new Size(tip.Width,0));
                    check(textSize.Width<=tip.Width && textSize.Height<=tip.Height &&
                        tip.Bottom<peers.Top && peers.Height>=peers.ItemHeight,
                        $"{caption} nearby hint {textSize} fits in {tip.Size} above the device list");
                    var point=new Point(ui.Px(56),ui.Px(15));
                    if(width>=852)check(peers.ClippedDeviceName(point)=="",caption+" ordinary computer name fits");
                    string name=sample.Name;
                    sample.Name=new string('测',90);
                    check(peers.ClippedDeviceName(point)==sample.Name,caption+" hover reports all of a long advertised name");
                    sample.Name=name;
                }
                menu.Fit(dpi);
                check(menu.Items.OfType<ToolStripMenuItem>().All(row=>row.Height>=ui.Px(42) &&
                    row.Width>=ui.Measure(row.Text??"").Width+ui.Px(51)),"menu fits on "+screen.DeviceName);
            }
        }
        finally
        {
            peers.Items.Clear();
            form.Bounds=original;
            Application.DoEvents();
        }
    }

    readonly record struct Ink(Rectangle Bounds, int Pixels)
    {
        internal bool Centered(Size size, int tolerance) =>
            Pixels > 0 && Bounds.Left > 0 && Bounds.Top > 0 &&
            Bounds.Right < size.Width && Bounds.Bottom < size.Height &&
            Math.Abs(Bounds.Left + Bounds.Right - size.Width) <= 2 * tolerance &&
            Math.Abs(Bounds.Top + Bounds.Bottom - size.Height) <= 2 * tolerance;

        internal bool SimilarTo(Ink reference, int tolerance) =>
            reference.Pixels > 0 &&
            Math.Abs(Bounds.Width - reference.Bounds.Width) <= tolerance &&
            Math.Abs(Bounds.Height - reference.Bounds.Height) <= tolerance &&
            Math.Abs(Pixels - reference.Pixels) <= Math.Max(10, reference.Pixels * 0.22);
    }

    static Ink Render(int dpi, Size size, Action<Graphics, Rectangle> paint)
    {
        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
        bitmap.SetResolution(dpi, dpi);
        var client = new Rectangle(Point.Empty, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.White);
            paint(g, client);
        }
        int left = size.Width, top = size.Height, right = -1, bottom = -1, count = 0;
        var data = bitmap.LockBits(client, ImageLockMode.ReadOnly, bitmap.PixelFormat);
        try
        {
            var row = new byte[size.Width * 4];
            for (int y = 0; y < size.Height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                for (int x = 0; x < size.Width; x++)
                {
                    int i = x * 4;
                    // Weight antialiasing coverage so a half-pixel shift of a vector
                    // stroke doesn't double its apparent area.
                    int light = row[i] + row[i+1] + row[i+2];
                    count += 3 * 255 - light;
                    if (light > 3 * 220) continue;
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }
            }
        }
        finally { bitmap.UnlockBits(data); }
        return new(right < 0 ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right + 1, bottom + 1), count / (3*255));
    }

    internal static void Run(Action<bool, string> check)
    {
        (string Label, string Icon, bool Primary, bool Quiet)[] cases =
        [
            ("", "\uE713", false, false),
            ("刷新", "\uE72C", false, true),
            ("查找中", "\uE72C", false, true),
            ("添加文件", "\uE710", false, true),
            ("清空", "\uE74D", false, true),
            ("清空", "", false, true),
            ("接收文件夹", Style.FolderIcon, false, false),
            ("发送 128 个文件", "\uE724", true, false)
        ];
        int previous = 0;
        foreach (int dpi in new[] { 96, 120, 144, 168, 192, 240 })
        {
            var metrics = new Style.Metrics(dpi);
            var widths = new[] { 200, 251, 299 }.Select(w => metrics.Px(w)).ToArray();
            var tips = widths.Select(w => ShareTips.MeasureTips(dpi, w)).ToArray();
            check(tips.Select((s,i) => s.Width > 0 && s.Width <= widths[i] &&
                s.Height > 0 && s.Height <= metrics.Px(46) + 1).All(fits => fits),
                $"{dpi} dpi: both share tips fit narrow, default and wide panels");
            check(tips[0].Height > tips[2].Height && tips[2].Height <= metrics.Px(24) + 1,
                $"{dpi} dpi: narrow share tips wrap and wide tips fit one line");
            int tolerance = Math.Max(3, metrics.Px(3));
            int measured = metrics.Measure("添加文件").Width;
            check(measured > previous && metrics.Px(96) == dpi, $"{dpi} dpi: text and layout scale together");
            previous = measured;
            foreach (var (label, icon, primary, quiet) in cases)
            {
                using var button = new ActionButton(label, icon, primary, quiet);
                var size = button.PreferredFor(dpi);
                var loose = new Size(size.Width + 2 * metrics.Px(40), size.Height + 2 * metrics.Px(10));
                void Draw(Graphics g, Rectangle rect) => button.PaintContent(g, dpi, rect, Color.Black);
                var actual = Render(dpi, size, Draw);
                var reference = Render(dpi, loose, Draw);
                string title = label.Length == 0 ? "settings" : label;
                check(actual.Centered(size, tolerance) && actual.SimilarTo(reference, tolerance),
                    $"{dpi} dpi: {title} centered and unclipped at preferred size {size}, ink {actual.Bounds}, roomy {reference.Bounds}");
                if (icon.Length != 0)
                {
                    void DrawIcon(Graphics g, Rectangle rect) => metrics.Glyph(g, icon, rect, Color.Black, 11);
                    var spacious = Render(dpi, new Size(metrics.Px(60), metrics.Px(60)), DrawIcon);
                    var compact = label.Length == 0 ? actual :
                        Render(dpi, new Size(metrics.Px(22), size.Height), DrawIcon);
                    check(spacious.Bounds.Height >= metrics.Px(7) && compact.SimilarTo(spacious, tolerance),
                        $"{dpi} dpi: {title} icon retains its full silhouette instead of ellipsis");
                    if (label.Length > 0)
                        check(actual.Bounds.Width >= metrics.Measure(label, 10, primary).Width + spacious.Bounds.Width - tolerance,
                            $"{dpi} dpi: {title} includes both text and icon");
                }
                if (label == "刷新")
                    check(button.PreferredFor(dpi, "正在查找附近的设备").Width > size.Width + metrics.Px(30),
                        $"{dpi} dpi: longer button label expands preferred width");
            }
        }
    }
}
