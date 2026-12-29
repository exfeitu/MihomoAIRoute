using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// 由托盘独占后台生命周期。每个回调携带原进程，避免上一代的迟到回复影响新实例。
partial class RouteTray {
    int failures;
    readonly Stopwatch uptime = new Stopwatch();

    void OnWorkerMessage(Process source, Action handle) {
        if (IsDisposed) return;
        try {
            BeginInvoke((Action)(() => {
                if (!IsDisposed && child == source) handle();
            }));
        } catch (InvalidOperationException) { } // 退出时窗口句柄可能已经释放。
    }

    void StartEngine(bool recovery = false) {
        if (exitRequested || IsDisposed || child != null) return;
        bool first = !recovery && !File.Exists(Path.Combine(Home, "state.json"));
        bool generated = false;
        uptime.Restart();
        try {
            Directory.CreateDirectory(Home);
            generated = first && TryAutoBind();
            var info = Info("watch");
            info.EnvironmentVariables["AIROUTE_RESTORE_PAUSE"] = paused ? "1" : "0";
            info.EnvironmentVariables["AIROUTE_RESTORE_METER_PAUSE"] = meterPaused ? "1" : "0";
            var worker = new Process {StartInfo = info, EnableRaisingEvents = true};
            child = worker;
            worker.OutputDataReceived += (s, e) => {
                if (e.Data != null && !IsDisposed && child == worker) HandleEngineLine(e.Data, worker);
            };
            worker.Exited += (s, e) => OnWorkerMessage(worker, WorkerLost);
            worker.Start();
            worker.BeginOutputReadLine();
            stopped = false;
        } catch {
            // Start 成功但未能读取输出时，先关闭输入让原后台退出，不并发拉起第二个。
            if (child != null) {
                try {
                    if (!child.HasExited) { child.StandardInput.Close(); return; }
                } catch (InvalidOperationException) { }
            }
            WorkerLost();
            return;
        }
        SendJson(new {cmd="meter_settings_get", reqId=nextReqId++});
        SyncTrafficView(true); // 新后台没有上一个进程的界面状态。
        if (first && !silentStart) {
            if (generated) ImportGuide();
            else Rebind();
        }
    }

    async void WorkerLost() {
        var old = child;
        child = null;
        if (old != null) old.Dispose();
        if (exitRequested) { Close(); return; }
        if (uptime.Elapsed >= TimeSpan.FromMinutes(5)) failures = 0;
        meterStatus = new MeterStatus();
        foreach (var request in settingsRequests.Values.ToArray())
            request.TrySetResult(new SettingsReply {error="后台已中断，请恢复后重新核对设置。"});
        if (++failures > 5) {
            Stopped("后台多次异常，请检查文件或运行锁后重启应用。");
            return;
        }
        int seconds = 1 << failures;
        Stopped("后台中断 · " + seconds + " 秒后自动恢复（" + failures + "/5）");
        await Task.Delay(seconds * 1000);
        // 配置看护进程优先处理未完成的切换。仍有日志则由新后台按原有恢复流程复查。
        for (int i=0; i<12 && !exitRequested && !IsDisposed && File.Exists(Path.Combine(Home,"pending.json")); i++)
            await Task.Delay(500);
        StartEngine(true);
    }
}
