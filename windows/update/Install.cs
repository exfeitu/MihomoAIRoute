using System;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed partial class ReleaseUpdater {
    // 调用安装目录里的 airoute.exe，让更新程序和用户手动操作走同一套启停流程。
    RouteStatus Command(string verb) {
        var info = new ProcessStartInfo(Path.Combine(root, "airoute.exe"), verb + " --json") {
            WorkingDirectory = root, CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
        };
        using (var p = Process.Start(info)) {
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(75000) || !output.Wait(3000)) throw new IOException("等待程序响应超时，请检查托盘状态。");
            var state = new JavaScriptSerializer().Deserialize<RouteStatus>(output.Result);
            if (state == null || p.ExitCode != 0 || state.error != null)
                throw new IOException(state == null ? "无法读取程序状态。" : state.error);
            return state;
        }
    }

    void Resume(RouteStatus previous, Version version) {
        if (previous.pid == 0) return;
        var next = Command("start");
        if (next.workerPid == 0 || next.version != version.ToString()) throw new IOException("后台未就绪。");
        if (previous.paused && !next.paused) Command("pause");
        if (previous.meter == "paused" && next.meter != "paused") Command("meter-pause");
        // 升级前已经绑定且正常采集时，不能仅凭进程存在判定升级成功。
        bool checkBinding = previous.bindingCode == "verified" && !previous.paused;
        bool checkMeter = previous.meter == "running";
        for (int i = 0; i < 20; i++) {
            next = Command("status");
            if (next.workerPid == 0 || next.version != version.ToString())
                throw new IOException("后台在启动后退出。");
            if ((!checkBinding || next.bindingCode == "verified") &&
                (!checkMeter || next.meter == "running") &&
                (!previous.paused || next.paused) &&
                (previous.meter != "paused" || next.meter == "paused")) break;
            if (i == 19) throw new IOException("升级前的监测或计量状态未恢复。");
            Thread.Sleep(500);
        }
        if (previous.visible) Command("show");
    }

    // 在停止旧进程之前保存运行状态。安装成功和回滚都要恢复原先的暂停状态及窗口可见性。
    internal void Apply(string stage, Version version, CancellationToken cancel = default(CancellationToken)) {
        if (version <= Current || InstalledVersion(root) != Current || InstalledVersion(stage) != version)
            throw new IOException("安装目录或版本已变化，请重新检查更新。");
        var old = Command("status");
        if (old.busy || old.state == "starting" || old.state == "stopping" ||
            File.Exists(Path.Combine(root, "data", "pending.json")))
            throw new IOException("正在检测或保存配置，请稍后再更新。");
        // 最后一个可取消点。开始停机后即使用户关窗，也必须完整执行替换、恢复或回滚。
        cancel.ThrowIfCancellationRequested();
        var backup = Path.Combine(root, "updates", "backup-" + Current + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(backup);
        bool started=false, resuming=false;
        if(File.Exists(Marker(root))) throw new IOException("请先恢复上一次未完成的安装。");
        report("正在保存运行状态并安全退出…");
        if (old.pid != 0) Command("stop");
        try {
            if (File.Exists(Path.Combine(root, "data", "running.lock")))
                throw new IOException("后台锁尚未释放。");
            report("正在安装 v" + version + "…");
            var journal=BeginInstall(root,stage,backup);
            started=true;
            for (int i=0;i<Files.Length;i++) {
                var name=Files[i];
                string target = Path.Combine(root, name), file = Path.Combine(stage, name);
                if (Digest(target)!=journal.before[i] || Digest(file)!=journal.after[i]) throw new IOException("安装文件已变化。");
                if (File.Exists(target)) File.Replace(file, target, Path.Combine(backup, name));
                else File.Move(file, target);

            }
            report("正在确认新版本状态…");
            if(!Files.Select(name=>Digest(Path.Combine(root,name))).SequenceEqual(journal.after))throw new IOException("新版本校验失败。");
            resuming=true;
            Resume(old, version);
            File.Delete(Marker(root));
        } catch (Exception cause) {
            try {
                if (resuming && old.pid != 0) Command("stop");
                if(started) RecoverInstall(root);
                Resume(old, Current);
            } catch (Exception rollback) {
                throw new IOException("自动恢复未完成，请检查备份 " + backup + "。 " + rollback.Message);
            }
            throw new IOException("未完成更新，已恢复旧版。 " + cause.Message);
        }
    }
}
