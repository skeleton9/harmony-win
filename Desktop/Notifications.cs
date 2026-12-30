using LumiShare.Core.Transfer;
using static HarmonyWin.Desktop.Style;

namespace HarmonyWin.Desktop;

internal sealed partial class MainWindow
{
    OfferWindow? request;
    bool askedAboutTray;
    void SetupTray()
    {
        tray.Icon=Icon;tray.Text="鸿传  ·  HarmonyWin-Lenovo";
        tray.ContextMenuStrip=trayMenu;
        tray.MouseClick+=(_,e)=>{if(e.Button==MouseButtons.Left)ActivateWithFiles([]);};
        tray.BalloonTipClicked+=(_,_)=>{if(request!=null)request.Activate();else ActivateWithFiles([]);};
        tray.Visible=true;
        trayMenu.AddRow("打开鸿传","\uE8A7",(_,_)=>ActivateWithFiles([]));
        trayMenu.AddRow("打开接收文件夹",FolderIcon,(_,_)=>OpenInbox());
        menu.AddRow("更改接收文件夹",FolderIcon,(_,_)=>Post(ChangeInbox));
        trayMenu.AddRow("更改接收文件夹","\uE70F",(_,_)=>Post(ChangeInbox));
        var toggle=menu.AddRow("资源管理器右键发送","\uE724",toggle:true);

        menu.Opening+=(_,_)=>{try{toggle.Checked=ShellIntegration.MenuEnabled;}catch{toggle.Enabled=false;}};
        toggle.Click+=(_,_)=>{
            try{ShellIntegration.MenuEnabled=!ShellIntegration.MenuEnabled;}
            catch(Exception ex){Warn(ex.Message);}
        };
        var clearMenu=menu.AddRow("清空传输记录","\uE74D",(_,_)=>ClearHistory());
        menu.Opening+=(_,_)=>clearMenu.Enabled=clearHistory.Enabled;
        menu.AddRow("最小化到托盘","\uE921",(_,_)=>Hide());
        foreach(var target in new[]{menu,trayMenu}){
            target.Items.Add(new ToolStripSeparator());
            target.AddRow("退出鸿传","\uE7E8",async (_,_)=>await Quit(),exit:true);
            target.Fit();
        }
    }
    void Notify(string title,string text)
    {
        tray.ShowBalloonTip(6000,title,Clean(text),ToolTipIcon.Info);
    }
    Task<bool> Confirm(IncomingOffer offer,CancellationToken ct)
    {
        var reply=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(()=>{
            if(ct.IsCancellationRequested||request!=null){reply.TrySetResult(false);return;}
            var prompt=new OfferWindow(offer,Icon!);
            request=prompt;
            var token=ct.Register(()=>Post(()=>{if(!prompt.IsDisposed)prompt.Close();}));
            prompt.FormClosed+=(_,_)=>{
                token.Dispose();request=null;
                reply.TrySetResult(prompt.Accepted&&!ct.IsCancellationRequested);
            };
            Notify("收到文件请求",$"{offer.KnownName} 想发送 {offer.FileCount} 个文件，共 {Bytes(offer.TotalBytes)}");
            prompt.Show();
            prompt.Activate();
        });
        return reply.Task.WaitAsync(ct);
    }
    void OnTransfer(TransferEvent e)
    {
        var record=new Entry(e,DateTime.Now);
        for(int i=0;i<history.Items.Count;i++){
            var prior=(Entry)history.Items[i];
            if(!prior.Transfer.Done && prior.Transfer.Incoming==e.Incoming){
                history.Items[i]=record;
                if(e.Done)Finish();
                return;
            }
        }
        history.Items.Insert(0,record);
        while(history.Items.Count>60)history.Items.RemoveAt(history.Items.Count-1);

        Finish();
        void Finish(){
            empty.Visible=false;
            history.Visible=true;
            if(!e.Incoming)UpdateSend();
            if(!e.Done)return;
            SyncHistory();
            SaveHistory(history.Items.Cast<Entry>());
            var title=e.Success||e.Unconfirmed?e.Status:e.Incoming?"接收未完成":"发送未完成";
            var detail=e.Unconfirmed?"请先在对方设备上核对文件，避免重复发送":e.Success?Bytes(e.Bytes):e.Status;
            Notify(title,$"{e.PeerName} · {e.FileName} · {detail}");
            try{
                var line=new { time=DateTimeOffset.Now, incoming=e.Incoming,success=e.Success,bytes=e.Bytes,total=e.Total,status=e.Status,
                    files=e.Paths?.Length,confirmedFiles=e.ConfirmedFiles,unconfirmed=e.Unconfirmed };
                File.AppendAllText(Path.Combine(root,"state","transfers.jsonl"),System.Text.Json.JsonSerializer.Serialize(line)+Environment.NewLine);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if(e.CloseReason==CloseReason.UserClosing&&!quitting){
            e.Cancel=true;
            Hide();
            if(!askedAboutTray){
                askedAboutTray=true;Notify("鸿传正在后台运行","单击托盘图标重新打开，右键可退出。");
            }
        }
        base.OnFormClosing(e);
    }
    async Task Quit()
    {
        if(quitting)return;
        if((service.HasPendingSends || history.Items.Cast<Entry>().Any(x=>!x.Transfer.Done))&&MessageBox.Show(this,"退出将中断传输，确定退出吗？","鸿传",MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        quitting=true;Enabled=false;
        request?.Close();
        pulse.Stop();
        try{await service.DisposeAsync();}
        finally{Close();}
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){
            tray.Visible=false;tray.Dispose();menu.Dispose();trayMenu.Dispose();
            tips.Dispose();pulse.Dispose();logo.Image?.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class OfferWindow : Form
{
    public bool Accepted {get;private set;}
    public OfferWindow(IncomingOffer o,Icon icon)
    {
        Icon=icon;
        Text="鸿传  ·  接收请求";
        BackColor=Color.White;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        StartPosition=FormStartPosition.Manual;
        MinimizeBox=MaximizeBox=false;
        TopMost=true;
        this.UseMonitorDpi();
        ClientSize=new(this.Px(378),this.Px(195));
        var work=Screen.PrimaryScreen!.WorkingArea;
        Location=new(work.Right-Width-this.Px(18),work.Bottom-Height-this.Px(18));
        var name=MainWindow.LabelOf(Clean(o.KnownName),13,true);
        var detail=MainWindow.LabelOf($"发来 {o.FileCount} 个文件，共 {Bytes(o.TotalBytes)}",11);
        var note=MainWindow.LabelOf($"请核对来源  ·  {o.PeerIp}",9,false,Grey);
        var no=new ActionButton("拒绝");var yes=new ActionButton("接收","\uE896",true);
        Controls.AddRange([name,detail,note,no,yes]);
        name.Box(20,13,338,35);detail.Box(20,50,338,29);note.Box(20,82,338,27);
        no.Box(20,132,118,42);yes.Box(147,132,211,42);
        no.Click+=(_,_)=>Close();
        yes.Click+=(_,_)=>{Accepted=true;Close();};
        CancelButton=no;
        ActiveControl=no;
    }
}
