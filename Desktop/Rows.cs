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
    void DrawRow(Graphics g,int index,Rectangle bounds,bool chosen)
    {
        int u(int a)=>this.Px(a);
        var width=bounds.Width;
        int top=bounds.Top;
        void DrawRemove()=>Glyph(g,"\uE711",new(width-u(RemoveWidth),top,u(RemoveWidth),bounds.Height),Grey,9);
        Rectangle r(int x,int y,int w,int h) => new(u(x),top+u(y),u(w),u(h));
        Rectangle line(int x,int y,int right,int h) => new(u(x),top+u(y),width-u(x+right),u(h));
        g.SmoothingMode=SmoothingMode.AntiAlias;


        if(chosen) Tile(g,new(1,top+1,width-2,bounds.Height-3),kind==RowKind.Devices?BlueTint:Paper,u(10),
            kind==RowKind.Devices?Blue:null);
        if(Items[index] is Peer p){
            Tile(g,r(9,9,36,36),chosen?Blue:Paper,u(10));
            Glyph(g,p.Kind==PeerKind.Phone?"\uE8EA":p.Kind==PeerKind.Computer?"\uE7F4":"\uE70A",r(9,9,36,36),chosen?Color.White:Grey,15);
            Caption(g,Clean(p.Name),line(55,5,34,23),Ink,10,true);
            Caption(g,$"{p.Ip}   ·   {(p.Accepts?"可接收":"未开启接收")}",line(55,27,22,20),p.Accepts?Teal:Grey,9);
            if(chosen)Glyph(g,"\uE73E",new(width-u(31),top+u(11),u(24),u(32)),Blue);
        } else if(Items[index] is Pick f){
            var ext=System.IO.Path.GetExtension(f.Path).ToLowerInvariant();
            var (sym,bg,fg)=ext switch{
                ".jpg" or ".png" or ".jpeg" or ".webp" or ".heic"=>("\uEB9F",Mint,Teal),
                ".mp4" or ".mkv" or ".mov"=>("\uE714",C("F2EDFF"),C("7550C3")),
                _=>("\uE8A5",BlueTint,Blue)
            };
            Tile(g,r(6,6,30,30),bg,u(7));
            Glyph(g,sym,r(6,6,30,30),fg,12);
            Caption(g,Clean(f.ToString()),line(46,0,113,42),Ink);
            Caption(g,Bytes(f.Size),new(width-u(112),top,u(76),u(42)),Grey,9,false,TextFormatFlags.Right);
            DrawRemove();
        } else if(Items[index] is Entry row){
            var t=row.Transfer;
            var fg=t.Incoming?Teal:Blue;
            Tile(g,r(7,10,34,34),t.Incoming?Mint:BlueTint,u(17));
            Glyph(g,t.Incoming?"\uE896":"\uE898",r(7,10,34,34),fg);
            if(t.Done){
                DrawRemove();
                width-=u(RemoveWidth);
            }
            Caption(g,Clean(t.FileName),line(53,4,280,24),Ink,10,true);
            Caption(g,$"{(t.Incoming?"来自":"发往")} {Clean(t.PeerName)}    ·    {Bytes(t.Bytes)}"+(!t.Done&&t.Total>0?" / "+Bytes(t.Total):""),line(53,28,280,19),Grey,9);
            if(t.Success)Glyph(g,FolderIcon,new(width-u(205),top+u(12),u(26),u(30)),Grey,11);
            var status=t.Done?(t.Success?Teal:Error):Blue;
            var pct=t.Total>0?Math.Clamp(t.Bytes/(double)t.Total,0,1):0;
            var label=Clean(t.Status)+(!t.Done&&t.Total>0?$"   {pct:P0}":"");
            Caption(g,label,new(width-u(269),top,u(180),u(t.Done?54:38)),status,9,false,TextFormatFlags.Right);
            if(!t.Done){
                Tile(g,new(width-u(238),top+u(37),u(149),u(4)),BlueTint,u(2));
                if(pct>0) Tile(g,new(width-u(238),top+u(37),u(149)*(float)pct,u(4)),Blue,u(2));
            }
            Caption(g,row.Time.ToString("HH:mm:ss"),new(width-u(74),top,u(66),u(54)),Grey,9,false,TextFormatFlags.Right);
        }
    }
}
