global using System; global using System.Collections.Generic; global using System.Linq; global using System.Threading; global using System.Threading.Tasks; global using System.IO; global using System.Net.Http;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using LumiShare.Core;
using LumiShare.Core.Network;
using LumiShare.Core.Transfer;

public static class HarmonyWin
{
    const string Name = "HarmonyWin-Lenovo";
    static readonly object Gate = new();
    static TaskCompletionSource<ReceiveDecision>? pending;
    static void Show(string s)
    {
        lock(Gate) Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {new string(s.Where(c=>!char.IsControl(c)).ToArray())}");
    }
    static void Log(string s)
    {
        if(s.Contains("手机正在尝试同账号认证") || s.Contains("会话失败：peer closed") || s.Contains("预览通道异常") || s.Contains("认证帧") || s.Contains("TLV") || s.Contains("通道帧")) return;
        if(s.Contains("失败") || s.Contains("异常") || s.Contains("请求") || s.Contains("监听") || s.Contains("认证") || s.Contains("已接受")) Show(s);
    }
    static async Task<ReceiveDecision> Ask(IncomingOffer o,CancellationToken ct)
    {
        if(o.FileCount!=1 || o.Folders!=0 || o.TotalBytes is <0 or > 33554432){
            Show("测试版仅接受单个 32 MiB 以内文件"); return new(false);
        }
        var reply=new TaskCompletionSource<ReceiveDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock(Gate){
            if(pending!=null) return new(false);
            pending=reply;
            Show($"来自 {o.PeerIp} 的文件，{o.TotalBytes} 字节。确认是自己的手机后输入 y 回车接收，n 拒绝，30 秒超时。");
        }
        try {return await reply.Task.WaitAsync(ct);}
        finally {lock(Gate) pending=null;}
    }
    static string Hash(string path){
        using var stream=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    static async Task Round(string root,string a,string b,byte[] data)
    {
        var dir=Path.Combine(root,b);
        Directory.CreateDirectory(dir);
        var file=Path.Combine(root,a+"-测试.bin");
        File.WriteAllBytes(file,data);
        var done=new TaskCompletionSource<ReceiveOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var rx=new ShareReceiver(DeviceIdentity.LoadOrCreate(Path.Combine(root,b+".pem")),b,
            new(){ReceiveDirectory=dir,AutoAcceptTrusted=false},
            (o,_)=>Task.FromResult(new ReceiveDecision(o.PeerIp=="127.0.0.1" && o.TotalBytes==data.Length)),log:Log);
        rx.Completed+=r=>done.TrySetResult(r);
        rx.Start(0);
        var tx=new ShareSender(DeviceIdentity.LoadOrCreate(Path.Combine(root,a+".pem")),a,new(){FileChannels=1,AutoRetry=false},Log);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var sent=await tx.SendAsync(new Peer{Id=b,Name=b,Ip="127.0.0.1",Port=rx.Port,Accepts=true,Kind=PeerKind.Phone},new[]{file},_=>{},limit.Token);
        if(!sent.Success) throw new Exception(sent.Error);
        var result=await done.Task.WaitAsync(limit.Token);
        var got=Directory.GetFiles(dir).Single();
        if(!result.Success || Hash(got)!=Hash(file) || Path.GetFileName(file)!=Path.GetFileName(got)) throw new Exception("校验失败");
        Show($"PASS {a} -> {b} {data.Length} bytes SHA256 {Hash(got)}");
    }
    public static async Task Main(string[] args)
    {
        Console.OutputEncoding=Encoding.UTF8;
        var root=Path.GetFullPath("state");
        if(args.Contains("--test")){
            root=Path.Combine(root,Guid.NewGuid().ToString("N"));
            await Round(root,"A","B",RandomNumberGenerator.GetBytes(5243003));
            await Round(root,"B","A",Encoding.UTF8.GetBytes("鸿蒙分享回传验证"));
            return;
        }
        var id=DeviceIdentity.LoadOrCreate(Path.Combine(root,"pc.pem"));
        var inbox=Path.GetFullPath("Received");
        Directory.CreateDirectory(inbox);
        await using var receiver=new ShareReceiver(id,Name,new(){ReceiveDirectory=inbox,AutoAcceptTrusted=false},Ask,log:Log);
        receiver.Completed+=r=>{
            Show($"接收结果 {r.PeerIp} 成功={r.Success} {r.Bytes} 字节 {r.Error}");
            foreach(var path in r.Saved) if(File.Exists(path)){
                var hash=Hash(path);
                Show($"{path} SHA256 {hash}");
                if(r.Success && Directory.EnumerateFiles(root,"HarmonyWin-*.txt").Any(f=>Hash(f)==hash))
                    Show("回传内容与本机生成的测试文件一致");
            }
        };
        receiver.Start();
        await using var discovery=new DiscoveryService(id,receiver.Port,Name,log:Log);
        discovery.PeerUpserted+=p=>Show($"发现 {p.Name} {p.Endpoint} {p.KindLabel}");
        discovery.Start();
        Show($"本机 {Name}，手机请开启华为分享。输入 l 刷新列表，输入编号发送测试文本，q 退出。");
        if(args.Contains("--probe")){
            await Task.Delay(25000);
            Show($"发现报文 发 {discovery.PacketsSent} 收 {discovery.PacketsReceived}，其他设备 {discovery.Peers.Count}");
            foreach(var p in discovery.Peers) Show($"{p.Name} {p.Endpoint}");
            return;
        }
        string? selected=null;
        Show("也可先输入 f 空格加文件路径，再输入 l 和手机编号发送该文件。输入 t 恢复测试文本。");
        Peer[] listed=[];
        while(Console.ReadLine() is string line && line!="q"){
            lock(Gate){
                if(pending!=null){
                    if(line=="y" || line=="n") pending.TrySetResult(new(line=="y"));
                    continue;
                }
            }
            if(line=="t"){selected=null; Show("已切换到随机测试文本");continue;}
            if(line.StartsWith("f ")){
                selected=null;
                var candidate=line[2..].Trim().Trim((char)34);
                if(!Path.IsPathFullyQualified(candidate) || candidate.StartsWith(@"\\") || !File.Exists(candidate) || new FileInfo(candidate).Length>33554432){
                    Show("请选择 32 MiB 以内的本地文件，使用完整路径"); continue;
                }
                selected=candidate;
                Show($"待发送 {selected}");
                continue;
            }
            if(!int.TryParse(line,out var n)){
                discovery.ScanNow();
                listed=discovery.Peers.Where(p=>p.IsVisible && p.Kind==PeerKind.Phone && p.Port>0 && discovery.Nics.Any(i=>i.Contains(IPAddress.Parse(p.Ip)))).ToArray();
                Show($"近期发现手机 {listed.Length} 台");
                for(int i=0;i<listed.Length;i++) Show($"{i+1}  {listed[i].Name}  {listed[i].Endpoint} 可接收标记={listed[i].Accepts}");
                continue;
            }
            if(n<1 || n>listed.Length || !listed[n-1].IsVisible){Show("请重新输入 l 刷新"); continue;}
            var peer=listed[n-1];
            var file=selected??Path.Combine(root,$"HarmonyWin-{Guid.NewGuid().ToString("N")[..8]}.txt");
            if(selected!=null){
                Show($"确认将 {file} 发送到 {peer.Name} {peer.Endpoint}？输入 send 回车确认");
                var endpoint=peer.Endpoint;
                var name=peer.Name;
                if(Console.ReadLine()!="send" || endpoint!=peer.Endpoint || name!=peer.Name || !File.Exists(file)){Show("已取消");continue;}
                selected=null;
            } else File.WriteAllText(file,$"HarmonyWin 双向验证 {Guid.NewGuid()}");
            Show($"发送到 {peer.Name} {peer.Endpoint}，请在手机确认后原样分享回来。文件 {Path.GetFileName(file)} SHA256 {Hash(file)}");
            var tx=new ShareSender(id,Name,new(){FileChannels=1,AutoRetry=false},Log);
            SendPhase? last=null;
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try{
                var r=await tx.SendAsync(peer,new[]{file},p=>{if(p.Phase!=last) Show((last=p.Phase).ToString()!);},timeout.Token);
                Show($"发送结果 成功={r.Success} {r.Bytes} 字节 {r.Error}");
            }catch(Exception ex){Show(ex.Message);}
        }
    }
}
