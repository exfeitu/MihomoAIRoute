using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class UpdateWindow : Form {
    readonly Label heading, detail, versions;
    readonly PaperButton action;
    readonly string root;
    ReleaseUpdater updater;
    Version latest;
    bool installing;

    internal UpdateWindow(string directory) {
        root = directory;
        Text = "Mihomo AI Route";
        BackColor = Theme.Paper;
        ForeColor = Theme.Ink;
        Font = Theme.Body;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = Ui.Size(468, 248);
        using (var stream = typeof(UpdateWindow).Assembly.GetManifestResourceStream("tray.ico"))
            Icon = new Icon(stream, Ui.Size(36, 36));
        var logo = new Panel();
        logo.Paint += (s,e) => e.Graphics.DrawIcon(Icon, logo.ClientRectangle);
        Controls.Add(logo);
        logo.Place(25, 27, 36, 36);
        heading = Theme.Label(this, "正在检查更新", Theme.Heading, Theme.Ink);
        heading.Place(75, 15, 366, 34);
        versions = Theme.Label(this, "Mihomo AI Route", Theme.Small, Theme.Quiet);
        versions.Place(75, 48, 366, 23);
        detail = Theme.Label(this, "", Theme.Body, Theme.Quiet);
        detail.TextAlign = ContentAlignment.TopLeft;
        detail.Place(26, 89, 416, 89);
        var notes = new PaperButton(this, "查看发布说明", "plain", "", () => {
            try { Process.Start(ReleaseUpdater.Releases + (latest == null ? "latest" : "tag/v" + latest)); }
            catch (Exception e) { detail.Text = e.Message; }
        });
        notes.Place(14, 187, 110, 36);
        action = new PaperButton(this, "检查中…", "primary", "", ClickAction);
        action.Place(308, 186, 134, 38);
        AcceptButton = action;
        HandleCreated += (s,e) => Theme.StyleWindow(this);
        FormClosing += (s,e) => { if (installing && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
    }

    void ShowState(string title, string text, string button) {
        heading.Text = title;
        detail.Text = text;
        action.Text = button;
        action.Enabled = true;
    }

    internal void Offer(Version current, Version available) {
        latest = available;
        versions.Text = "当前版本  v" + current + (available > current ? "    →    v" + available : "");
        if (available > current)
            ShowState("发现新版本", "从 GitHub 下载并校验后，运行中的程序会自动重启。\r\n订阅、监测计划和流量历史都会保留。", "一键更新");
        else
            ShowState("已是最新版本", "当前版本无需更新。", "完成");
    }

    async void Check() {
        latest = null;
        action.Enabled = false;
        heading.Text = "正在检查更新";
        detail.Text = "正在连接 GitHub…";
        action.Text = "检查中…";
        try {
            updater = new ReleaseUpdater(root, text => {
                if (!IsDisposed) BeginInvoke((Action)(() => detail.Text = text));
            });
            versions.Text = "当前版本  v" + updater.Current;
            var v = await Task.Run(() => ReleaseUpdater.Latest());
            if (!IsDisposed) Offer(updater.Current, v);
        } catch (Exception ex) {
            if (!IsDisposed) ShowState("无法检查更新", Describe(ex), "重试");
        }
    }

    async void ClickAction() {
        if (latest == null) { Check(); return; }
        if (latest <= updater.Current) { Close(); return; }
        installing = true;
        action.Enabled = false;
        heading.Text = "正在更新";
        action.Text = "更新中…";
        detail.Text = "正在获取校验文件…";
        try {
            await Task.Run(() => updater.Install(latest));
            heading.Text = "更新完成";
            versions.Text = "当前版本  v" + latest;
            detail.Text = "已安装 v" + latest + "，此窗口将自动关闭。";
            installing = false;
            await Task.Delay(1600);
            if (!IsDisposed) Close();
        } catch (Exception ex) {
            installing = false;
            latest = null;
            ShowState("更新未完成", Describe(ex), "重新检查");
        }
    }

    static string Describe(Exception ex) {
        return ex is WebException ? "无法从 GitHub 获取更新，请检查网络连接或稍后重试。\r\n" + ex.Message : ex.Message;
    }

    [STAThread]
    static int Main(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var here = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        bool embedded = args.Contains("--embedded");
        if (embedded && (here.Parent == null || here.Parent.Name != "updates" || here.Parent.Parent == null)) return 2;
        string folder = embedded ? here.Parent.Parent.FullName : here.FullName;
        bool silent = args.Length == 1 && (args[0] == "--check" || args[0] == "--install");
        bool first;
        using (var guard = new Mutex(true, @"Local\MihomoAIRoute.Updater", out first)) {
            if (!first) {
                if (!silent) MessageBox.Show("更新窗口已经打开，请切换到该窗口。", "Mihomo AI Route");
                return 1;
            }
            if (!silent) {
                Theme.SetDark(args.Contains("--dark"));
                using (var window = new UpdateWindow(folder)) {
                    window.Shown += (s,e) => window.Check();
                    Application.Run(window);
                }
                return 0;
            }
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
            var json = new JavaScriptSerializer();
            try {
                var update = new ReleaseUpdater(folder, text => Console.Error.WriteLine(text));
                var version = ReleaseUpdater.Latest();
                bool apply = args[0] == "--install" && version > update.Current;
                if (apply) update.Install(version);
                Console.WriteLine(json.Serialize(new { current = (apply ? version : update.Current).ToString(),
                    latest = version.ToString(), updated = apply }));
                return 0;
            } catch (Exception e) {
                Console.WriteLine(json.Serialize(new { error = Describe(e) }));
                return 1;
            }
        }
    }
}
