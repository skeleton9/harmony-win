using System.Drawing.Drawing2D;
using LumiShare.Core.Network;
using static HarmonyWin.Desktop.Style;

namespace HarmonyWin.Desktop;
internal record Pick(string Path,long Size)
{
    public override string ToString()=>System.IO.Path.GetFileName(Path);
}
internal record Entry(TransferEvent Transfer,DateTime Time)
{
    public override string ToString()=>$"{Transfer.PeerName} {Transfer.FileName} {Transfer.Status}";
}
internal enum RowKind { Files, Devices, Transfers }

internal sealed partial class Rows
{
    // Only reserve the check mark column for the selected row.
    int DeviceTextWidth(int width,bool chosen) => Math.Max(0,width-this.Px(55+(chosen?34:10)));
    internal string ClippedDeviceName(Point location)
    {
        int index=IndexFromPoint(location);
        if(index<0 || Items[index] is not Peer peer)return "";
        string name=Clean(peer.Name);
        return new Metrics(this.UiDpi()).Measure(name,10,true).Width>DeviceTextWidth(RowWidth,index==selected) ? name : "";
    }

    void DrawRow(Graphics g,int index,Rectangle bounds,bool chosen)
    {
        var ui=new Metrics(this.UiDpi());
        int u(int a)=>ui.Px(a);
        var width=bounds.Width;
        int top=bounds.Top;
        void DrawRemove()=>ui.Glyph(g,"\uE711",new(width-u(RemoveWidth),top,u(RemoveWidth),bounds.Height),Grey,9);
        Rectangle r(int x,int y,int w,int h) => new(u(x),top+u(y),u(w),u(h));
        Rectangle line(int x,int y,int right,int h) => new(u(x),top+u(y),width-u(x+right),u(h));
        g.SmoothingMode=SmoothingMode.AntiAlias;


        if(chosen) Tile(g,new(1,top+1,width-2,bounds.Height-3),kind==RowKind.Devices?BlueTint:Paper,u(10),
            kind==RowKind.Devices?Blue:null);
        if(Items[index] is Peer p){
            Tile(g,r(9,9,36,36),chosen?Blue:Paper,u(10));
            ui.Glyph(g,p.Kind==PeerKind.Phone?"\uE8EA":p.Kind==PeerKind.Computer?"\uE7F4":"\uE70A",r(9,9,36,36),chosen?Color.White:Grey,15);
            int available=DeviceTextWidth(width,chosen);
            ui.Caption(g,Clean(p.Name),new(u(55),top+u(5),available,u(23)),Ink,10,true);
            ui.Caption(g,$"{p.Ip}   ·   {(p.Accepts?"可接收":"未开启接收")}",new(u(55),top+u(27),available,u(20)),p.Accepts?Teal:Grey,9);
            if(chosen)ui.Glyph(g,"\uE73E",new(width-u(31),top+u(11),u(24),u(32)),Blue);
        } else if(Items[index] is Pick f){
            var ext=System.IO.Path.GetExtension(f.Path).ToLowerInvariant();
            var (sym,bg,fg)=ext switch{
                ".jpg" or ".png" or ".jpeg" or ".webp" or ".heic"=>("\uEB9F",Mint,Teal),
                ".mp4" or ".mkv" or ".mov"=>("\uE714",C("F2EDFF"),C("7550C3")),
                _=>("\uE8A5",BlueTint,Blue)
            };
            Tile(g,r(6,6,30,30),bg,u(7));
            ui.Glyph(g,sym,r(6,6,30,30),fg,12);
            ui.Caption(g,Clean(f.ToString()),line(46,0,113,42),Ink);
            ui.Caption(g,Bytes(f.Size),new(width-u(112),top,u(76),u(42)),Grey,9,false,TextFormatFlags.Right);
            DrawRemove();
        } else if(Items[index] is Entry row){
            var t=row.Transfer;
            var fg=t.Incoming?Teal:Blue;
            Tile(g,r(7,10,34,34),t.Incoming?Mint:BlueTint,u(17));
            ui.Glyph(g,t.Incoming?"\uE896":"\uE898",r(7,10,34,34),fg);
            if(t.Done){
                DrawRemove();
                width-=u(RemoveWidth);
            }
            var status=!t.Done?Blue:t.Success?Teal:t.Unconfirmed?C("93600B"):Error;
            var pct=t.Total>0?Math.Clamp(t.Bytes/(double)t.Total,0,1):0;
            var label=Clean(t.Status)+(!t.Done&&t.Total>0?$"   {pct:P0}":"");
            var time=row.Time.ToString("HH:mm:ss");
            int clock=ui.Measure(time,9).Width+u(2);
            int end=width-u(8)-clock-u(14);
            int info=Math.Clamp(ui.Measure(label,9).Width+u(2),u(t.Done?52:149),u(180));
            int start=end-info;
            if(t.Success){
                ui.Glyph(g,FolderIcon,new(start-u(36),top+u(12),u(26),u(30)),Grey,11);
                start-=u(36);
            }
            int details=start-u(53+12);
            ui.Caption(g,Clean(t.FileName),new(u(53),top+u(4),details,u(24)),Ink,10,true);
            ui.Caption(g,$"{(t.Incoming?"来自":"发往")} {Clean(t.PeerName)}    ·    {Bytes(t.Bytes)}"+(!t.Done&&t.Total>0?" / "+Bytes(t.Total):""),new(u(53),top+u(28),details,u(19)),Grey,9);
            ui.Caption(g,label,new(end-info,top,info,u(t.Done?54:38)),status,9,false,TextFormatFlags.Right);
            if(!t.Done){
                Tile(g,new(end-info,top+u(37),info,u(4)),BlueTint,u(2));
                if(pct>0) Tile(g,new(end-info,top+u(37),info*(float)pct,u(4)),Blue,u(2));
            }
            ui.Caption(g,time,new(width-u(8)-clock,top,clock,u(54)),Grey,9,false,TextFormatFlags.Right);
        }
    }
}
