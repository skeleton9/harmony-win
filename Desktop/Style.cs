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
    internal static int Px(this Control c, int x) => (int)Math.Round((double)x*c.DeviceDpi/96);
    internal static void Box(this Control c,int x,int y,int w,int h) =>
        c.SetBounds(c.Px(x),c.Px(y),c.Px(w),c.Px(h));
    internal static int LogicalWidth(this Control c) => (int)Math.Round(c.Width*96.0/c.DeviceDpi);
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
    // Only the fixed set of UI typefaces is cached, never file names or device names.
    [ThreadStatic] static Dictionary<(string,float,bool),Font>? captions;
    internal static void Caption(Graphics g,string text,Rectangle r,Color color,float size=10,bool bold=false,
        TextFormatFlags align=TextFormatFlags.Left,string font="Microsoft YaHei UI")
    {
        if(captions==null){
            captions=new();
            Application.ThreadExit+=(_,_)=>{
                if(captions==null)return;
                foreach(var f in captions.Values)f.Dispose();
                captions=null;
            };
        }
        var key=(font,size,bold);
        if(!captions.TryGetValue(key,out var face))captions[key]=face=Face(size,bold,font);
        TextRenderer.DrawText(g,text,face,r,color,TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|
            TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|align);
    }
    internal static string Bytes(long b) => b switch
    {
        >=1073741824 => $"{b/1073741824d:0.##} GiB", >=1048576 => $"{b/1048576d:0.##} MiB",
        >=1024 => $"{b/1024d:0.#} KiB", _ => $"{b} B"
    };
    internal static string Clean(string? s) => new((s??"").Where(c=>!char.IsControl(c) && char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).Take(255).ToArray());
    internal const string FolderIcon = "folder";
    internal static void Glyph(Graphics g,string symbol,Rectangle r, Color col,float pt=12)
    {
        if(symbol!=FolderIcon){
            Caption(g,symbol,r,col,pt,false,TextFormatFlags.HorizontalCenter,"Segoe MDL2 Assets");
            return;
        }
        var saved=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float scale=Math.Min(Math.Min(r.Width,r.Height)/20f,pt*g.DpiX/864f);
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

internal class ActionButton : Button
{
    internal bool Primary, Quiet, Danger;
    internal string Symbol="";
    private bool hot;
    public ActionButton(string text, string icon="", bool primary=false,bool quiet=false)
    {
        Text=text; Symbol=icon; Primary=primary; Quiet=quiet;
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
        using var font=Style.Face(10,Primary);
        var tw=TextRenderer.MeasureText(g,Text,font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width;
        var iconWidth=Symbol==""?0:this.Px(21);
        int x=Math.Max(this.Px(3),(Width-tw-iconWidth)/2);
        if(Symbol!="") Style.Glyph(g,Symbol,new(x,0,this.Px(18),Height),ink,11);
        if(Text!="") Style.Caption(g,Text,new(x+iconWidth,0,Width-x-iconWidth,Height),ink,10,Primary);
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
        g.ScaleTransform(DeviceDpi/96f,DeviceDpi/96f);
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
        Style.Caption(g,Active?"松开以添加文件":"将文件拖到这里",new(0,Height/2+this.Px(11),Width,this.Px(26)),Style.Ink,12,true,TextFormatFlags.HorizontalCenter);
        Style.Caption(g,"或点击选择文件",new(0,Height/2+this.Px(40),Width,this.Px(22)),Style.Blue,10,false,TextFormatFlags.HorizontalCenter);
    }
}
