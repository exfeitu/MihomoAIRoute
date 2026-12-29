using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// 主窗口和托盘共用一个实例。界面布局见 Tray.Layout.cs，后台消息见 Tray.Engine.cs。
partial class RouteTray : Form {
    [STAThread]
    static void Main(string[] args) {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var singleton = new Mutex(true, @"Local\MihomoAIRoute", out first)) {
            if (!first) { if (Array.IndexOf(args, "--tray") < 0) Sheet.Tell(null, "监测程序已在运行", "双击系统托盘中的 " + ProductInfo.DisplayName + " 图标即可打开面板。"); return; }
            try { if (UpdateLauncher.RecoverIfInterrupted()) return; }
            catch (Exception e) {
                if (!args.Contains("--tray")) Sheet.Tell(null,"更新恢复未完成",e.Message);
                return;
            }
            Application.Run(new RouteTray(Array.IndexOf(args, "--tray") >= 0));
        }
    }

    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Home = Path.Combine(Root, "data");
    readonly LoginStartup loginStartup = new LoginStartup(Application.ExecutablePath);
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
    readonly ControlPipe control = new ControlPipe();
    readonly object stdinLock = new object();
    readonly NotifyIcon icon = new NotifyIcon();
    readonly TrayNotifications notices = new TrayNotifications(Home);
    string noticeTip;
    DateTime noticeTipUntil;

    void Notify(string title, string body) {
        if (exitRequested || IsDisposed || String.IsNullOrWhiteSpace(title)) return;
        if (notices.Show(activePalette, title, body ?? "")) return;
        // 通知服务不可用时保留托盘提示，不改用系统感叹号或强制弹窗。
        noticeTip = ProductInfo.DisplayName + "\n" + title;
        if (noticeTip.Length > 63) noticeTip = noticeTip.Substring(0, 63);
        noticeTipUntil = DateTime.UtcNow.AddSeconds(30);
        icon.Text = noticeTip;
    }
    Icon windowIcon, headerIcon;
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
    readonly ContextMenuStrip filters = Theme.Menu();
    readonly TrayMenu tray = new TrayMenu(), paletteMenu = new TrayMenu(172);
    readonly System.Windows.Forms.Timer trayClick = new System.Windows.Forms.Timer();
    Point trayAnchor;
    IconPalette activePalette;
    readonly ToolStripMenuItem trayScan, trayTop, trayPause, trayRestart;
    readonly ToolStripMenuItem trayMeterPause;
    readonly TrayMenu.InfoRow trayToday, traySpeed, traySub;
    readonly string[] modes = { "全部节点", "统一出口候选", "仅基础通过", "其他节点" };
    NodeRow[] shown = new NodeRow[0];
    MonitorUpdate current = new MonitorUpdate();
    MeterStatus meterStatus = new MeterStatus();
    MeterSettings meterSettings = new MeterSettings();
    bool panelActive, viewingTraffic;
    Process child;
    bool exitRequested, paused, stopped, meterPaused, silentStart, userPickedTab;
    int activePage; // 0 = nodes, 1 = history, 2 = traffic
    int mode;
    int nextReqId = 1, latestMeterQuery;
    string lastRows, lastHistory;

    internal RouteTray(bool silent) {
        silentStart = silent;
        Text = ProductInfo.DisplayName;
        if (silent) { ShowInTaskbar = false; WindowState = FormWindowState.Minimized; }
        AutoScaleMode = AutoScaleMode.None; Font = Theme.Body;
        BackColor = Theme.Paper; ForeColor = Theme.Ink;
        DoubleBuffered = true; ResizeRedraw = true;
        ApplyIcon(IconPalette.Load(Home));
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
        gem = new OutletButton(this, "Gemini / Antigravity");
        ai = new OutletButton(this, "GPT");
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
        Activated += (s,e) => { panelActive = true; SyncTrafficView(); };
        Deactivate += (s,e) => { panelActive = false; SyncTrafficView(); };
        Resize += (s,e) => SyncTrafficView();
        trafficPanel.VisibleChanged += (s,e) => SyncTrafficView();

        empty = Theme.Label(this, "正在读取监测状态…", Theme.Body, Theme.Quiet);
        empty.TextAlign = ContentAlignment.MiddleCenter;
        empty.Click += (s,e) => { if (current.reason != null) BindingHelp(); };

        status = Theme.Label(this, "正在启动…", Theme.Small, Theme.Quiet);
        status.Cursor = Cursors.Hand;
        status.Click += (s,e) => { if (current.reason != null) BindingHelp(); else Settings(); };
        stamp = Theme.Label(this, "", Theme.Small, Theme.Quiet);
        stamp.TextAlign = ContentAlignment.MiddleRight;
        pause = new PaperButton(this, "暂停", "plain", "pause", TogglePause);
        pause.Enabled = full.Enabled = top.Enabled = false;

        tray.AddRow("打开面板", OpenPanel);
        tray.AddRow("打开流量账本", OpenTrafficLedger);
        tray.Divide();
        trayToday = tray.Info("今日代理");
        traySpeed = tray.Info("当前网速");
        traySub = tray.Info("当前订阅");
        tray.Divide();
        trayPause = tray.AddRow("自动监测", TogglePause);
        trayMeterPause = tray.AddRow("流量记录", ToggleMeterPause);
        tray.Divide();
        trayTop = tray.AddRow("复测优先节点", () => Send("top"));
        trayScan = tray.AddRow("全量检测", () => Send("full"));
        tray.Divide();
        tray.AddRow("监测设置", () => { OpenPanel(); Settings(); });
        tray.AddRow("流量统计设置", () => { OpenTrafficLedger(); OpenTrafficSettings(); });
        tray.AddRow("Gemini 地区优先级", () => ChooseRegions(this));
        PopulatePalette(paletteMenu);
        tray.AddRow("图标配色").DropDown = paletteMenu;
        tray.Divide();
        tray.AddRow("检查更新", () => UpdateLauncher.Open(this));
        trayRestart = tray.AddRow("重启应用", Restart);
        tray.AddRow("退出应用", Quit);
        trayMeterPause.Enabled = trayScan.Enabled = trayTop.Enabled = trayPause.Enabled = false;

        icon.Text = Text;
        icon.ContextMenuStrip = tray;
        // 单击等到系统双击窗口结束，避免双击打开面板后又弹出菜单。
        icon.MouseClick += TrayClick;
        icon.MouseDoubleClick += TrayDoubleClick;
        trayClick.Tick += (s, e) => {
            trayClick.Stop();
            if (!exitRequested && !tray.Visible) tray.OpenAt(trayAnchor);
        };
        tray.Opening += (s, e) => trayClick.Stop();
        FormClosing += (s, e) => {
            if (e.CloseReason == CloseReason.UserClosing && !exitRequested) { e.Cancel = true; Hide(); }
            else { Send("quit"); icon.Visible = false; }
        };
        Load += (s, e) => {
            Theme.StyleWindow(this);
            icon.Visible = true;
            BeginInvoke((Action)(() => {
                try {
                    loginStartup.ApplyFirstRunDefault(Home);
                } catch (Exception ex) {
                    if (!LoginStartup.IsAccessError(ex)) throw;
                    Notify("未能设置登录自启", "可在「监测设置」中重试。");
                }
                notices.Refresh(activePalette);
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
            if (windowIcon != null) windowIcon.Dispose();
            trayClick.Dispose(); hint.Dispose(); filters.Dispose(); tray.Dispose(); paletteMenu.Dispose();
            if (child != null) child.Dispose();
        }
        base.Dispose(disposing);
    }

    void TrayClick(object sender, MouseEventArgs e) {
        if (e.Button != MouseButtons.Left || exitRequested) return;
        trayClick.Stop();
        trayAnchor = Cursor.Position;
        trayClick.Interval = SystemInformation.DoubleClickTime;
        trayClick.Start();
    }

    void TrayDoubleClick(object sender, MouseEventArgs e) {
        if (e.Button != MouseButtons.Left || exitRequested) return;
        trayClick.Stop();
        tray.Close();
        OpenPanel();
    }

    void PopulatePalette(TrayMenu menu) {
        foreach (var color in IconPalette.All) {
            var choice = menu.AddRow(color.label, () => {
                if (color == activePalette) return;
                try {
                    color.Save(Home);
                } catch (Exception ex) {
                    if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    Sheet.Tell(this, "未能保存配色", "请检查 data 目录的写入权限后重试。");
                    return;
                }
                ApplyIcon(color);
            });
            choice.Tag = color;
        }
        menu.Divide();
        menu.AddRow("配色预览…", () => ChooseIcon(this));
        menu.Opening += (s, e) => {
            foreach (var item in menu.Items.OfType<ToolStripMenuItem>())
                item.Checked = item.Tag == activePalette;
        };
    }

    // 先让三个使用者都指向新图标，再释放旧资源，避免反复切换时累积 Windows 图标句柄。
    void ApplyIcon(IconPalette color) {
        activePalette = color;
        var oldWindow = windowIcon;
        var oldHeader = headerIcon;
        var oldTray = icon.Icon;
        windowIcon = color.CreateIcon(SystemInformation.IconSize);
        headerIcon = color.CreateIcon(Ui.Size(26, 26));
        Icon = windowIcon;
        icon.Icon = color.CreateIcon(SystemInformation.SmallIconSize);
        if (icon.Visible) notices.Refresh(color);
        Invalidate();
        if (oldTray != null) oldTray.Dispose();
        if (oldHeader != null) oldHeader.Dispose();
        if (oldWindow != null) oldWindow.Dispose();
    }

    void ChooseIcon(Form owner) {
        using (var dialog = new IconSheet(Home, ApplyIcon)) {
            if (!owner.Visible) dialog.StartPosition = FormStartPosition.CenterScreen;
            dialog.ShowDialog(owner);
        }
    }

    void ChooseRegions(Form owner) {
        var counts = (current.rows ?? new NodeRow[0]).Where(row => row.rank > 0)
            .GroupBy(row => row.loc).ToDictionary(group => group.Key, group => group.Count());
        using (var dialog = new GeminiSheet(current.geminiRegions, counts, SaveRegions)) {
            if (!owner.Visible) dialog.StartPosition = FormStartPosition.CenterScreen;
            dialog.ShowDialog(owner);
        }
    }

    async void ChooseRules(Form owner) {
        owner.Enabled=false;
        var reply=await RuleSettings("get",null,null,false);
        if(owner.IsDisposed)return;
        owner.Enabled=true;
        if(reply.local==null){Sheet.Tell(owner,"无法读取本地规则",reply.error);return;}
        using(var editor=new LocalRulesSheet(reply.local,RuleSettings))editor.ShowDialog(owner);
    }

    void Settings() {
        using (var dialog = Sheet.Settings(Home, loginStartup, RequestSchedule, Rebind, () => UpdateLauncher.Open(this), ChooseIcon, ChooseRegions, ChooseRules))
            dialog.ShowDialog(this);
    }
    void Rebind() {
        using (var setup = new BindSheet(Info, File.Exists(Path.Combine(Home, "state.json")), BindRoute)) {
            if (setup.ShowDialog(this) == DialogResult.OK) ImportGuide();
        }
    }
    void BindingHelp() {
        using (var note = Sheet.Note(current.reason, current.nextStep, "重新检查", true)) {
            var bind = new PaperButton(note, "重新绑定", "plain", "", () => note.DialogResult = DialogResult.Retry);
            bind.Place(18,156,100,38);
            var open = new PaperButton(note, "打开目录", "plain", "", () => Process.Start("explorer.exe", "\"" + Home + "\""));
            open.Place(120,156,100,38);
            var choice = note.ShowDialog(this);
            if (choice == DialogResult.Retry) Rebind();
            if (choice == DialogResult.OK) SendJson(new { cmd = "route_recheck" });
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

    // 只在前台查看流量页时请求高频采样。报表查询、导出和自动刷新不改变采样档位。
    void SyncTrafficView(bool force = false) {
        bool active = panelActive && trafficPanel.Visible && WindowState != FormWindowState.Minimized;
        if (!force && active == viewingTraffic) return;
        viewingTraffic = active;
        SendJson(new { cmd = "meter_view", active = active });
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

    // 只有 airoute.exe 的命令走这里。确认收到 stop 后先回包，再异步执行正常退出流程。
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
            bindingCode = current.bindingCode, reason = current.reason, nextStep = current.nextStep,
            state = exitRequested || command == RouteCommand.Stop ? "stopping" :
                !alive ? "offline" : meterStatus.status == null ? "starting" :
                paused ? "paused" : current.busy ? "scanning" : current.rows == null ? "waiting" : "monitoring",
            meter = meterStatus.status, busy = current.busy, paused = paused, error = error
        };
    }

    // 由安装目录内的 CLI 等待旧进程释放托盘图标、单实例锁和账本，再启动新实例。
    // UI 线程必须继续处理 CLI 的 stop 消息，不能同步等待 CLI 退出。
    async void Restart() {
        if (exitRequested || !trayRestart.Enabled) return;
        trayRestart.Enabled = false;
        try {
            var info = new ProcessStartInfo(Path.Combine(Root, "airoute.exe"), "restart") {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Root,
                RedirectStandardError = true, StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            using (var command = Process.Start(info)) {
                string error = await command.StandardError.ReadToEndAsync();
                if (error.Trim().Length > 0) Notify("应用重启失败", error.Trim());
            }
        } catch (Exception ex) {
            Notify("应用重启失败", ex.Message);
        } finally {
            if (!exitRequested && !IsDisposed) trayRestart.Enabled = true;
        }
    }

    // 关窗口默认只隐藏。真正退出要先通知后台写完账本，再由子进程退出回调关闭窗体。
    void Quit() {
        if (exitRequested) return;
        exitRequested = true; Send("quit"); status.Text = "等待当前请求结束…";
        trayClick.Stop();
        trayMeterPause.Enabled = trayRestart.Enabled = trayScan.Enabled = trayTop.Enabled = trayPause.Enabled = full.Enabled = top.Enabled = pause.Enabled = false;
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
        using (var dialog = Sheet.Details(r.name, r.loc, r.ai ? "通过" : "未通过", r.rank > 0 ? r.rank.ToString() : "未入选",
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
        empty.Cursor = current.reason == null ? Cursors.Default : Cursors.Hand;
        empty.TextAlign = current.reason == null ? ContentAlignment.MiddleCenter : ContentAlignment.TopLeft;
        if (current.reason != null) empty.Text = current.reason + "\r\n" + current.nextStep + "\r\n点击查看绑定操作。";
        else if (activePage == 1) empty.Text = "还没有检测记录。完成一次检测后，结果会显示在这里。";
        else if (current.rows != null && current.rows.Length > 0) empty.Text = "没有符合条件的节点。选择“全部节点”查看完整列表。";
        else if (current.busy) empty.Text = "正在检测线路，完成后会显示节点排名。";
        else if (stopped) empty.Text = "请从托盘菜单退出，然后重新启动程序。";
        else if (current.message != null) empty.Text = paused ? "继续监测后将检查当前订阅。" : current.message;
    }

    void RefreshMeterStatus(MeterStatus ms) {
        if (exitRequested) return;
        meterStatus = ms;
        meterPaused = ms.paused;
        if (Visible && sidebar == 190) Invalidate(new Rectangle(0, ClientSize.Height-Ui.Px(224), Ui.Px(sidebar), Ui.Px(118)));
        trayMeterPause.Enabled = !stopped;
        trayMeterPause.Checked = !stopped && !meterPaused;
        long todayTot = ms.today != null ? ms.today.proxyTotal : 0;
        long todayBill = ms.today != null ? ms.today.billTotal : 0;
        trayToday.UpdateValue(Theme.FormatBytes(todayTot) +
            (todayBill != todayTot ? " (估 " + Theme.FormatBytes(todayBill) + ")" : ""));
        traySpeed.UpdateValue("↓ " + Theme.FormatSpeed(ms.downSpeed) + "   ↑ " + Theme.FormatSpeed(ms.upSpeed));
        var budget = ms.activeBudget;
        if (budget != null && budget.usageKnown && !budget.expired && budget.totalBytes > 0) {
            string rem = (budget.remainingBytes / 1073741824.0).ToString("0.0") + " GiB";
            traySub.UpdateValue(budget.name, " · 剩 " + rem);
        } else {
            traySub.UpdateValue(string.IsNullOrEmpty(ms.sub) ? "未识别" : ms.sub);
        }

        // NotifyIcon.Text strictly limited to 63 chars on .NET 4.8
        string tip = ProductInfo.DisplayName + "\n↓" + Theme.FormatSpeed(ms.downSpeed) + " ↑" + Theme.FormatSpeed(ms.upSpeed) + "\n今日 " + Theme.FormatBytes(todayTot);
        if (tip.Length > 63) tip = tip.Substring(0, 63);
        icon.Text = DateTime.UtcNow < noticeTipUntil ? noticeTip : tip;

        if (activePage == 2) trafficPanel.UpdateLiveSpeed(ms.downSpeed, ms.upSpeed);
    }

    static string Number(int n) { return n > 0 ? n.ToString() : "—"; }
    static string Duration(int n) { return n > 0 ? n + " ms" : "—"; }

    void RenderRows(bool reset) {
        var rows = current.rows ?? new NodeRow[0];
        string version = json.Serialize(rows);
        if (reset || version != lastRows) {
            lastRows = version;
            shown = rows.Where(x => mode == 0 || mode == 1 && x.rank > 0 || mode == 2 && x.ai && x.rank == 0 || mode == 3 && x.rank == 0 && !x.ai).ToArray();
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

    // 界面只消费监测快照；候选资格和优先顺序由 src/plan.js 决定。
    void RefreshStatus(MonitorUpdate u) {
        if (exitRequested) return;
        current = u; paused = u.paused;
        pause.Text = paused ? "继续" : "暂停"; pause.Glyph = paused ? "play" : "pause";
        trayPause.Checked = !stopped && !paused;
        if (stopped) trayMeterPause.Checked = trayMeterPause.Enabled = false;
        trayPause.Enabled = pause.Enabled = !stopped;
        trayScan.Enabled = trayTop.Enabled = full.Enabled = top.Enabled = !paused && !u.busy && !stopped && u.rows != null;
        profile.Text = u.profile ?? "";
        hint.SetToolTip(profile,profile.Text);
        stamp.Text = String.IsNullOrEmpty(u.updated) || u.updated == "—" ? "" : "上次完成  " + u.updated;
        gem.UpdateRoute(u.gemini, u.rows == null ? (int?)null : u.rows.Count(x => x.rank > 0), Outlet(u.gemini) != null);
        ai.UpdateRoute(u.ai, !u.gpt || u.rows == null ? (int?)null : u.rows.Count(x => x.rank > 0), Outlet(u.ai) != null);
        string message = u.message ?? "正在启动…";
        status.Text = message + (u.total > 0 ? "    " + u.done + " / " + u.total : "");
        status.ForeColor = StatusColor();
        if (u.rows == null && !u.busy) status.Text = u.reason ?? message;
        if (!stopped && paused && !message.StartsWith("已暂停")) status.Text = "已暂停监测";
        hint.SetToolTip(status, status.Text + "\r\n" + (u.nextStep ?? (u.bindingCode == "verified" ? "绑定已验证 · 点击修改监测计划" : "点击修改监测计划")));
        hint.SetToolTip(pause, (paused ? "继续" : "暂停") + "监测");
        hint.SetToolTip(gem, gem.Text); hint.SetToolTip(ai, ai.Text);
        RenderRows(false);
        if (child != null && !userPickedTab && activePage == 0 && u.rows == null && !u.busy && u.reason == null) {
            SelectTab(2);
        }
        Invalidate();
    }
}
