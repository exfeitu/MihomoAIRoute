using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class RouteTray : Form {
    class NodeRow {
        public string name, loc, result, rounds;
        public int rank, ms, score;
        public bool ai;
        public string[] Values() {
            return new[] { Number(rank), name, loc, ai ? "入选" : "—", Number(ms), Number(score), rounds, result, "查看详情" };
        }
    }
    class Record {
        public string time, kind;
        public int count, ai, gemini;
    }
    class MonitorUpdate {
        public string message, profile, updated, gemini, ai;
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

    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Home = Path.Combine(Root, "data");
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
    readonly object stdinLock = new object();
    readonly NotifyIcon icon = new NotifyIcon();
    readonly Icon headerIcon;
    readonly ToolTip hint = new ToolTip();
    readonly RouteGrid table, history;
    readonly TrafficPanel trafficPanel;
    readonly Label title, profile, stamp, status, empty;
    readonly OutletButton gem, ai;
    const int TabY = 54, TabBottom = 96, RouteY = 160, Footer = 44;
    readonly PaperButton full, top, settings, pause, nodes, records, traffic, filter;
    readonly ContextMenuStrip filters = Theme.Menu(), tray = Theme.Menu();
    readonly ToolStripMenuItem trayScan, trayTop, trayPause;
    readonly ToolStripMenuItem trayToday, traySpeed, traySub, trayMeterPause;
    readonly string[] modes = { "全部节点", "Gemini 候选", "普通 AI 候选", "未入选" };
    NodeRow[] shown = new NodeRow[0];
    MonitorUpdate current = new MonitorUpdate();
    MeterStatus meterStatus = new MeterStatus();
    MeterSettings meterSettings = new MeterSettings();
    Process child;
    bool exitRequested, paused, stopped, meterPaused, silentStart, userPickedTab;
    int activePage; // 0 = nodes, 1 = history, 2 = traffic
    int mode;
    int nextReqId = 1;
    string lastRows, lastHistory;

    internal RouteTray(bool silent) {
        silentStart = silent;
        Text = "Mihomo AI Route";
        if (silent) { ShowInTaskbar = false; WindowState = FormWindowState.Minimized; }
        AutoScaleMode = AutoScaleMode.None; Font = Theme.Body;
        BackColor = Theme.Paper; ForeColor = Theme.Ink;
        DoubleBuffered = true; ResizeRedraw = true;
        using (var stream = typeof(RouteTray).Assembly.GetManifestResourceStream("tray.ico"))
            Icon = new Icon(stream, SystemInformation.IconSize);
        headerIcon = new Icon(Icon, Ui.Size(26, 26));
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = Ui.Size(546, 470);
        var space = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = Ui.Size(Math.Min(1080, Ui.Dip(space.Width) - 44), Math.Min(740, Ui.Dip(space.Height) - 72));

        title = Theme.Label(this, Text, Theme.Brand, Theme.Ink);
        profile = Theme.Label(this, "", Theme.Body, Theme.Quiet);
        top = new PaperButton(this, "复测优先节点", "outline", "", () => Send("top"));
        full = new PaperButton(this, "全量检测", "primary", "scan", () => Send("full"));
        settings = new PaperButton(this, "", "plain", "more", Settings);
        settings.AccessibleName = "监测设置与本地数据";
        hint.SetToolTip(settings, "监测设置与本地数据");
        hint.SetToolTip(top, "复测 Gemini 优先候选");
        gem = new OutletButton(this, "Gemini");
        ai = new OutletButton(this, "普通 AI");
        gem.Click += (s, e) => ShowOutlet(gem);
        ai.Click += (s, e) => ShowOutlet(ai);

        nodes = new PaperButton(this, "节点排名", "tab", "", () => { userPickedTab = true; SelectTab(0); });
        records = new PaperButton(this, "检测历史", "tab", "", () => { userPickedTab = true; SelectTab(1); });
        traffic = new PaperButton(this, "流量统计", "tab", "", () => { userPickedTab = true; SelectTab(2); });
        nodes.Active = true;
        filter = new PaperButton(this, modes[0], "outline", "down", () => filters.Show(filter, new Point(0, filter.Height + Ui.Px(3))));
        for (int i = 0; i < modes.Length; i++) {
            int pick = i;
            Theme.Item(filters, modes[pick], () => FilterBy(pick), 160);
        }
        table = new RouteGrid(this, false); history = new RouteGrid(this, true);
        table.Details = ShowDetails; history.Hide();

        trafficPanel = new TrafficPanel(this);
        trafficPanel.Hide();
        trafficPanel.OnQuery = SendMeterQuery;
        trafficPanel.OnExportCsv = SendMeterExportCsv;
        trafficPanel.OnOpenSettings = OpenTrafficSettings;
        trafficPanel.OnToggleTheme = ToggleTheme;
        trafficPanel.OnToggleAutoRefresh = SaveAutoRefresh;

        empty = Theme.Label(this, "正在读取监测状态…", Theme.Body, Theme.Quiet);
        empty.TextAlign = ContentAlignment.MiddleCenter;

        status = Theme.Label(this, "正在启动…", Theme.Small, Theme.Quiet);
        stamp = Theme.Label(this, "", Theme.Small, Theme.Quiet);
        stamp.TextAlign = ContentAlignment.MiddleRight;
        pause = new PaperButton(this, "暂停", "plain", "pause", TogglePause);
        pause.Enabled = full.Enabled = top.Enabled = false;

        // Tray context menu
        Theme.Item(tray, "打开面板", OpenPanel);
        Theme.Item(tray, "打开流量账本", OpenTrafficLedger);
        tray.Items.Add(new ToolStripSeparator());
        trayToday = Theme.Item(tray, "今日代理: —", null); trayToday.Enabled = false;
        traySpeed = Theme.Item(tray, "当前网速: ↓ 0 B/s  ↑ 0 B/s", null); traySpeed.Enabled = false;
        traySub = Theme.Item(tray, "当前订阅: —", null); traySub.Enabled = false;
        tray.Items.Add(new ToolStripSeparator());
        trayMeterPause = Theme.Item(tray, "暂停流量记录", ToggleMeterPause);
        Theme.Item(tray, "流量统计设置", () => { OpenTrafficLedger(); OpenTrafficSettings(); });
        tray.Items.Add(new ToolStripSeparator());
        trayScan = Theme.Item(tray, "全量检测", () => Send("full"));
        trayTop = Theme.Item(tray, "复测优先节点", () => Send("top"));
        trayPause = Theme.Item(tray, "暂停监测", TogglePause);
        Theme.Item(tray, "监测设置", () => { OpenPanel(); Settings(); });
        tray.Items.Add(new ToolStripSeparator());
        Theme.Item(tray, "退出", Quit);
        trayScan.Enabled = trayTop.Enabled = trayPause.Enabled = false;

        icon.Text = Text;
        icon.Icon = new Icon(Icon, SystemInformation.SmallIconSize);
        icon.ContextMenuStrip = tray;
        icon.DoubleClick += (s, e) => OpenPanel();
        FormClosing += (s, e) => {
            if (e.CloseReason == CloseReason.UserClosing && !exitRequested) { e.Cancel = true; Hide(); }
            else { Send("quit"); icon.Visible = false; }
        };
        Load += (s, e) => {
            Theme.StyleWindow(this);
            icon.Visible = true;
            BeginInvoke((Action)StartEngine);
        };
        Shown += (s, e) => { if (silent) Hide(); };
        SizeChanged += (s, e) => Arrange();
        Arrange();
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            var trayImage = icon.Icon;
            icon.Dispose();
            if (trayImage != null) trayImage.Dispose();
            if (headerIcon != null) headerIcon.Dispose();
            hint.Dispose(); filters.Dispose(); tray.Dispose();
            if (child != null) child.Dispose();
        }
        base.Dispose(disposing);
    }

    void Arrange() {
        if (WindowState == FormWindowState.Minimized) return;
        int w = Ui.Dip(ClientSize.Width), h = Ui.Dip(ClientSize.Height);
        bool small = w < 750;
        int l = small ? 15 : 26, r = w - l, half = w / 2;
        SuspendLayout();
        title.Place(l + 36, 8, 184, 39);
        settings.Place(r - 36, 10, 36, 36);
        full.Place(r - 152, 10, 110, 36);
        top.Place(r - (small ? 230 : 290), 10, small ? 70 : 130, 36);
        top.Text = small ? "复测" : "复测优先节点"; top.AccessibleName = "复测优先节点";
        profile.Place(l + 221, 10, Math.Max(0, Ui.Dip(top.Left) - l - 231), 36);
        profile.Visible = !small;

        nodes.Place(l - 5, TabY, 112, TabBottom - TabY);
        records.Place(l + 108, TabY, 92, TabBottom - TabY);
        traffic.Place(l + 201, TabY, 92, TabBottom - TabY);
        filter.Place(r - 140, TabY + 3, 140, 32);

        gem.Place(l, TabBottom + 5, half - l - 9, 52);
        ai.Place(half + 9, TabBottom + 5, half - l - 9, 52);
        int gridHeight = h - RouteY - Footer;
        table.Place(l, RouteY, w - 2 * l, table.RowCount > 0 ? gridHeight : 36);
        history.Place(l, RouteY, w - 2 * l, history.RowCount > 0 ? gridHeight : 36);
        trafficPanel.Place(l, TabBottom + 10, w - 2 * l, h - TabBottom - Footer - 12);
        empty.Place(l + 14, RouteY + 40, w - 2 * l - 28, Math.Max(58, gridHeight - 44));
        pause.Place(r - 79, h - 39, 80, 34);
        stamp.Place(r - 324, h - 39, 234, 34);
        stamp.Visible = !small;
        status.Place(l + 17, h - 39, r - (small ? 79 : 324) - l - 23, 34);
        ResumeLayout();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        if (table == null) return;
        var g = e.Graphics;
        g.DrawIcon(headerIcon, new Rectangle(table.Left, Ui.Px(15), Ui.Px(26), Ui.Px(26)));
        Ui.Canvas(g);
        int l = Ui.Dip(table.Left), w = Ui.Dip(ClientSize.Width), h = Ui.Dip(ClientSize.Height);
        bool isTraffic = activePage == 2;

        using (var p = isTraffic ? new Pen(Theme.SectionRule) : new Pen(Theme.Line, 1f / Ui.Scale)) {
            g.DrawLine(p, l, TabBottom, w - l, TabBottom);
            if (!isTraffic) {
                g.DrawLine(p, w / 2, TabBottom + 12, w / 2, RouteY - 12);
                g.DrawLine(p, l, RouteY - 1, w - l, RouteY - 1);
            }
            g.DrawLine(p, 0, h - Footer, w, h - Footer);
        }
        if (current.busy && current.total > 0) {
            using (var p = new Pen(Theme.Clay, 3)) g.DrawLine(p, 0, h - Footer, w * current.done / current.total, h - Footer);
        }
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(status.ForeColor)) g.FillEllipse(b, l + 1, h - 26, 8, 8);
    }

    void Settings() { using (var dialog = Sheet.Settings(Home, RunKey, Rebind)) dialog.ShowDialog(this); }
    void Rebind() {
        using (var setup = new BindSheet(Info, true)) {
            if (setup.ShowDialog(this) == DialogResult.OK) {
                var msg = new Dictionary<string, object>();
                msg["cmd"] = "route_recheck";
                SendJson(msg);
                using (var note = Sheet.Note("已更新绑定", "已在 data 目录生成最新的 MihomoAIRoute.js。\r\n如尚未导入 Clash Party 全局覆写，请导入并启用。", "打开目录", true)) {
                    if (note.ShowDialog(this) == DialogResult.OK) Process.Start("explorer.exe", "\"" + Home + "\"");
                }
            }
        }
    }
    void OpenPanel() { ShowInTaskbar = true; Show(); WindowState = FormWindowState.Normal; Activate(); }
    void OpenTrafficLedger() { OpenPanel(); SelectTab(2); }

    void OpenTrafficSettings() {
        var subList = new List<string>();
        if (meterStatus != null && meterStatus.budgets != null) {
            foreach (var b in meterStatus.budgets) if (!string.IsNullOrEmpty(b.name) && !subList.Contains(b.name)) subList.Add(b.name);
        }
        if (meterStatus != null && !string.IsNullOrEmpty(meterStatus.sub) && !subList.Contains(meterStatus.sub)) subList.Add(meterStatus.sub);
        using (var dlg = new TrafficSettingsSheet(meterSettings, subList.ToArray())) {
            if (dlg.ShowDialog(this) == DialogResult.OK) {
                meterSettings = dlg.Result;
                var msg = new Dictionary<string, object>();
                msg["cmd"] = "meter_settings_set";
                msg["reqId"] = nextReqId++;
                msg["settings"] = meterSettings;
                SendJson(msg);
                trafficPanel.RequestQuery();
            }
        }
    }

    void ToggleTheme(bool dark) {
        Theme.SetDark(dark);
        ApplyTheme();
        meterSettings.darkMode = dark;
        var msg = new Dictionary<string, object>();
        msg["cmd"] = "meter_settings_set";
        msg["reqId"] = nextReqId++;
        msg["settings"] = meterSettings;
        SendJson(msg);
    }

    void SaveAutoRefresh(bool enabled) {
        meterSettings.autoRefresh = enabled;
        var msg = new Dictionary<string, object>();
        msg["cmd"] = "meter_settings_set";
        msg["reqId"] = nextReqId++;
        msg["settings"] = meterSettings;
        SendJson(msg);
    }

    void ApplyTheme() {
        Theme.StyleWindow(this);
        BackColor = Theme.Paper;
        ForeColor = Theme.Ink;
        title.ForeColor = Theme.Ink;
        profile.ForeColor = Theme.Quiet;
        gem.Invalidate();
        ai.Invalidate();
        stamp.ForeColor = Theme.Quiet;
        status.ForeColor = StatusColor();
        empty.ForeColor = Theme.Quiet;
        table.ApplyTheme();
        history.ApplyTheme();
        trafficPanel.ApplyTheme();
        Invalidate(true);
    }

    void Quit() {
        if (exitRequested) return;
        exitRequested = true; Send("quit"); status.Text = "等待当前请求结束…";
        trayScan.Enabled = trayTop.Enabled = trayPause.Enabled = full.Enabled = top.Enabled = pause.Enabled = false;
        if (child == null || child.HasExited) Close();
    }

    void TogglePause() { Send(paused ? "resume" : "pause"); }
    void ToggleMeterPause() { Send(meterPaused ? "meter_resume" : "meter_pause"); }

    // Kept for backwards compatibility with Preview.cs
    void SelectPage(bool log) { SelectTab(log ? 1 : 0); }

    void SelectTab(int page) {
        if (activePage == page && (page == 2 ? trafficPanel.Visible : (page == 1 ? history.Visible : table.Visible))) return;
        SuspendLayout();
        activePage = page;
        nodes.Active = page == 0;
        records.Active = page == 1;
        traffic.Active = page == 2;
        nodes.AccessibleName = page == 0 ? "节点排名，当前页" : "节点排名";
        records.AccessibleName = page == 1 ? "检测历史，当前页" : "检测历史";
        traffic.AccessibleName = page == 2 ? "流量统计，当前页" : "流量统计";
        table.Visible = filter.Visible = page == 0;
        history.Visible = page == 1;
        trafficPanel.Visible = page == 2;
        gem.Visible = ai.Visible = page != 2;
        UpdateEmpty();
        ResumeLayout(true);
        Invalidate();
    }

    void FilterBy(int choice) {
        if (mode == choice) return;
        mode = choice; filter.Text = modes[mode];
        RenderRows(true); filter.Focus();
    }

    void ShowDetails(int index) {
        if (index >= 0 && index < shown.Length) ShowNode(shown[index]);
    }

    NodeRow Outlet(string name) {
        if (current.rows == null || String.IsNullOrEmpty(name) || name == "—" || name == "已隐藏") return null;
        var matches = current.rows.Where(row => row.name == name).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    void ShowOutlet(OutletButton button) {
        var row = Outlet(button.Text);
        if (row != null) ShowNode(row);
    }

    void ShowNode(NodeRow r) {
        using (var dialog = Sheet.Details(r.name, r.loc, r.ai ? "入选" : "未入选", r.rank > 0 ? r.rank.ToString() : "未入选",
            Duration(r.ms), Duration(r.score), r.rounds == "—" ? "—" : r.rounds + " ms", r.result)) dialog.ShowDialog(this);
    }

    void UpdateEmpty() {
        if (activePage == 2) {
            empty.Visible = false;
            return;
        }
        if (WindowState != FormWindowState.Minimized) {
            table.Height = table.RowCount == 0 ? Ui.Px(36) : ClientSize.Height - Ui.Px(RouteY + Footer);
            history.Height = history.RowCount == 0 ? Ui.Px(36) : ClientSize.Height - Ui.Px(RouteY + Footer);
        }
        empty.Visible = (activePage == 1 ? history : table).RowCount == 0;
        if (activePage == 1) empty.Text = "还没有检测记录。完成一次检测后，结果会显示在这里。";
        else if (current.rows != null && current.rows.Length > 0) empty.Text = "没有符合条件的节点。选择“全部节点”查看完整列表。";
        else if (current.busy) empty.Text = "正在检测线路，完成后会显示节点排名。";
        else if (stopped) empty.Text = "请从托盘菜单退出，然后重新启动程序。";
        else if (current.message != null) empty.Text = paused ? "继续监测后将检查当前订阅。" : current.message;
    }

    ProcessStartInfo Info(string args) {
        var psi = new ProcessStartInfo(Path.Combine(Root, "node.exe"), "--no-warnings engine.cjs " + args) {
            WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
        };
        psi.EnvironmentVariables["MIHOMO_AI_ROUTE_HOME"] = Home;
        return psi;
    }

    bool Setup() {
        OpenPanel();
        using (var setup = new BindSheet(Info)) if (setup.ShowDialog(this) != DialogResult.OK) return false;
        using (var note = Sheet.Note("导入全局覆写", "在 Clash Party 中导入本地文件 MihomoAIRoute.js。\r\n启用全局覆写并重新应用配置，监测将自动开始。", "打开目录", true)) {
            if (note.ShowDialog(this) == DialogResult.OK) Process.Start("explorer.exe", "\"" + Home + "\"");
        }
        return true;
    }

    class AutoDetectPayload {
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
                if (res == null || string.IsNullOrEmpty(res.suggestedGroup)) return false;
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

    void StartEngine() {
        try {
            Directory.CreateDirectory(Home);
            if (!File.Exists(Path.Combine(Home, "state.json"))) {
                if (!TryAutoBind() && !silentStart) {
                    // Only ask user when auto-detection finds multiple or zero candidates
                    Setup();
                }
            }
            child = new Process { StartInfo = Info("watch"), EnableRaisingEvents = true };
            child.OutputDataReceived += (s, e) => {
                if (e.Data == null || IsDisposed) return;
                HandleEngineLine(e.Data);
            };
            child.Exited += (s, e) => {
                if (!IsDisposed) BeginInvoke((Action)(() => {
                    if (exitRequested) Close(); else Stopped("后台已停止，请从托盘退出后重启。");
                }));
            };
            child.Start(); child.BeginOutputReadLine();
            // Request initial meter settings
            var getSettings = new Dictionary<string, object>();
            getSettings["cmd"] = "meter_settings_get";
            getSettings["reqId"] = nextReqId++;
            SendJson(getSettings);
        } catch {
            child = null;
            Stopped("启动失败，请检查程序目录中的 node.exe 和 engine.cjs。");
        }
    }

    void HandleEngineLine(string line) {
        try {
            if (line.IndexOf("\"type\":\"resolve_ports\"", StringComparison.Ordinal) >= 0) {
                var req = json.Deserialize<ResolvePortsRequest>(line);
                if (req != null) {
                    ThreadPool.QueueUserWorkItem(_ => {
                        try {
                            var resolved = ProcessLookup.Resolve(req.tcp, req.udp);
                            resolved["cmd"] = "ports_resolved";
                            resolved["reqId"] = req.reqId;
                            SendJson(resolved);
                        } catch { }
                    });
                }
                return;
            }
            if (line.IndexOf("\"type\":\"meter_status\"", StringComparison.Ordinal) >= 0) {
                var ms = json.Deserialize<MeterStatus>(line);
                if (ms != null) BeginInvoke((Action)(() => RefreshMeterStatus(ms)));
                return;
            }
            if (line.IndexOf("\"type\":\"meter_report\"", StringComparison.Ordinal) >= 0) {
                var env = json.Deserialize<MeterReportEnvelope>(line);
                if (env != null && env.data != null) BeginInvoke((Action)(() => trafficPanel.ApplyReport(env.data)));
                return;
            }
            if (line.IndexOf("\"type\":\"meter_settings\"", StringComparison.Ordinal) >= 0) {
                var env = json.Deserialize<MeterSettingsEnvelope>(line);
                if (env != null && env.settings != null) {
                    BeginInvoke((Action)(() => {
                        meterSettings = env.settings;
                        trafficPanel.SetAutoRefresh(meterSettings.autoRefresh);
                        if (meterSettings.darkMode != Theme.Dark) {
                            Theme.SetDark(meterSettings.darkMode);
                            ApplyTheme();
                        }
                    }));
                }
                return;
            }
            if (line.IndexOf("\"type\":\"meter_csv\"", StringComparison.Ordinal) >= 0) {
                var env = json.Deserialize<MeterCsvEnvelope>(line);
                if (env != null) {
                    BeginInvoke((Action)(() => {
                        if (env.ok) Sheet.Tell(this, "导出成功", "已导出代理流量明细至：\r\n" + env.path);
                        else Sheet.Tell(this, "导出失败", "无法写入 CSV 文件：" + (env.error ?? "未知错误"));
                    }));
                }
                return;
            }
            var data = json.Deserialize<MonitorUpdate>(line);
            if (data != null) BeginInvoke((Action)(() => RefreshStatus(data)));
        } catch (ArgumentException) { } catch (InvalidOperationException) { }
    }

    void RefreshMeterStatus(MeterStatus ms) {
        if (exitRequested) return;
        meterStatus = ms;
        meterPaused = ms.paused;
        trayMeterPause.Text = meterPaused ? "恢复流量记录" : "暂停流量记录";
        long todayTot = ms.today != null ? ms.today.proxyTotal : 0;
        long todayBill = ms.today != null ? ms.today.billTotal : 0;
        trayToday.Text = "今日代理: " + Theme.FormatBytes(todayTot) + (todayBill != todayTot ? " (估 " + Theme.FormatBytes(todayBill) + ")" : "");
        traySpeed.Text = "当前网速: ↓ " + Theme.FormatSpeed(ms.downSpeed) + "  ↑ " + Theme.FormatSpeed(ms.upSpeed);
        if (ms.activeBudget != null && ms.activeBudget.usageKnown && !ms.activeBudget.expired && ms.activeBudget.totalBytes > 0) {
            string rem = (ms.activeBudget.remainingBytes / 1073741824.0).ToString("0.0") + " GiB";
            traySub.Text = "订阅: " + Truncate(ms.activeBudget.name, 12) + " · 剩 " + rem;
        } else if (!string.IsNullOrEmpty(ms.sub)) {
            traySub.Text = "当前订阅: " + Truncate(ms.sub, 18);
        } else {
            traySub.Text = "当前订阅: 未识别";
        }

        // NotifyIcon.Text strictly limited to 63 chars on .NET 4.8
        string tip = "Mihomo AI Route\n↓" + Theme.FormatSpeed(ms.downSpeed) + " ↑" + Theme.FormatSpeed(ms.upSpeed) + "\n今日 " + Theme.FormatBytes(todayTot);
        if (tip.Length > 63) tip = tip.Substring(0, 63);
        icon.Text = tip;

        if (activePage == 2) trafficPanel.UpdateLiveSpeed(ms.downSpeed, ms.upSpeed);
    }

    static string Truncate(string s, int max) {
        if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
        return s.Substring(0, max - 1) + "…";
    }

    void SendMeterQuery(Dictionary<string, object> p) {
        var msg = new Dictionary<string, object>();
        msg["cmd"] = "meter_query";
        msg["reqId"] = nextReqId++;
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
        RefreshStatus(new MonitorUpdate { message = reason });
        icon.Text = Text + " · 已停止";
    }

    void Send(string cmd) {
        lock (stdinLock) {
            try {
                if (child == null || child.HasExited) return;
                // .NET Framework uses the Windows input code page for StandardInput. Node reads UTF-8.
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

    static string Number(int n) { return n > 0 ? n.ToString() : "—"; }
    static string Duration(int n) { return n > 0 ? n + " ms" : "—"; }

    void RenderRows(bool reset) {
        var rows = current.rows ?? new NodeRow[0];
        string version = json.Serialize(rows);
        if (reset || version != lastRows) {
            lastRows = version;
            shown = rows.Where(x => mode == 0 || mode == 1 && x.rank > 0 || mode == 2 && x.ai || mode == 3 && !x.ai).ToArray();
            table.Replace(shown.Select(r => r.Values()).ToArray(), shown.Select(r => r.name).ToArray(), reset);
        }
        var log = current.history ?? new Record[0];
        string logVersion = json.Serialize(log);
        if (lastHistory != logVersion) {
            lastHistory = logVersion;
            history.Replace(log.Select(r => new[] { r.time, r.kind, r.count.ToString(), r.ai.ToString(), r.gemini.ToString() }).ToArray(),
                log.Select(r => r.time).ToArray(), false);
        }
        nodes.Text = "节点排名  " + rows.Length;
        UpdateEmpty();
    }

    Color StatusColor() {
        if (paused || current.busy) return Theme.Clay;
        string message = current.message;
        if (message == null) return Theme.Quiet;
        return message.StartsWith("正在监测") || message.StartsWith("已更新") ? Theme.Green : Theme.Red;
    }

    void RefreshStatus(MonitorUpdate u) {
        if (exitRequested) return;
        current = u; paused = u.paused;
        pause.Text = paused ? "继续" : "暂停"; pause.Glyph = paused ? "play" : "pause";
        trayPause.Text = paused ? "继续监测" : "暂停监测";
        trayPause.Enabled = pause.Enabled = !stopped;
        trayScan.Enabled = trayTop.Enabled = full.Enabled = top.Enabled = !paused && !u.busy && !stopped && u.rows != null;
        profile.Text = u.profile ?? "";
        stamp.Text = String.IsNullOrEmpty(u.updated) || u.updated == "—" ? "" : "上次完成  " + u.updated;
        gem.UpdateRoute(u.gemini, u.rows == null ? (int?)null : u.rows.Count(x => x.rank > 0), Outlet(u.gemini) != null);
        ai.UpdateRoute(u.ai, u.rows == null ? (int?)null : u.rows.Count(x => x.ai), Outlet(u.ai) != null);
        string message = u.message ?? "正在启动…";
        status.Text = message + (u.total > 0 ? "    " + u.done + " / " + u.total : "");
        status.ForeColor = StatusColor();
        if (u.rows == null && !u.busy) status.Text = stopped ? "监测已停止" : "等待监测条件就绪";
        if (paused && !message.StartsWith("已暂停")) status.Text = "已暂停监测";
        hint.SetToolTip(status, status.Text);
        hint.SetToolTip(pause, (paused ? "继续" : "暂停") + "监测");
        hint.SetToolTip(gem, gem.Text); hint.SetToolTip(ai, ai.Text);
        RenderRows(false);
        if (child != null && !userPickedTab && activePage == 0 && u.rows == null && !u.busy) {
            SelectTab(2);
        }
        Invalidate();
    }

    [STAThread]
    static void Main(string[] args) {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var singleton = new Mutex(true, @"Local\MihomoAIRoute", out first)) {
            if (!first) { Sheet.Tell(null, "监测程序已在运行", "双击系统托盘中的 Mihomo AI Route 图标即可打开面板。"); return; }
            Application.Run(new RouteTray(Array.IndexOf(args, "--tray") >= 0));
        }
    }
}
