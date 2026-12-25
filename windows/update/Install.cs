using System;
using System.Collections.Generic;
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
        // 每替换成功一个文件就压栈，失败时按相反顺序恢复。没有动过的文件不参与回滚。
        var replaced = new Stack<string>();
        report("正在保存运行状态并安全退出…");
        if (old.pid != 0) Command("stop");
        try {
            if (File.Exists(Path.Combine(root, "data", "running.lock")))
                throw new IOException("后台锁尚未释放。");
            report("正在安装 v" + version + "…");
            foreach (var name in Files) {
                string target = Path.Combine(root, name), file = Path.Combine(stage, name);
                if (File.Exists(target)) File.Replace(file, target, Path.Combine(backup, name));
                else File.Move(file, target);
                replaced.Push(name);
            }
            report("正在确认新版本状态…");
            Resume(old, version);
        } catch (Exception cause) {
            try {
                if (replaced.Count == Files.Length && old.pid != 0) Command("stop");
                while (replaced.Count > 0) {
                    var name = replaced.Peek();
                    string target = Path.Combine(root, name), before = Path.Combine(backup, name);
                    if (File.Exists(before)) File.Copy(before, target, true);
                    else File.Delete(target);
                    replaced.Pop();
                }
                Resume(old, Current);
            } catch (Exception rollback) {
                throw new IOException("自动恢复未完成，请检查备份 " + backup + "。 " + rollback.Message);
            }
            throw new IOException("未完成更新，已恢复旧版。 " + cause.Message);
        }
    }
}
