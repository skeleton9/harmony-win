using System.Diagnostics;
using static HarmonyWin.Desktop.Style;

namespace HarmonyWin.Desktop;

internal sealed class ShareTips : Control
{
    const string Huawei="请开启华为分享，且与电脑连接同一WiFi";
    const string Apple="苹果设备请打开 鸿蒙星河互联APP";
    const int HoldMs=5000, SlideMs=240;
    const float TextSize=9.5f;
    readonly System.Windows.Forms.Timer timer=new(){Interval=HoldMs};
    bool apple,hover;
    long started;
    double offset;

    internal ShareTips()
    {
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
            ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        BackColor=Color.White;
        TabStop=false;
        AccessibleRole=AccessibleRole.StaticText;
        AccessibleName=Huawei+"\n"+Apple;
        timer.Tick+=(_,_)=>Tick();
    }

    // Wrap at a phrase boundary. Measurement and painting use the same font and split.
    static string[] Lines(Metrics ui,string text,int width)
    {
        if(ui.Measure(text,TextSize).Width<=width)return [text];
        int split=text==Huawei ? text.IndexOf('，')+1 : text.IndexOf(' ');
        return [text[..split],text[split..].TrimStart()];
    }

    internal static Size MeasureTips(int dpi,int width)
    {
        var ui=new Metrics(dpi);
        var needed=new Size(0,ui.Px(23));
        foreach(string text in new[]{Huawei,Apple}){
            var lines=Lines(ui,text,width);
            needed.Height=Math.Max(needed.Height,lines.Length*ui.Px(21));
            foreach(var line in lines)needed.Width=Math.Max(needed.Width,ui.Measure(line,TextSize).Width);
        }
        return needed;
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        MeasureTips(this.UiDpi(),proposedSize.Width>0 ? proposedSize.Width : int.MaxValue);

    internal void SyncPlayback()
    {
        bool run=Visible && IsHandleCreated && !hover && FindForm()?.WindowState!=FormWindowState.Minimized;
        if(run==timer.Enabled)return;
        if(!run && started!=0)Settle(offset>=.5);
        timer.Enabled=run;
    }

    void Settle(bool advance)
    {
        if(advance)apple=!apple;
        offset=0;
        started=0;
        timer.Interval=HoldMs;
        Invalidate();
    }

    void Tick()
    {
        if(started==0){
            if(!SystemInformation.IsMenuAnimationEnabled){Settle(true);return;}
            started=Stopwatch.GetTimestamp();
            timer.Interval=15;
            return;
        }
        double t=Stopwatch.GetElapsedTime(started).TotalMilliseconds/SlideMs;
        if(t>=1){Settle(true);return;}
        offset=t*t*(3-2*t);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var ui=new Metrics(this.UiDpi());
        void PaintTip(string text,int top)
        {
            var lines=Lines(ui,text,Width);
            int lineHeight=ui.Px(21);
            int y=top+(Height-lines.Length*lineHeight)/2;
            foreach(var line in lines){
                ui.Caption(e.Graphics,line,new(0,y,Width,lineHeight),Grey,TextSize);
                y+=lineHeight;
            }
        }
        int dy=(int)Math.Round(Height*offset);
        PaintTip(apple?Apple:Huawei,-dy);
        if(dy>0)PaintTip(apple?Huawei:Apple,Height-dy);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if(!Visible)hover=false;
        SyncPlayback();
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);SyncPlayback();}
    protected override void OnMouseEnter(EventArgs e){hover=true;SyncPlayback();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){hover=false;SyncPlayback();base.OnMouseLeave(e);}
    protected override void Dispose(bool disposing)
    {
        if(disposing)timer.Dispose();
        base.Dispose(disposing);
    }
}
