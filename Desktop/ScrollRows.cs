using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using static HarmonyWin.Desktop.Style;

[assembly: InternalsVisibleTo("UiSmoke")]
namespace HarmonyWin.Desktop;

// The native list box can erase or scroll its client pixels before owner drawing runs.
// Use one opaque, buffered surface for rows, selection and scroll thumb together.
internal sealed partial class Rows : Control
{
    readonly RowKind kind;
    readonly System.Windows.Forms.Timer animation=new(){Interval=15};
    int selected=-1,itemHeight=42,offset,dragOffset=-1;
    double origin,target;
    long started;
    bool railDown;
    const int RemoveWidth=30;
    internal RowItems Items {get;}
    internal event Action<int>? RemoveItem;
    internal event EventHandler? SelectedIndexChanged;
    [System.ComponentModel.DefaultValue(42)]
    internal int ItemHeight
    {
        get=>itemHeight;
        set{
            if(value==itemHeight || value<1)return;
            double row=offset/(double)itemHeight;
            itemHeight=value;
            Jump(row*value);Invalidate();
        }
    }
    [System.ComponentModel.DefaultValue(-1)]
    internal int SelectedIndex
    {
        get=>selected;
        set{
            if(value < -1 || value>=Items.Count)throw new ArgumentOutOfRangeException(nameof(value));
            if(value==selected)return;
            int old=selected;selected=value;
            RedrawRow(old);RedrawRow(value);
            SelectedIndexChanged?.Invoke(this,EventArgs.Empty);
        }
    }
    internal object? SelectedItem=>selected<0?null:Items[selected];
    [System.ComponentModel.DefaultValue(0)]
    internal int TopIndex {get=>offset/itemHeight; set=>Jump(value*(double)itemHeight);}
    internal int ScrollOffset=>offset;
    int MaxScroll=>Math.Max(0,Items.Count*itemHeight-ClientSize.Height);
    int RowWidth=>Math.Max(0,ClientSize.Width-this.Px(12));
    internal bool IsDeleteColumn(int x)=>x>=RowWidth-this.Px(RemoveWidth)&&x<RowWidth;
    internal Rectangle GetItemRectangle(int index)=>new(0,index*itemHeight-offset,RowWidth,itemHeight);
    internal int IndexFromPoint(Point p)
    {
        if(!ClientRectangle.Contains(p)||p.X>=RowWidth)return -1;
        int i=(offset+p.Y)/itemHeight;
        return i<Items.Count?i:-1;
    }

    internal Rows(RowKind k)
    {
        kind=k;
        Items=new RowItems(this);
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
            ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque|ControlStyles.ResizeRedraw|
            ControlStyles.Selectable,true);
        SetStyle(ControlStyles.StandardDoubleClick,false);
        BackColor=Color.White;
        Cursor=Cursors.Hand;
        TabStop=true;
        AccessibleRole=AccessibleRole.List;
        AccessibleName=k switch {RowKind.Devices=>"附近设备",RowKind.Files=>"文件列表",_=>"传输记录"};
        animation.Tick+=(_,_)=>Step();
    }

    internal sealed class RowItems(Rows owner) : Collection<object>
    {
        internal void AddRange(IEnumerable<object> added)
        {
            foreach(var item in added)Items.Add(item);
            owner.Invalidate();
        }
        protected override void SetItem(int index,object item)
        {
            base.SetItem(index,item);
            owner.RedrawRow(index);
        }
        protected override void InsertItem(int index,object item)
        {
            base.InsertItem(index,item);
            if(owner.selected>=index)owner.selected++;
            if(owner.offset>0 && index<=owner.TopIndex)owner.Jump(owner.offset+owner.itemHeight);
            owner.Invalidate();
        }
        protected override void RemoveItem(int index)
        {
            base.RemoveItem(index);
            if(owner.selected==index)owner.SelectedIndex=-1;
            else if(owner.selected>index)owner.selected--;
            owner.Jump(owner.offset-(index<owner.TopIndex?owner.itemHeight:0));
            owner.Invalidate();
        }
        protected override void ClearItems()
        {
            base.ClearItems();
            owner.SelectedIndex=-1;
            owner.Jump(0);
            owner.Invalidate();
        }
    }

    internal void ReplaceItems(object[] data,int selection)
    {
        // Device discovery snapshots should not flash an empty list or change focus.
        int y=offset;
        selected=-1;
        Items.Clear();
        Items.AddRange(data);
        selected=selection;
        Jump(y);
        Invalidate();
    }

    void RedrawRow(int index)
    {
        if(index<0)return;
        var area=Rectangle.Intersect(ClientRectangle,GetItemRectangle(index));
        if(area.Width>0&&area.Height>0)Invalidate(area);
    }
    void Display(double y)
    {
        int pos=(int)Math.Round(Math.Clamp(y,0,MaxScroll));
        if(pos==offset)return;
        offset=pos;
        Invalidate();
    }
    void Jump(double y)
    {
        animation.Stop();
        target=Math.Clamp(y,0,MaxScroll);
        Display(target);
    }
    void Step()
    {
        double t=Math.Min(1,Stopwatch.GetElapsedTime(started).TotalMilliseconds/125);
        if(t>=1){Jump(target);return;}
        Display(target+(origin-target)*Math.Pow(1-t,3));
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if(MaxScroll==0 || dragOffset>=0 || e.Delta==0)return;
        int lines=SystemInformation.MouseWheelScrollLines;
        if(lines==0)return;
        int step=lines<0?Height:Math.Min(lines*itemHeight,Math.Max(itemHeight,Height-itemHeight));
        if(animation.Enabled)Step();
        target=Math.Clamp(target-e.Delta*step/120d,0,MaxScroll);
        if(e is HandledMouseEventArgs handled)handled.Handled=true;
        // Trackpads already supply intermediate positions. Do not add inertia to them.
        if(!Visible || !IsHandleCreated || Math.Abs(e.Delta)<120 || !SystemInformation.IsMenuAnimationEnabled)
            Jump(target);
        else{
            origin=offset;
            started=Stopwatch.GetTimestamp();
            animation.Start();
        }
        base.OnMouseWheel(e);
    }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if(Items!=null)Jump(offset);
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if(!Visible && Items!=null)Jump(target);
    }
    Rectangle Thumb
    {
        get{
            if(MaxScroll==0||Height<2)return Rectangle.Empty;
            int h=Math.Clamp((int)(Height*(double)Height/(Height+MaxScroll)),Math.Min(this.Px(24),Height-1),Height-1);
            return new(RowWidth+this.Px(4),(int)Math.Round((Height-h)*offset/(double)MaxScroll),this.Px(4),h);
        }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if(e.Button==MouseButtons.Left){
            Jump(offset);
            railDown=e.X>=RowWidth;
            if(railDown && MaxScroll>0){
                var thumb=Thumb;
                if(e.Y>=thumb.Top&&e.Y<thumb.Bottom){
                    dragOffset=e.Y-thumb.Top;
                    Capture=true;
                    Invalidate();
                }else Jump(offset+(e.Y<thumb.Top?-Height:Height));
            }
        }
        base.OnMouseDown(e);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(dragOffset>=0 && Capture && MaxScroll>0)
            Jump((e.Y-dragOffset)*(double)MaxScroll/Math.Max(1,Height-Thumb.Height));
        base.OnMouseMove(e);
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if(!Capture&&dragOffset>=0){dragOffset=-1;Invalidate();}
        base.OnMouseCaptureChanged(e);
    }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        if(railDown || e.Button!=MouseButtons.Left)return;
        int i=IndexFromPoint(e.Location);
        if(i<0)return;
        if(kind!=RowKind.Devices && IsDeleteColumn(e.X)){
            if(Items[i] is not Entry { Transfer.Done:false })RemoveItem?.Invoke(i);
            return;
        }
        SelectedIndex=i;
        base.OnMouseClick(e);
    }
    protected override bool IsInputKey(Keys keyData)=>(keyData&Keys.KeyCode) is
        Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if(Items.Count>0){
            int page=Math.Max(1,Height/itemHeight);
            int next=e.KeyCode switch {
                Keys.Up=>selected-1,Keys.Down=>selected+1,Keys.PageUp=>selected-page,
                Keys.PageDown=>selected+page,Keys.Home=>0,Keys.End=>Items.Count-1,_=>int.MinValue};
            if(next!=int.MinValue){
                SelectedIndex=Math.Clamp(next,0,Items.Count-1);
                var r=GetItemRectangle(selected);
                Jump(offset+(r.Top<0?r.Top:Math.Max(0,r.Bottom-Height)));
                e.SuppressKeyPress=true;
            }else if(e.KeyCode==Keys.Delete&&selected>=0){
                e.SuppressKeyPress=true;
                RemoveItem?.Invoke(selected);
            }
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        // Fill the entire dirty rectangle, including the first pixel of every edge.
        g.SmoothingMode=SmoothingMode.None;
        g.FillRectangle(Brushes.White,e.ClipRectangle);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var end=Math.Min(Items.Count,(e.ClipRectangle.Bottom+offset+itemHeight-1)/itemHeight);
        for(int i=(e.ClipRectangle.Top+offset)/itemHeight;i<end;i++)
            DrawRow(g,i,GetItemRectangle(i),i==selected);
        var thumb=Thumb;
        if(!thumb.IsEmpty)Tile(g,thumb,dragOffset>=0?Grey:C("C1CCDA"),thumb.Width/2f);
        base.OnPaint(e);
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing)animation.Dispose();
        base.Dispose(disposing);
    }
}
