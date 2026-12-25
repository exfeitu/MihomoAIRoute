using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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
    readonly ControlPipe control = new ControlPipe();
    readonly object stdinLock = new object();
    readonly NotifyIcon icon = new NotifyIcon();
    readonly Icon headerIcon;
    readonly ToolTip hint = new ToolTip();
    readonly RouteGrid table, history;
    readonly TrafficPanel trafficPanel;
    readonly Label title, profile, stamp, status, empty;
    readonly OutletButton gem, ai;
    const int Footer = 44;
    int sidebar, routeY = 154;
    bool? expanded;
    static readonly string[] pages = { "节点排名", "检测历史", "流量统计" };
    readonly PaperButton fold, appearance;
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
    int nextReqId = 1, latestMeterQuery;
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
        profile = Theme.Label(this, "", Theme.Small, Theme.Quiet);
        top = new PaperButton(this, "复测优先节点", "outline", "", () => Send("top"));
        full = new PaperButton(this, "全量检测", "primary", "scan", () => Send("full"));
        fold = new PaperButton(this, "", "plain", "panel", () => { expanded = sidebar != 190; Arrange(); });
        appearance = new PaperButton(this, "深色模式", "nav", "moon", () => ToggleTheme(!Theme.Dark));
        hint.SetToolTip(appearance, "切换深浅模式");
        settings = new PaperButton(this, "监测设置", "nav", "settings", Settings);
        settings.AccessibleName = "监测设置与本地数据";
        hint.SetToolTip(settings, "监测设置与本地数据");
        hint.SetToolTip(top, "复测 Gemini 优先候选");
        gem = new OutletButton(this, "Gemini");
        ai = new OutletButton(this, "普通 AI");
        gem.Click += (s, e) => ShowOutlet(gem);
        ai.Click += (s, e) => ShowOutlet(ai);

        nodes = new PaperButton(this, pages[0], "nav", "nodes", () => { userPickedTab = true; SelectTab(0); });
        records = new PaperButton(this, pages[1], "nav", "history", () => { userPickedTab = true; SelectTab(1); });
        traffic = new PaperButton(this, pages[2], "nav", "traffic", () => { userPickedTab = true; SelectTab(2); });
        nodes.Active = true;
        hint.SetToolTip(records,pages[1]);
        hint.SetToolTip(traffic,pages[2]);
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
        trafficPanel.OnToggleAutoRefresh = SaveAutoRefresh;

        empty = Theme.Label(this, "正在读取监测状态…", Theme.Body, Theme.Quiet);
        empty.TextAlign = ContentAlignment.MiddleCenter;

        status = Theme.Label(this, "正在启动…", Theme.Small, Theme.Quiet);
        status.Cursor = Cursors.Hand;
        status.Click += (s,e) => Settings();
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
        Theme.Item(tray, "检查更新", () => UpdateLauncher.Open(this));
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
            BeginInvoke((Action)(() => {
                StartEngine();
                control.Listen(HandleCommand);
            }));
        };
        Shown += (s, e) => { if (silent) Hide(); };
        SizeChanged += (s, e) => Arrange();
        Arrange();
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            control.Dispose();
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
        if (Disposing || IsDisposed || WindowState == FormWindowState.Minimized) return;
        int w = Ui.Dip(ClientSize.Width), h = Ui.Dip(ClientSize.Height);
        bool narrow = w < 750;
        sidebar = narrow ? 0 : (expanded ?? w >= 1040) ? 190 : 64;
        int pad = narrow ? 15 : w < 900 ? 18 : 24;
        int l = sidebar + pad, r = w - pad, body = r-l;
        int y = narrow ? 10 : 18, intro = narrow ? 100 : 70;
        routeY = narrow ? 170 : 154;
        SuspendLayout();
        var nav = new[] { nodes, records, traffic, appearance, settings };
        for (int i = 0; i < nav.Length; i++) {
            var button = nav[i];
            button.InSidebar = !narrow;
            if (!narrow)
                button.Place(12, i < 3 ? 76 + i * 42 : h - 14 - (5 - i) * 42, sidebar - 24, 38);
            button.Invalidate();
        }
        if (narrow) {
            nodes.Place(l, 54, 128, 34);
            records.Place(l+132, 54, 103, 34);
            traffic.Place(l+239, 54, 103, 34);
            appearance.Place(r-74, y, 34, 34);
            settings.Place(r-36, y, 34, 34);
        }
        bool ledgerHeader = activePage == 2 && !narrow && body >= 650;
        Control header = ledgerHeader ? (Control)trafficPanel : this;
        if (fold.Parent != header) {
            fold.Parent = header;
            title.Parent = header;
        }
        fold.Visible = !narrow;
        fold.Place(ledgerHeader ? 0 : l, ledgerHeader ? 0 : y, 32, 34);
        hint.SetToolTip(fold, fold.AccessibleName = sidebar == 64 ? "展开侧栏" : "收起侧栏");
        title.Font = narrow ? Theme.Brand : Theme.Heading;
        title.Text = narrow ? Text : pages[activePage];
        title.Place(ledgerHeader ? 40 : l+(narrow ? 34 : 40), ledgerHeader ? 0 : y, narrow ? 165 : 88, 34);
        top.Visible = full.Visible = !ledgerHeader;
        int edge = narrow ? r-82 : r;
        full.Place(edge-112, y, 112, 34);
        top.Place(edge-(narrow ? 192 : 246), y, narrow ? 72 : 126, 34);
        top.Text = narrow ? "复测" : "复测优先节点";
        top.AccessibleName = "复测优先节点";
        int filterX = narrow ? r-134 : edge-394;
        filter.Place(filterX, narrow ? 54 : y, 134, 34);
        int nameWidth = (activePage == 0 ? filterX : edge-246) - l - 144;
        profile.Visible = !narrow && !ledgerHeader && nameWidth >= 72;
        profile.Place(l+130, y, Math.Max(0,nameWidth), 34);

        int gap = narrow ? 10 : 14, half = (body-gap)/2;
        gem.Place(l, intro, half, routeY-intro-12);
        ai.Place(l+half+gap, intro, body-half-gap, routeY-intro-12);
        int gridHeight = h - routeY - Footer;
        table.Place(l, routeY, body, table.RowCount > 0 ? gridHeight : 36);
        history.Place(l, routeY, body, history.RowCount > 0 ? gridHeight : 36);
        int ledgerY = ledgerHeader ? y : intro;
        trafficPanel.PlaceLedger(l, ledgerY, body, h - ledgerY - Footer - 2, ledgerHeader);
        empty.Place(l+14, routeY+40, body-28, Math.Max(58,gridHeight-44));
        pause.Place(r - 77, h - 39, 78, 34);
        stamp.Place(r - 324, h - 39, 234, 34);
        stamp.Visible = body >= 680;
        status.Place(l + 17, h - 39, body - (body >= 680 ? 324 : 79) - 23, 34);
        ResumeLayout();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        if (table == null) return;
        var g = e.Graphics;
        int w = Ui.Dip(ClientSize.Width), h = Ui.Dip(ClientSize.Height);
        if (sidebar > 0) {
            using (var fill = new SolidBrush(Theme.Sidebar)) g.FillRectangle(fill, 0, 0, Ui.Px(sidebar), ClientSize.Height);
        }
        int catX = sidebar > 0 ? 19 : 15;
        g.DrawIcon(headerIcon, new Rectangle(Ui.Px(catX), Ui.Px(sidebar > 0 ? 22 : 14), Ui.Px(26), Ui.Px(26)));
        Ui.Canvas(g);
        int l = Ui.Dip(table.Left);
        if (sidebar == 190) {
            Ui.Caption(g, Text, Theme.Brand, new Rectangle(52,17,132,36), Theme.Ink);
            if (h >= 470 && meterStatus.status != null) DrawUsage(g, h-222);
        }
        using (var p = new Pen(Theme.Line, 1f / Ui.Scale)) {
            if (sidebar > 0) g.DrawLine(p,sidebar,0,sidebar,h);
            g.DrawLine(p,sidebar,h-Footer,w,h-Footer);
        }
        if (current.busy && current.total > 0) {
            using (var p = new Pen(Theme.Clay, 2)) g.DrawLine(p, sidebar, h-Footer,
                sidebar + (w-sidebar)*current.done/current.total, h-Footer);
        }
        using (var b = new SolidBrush(status.ForeColor)) g.FillEllipse(b,l+1,h-26,8,8);
    }

    void DrawUsage(Graphics g, int y) {
        var ms = meterStatus;
        Ui.Caption(g, meterPaused ? "今日代理流量 · 已暂停" : "今日代理流量", Theme.Tiny, new Rectangle(23,y,150,20), Theme.Quiet);
        Ui.Caption(g, ms.today == null ? "—" : Theme.FormatBytes(ms.today.proxyTotal), Theme.Metric,
            new Rectangle(22,y+21,154,29), Theme.Ink);
        for (int i=0;i<2;i++) {
            int row = y+55+i*23;
            Ui.Caption(g, i==0 ? "↓  下载" : "↑  上传", Theme.Small, new Rectangle(23,row,64,20),
                i==0 ? Theme.DownloadText : Theme.UploadText);
            Ui.Caption(g, meterPaused ? "—" : Theme.FormatSpeed(i==0 ? ms.downSpeed : ms.upSpeed),
                Theme.NumberSmall, new Rectangle(82,row,85,20), Theme.Quiet, StringAlignment.Far);
        }
        using(var pen=new Pen(Theme.Line,1f/Ui.Scale)) g.DrawLine(pen,22,y+111,sidebar-22,y+111);
    }

    readonly Dictionary<int, TaskCompletionSource<ScheduleReply>> scheduleRequests =
        new Dictionary<int, TaskCompletionSource<ScheduleReply>>();

    async Task<ScheduleReply> RequestSchedule(string action, string key, ScheduleRule rule) {
        int id = nextReqId++;
        var pending = new TaskCompletionSource<ScheduleReply>();
        scheduleRequests.Add(id, pending);
        try {
            SendJson(new { cmd = "schedule", reqId = id, action, key, rule });
            if (await Task.WhenAny(pending.Task, Task.Delay(5000)) == pending.Task) return await pending.Task;
            return new ScheduleReply { error = "后台未响应，请重新打开设置核对计划。" };
        } finally { scheduleRequests.Remove(id); }
    }

    void Settings() { using (var dialog = Sheet.Settings(Home, RunKey, RequestSchedule, Rebind, () => UpdateLauncher.Open(this))) dialog.ShowDialog(this); }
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
        appearance.Text = Theme.Dark ? "浅色模式" : "深色模式";
        appearance.Glyph = Theme.Dark ? "sun" : "moon";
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

    RouteStatus HandleCommand(RouteCommand command) {
        bool alive = child != null && !child.HasExited && !stopped;
        string error = null;
        if (command == RouteCommand.Stop) {
            if (!exitRequested) BeginInvoke((Action)Quit);
        } else if (command != RouteCommand.Status) {
            if (exitRequested) error = "程序正在退出";
            else if (command == RouteCommand.Show) OpenPanel();
            else if (command == RouteCommand.Hide) Hide();
            else if (command == RouteCommand.Traffic) OpenTrafficLedger();
            else if (!alive) error = "后台未运行";
            else switch (command) {
                case RouteCommand.Pause: Send("pause"); break;
                case RouteCommand.Resume: Send("resume"); break;
                case RouteCommand.MeterPause: Send("meter_pause"); break;
                case RouteCommand.MeterResume: Send("meter_resume"); break;
                case RouteCommand.Top:
                case RouteCommand.Full:
                    if (!full.Enabled) error = "当前无法检测，请检查暂停、绑定和检测状态";
                    else Send(command == RouteCommand.Top ? "top" : "full");
                    break;
                default: error = "未知命令"; break;
            }
        }
        return new RouteStatus {
            pid = Process.GetCurrentProcess().Id, workerPid = alive ? child.Id : 0,
            version = Application.ProductVersion, visible = Visible && WindowState != FormWindowState.Minimized,
            state = exitRequested || command == RouteCommand.Stop ? "stopping" :
                !alive ? "offline" : meterStatus.status == null ? "starting" :
                paused ? "paused" : current.busy ? "scanning" : current.rows == null ? "waiting" : "monitoring",
            meter = meterStatus.status, busy = current.busy, paused = paused, error = error
        };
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
        Arrange();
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
            table.Height = table.RowCount == 0 ? Ui.Px(36) : ClientSize.Height - Ui.Px(routeY + Footer);
            history.Height = history.RowCount == 0 ? Ui.Px(36) : ClientSize.Height - Ui.Px(routeY + Footer);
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
            if (line.IndexOf("\"type\":\"schedule\"", StringComparison.Ordinal) >= 0) {
                var reply = json.Deserialize<ScheduleReply>(line);
                BeginInvoke((Action)(() => {
                    TaskCompletionSource<ScheduleReply> pending;
                    if (scheduleRequests.TryGetValue(reply.reqId, out pending)) pending.TrySetResult(reply);
                }));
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
                if (env != null && env.data != null) BeginInvoke((Action)(() => {
                    if (env.reqId == latestMeterQuery) trafficPanel.ApplyReport(env.data);
                }));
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
        if (Visible && sidebar == 190) Invalidate(new Rectangle(0, ClientSize.Height-Ui.Px(224), Ui.Px(sidebar), Ui.Px(118)));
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
        nodes.CountLabel = rows.Length.ToString();
        nodes.Invalidate();
        hint.SetToolTip(nodes, "节点排名 · " + rows.Length);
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
        hint.SetToolTip(profile,profile.Text);
        stamp.Text = String.IsNullOrEmpty(u.updated) || u.updated == "—" ? "" : "上次完成  " + u.updated;
        gem.UpdateRoute(u.gemini, u.rows == null ? (int?)null : u.rows.Count(x => x.rank > 0), Outlet(u.gemini) != null);
        ai.UpdateRoute(u.ai, u.rows == null ? (int?)null : u.rows.Count(x => x.ai), Outlet(u.ai) != null);
        string message = u.message ?? "正在启动…";
        status.Text = message + (u.total > 0 ? "    " + u.done + " / " + u.total : "");
        status.ForeColor = StatusColor();
        if (u.rows == null && !u.busy) status.Text = stopped ? "监测已停止" : "等待监测条件就绪";
        if (paused && !message.StartsWith("已暂停")) status.Text = "已暂停监测";
        hint.SetToolTip(status, status.Text + "\r\n点击修改监测计划");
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
            if (!first) { if (Array.IndexOf(args, "--tray") < 0) Sheet.Tell(null, "监测程序已在运行", "双击系统托盘中的 Mihomo AI Route 图标即可打开面板。"); return; }
            Application.Run(new RouteTray(Array.IndexOf(args, "--tray") >= 0));
        }
    }
}
