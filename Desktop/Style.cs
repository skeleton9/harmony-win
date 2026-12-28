using System.Drawing.Drawing2D;

namespace HarmonyWin.Desktop;

internal static class Style
{
    internal static readonly Color Ink = C("14243F"), Grey = C("5D6D85"), Edge = C("DEE5F0"),
        Blue = C("2357DE"), BlueTint = C("ECF2FF"), Teal = C("05826C"), Paper = C("F5F8FC"),
        Error = C("BA4232"), Mint = C("E4F7F0");
    internal static Color C(string hex) => ColorTranslator.FromHtml("#"+hex);
    internal static Font Face(float pt=10, bool bold=false, string name="Microsoft YaHei UI") =>
        new(name,pt,bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
    // Hidden descendants may still carry the previous monitor's DeviceDpi.
    internal static int UiDpi(this Control c) => c.TopLevelControl?.DeviceDpi??c.DeviceDpi;
    internal static int Px(this Control c, int x) => new Metrics(c.UiDpi()).Px(x);
    internal static void Box(this Control c,int x,int y,int w,int h)
    {
        var ui=new Metrics(c.UiDpi());
        c.SetBounds(ui.Px(x),ui.Px(y),ui.Px(w),ui.Px(h));
    }

    internal static void UseMonitorDpi(this Form form)
    {
        form.AutoScaleDimensions=new SizeF(form.DeviceDpi,form.DeviceDpi);
        form.AutoScaleMode=AutoScaleMode.Dpi;
    }
    internal static GraphicsPath Round(RectangleF r,float radius)
    {
        var p=new GraphicsPath();
        var d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
        if(d<=1) {p.AddRectangle(r);return p;}
        p.AddArc(r.Left,r.Top,d,d,180,90);
        p.AddArc(r.Right-d,r.Top,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
        p.AddArc(r.Left,r.Bottom-d,d,d,90,90);
        p.CloseFigure();
        return p;
    }
    internal static void Tile(Graphics g, RectangleF bounds, Color fill, float radius, Color? edge=null,float stroke=1, bool dotted=false)
    {
        using var p=Round(bounds,radius);
        using var b=new SolidBrush(fill);
        g.FillPath(b,p);
        if(edge.HasValue) {
            using var pen=new Pen(edge.Value,stroke);
            if(dotted) pen.DashPattern=[5f,4f];
            g.DrawPath(pen,p);
        }
    }
    // A screen DC may still report the primary monitor's DPI after a move.
    // Use the owning window's DPI for both GDI text and GDI+ coordinates.
    [ThreadStatic] static Dictionary<(string,float,bool,int),Font>? captions;
    internal readonly struct Metrics(int dpi)
    {
        const string Symbols = "Segoe MDL2 Assets", TextFace = "Microsoft YaHei UI";
        const TextFormatFlags Format = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter |
            TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform;

        internal int Px(int n) => (int)Math.Round(n*dpi/96d);
        Font GetFont(string family,float pt,bool bold)
        {
            if(captions==null){
                captions=new();
                Application.ThreadExit+=(_,_)=>{
                    if(captions==null)return;
                    foreach(var f in captions.Values)f.Dispose();
                    captions=null;
                };
            }
            var key=(family,pt,bold,dpi);
            if(!captions.TryGetValue(key,out var font))
                captions[key]=font=new Font(family,pt*dpi/72f,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
            return font;
        }

        internal Size Measure(string text,float pt=10,bool bold=false) =>
            text.Length==0 ? Size.Empty : TextRenderer.MeasureText(text,GetFont(TextFace,pt,bold),Size.Empty,Format);

        internal int IconWidth(string symbol,float pt) => symbol switch
        {
            "" => 0,
            FolderIcon => Px(18),
            _ => Math.Max(Px(18),TextRenderer.MeasureText(symbol,GetFont(Symbols,pt,false),Size.Empty,Format).Width)
        };

        internal void Caption(Graphics g,string text,Rectangle r,Color color,float size=10,bool bold=false,
            TextFormatFlags align=TextFormatFlags.Left)
        {
            if(r.Width>0 && r.Height>0)
                TextRenderer.DrawText(g,text,GetFont(TextFace,size,bold),r,color,Format|TextFormatFlags.EndEllipsis|align);
        }

        internal void Glyph(Graphics g,string symbol,Rectangle r,Color col,float pt=12)
        {
            if(symbol!=FolderIcon){
                // An icon is one glyph. Truncating it to an ellipsis destroys the icon.
                TextRenderer.DrawText(g,symbol,GetFont(Symbols,pt,false),r,col,Format|TextFormatFlags.HorizontalCenter);
                return;
            }
            var saved=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float scale=Math.Min(Math.Min(r.Width,r.Height)/20f,pt*dpi/1200f);
            g.TranslateTransform(r.Left+r.Width/2f-10*scale,r.Top+r.Height/2f-10*scale);
            g.ScaleTransform(scale,scale);
            using var shape=new GraphicsPath();
            shape.AddLine(3,3,7.5f,3);
            shape.AddLine(7.5f,3,10,5.5f);
            shape.AddLine(10,5.5f,17,5.5f);
            shape.AddArc(15,5.5f,4,4,270,90);
            shape.AddLine(19,7.5f,19,15);
            shape.AddArc(15,13,4,4,0,90);
            shape.AddLine(17,17,3,17);
            shape.AddArc(1,13,4,4,90,90);
            shape.AddLine(1,15,1,5);
            shape.AddArc(1,3,4,4,180,90);
            shape.CloseFigure();
            using var pen=new Pen(col,1.65f){LineJoin=LineJoin.Round};
            g.DrawPath(pen,shape);
            g.Restore(saved);
        }
    }
    internal static string Bytes(long b) => b switch
    {
        >=1073741824 => $"{b/1073741824d:0.##} GiB", >=1048576 => $"{b/1048576d:0.##} MiB",
        >=1024 => $"{b/1024d:0.#} KiB", _ => $"{b} B"
    };
    internal static string Clean(string? s) => new((s??"").Where(c=>!char.IsControl(c) && char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).Take(255).ToArray());
    internal const string FolderIcon = "folder";
}

internal class ActionButton : Button
{
    internal bool Primary, Quiet, Danger;
    internal string Symbol="";
    private bool hot;
    public ActionButton(string text, string icon="", bool primary=false,bool quiet=false)
    {
        Symbol=icon; Primary=primary; Quiet=quiet; Text=text;
        FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
        Cursor=Cursors.Hand;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
    }
    protected override void OnMouseEnter(EventArgs e) {hot=true;Invalidate();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e) {hot=false;Invalidate();base.OnMouseLeave(e);}
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor??Color.White);
        var fill=Primary?(Enabled?(hot?Style.C("1544BB"):Style.Blue):Style.C("E3E9F3")):
            hot?Style.BlueTint:Quiet?Parent!.BackColor:Color.White;
        var ink=!Enabled?Style.C("7B8BA2"):Primary?Color.White:Danger?Style.Error:hot?Style.Blue:Style.Ink;
        Style.Tile(g,new RectangleF(1,1,Width-2,Height-2),fill,this.Px(9),Primary||Quiet?null:Style.Edge);
        if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-5,-5));
        PaintContent(g,this.UiDpi(),ClientRectangle,ink);
    }

    (int Icon,int Gap,Size Text) Content(Style.Metrics ui,string label)
    {
        int icon=ui.IconWidth(Symbol,11);
        return (icon,icon>0 && label.Length>0 ? ui.Px(5) : 0,ui.Measure(label,10,Primary));
    }

    internal Size PreferredFor(int dpi,string? label=null)
    {
        var ui=new Style.Metrics(dpi);
        var (icon,gap,text)=Content(ui,label??Text);
        int pad=ui.Px(Quiet?10:14);
        int height=Math.Max(ui.Px(Quiet?32:38),Math.Max(text.Height,icon)+ui.Px(10));
        return new(text.Width==0 ? Math.Max(icon+ui.Px(16),height) : icon+gap+text.Width+2*pad,height);
    }

    public override Size GetPreferredSize(Size proposedSize) => PreferredFor(this.UiDpi());

    internal void PaintContent(Graphics g,int dpi,Rectangle rect,Color ink)
    {
        var ui=new Style.Metrics(dpi);
        var (icon,gap,text)=Content(ui,Text);
        int x=rect.Left+Math.Max(0,(rect.Width-icon-gap-text.Width)/2);
        if(icon>0)ui.Glyph(g,Symbol,new(x,rect.Top,icon,rect.Height),ink,11);
        x+=icon+gap;
        if(Text.Length>0)ui.Caption(g,Text,new(x,rect.Top,rect.Right-x,rect.Height),ink,10,Primary);
    }
}

internal class Card : Panel
{
    public Card()
    {
        BackColor=Color.White;
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.UserPaint,true);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor??Style.Paper);
        Style.Tile(g,new(1,1,Width-2,Height-2),BackColor,this.Px(15),Style.Edge);
        base.OnPaint(e);
    }
}

internal class DropArea : Button
{
    internal bool Active;
    public DropArea()
    {
        AccessibleName="拖放文件或选择文件"; Cursor=Cursors.Hand;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.Clear(Color.White);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var hot=Active||ClientRectangle.Contains(PointToClient(MousePosition))||Focused&&ShowFocusCues;
        Style.Tile(g,new(1,1,Width-2,Height-2),hot?Style.BlueTint:Style.C("F7FAFF"),this.Px(11),
            hot?Style.Blue:Style.C("BACCF5"),this.Px(1),true);
        var saved=g.Save();
        g.TranslateTransform(Width/2f,Height/2f-this.Px(35));
        float scale=this.UiDpi()/96f;
        g.ScaleTransform(scale,scale);
        using var mint=new SolidBrush(Style.C("88E6CA"));
        using var navy=new SolidBrush(Style.C("1647B6"));
        using var sea=new SolidBrush(Style.C("027F87"));
        using var white=new SolidBrush(Color.White);
        var left=g.Save();
        g.TranslateTransform(-30,0);g.RotateTransform(-15);
        Style.Tile(g,new(-27,-18,54,42),Style.C("BBEFE2"),7);
        g.FillEllipse(white,-19,-12,10,10);
        g.FillPolygon(sea,new Point[]{new(-23,16),new(-9,1),new(-2,9),new(9,-4),new(22,16)});
        g.Restore(left);
        var right=g.Save();
        g.TranslateTransform(32,-1);g.RotateTransform(15);
        Style.Tile(g,new(-22,-22,44,48),Style.C("A8BFFF"),7);
        g.FillPolygon(navy,new Point[]{new(0,-7),new(0,10),new(13,2)});
        g.Restore(right);
        Style.Tile(g,new(-26,-6,52,43),Style.C("D5E2FA"),8);
        Style.Tile(g,new(-26,-9,52,43),Style.Blue,8,Color.White,2);
        using var pen=new Pen(Color.White,3.4f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round};
        g.DrawLines(pen,new Point[]{new(-9,11),new(0,3),new(9,11)});
        g.DrawLine(pen,0,4,0,22);
        g.FillEllipse(mint,59,-26,7,7);
        g.Restore(saved);
        var ui=new Style.Metrics(this.UiDpi());
        ui.Caption(g,Active?"松开以添加文件":"将文件拖到这里",new(0,Height/2+this.Px(11),Width,this.Px(26)),Style.Ink,12,true,TextFormatFlags.HorizontalCenter);
        ui.Caption(g,"或点击选择文件",new(0,Height/2+this.Px(40),Width,this.Px(22)),Style.Blue,10,false,TextFormatFlags.HorizontalCenter);
    }
}
