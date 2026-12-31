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
    readonly ShareTips shareTip=new();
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
        hint=LabelOf("暂未发现设备\n请确认设备在同一局域网且可见",10,false,Grey),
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
        this.UseMonitorDpi();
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
        tips.SetToolTip(clear,"只清空待发送列表，保留原文件和已提交的任务");
        tips.SetToolTip(summary,"发送后保留清单，可重试或选择其他设备继续发送");
        tips.SetToolTip(shareTip,shareTip.AccessibleName+"\n鸿蒙设备请选择「所有人可见」。使用 Petal Interconnect 时请保持应用在前台。");

        clearHistory.AccessibleName="清空传输记录";
        tips.SetToolTip(clearHistory,"只清空已结束的传输记录，保留文件");

        hint.Visible=empty.Visible=true; peers.Visible=history.Visible=cancel.Visible=false;
        pickTitle.BackColor=peerTitle.BackColor=recentTitle.BackColor=Color.White;
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        SetMinimum(area);
        ClientSize=new(Math.Min(this.Px(852),area.Width-this.Px(36)),Math.Min(this.Px(608),area.Height-this.Px(65)));
        Resize+=(_,_)=>{shareTip.SyncPlayback();Arrange();};
        DpiChanged+=(_,_)=>Post(RefreshLayout);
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
        peers.MouseMove+=(_,e)=>{
            string name=peers.ClippedDeviceName(e.Location);
            if(tips.GetToolTip(peers)!=name)tips.SetToolTip(peers,name);
        };
        peers.MouseLeave+=(_,_)=>tips.SetToolTip(peers,null);
        peers.MouseWheel+=(_,_)=>tips.SetToolTip(peers,null);
        cancel.Click+=(_,_)=>{service.Cancel();UpdateSend();};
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
            menu.Fit(DeviceDpi);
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
        service.Changed+=t=>Post(()=>OnTransfer(t));
        pulse.Tick+=(_,_)=>UpdatePeers();
        Shown+=(_,_)=>{
            RefreshLayout();
            try{
                service.Start();RestoreHistory();
                ready=true;
                status.Text="●  华为分享已就绪";status.ForeColor=Teal;
                pulse.Start();
                UpdatePeers();
            }catch(Exception ex){status.Text="●  启动失败";status.ForeColor=Style.Error;Warn(ex.Message);}
        };
    }
    void SetMinimum(Rectangle area)
    {
        var min=SizeFromClientSize(new(this.Px(730),this.Px(512)));
        MinimumSize=new(Math.Min(min.Width,area.Width),Math.Min(min.Height,area.Height));
    }
    void RefreshLayout()
    {
        SetMinimum(Screen.FromControl(this).WorkingArea);
        Arrange();
        Invalidate(true);
    }
    void Arrange()
    {
        if(WindowState==FormWindowState.Minimized)return;
        int w=(int)Math.Round(ClientSize.Width*96d/DeviceDpi);
        int h=(int)Math.Round(ClientSize.Height*96d/DeviceDpi);
        int right=(int)(w*.394),left=w-right-64,ch=Math.Clamp(h-298,Math.Clamp(h-238,205,266),352);
        int bottom=90+ch, bh=h-bottom-38;
        // Work in physical pixels for content measured by GDI. Reserve space
        // from the right edge, then give the remaining width to the label.
        int U(int value)=>this.Px(value);
        int Place(ActionButton button,int end,int y,int height,string? reserve=null)
        {
            var preferred=button.PreferredFor(DeviceDpi);
            int width=preferred.Width;
            if(reserve!=null)width=Math.Max(width,button.PreferredFor(DeviceDpi,reserve).Width);
            button.SetBounds(end-width,U(y),width,Math.Max(U(height),preferred.Height));
            return button.Left;
        }
        void Title(Label label,int start,int end,int y,int height) =>
            label.SetBounds(U(start),U(y),Math.Max(0,end-U(start+6)),U(height));
        logo.Box(25,18,38,38);brand.Box(72,13,73,45);
        int gear=Place(settings,ClientSize.Width-U(24),18,38);
        int inbox=Place(folder,gear-U(10),18,38);
        Title(device,146,inbox,22,30);
        pick.Box(24,74,left,ch);nearby.Box(40+left,74,right,ch);
        recent.Box(24,bottom,w-48,bh);
        status.Box(26,h-36,300,32);running.Box(w-330,h-36,306,32);
        int pickEnd=pick.Width-U(14);
        int clearLeft=Place(clear,pickEnd,9,34);
        int addLeft=Place(add,files.Items.Count==0?pickEnd:clearLeft-U(3),9,34);
        Title(pickTitle,18,addLeft,10,34);
        drop.Box(18,53,left-36,ch-101);files.Box(14,52,left-28,ch-100);
        summary.Box(18,ch-42,left-36,32);
        int scan=Place(refresh,nearby.Width-U(13),9,34,"查找中");
        Title(peerTitle,18,scan,10,34);
        int tipWidth=U(right-36);
        int tipHeight=shareTip.GetPreferredSize(new Size(tipWidth,0)).Height;
        shareTip.SetBounds(U(18),U(41),tipWidth,tipHeight);
        send.Box(17,ch-59,right-34,42);
        int listTop=shareTip.Bottom+U(6);
        peers.SetBounds(U(12),listTop,U(right-24),Math.Max(0,send.Top-U(10)-listTop));
        hint.Bounds=peers.Bounds;
        int historyEnd=Place(clearHistory,recent.Width-U(14),9,32);
        int cancelLeft=Place(cancel,historyEnd-U(6),9,32);
        Title(recentTitle,18,cancelLeft,9,32);
        int rowHeight=U(54);
        int rows=Math.Max(1,(recent.Height-U(53))/rowHeight);
        history.SetBounds(U(13),U(45),recent.Width-U(26),Math.Min(rows*rowHeight,Math.Max(0,recent.Height-U(50))));
        empty.Box(15,39,w-78,bh-49);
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
        var valid=ShellIntegration.ParseFiles(paths,out var issue);
        var known=files.Items.Cast<Pick>().Select(x=>x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try{
            foreach(var path in valid)
                if(known.Add(path)) files.Items.Add(new Pick(path,new FileInfo(path).Length));
            if(issue!=null)Warn(valid.Length==0?issue:"部分文件未添加。"+issue);
        } catch(Exception ex){Warn(ex.Message);}
        SyncFiles();
    }
    void SyncFiles()
    {
        int n=files.Items.Count;
        drop.Visible=n==0;files.Visible=clear.Visible=n>0;
        Arrange();
        summary.Text=n==0?"可添加图片、视频和文档":$"已选 {n} 个文件    ·    {Bytes(files.Items.Cast<Pick>().Sum(f=>f.Size))}";
        UpdateSend();
    }
    void UpdatePeers()
    {
        if(!ready)return;
        var current=service.Peers;
        var key=string.Join("|",current.Select(p=>$"{p.Id}/{p.Kind}/{p.Name}/{p.Endpoint}/{p.Accepts}"));
        if(key==fingerprint)return;
        fingerprint=key;
        tips.SetToolTip(peers,null);
        var last=peers.SelectedItem as Peer;
        peers.ReplaceItems(current,Array.FindIndex(current,p=>last!=null && TransferService.SameTarget(p,last)));
        peers.Visible=current.Length!=0;
        hint.Visible=!peers.Visible;
        peerTitle.Text=current.Length==0?"附近设备":$"附近设备   {current.Length}";
        UpdateSend();
    }
    string[] SelectedPaths() => files.Items.Cast<Pick>().Select(f=>f.Path).ToArray();

    void UpdateSend()
    {
        var peer=peers.SelectedItem as Peer;
        int count=files.Items.Count;
        bool pending=service.HasPendingSends;
        cancel.Visible=pending;
        var state=peer!=null && count>0 && pending
            ? service.GetSendState(peer,SelectedPaths()) : SendState.None;
        send.Enabled=ready && peer is {Accepts:true,Port:>0} && count>0 && state==SendState.None;
        send.Text=state switch {
            SendState.Sending => $"正在发送 {count} 个文件",
            SendState.Queued => $"已排队 {count} 个文件",
            _ when count==0 => "发送文件",
            _ when peer==null => "请选择目标设备",
            _ when !peer.Accepts || peer.Port==0 => "请在设备上开启接收",
            _ => $"发送 {count} 个文件"
        };
    }
    void SendFiles()
    {
        if(!send.Enabled || peers.SelectedItem is not Peer {Accepts:true} p)return;
        try{
            service.Enqueue(p,SelectedPaths());
            UpdateSend();
        }catch(Exception ex){Warn(ex.Message);}
    }
    void Warn(string message)=>MessageBox.Show(this,message,"鸿传",MessageBoxButtons.OK,MessageBoxIcon.Information);
    void OpenDir(string folderPath)
    {
        try{if(Directory.Exists(folderPath))Process.Start(new ProcessStartInfo(folderPath){UseShellExecute=true});else Warn("文件夹已移动或不存在。");}
        catch(Exception ex){Warn(ex.Message);}
    }
}
