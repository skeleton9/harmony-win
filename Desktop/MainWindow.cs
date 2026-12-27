using System.Diagnostics;
using LumiShare.Core.Network;
using LumiShare.Core.Transfer;
using static HarmonyWin.Desktop.Style;

namespace HarmonyWin.Desktop;

internal static class DesktopProgram
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            using var shell=new ShellIntegration();
            string[] files=ShellIntegration.ParseFiles(args);
            if(!shell.TryAcquire(files))return;
            using var window=new MainWindow();
            window.Load+=(_,_)=>{
                shell.Listen(paths=>window.Post(()=>window.ActivateWithFiles(paths)));
                window.AddFiles(files);
            };
            Application.Run(window);
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"鸿传启动失败",MessageBoxButtons.OK,MessageBoxIcon.Error);}
    }
}
internal sealed partial class MainWindow : Form
{
    readonly Card pick=new(), nearby=new(), recent=new();
    readonly Rows files=new(RowKind.Files), peers=new(RowKind.Devices), history=new(RowKind.Transfers);
    readonly DropArea drop=new();
    readonly ActionButton folder=new("接收文件夹",FolderIcon),settings=new("","\uE713"),
        clear=new("清空","",false,true),add=new("添加文件","\uE710",false,true),
        refresh=new("刷新","\uE72C",false,true),send=new("发送文件","\uE724",true),
        clearHistory=new("清空","\uE74D",false,true){Enabled=false},
        cancel=new("停止发送","",false,true){Danger=true};
    readonly Label brand=LabelOf("鸿传",18,true),device=LabelOf(TransferService.DeviceName,10,false,Grey),
        pickTitle=LabelOf("待发送",12,true),summary=LabelOf("可添加图片、视频和文档",9.5f,false,Grey),
        peerTitle=LabelOf("附近设备",12,true), recentTitle=LabelOf("传输记录",12,true),
        shareTip=LabelOf("设备端请开启“华为分享”",9.5f,false,Grey),
        hint=LabelOf("暂未发现设备\n请选择「所有人可见」后刷新",10,false,Grey),
        empty=LabelOf("收发记录会显示在这里",10,false,Grey),
        status=LabelOf("●  正在启动",9,false,Grey), running=LabelOf("关闭窗口后在系统托盘运行",9,false,Grey);
    readonly PictureBox logo=new(){SizeMode=PictureBoxSizeMode.Zoom};
    readonly System.Windows.Forms.Timer pulse=new(){Interval=1000};
    readonly NotifyIcon tray=new();
    readonly ToolTip tips=new();
    readonly Popup menu=new(), trayMenu=new();
    readonly TransferService service;
    readonly string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,".."));
    bool quitting,ready;
    string fingerprint="";
    long nextScan;

    internal static Label LabelOf(string title,float pt=10,bool bold=false,Color? color=null) =>
        new(){Text=title,Font=Face(pt,bold),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,
            UseMnemonic=false,ForeColor=color??Ink,BackColor=Color.Transparent};

    internal MainWindow()
    {
        Text="鸿传  ·  HarmonyWin";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        logo.Image=new Icon(Icon!,64,64).ToBitmap();
        BackColor=Paper;
        Font=Face();
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        StartPosition=FormStartPosition.CenterScreen;
        service=new(root,Confirm);
        Controls.AddRange([logo,brand,device,folder,settings,pick,nearby,recent,status,running]);
        pick.Controls.AddRange([pickTitle,clear,add,drop,files,summary]);
        nearby.Controls.AddRange([peerTitle,refresh,shareTip,peers,hint,send]);
        recent.Controls.AddRange([recentTitle,cancel,clearHistory,history,empty]);
        hint.TextAlign=empty.TextAlign=ContentAlignment.MiddleCenter;
        running.TextAlign=ContentAlignment.MiddleRight;
        settings.AccessibleName="设置与退出";
        tips.SetToolTip(settings,"设置与退出");

        clearHistory.AccessibleName="清空传输记录";
        tips.SetToolTip(clearHistory,"只清空已结束的传输记录，保留文件");

        hint.Visible=empty.Visible=true; peers.Visible=history.Visible=cancel.Visible=false;
        pickTitle.BackColor=peerTitle.BackColor=recentTitle.BackColor=Color.White;
        MinimumSize=SizeFromClientSize(new(this.Px(730),this.Px(512)));
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize=new(Math.Min(this.Px(852),area.Width-this.Px(36)),Math.Min(this.Px(608),area.Height-this.Px(65)));
        Resize+=(_,_)=>Arrange();
        DpiChanged+=(_,_)=>Post(Arrange);
        drop.Click+=(_,_)=>Choose();
        add.Click+=(_,_)=>Choose();
        clear.Click+=(_,_)=>{files.Items.Clear();SyncFiles();};
        files.RemoveItem+=i=>{files.Items.RemoveAt(i);SyncFiles();};
        UpdateInboxTip();
        folder.Click+=(_,_)=>OpenInbox();
        refresh.Click+=async(_,_)=>{
            service.Scan();refresh.Enabled=false;refresh.Text="查找中";
            await Task.Delay(1400);
            if(!IsDisposed){refresh.Enabled=true;refresh.Text="刷新";UpdatePeers();}
        };
        send.Click+=(_,_)=>SendFiles();
        peers.SelectedIndexChanged+=(_,_)=>UpdateSend();
        cancel.Click+=(_,_)=>service.Cancel();
        clearHistory.Click+=(_,_)=>ClearHistory();
        history.RemoveItem+=index=>RemoveHistory((Entry)history.Items[index]);
        history.MouseClick+=(_,e)=>{
            if(e.Button!=MouseButtons.Left || e.Clicks!=1) return;
            int index=history.IndexFromPoint(e.Location);
            if(index<0)return;
            var row=(Entry)history.Items[index];
            InspectHistory(row);
        };
        history.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter && history.SelectedItem is Entry item){e.SuppressKeyPress=true;InspectHistory(item);}};
        settings.Click+=(_,_)=>{
            menu.Fit();
            menu.Show(settings,new Point(settings.Width,settings.Height+this.Px(6)),ToolStripDropDownDirection.BelowLeft);
        };
        SetupTray();
        foreach(Control target in new Control[]{this,pick,nearby,recent,drop,files,peers,history})
        {
            target.AllowDrop=true;
            target.DragEnter+=(_,e)=>{
                if(e.Data?.GetDataPresent(DataFormats.FileDrop)==true){
                    e.Effect=DragDropEffects.Copy;
                    drop.Active=true;drop.Invalidate();
                }
            };
            target.DragLeave+=(_,_)=>{drop.Active=false;drop.Invalidate();};
            target.DragDrop+=(_,e)=>{
                drop.Active=false;drop.Invalidate();
                if(e.Data?.GetData(DataFormats.FileDrop) is string[] paths)AddFiles(paths);
            };
        }
        KeyPreview=true;
        KeyDown+=(_,e)=>{
            if(e.Control && e.KeyCode==Keys.O)Choose();
            if(e.KeyCode==Keys.F5)service.Scan();
        };
        SyncFiles();
        Arrange();
        service.Changed+=t=>Post(()=>OnTransfer(t));
        pulse.Tick+=(_,_)=>UpdatePeers();
        Shown+=(_,_)=>{
            try{
                service.Start();RestoreHistory();
                ready=true;
                status.Text="●  华为分享已就绪";status.ForeColor=Teal;
                pulse.Start();
                UpdatePeers();
            }catch(Exception ex){status.Text="●  启动失败";status.ForeColor=Style.Error;Warn(ex.Message);}
        };
    }
    void Arrange()
    {
        if(WindowState==FormWindowState.Minimized)return;
        int w=(int)Math.Round(ClientSize.Width*96d/DeviceDpi);
        int h=(int)Math.Round(ClientSize.Height*96d/DeviceDpi);
        int right=(int)(w*.394),left=w-right-64,ch=Math.Clamp(h-298,266,352);
        int bottom=90+ch, bh=h-bottom-38;
        logo.Box(25,18,38,38); brand.Box(72,13,73,45);device.Box(146,22,w-384,30);
        folder.Box(w-204,18,130,38);settings.Box(w-64,18,40,38);
        pick.Box(24,74,left,ch);nearby.Box(40+left,74,right,ch);
        recent.Box(24,bottom,w-48,bh);
        status.Box(26,h-36,300,32);running.Box(w-330,h-36,306,32);
        pickTitle.Box(18,10,110,34);add.Box(left-174,9,104,34);clear.Box(left-67,9,51,34);
        drop.Box(18,53,left-36,ch-101);files.Box(14,52,left-28,ch-100);
        summary.Box(18,ch-42,left-36,32);
        peerTitle.Box(18,10,154,34);refresh.Box(right-97,9,84,34);
        shareTip.Box(18,41,right-36,23);
        peers.Box(12,70,right-24,ch-139);hint.Box(12,70,right-24,ch-139);
        send.Box(17,ch-59,right-34,42);
        recentTitle.Box(18,9,180,32);cancel.Box(w-242,9,96,31);clearHistory.Box(w-140,9,78,31);
        history.Box(13,45,w-74,Math.Max(54,(bh-55)/54*54));empty.Box(15,39,w-78,bh-49);
        files.ItemHeight=this.Px(42);peers.ItemHeight=history.ItemHeight=this.Px(54);
    }
    internal void Post(Action a)
    {
        if(quitting||!IsHandleCreated)return;
        try{BeginInvoke(()=>{if(!quitting)a();});} catch(InvalidOperationException){}
    }
    internal void ActivateWithFiles(string[] add)
    {
        if(!Visible) Show();
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();BringToFront();AddFiles(add);
    }
    void Choose()
    {
        using var dlg=new OpenFileDialog{Multiselect=true,Title="选择要发送的文件",CheckFileExists=true};
        if(dlg.ShowDialog(this)==DialogResult.OK)AddFiles(dlg.FileNames);
    }
    internal void AddFiles(string[] paths)
    {
        if(paths.Length==0)return;
        var valid=ShellIntegration.ParseFiles(paths);
        var known=files.Items.Cast<Pick>().Select(x=>x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try{
            foreach(var path in valid)
                if(known.Add(path)) files.Items.Add(new Pick(path,new FileInfo(path).Length));
            if(valid.Length==0)Warn("请选择本地文件。文件夹、链接和网络路径无法直接发送。");
        } catch(Exception ex){Warn(ex.Message);}
        SyncFiles();
    }
    void SyncFiles()
    {
        int n=files.Items.Count;
        drop.Visible=n==0;files.Visible=clear.Visible=n>0;
        summary.Text=n==0?"可添加图片、视频和文档":$"已选 {n} 个文件    ·    {Bytes(files.Items.Cast<Pick>().Sum(f=>f.Size))}";
        UpdateSend();
    }
    void UpdatePeers()
    {
        if(!ready)return;
         // Upstream beacons reset their query deadline even when no query was sent.
        // Issue a fresh query before the 90-second peer expiration, even in the tray.
        if(Environment.TickCount64>=nextScan){
            service.Scan();nextScan=Environment.TickCount64+15000;
        }
        var current=service.Peers;
        var key=string.Join("|",current.Select(p=>$"{p.Id}/{p.Name}/{p.Endpoint}/{p.Accepts}"));
        if(key==fingerprint)return;
        fingerprint=key;
        var last=peers.SelectedItem as Peer;
        peers.ReplaceItems(current,Array.FindIndex(current,p=>last!=null && p.Id==last.Id && p.Endpoint==last.Endpoint && p.Name==last.Name));
        peers.Visible=current.Length!=0;
        hint.Visible=!peers.Visible;
        peerTitle.Text=current.Length==0?"附近设备":$"附近设备   {current.Length}";
        UpdateSend();
    }
    void UpdateSend()
    {
        send.Enabled=ready&&peers.SelectedItem is Peer {Accepts:true}&&files.Items.Count>0;
        send.Text=files.Items.Count==0?"发送文件":peers.SelectedItem==null?"请选择目标设备":peers.SelectedItem is Peer {Accepts:false}?"请在设备上开启接收":$"发送 {files.Items.Count} 个文件";
    }
    void SendFiles()
    {
        if(peers.SelectedItem is not Peer {Accepts:true} p)return;
        try{
            service.Enqueue(p,files.Items.Cast<Pick>().Select(f=>f.Path));
            files.Items.Clear();SyncFiles();
        }catch(Exception ex){Warn(ex.Message);}
    }
    void Warn(string message)=>MessageBox.Show(this,message,"鸿传",MessageBoxButtons.OK,MessageBoxIcon.Information);
    void OpenDir(string folderPath)
    {
        try{if(Directory.Exists(folderPath))Process.Start(new ProcessStartInfo(folderPath){UseShellExecute=true});else Warn("文件夹已移动或不存在。");}
        catch(Exception ex){Warn(ex.Message);}
    }
}
