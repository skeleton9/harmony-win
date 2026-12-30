using System.Diagnostics;
using System.Text.Json;
using static HarmonyWin.Desktop.Style;

namespace HarmonyWin.Desktop;

internal sealed partial class MainWindow
{
    string Journal=>Path.Combine(root,"state","history.json");

    void RestoreHistory()
    {
        if(!File.Exists(Journal))return;
        try{
            foreach(var row in (JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(Journal))??[]).Take(60))
                if(row?.Transfer is {Done:true,Success:true,Path:{Length:>0}})history.Items.Add(row);
            SyncHistory();
        }catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException){
            Notify("无法读取传输记录","仍可收发文件。");
        }
    }

    void SyncHistory()
    {
        history.Visible=history.Items.Count>0;
        empty.Visible=history.Items.Count==0;
        clearHistory.Enabled=history.Items.Cast<Entry>().Any(row=>row.Transfer.Done);
    }

    bool SaveHistory(IEnumerable<Entry> rows)
    {
        try{
            var recent=rows.Where(r=>r.Transfer.Success&&r.Transfer.Done).Take(60).ToArray();
            File.WriteAllText(Journal+".tmp",JsonSerializer.Serialize(recent));
            File.Move(Journal+".tmp",Journal,true);
            return true;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){
            Notify("未能保存传输记录","请检查本地目录写入权限和剩余空间。");
            return false;
        }
    }

    void ClearHistory()
    {
        if(!clearHistory.Enabled)return;
        var snapshot=history.Items.Cast<Entry>().Where(x=>x.Transfer.Done).ToArray();
        if(MessageBox.Show(this,"清空已结束的传输记录？\n发送和接收的文件都会保留，正在传输的任务不受影响。","清空传输记录",
            MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        // Transfers may finish while the confirmation dialog is open.
        RemoveEntries(snapshot);
    }

    void RemoveHistory(Entry? target)
    {
        RemoveEntries(history.Items.Cast<Entry>().Where(x=>x.Transfer.Done &&
            (target==null || ReferenceEquals(target,x))));
    }

    void RemoveEntries(IEnumerable<Entry> rows)
    {
        var removed=new HashSet<Entry>(rows,ReferenceEqualityComparer.Instance);
        if(removed.Count==0)return;
        // Only rewrite the journal. File paths in it are never used as write targets.
        if(!SaveHistory(history.Items.Cast<Entry>().Where(x=>!removed.Contains(x))))return;
        for(int i=history.Items.Count-1;i>=0;i--)
            if(removed.Contains((Entry)history.Items[i]))history.Items.RemoveAt(i);
        SyncHistory();
    }

    void InspectHistory(Entry item)
    {
        var t=item.Transfer;
        if(!t.Success){
            var advice=t.Unconfirmed?"\n请先在对方设备上核对文件，避免重复发送。":"";
            Warn($"{Clean(t.PeerName)}\n{Clean(t.FileName)}\n{Clean(t.Status)}{advice}");
            return;
        }
        try{
            // Do not execute a received file, even when Explorer no longer has it.
            if(t.Paths==null && t.Path is {Length:>3} dir && char.IsAsciiLetter(dir[0]) && dir[1]==':' && dir[2]==Path.DirectorySeparatorChar){
                OpenDir(Path.GetFullPath(dir));return;
            }
            var groups=(t.Paths??[]).Where(p=>!string.IsNullOrWhiteSpace(p)&&p.Length>3&&
                char.IsAsciiLetter(p[0])&&p[1]==':'&&p[2]=='\\'&&p.IndexOf(':',2)<0)
                .Select(Path.GetFullPath).GroupBy(p=>Path.GetDirectoryName(p)!,StringComparer.OrdinalIgnoreCase).ToArray();
            if(groups.Length==0){Warn("这条记录没有可用的文件位置。");return;}
            if(groups.Length==1){Reveal(groups[0].Key,groups[0].ToArray());return;}
            var folders=new ContextMenuStrip{ShowImageMargin=false,Font=Face()};
            foreach(var group in groups)
                folders.Items.Add($"{group.Key.Replace("&","&&")}  ·  {group.Count()} 个文件",null,
                    (_,_)=>Reveal(group.Key,group.ToArray()));
            folders.Closed+=(_,_)=>Post(folders.Dispose);
            folders.Show(Cursor.Position);
        }catch(Exception e){Warn(e.Message);}
    }

    void Reveal(string directory,string[] paths)
    {
        try{
            if(paths.Length!=1 || !File.Exists(paths[0])){OpenDir(directory);return;}
            // Explorer /select highlights the file. Never ShellExecute the file itself.
            var explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            Process.Start(new ProcessStartInfo(explorer,$"/select,\"{paths[0]}\""){UseShellExecute=false})?.Dispose();
        }catch(Exception e){Warn(e.Message);}
    }
}
