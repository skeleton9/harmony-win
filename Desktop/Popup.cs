using System.Drawing.Drawing2D;
using static HarmonyWin.Desktop.Style;

namespace HarmonyWin.Desktop;

// Keep native context-menu focus, arrow keys, outside-click dismissal and tray positioning.
internal sealed class Popup : ContextMenuStrip
{
    internal Popup()
    {
        AutoSize=false;
        BackColor=Color.White;
        ShowImageMargin=false;
        ShowCheckMargin=false;
        ShowItemToolTips=false;
        Renderer=new PopupRenderer();
        DropShadowEnabled=true;
        Font=Face();
    }

    internal ToolStripMenuItem AddRow(string title,string symbol,EventHandler? handler=null,bool toggle=false,bool exit=false)
    {
        var row=new PopupRow(symbol,toggle,exit){Text=title,AccessibleName=title,AutoSize=false,Margin=Padding.Empty};
        if(handler!=null)row.Click+=handler;
        Items.Add(row);
        return row;
    }

    protected override void OnOpening(System.ComponentModel.CancelEventArgs e)
    {
        base.OnOpening(e);
        Fit(SourceControl?.UiDpi()??DeviceDpi);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Fit(SourceControl?.UiDpi()??DeviceDpi);
    }

    Metrics metrics;
    internal void Fit(int? dpi=null)
    {
        SuspendLayout();
        metrics=new Metrics(dpi??DeviceDpi);
        int gap=metrics.Px(7);
        Padding=new Padding(gap);
        int width=Math.Max(metrics.Px(216),Items.OfType<PopupRow>()
            .Select(row=>row.RequiredWidth(metrics)+gap*2).DefaultIfEmpty().Max());
        int height=gap*2;
        foreach(ToolStripItem row in Items){
            row.Margin=Padding.Empty;
            row.AutoSize=false;
            row.Size=new(width-gap*2,metrics.Px(row is ToolStripSeparator ? 11 : 42));
            height+=row.Height;
        }
        Size=new(width,height);
        ResumeLayout(true);
        using var mask=Round(new RectangleF(0,0,Width,Height),metrics.Px(13));
        Region=new Region(mask);
    }

    sealed class PopupRenderer : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)=>e.Graphics.Clear(Color.White);
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var bar=e.ToolStrip;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using var p=Round(new RectangleF(.6f,.6f,bar.Width-1.2f,bar.Height-1.2f),bar.Px(13));
            using var pen=new Pen(C("D4DEEC"));
            e.Graphics.DrawPath(pen,p);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int inset=e.ToolStrip!.Px(11),mid=e.Item.Height/2;
            using var pen=new Pen(Edge);
            e.Graphics.DrawLine(pen,inset,mid,e.Item.Width-inset,mid);
        }
    }
    sealed class PopupRow(string symbol,bool toggle,bool exit) : ToolStripMenuItem
    {
        internal int RequiredWidth(Metrics ui) => ui.Measure(Text??"").Width+ui.Px(toggle?106:60);
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            var ui=((Popup)Owner!).metrics;
            int U(int n)=>ui.Px(n);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.FillRectangle(Brushes.White,0,0,Width,Height);
            bool hover=Enabled && (Selected||Pressed);
            if(hover)Tile(g,new RectangleF(0,1,Width,Height-2),exit?C("FFF1EE"):BlueTint,U(9));
            Color fg=!Enabled?C("A7B4C6"):exit?Style.Error:hover?Blue:Ink;
            ui.Glyph(g,symbol,new(U(9),0,U(24),Height),!Enabled||exit||hover?fg:Grey,12);
            ui.Caption(g,Text??"",new(U(41),0,Width-U(toggle?98:51),Height),fg,10);
            if(!toggle)return;
            var track=new RectangleF(Width-U(45),(Height-U(19))/2f,U(34),U(19));
            Tile(g,track,Checked?Blue:C("B7C3D5"),track.Height/2);
            float dot=track.Height-U(5);
            g.FillEllipse(Brushes.White,Checked?track.Right-dot-U(5)*.5f:track.X+U(5)*.5f,track.Y+U(5)*.5f,dot,dot);
        }
    }
}
