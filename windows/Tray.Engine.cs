using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// RouteTray 经 Rust 托盘与后台通信。第一次阅读从 Tray.Panel.cs 的 RunPanel 进入。
// 发出命令：Send / SendJson → src/engine.js。接收消息：HandleEngineLine → 各页面刷新。
partial class RouteTray {
    // 字段名直接对应 JSON。NodeRow.name 是界面可见的名称，不用它合并节点检测结果。
    class NodeRow {
        public string name, loc, result, rounds;
        public int rank, ms, score;
        public bool ai;
        public string[] Values() {
            return new[] { Number(rank), name, loc, ai ? "通过" : "—", Number(ms), Number(score), rounds, result, "查看详情" };
        }
    }
    class Record {
        public string time, kind;
        public int count, ai, gemini;
    }
    class MonitorUpdate {
        public string message, profile, updated, gemini, ai;
        public string bindingCode, reason, nextStep;
        public bool gpt;
        public string[] geminiRegions;
        public bool busy, paused;
        public int done, total;
        public NodeRow[] rows;
        public Record[] history;
    }
    class ResolvePortsRequest {
        public int reqId;
        public int[][] tcp;
        public int[] udp;
    }
    class MeterReportEnvelope {
        public int reqId;
        public MeterReport data;
    }
    class MeterSettingsEnvelope {
        public int reqId;
        public MeterSettings settings;
    }
    class MeterAlertEnvelope {
        public MeterAlert alert;
    }
    class MeterCsvEnvelope {
        public int reqId;
        public bool ok;
        public string path, error;
    }

    ProcessStartInfo Info(string args) {
        var psi = new ProcessStartInfo(Path.Combine(Root, "node.exe"), "--no-warnings engine.cjs " + args) {
            WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
        };
        psi.EnvironmentVariables["MIHOMO_AI_ROUTE_HOME"] = Home;
        return psi;
    }

    void ImportGuide() {
        using (var note = Sheet.Note("已生成脚本，等待验证", "在 Clash Party 中单独导入 MihomoAIRoute.js，启用全局并最后执行。重新应用后，回到面板检查绑定。请保留自己的覆写。", "打开目录", true)) {
            if (note.ShowDialog(this) == DialogResult.OK) Process.Start("explorer.exe", "\"" + Home + "\"");
        }
    }

    class AutoDetectPayload {
        public bool conflict;
        public string profileName, suggestedGroup;
        public string[] groups;
    }

    bool TryAutoBind() {
        try {
            var running = ProcessLookup.FindRunningMihomo();
            var cores = running.Length > 0 ? running : ProcessLookup.FindMihomoExecutables();
            if (cores.Length != 1) return false;
            using (var proc = Process.Start(Info("detect"))) {
                string output = proc.StandardOutput.ReadToEnd(); proc.WaitForExit();
                if (proc.ExitCode != 0 || string.IsNullOrEmpty(output)) return false;
                var res = json.Deserialize<AutoDetectPayload>(output);
                if (res == null || res.conflict || string.IsNullOrEmpty(res.suggestedGroup)) return false;
                // Only auto-bind silently when unambiguously matched (group == profileName or single group)
                bool unambiguous = (!string.IsNullOrEmpty(res.profileName) && res.suggestedGroup == res.profileName) ||
                    (res.groups != null && res.groups.Length == 1);
                if (!unambiguous) return false;
                using (var initProc = Process.Start(Info("init \"" + cores[0] + "\" \"" + res.suggestedGroup + "\""))) {
                    initProc.StandardOutput.ReadToEnd(); initProc.WaitForExit();
                    return initProc.ExitCode == 0;
                }
            }
        } catch { return false; }
    }

    // 回调运行在读取子进程输出的线程上。窗口和控件只能通过 BeginInvoke 回到 UI 线程更新。
    // 有 type 的消息按用途分发，普通监测状态没有 type，最后按 MonitorUpdate 读取。
    void HandleEngineLine(string line, Process sender) {
        try {
            if (line.IndexOf("\"type\":\"local_rules\"", StringComparison.Ordinal) >= 0 ||
                line.IndexOf("\"type\":\"schedule\"", StringComparison.Ordinal) >= 0 ||
                line.IndexOf("\"type\":\"gemini_regions\"", StringComparison.Ordinal) >= 0 ||
                line.IndexOf("\"type\":\"route_bind\"", StringComparison.Ordinal) >= 0) {
                var reply = json.Deserialize<SettingsReply>(line);
                OnWorkerMessage(sender, () => {
                    TaskCompletionSource<SettingsReply> pending;
                    if (settingsRequests.TryGetValue(reply.reqId, out pending)) pending.TrySetResult(reply);
                });
                return;
            }
            if (line.IndexOf("\"type\":\"resolve_ports\"", StringComparison.Ordinal) >= 0) {
                var req = json.Deserialize<ResolvePortsRequest>(line);
                if (req != null) {
                    ThreadPool.QueueUserWorkItem(_ => {
                        try {
                            var resolved = ProcessLookup.Resolve(req.tcp, req.udp);
                            resolved["cmd"] = "ports_resolved";
                            resolved["reqId"] = req.reqId;
                            if (child == sender) SendJson(resolved);
                        } catch { }
                    });
                }
                return;
            }
            if (line.IndexOf("\"type\":\"meter_alert\"", StringComparison.Ordinal) >= 0) {
                var envelope = json.Deserialize<MeterAlertEnvelope>(line);
                if (envelope != null && envelope.alert != null)
                    OnWorkerMessage(sender, () => Notify(envelope.alert.title, envelope.alert.body));
                return;
            }
            if (line.IndexOf("\"type\":\"meter_status\"", StringComparison.Ordinal) >= 0) {
                var ms = json.Deserialize<MeterStatus>(line);
                if (ms != null) OnWorkerMessage(sender, () => RefreshMeterStatus(ms));
                return;
            }
            if (line.IndexOf("\"type\":\"meter_report\"", StringComparison.Ordinal) >= 0) {
                if (latestMeterQuery == 0) return; // 关窗前发出的查询可能刚刚完成。
                var env = json.Deserialize<MeterReportEnvelope>(line);
                if (env != null && env.data != null) OnWorkerMessage(sender, () => {
                    // 用户连续切换时间范围时，旧报表不能覆盖刚选的新范围。
                    if (Visible && env.reqId == latestMeterQuery) trafficPanel.ApplyReport(env.data);
                });
                return;
            }
            if (line.IndexOf("\"type\":\"meter_settings\"", StringComparison.Ordinal) >= 0) {
                var env = json.Deserialize<MeterSettingsEnvelope>(line);
                if (env != null && env.settings != null) {
                    OnWorkerMessage(sender, () => {
                        meterSettings = env.settings;
                        trafficPanel.SetAutoRefresh(meterSettings.autoRefresh);
                        if (meterSettings.darkMode != Theme.Dark) {
                            Theme.SetDark(meterSettings.darkMode);
                            ApplyTheme();
                        }
                    });
                }
                return;
            }
            if (line.IndexOf("\"type\":\"meter_csv\"", StringComparison.Ordinal) >= 0) {
                var env = json.Deserialize<MeterCsvEnvelope>(line);
                if (env != null) {
                    OnWorkerMessage(sender, () => {
                        if (env.ok) Sheet.Tell(this, "导出成功", "已导出代理流量明细至：\r\n" + env.path);
                        else Sheet.Tell(this, "导出失败", "无法写入 CSV 文件：" + (env.error ?? "未知错误"));
                    });
                }
                return;
            }
            var data = json.Deserialize<MonitorUpdate>(line);
            if (data != null) OnWorkerMessage(sender, () => RefreshStatus(data));
        } catch (ArgumentException) { } catch (InvalidOperationException) { }
    }

    readonly Dictionary<int, TaskCompletionSource<SettingsReply>> settingsRequests =
        new Dictionary<int, TaskCompletionSource<SettingsReply>>();

    Task<SettingsReply> RequestSchedule(string action, string key, ScheduleRule rule) {
        return RequestSettings(id => new { cmd = "schedule", reqId = id, action, key, rule }, 5000);
    }

    // 地区顺序可能涉及内核校验与重载，比普通计划保存耗时更长。
    Task<SettingsReply> SaveRegions(string[] regions) {
        return RequestSettings(id => new { cmd = "gemini_regions", reqId = id, regions }, 60000);
    }

    Task<SettingsReply> RuleSettings(string action, LocalSettings settings, string revision, bool migrate) {
        return RequestSettings(id => new { cmd = "local_rules", reqId = id, action, settings, revision, migrate }, 120000);
    }

    Task<SettingsReply> BindRoute(string core, string group, string profileId, bool gpt) {
        return RequestSettings(id => new { cmd = "route_bind", reqId = id, core, group, profileId, gpt, confirmed = true }, 15000);
    }

    // 每个请求只接受同一 reqId 的回复。界面超时不代表后台一定没有保存。
    async Task<SettingsReply> RequestSettings(Func<int, object> build, int timeout) {
        int id = nextReqId++;
        var pending = new TaskCompletionSource<SettingsReply>();
        settingsRequests.Add(id, pending);
        try {
            SendJson(build(id));
            if (await Task.WhenAny(pending.Task, Task.Delay(timeout)) == pending.Task) return await pending.Task;
            return new SettingsReply { error = "后台未响应，请重新打开设置核对结果。" };
        } finally { settingsRequests.Remove(id); }
    }

    void SendMeterQuery(Dictionary<string, object> p) {
        var msg = new Dictionary<string, object>();
        msg["cmd"] = "meter_query";
        latestMeterQuery = nextReqId++;
        msg["reqId"] = latestMeterQuery;
        msg["params"] = p;
        SendJson(msg);
    }

    void SendMeterExportCsv(string filePath, Dictionary<string, object> p) {
        var msg = new Dictionary<string, object>();
        msg["cmd"] = "meter_export_csv";
        msg["reqId"] = nextReqId++;
        msg["path"] = filePath;
        msg["params"] = p;
        SendJson(msg);
    }

    void Stopped(string reason) {
        stopped = true;
        RefreshStatus(new MonitorUpdate { message = reason, paused=paused });
        icon.Text = Text + " · 已停止";
    }

    void Send(string cmd) {
        if (remote) { Post(cmd); return; }
        lock (stdinLock) {
            try {
                if (child == null || child.HasExited) return;
                // 按 UTF-8 直接写底层流，避免系统代码页损坏中文订阅名。锁保证两条消息不会交错。
                var bytes = Encoding.UTF8.GetBytes(cmd + "\n");
                var input = child.StandardInput.BaseStream;
                input.Write(bytes, 0, bytes.Length);
                input.Flush();
            }
            catch (InvalidOperationException) { } catch (IOException) { }
        }
    }

    void SendJson(object payload) {
        Send(json.Serialize(payload));
    }
}
