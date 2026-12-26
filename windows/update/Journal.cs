using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// 旧版便携包固定八个文件。日志只记顺序、摘要和备份目录名，绝不接受外部目标路径。
internal sealed partial class ReleaseUpdater {
    internal sealed class Journal {
        public string folder;
        public string[] before, after;
    }

    internal static string Marker(string home) {
        return Path.Combine(home, "updates", "pending-install.json");
    }

    static string Digest(string file) {
        if (!File.Exists(file)) return null;
        using(var sha=SHA256.Create())
        using(var stream=File.OpenRead(file)) return BitConverter.ToString(sha.ComputeHash(stream));
    }

    internal static Journal BeginInstall(string home, string stage, string backup) {
        var data = new Journal {
            folder = Path.GetFileName(backup),
            before = Files.Select(name=>Digest(Path.Combine(home,name))).ToArray(),
            after = Files.Select(name=>Digest(Path.Combine(stage,name))).ToArray()
        };
        if (data.after.Any(x=>x==null)) throw new IOException("安装文件不完整。");
        var marker = Marker(home);
        var temp = marker + "." + Guid.NewGuid().ToString("N");
        try {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
            using(var text=new StreamWriter(output)) {
                text.Write(new JavaScriptSerializer().Serialize(data));
                text.Flush(); output.Flush(true);
            }
            File.Move(temp,marker);
        } finally { if(File.Exists(temp))File.Delete(temp); }
        return data;
    }

    // 先检查全部文件，再逆序恢复。中途再次掉电时，已恢复的项可安全跳过。
    internal static void RecoverInstall(string home) {
        string marker=Marker(home);
        if(!File.Exists(marker))return;
        var data=new JavaScriptSerializer().Deserialize<Journal>(File.ReadAllText(marker));
        if(data==null || !Regex.IsMatch(data.folder??"", @"\Abackup-[0-9.]+-[0-9]{8}-[0-9]{6}-[0-9]{3}\z") ||
           data.before==null || data.after==null || data.before.Length!=Files.Length || data.after.Length!=Files.Length ||
           data.after.Any(x=>String.IsNullOrEmpty(x))) throw new InvalidDataException("无法读取安装日志。");
        var backup=Path.Combine(home,"updates",data.folder);
        for(int i=0;i<Files.Length;i++) {
            string current=Digest(Path.Combine(home,Files[i]));
            if(current==data.before[i])continue;
            if(current!=data.after[i] || Digest(Path.Combine(backup,Files[i]))!=data.before[i])
                throw new IOException("安装文件或备份已被修改，已停止恢复。请检查 "+Files[i]);
        }
        for(int i=Files.Length-1;i>=0;i--) {
            var target=Path.Combine(home,Files[i]);
            var saved=Path.Combine(backup,Files[i]);
            string current=Digest(target);
            if(current==data.before[i])continue;
            if(current!=data.after[i])throw new IOException("安装目录出现并发修改。");
            if(data.before[i]==null) File.Delete(target);
            else {
                string temp=Path.Combine(backup,Guid.NewGuid().ToString("N"));
                try {
                    File.Copy(saved,temp);
                    if(Digest(temp)!=data.before[i])throw new IOException("备份校验失败。");
                    File.Replace(temp,target,null);
                } finally { if(File.Exists(temp))File.Delete(temp); }
            }
        }
        if(!Files.Select(name=>Digest(Path.Combine(home,name))).SequenceEqual(data.before))
            throw new IOException("恢复后校验失败。");
        File.Delete(marker);
    }
}
