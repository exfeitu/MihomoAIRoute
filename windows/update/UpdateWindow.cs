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
    readonly CancellationTokenSource closed = new CancellationTokenSource();
    Task worker;
    Action<Version, CancellationToken> install;
    Version latest;
    bool available;

    internal UpdateWindow(string directory) {
        root = directory;
        Text = ProductInfo.DisplayName;
        BackColor = Theme.Paper;
        ForeColor = Theme.Ink;
        Font = Theme.Body;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = Ui.Size(468, 248);
        Icon = IconPalette.Load(Path.Combine(root, "data")).CreateIcon(Ui.Size(36, 36));
        var logo = new Panel();
        logo.Paint += (s,e) => e.Graphics.DrawIcon(Icon, logo.ClientRectangle);
        Controls.Add(logo);
        logo.Place(25, 27, 36, 36);
        heading = Theme.Label(this, "正在检查更新", Theme.Heading, Theme.Ink);
        heading.Place(75, 15, 366, 34);
        versions = Theme.Label(this, ProductInfo.DisplayName, Theme.Small, Theme.Quiet);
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
        FormClosed += (s,e) => closed.Cancel();
    }

    void ShowState(string title, string text, string button) {
        heading.Text = title;
        detail.Text = text;
        action.Text = button;
        action.Enabled = true;
    }

    internal void Offer(Version current, Version target, Action<Version, CancellationToken> installer = null) {
        latest = target;
        available = target > current;
        install = installer;
        versions.Text = "当前版本  v" + current + (available ? "    →    v" + target : "");
        if (available)
            ShowState("发现新版本", "从 GitHub 下载并校验后，运行中的程序会自动重启。\r\n订阅、监测计划和流量历史都会保留。", "一键更新");
        else
            ShowState("已是最新版本", "当前版本无需更新。", "完成");
    }

    // 关闭窗口和网络回调可能同时发生。后台任务只投递消息，绝不等待 UI，
    // 这样窗口销毁后仍能独立完成清理或安装，且不会因控件已释放触发回滚。
    void Post(Action show) {
        if (closed.IsCancellationRequested || !IsHandleCreated) return;
        try {
            BeginInvoke((Action)(() => { if (!closed.IsCancellationRequested && !IsDisposed) show(); }));
        } catch (InvalidOperationException) { /* 句柄恰好已销毁 */ }
    }

    void Check() {
        latest = null;
        action.Enabled = false;
        heading.Text = "正在检查更新";
        detail.Text = "正在连接 GitHub…";
        action.Text = "检查中…";
        worker = Task.Run(() => {
            try {
                var updater = new ReleaseUpdater(root, text => Post(() => detail.Text = text));
                Post(() => versions.Text = "当前版本  v" + updater.Current);
                var v = ReleaseUpdater.Latest(closed.Token);
                Post(() => Offer(updater.Current, v, updater.Install));
            } catch (Exception ex) {
                Post(() => ShowState("无法检查更新", Describe(ex), "重试"));
            }
        });
    }

    void ClickAction() {
        if (latest == null) { Check(); return; }
        if (!available) { Close(); return; }
        action.Enabled = false;
        heading.Text = "正在更新";
        action.Text = "更新中…";
        detail.Text = "正在获取校验文件…";
        worker = Task.Run(() => {
            try {
                install(latest, closed.Token);
                Post(Completed);
            } catch (Exception ex) {
                Post(() => {
                    latest = null;
                    ShowState("更新未完成", Describe(ex), "重新检查");
                });
            }
        });
    }

    async void Completed() {
        heading.Text = "更新完成";
        versions.Text = "当前版本  v" + latest;
        detail.Text = "已安装 v" + latest + "，此窗口将自动关闭。";
        await Task.Delay(1600);
        if (!IsDisposed) Close();
    }

    internal void WaitForWorker() {
        if (worker != null) worker.Wait();
        closed.Dispose();
    }

    static string Describe(Exception ex) {
        return ex is WebException ? "无法从 GitHub 获取更新，请检查网络连接或稍后重试。\r\n" + ex.Message : ex.Message;
    }

    [STAThread]
    static int Main(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        if (args.Length == 1 && args[0] == "--license") {
            using(var stream=typeof(ReleaseUpdater).Assembly.GetManifestResourceStream("LICENSE.txt"))
            using(var reader=new StreamReader(stream)) {
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)) {AutoFlush=true});
                Console.WriteLine(reader.ReadToEnd());
            }
            return 0;
        }
        var here = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        bool embedded = args.Contains("--embedded");
        if (embedded && (here.Parent == null || here.Parent.Name != "updates" || here.Parent.Parent == null)) return 2;
        string folder = embedded ? here.Parent.Parent.FullName : here.FullName;
        bool silent = args.Length == 1 && (args[0] == "--check" || args[0] == "--install");
        bool first;
        using (var guard = new Mutex(true, ProductInfo.UpdateMutex, out first)) {
            if (!first) return 1;
            bool recover=args.Contains("--recover");
            if (recover || (args.Length==0 && File.Exists(ReleaseUpdater.Marker(folder)))) {
                try {
                    // 托盘启动时发现未完成安装，会在释放单实例锁前启动本工具。
                    using(var gate=new Mutex(false,@"Local\MihomoAIRoute")) {
                        try { if(!gate.WaitOne(10000))throw new IOException("请退出主程序后再恢复。"); }
                        catch(AbandonedMutexException) {}
                        try { ReleaseUpdater.RecoverInstall(folder); }
                        finally { gate.ReleaseMutex(); }
                    }
                    if(recover){
                        if(embedded) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                            Path.Combine(folder,"MihomoAIRoute.exe"),"--tray"){WorkingDirectory=folder,UseShellExecute=false});
                        return 0;
                    }
                } catch(Exception e) {
                    if(!recover) MessageBox.Show(Describe(e),ProductInfo.DisplayName);
                    return 1;
                }
            }
            if (!silent) {
                Theme.SetDark(args.Contains("--dark"));
                using (var window = new UpdateWindow(folder)) {
                    window.Shown += (s,e) => window.Check();
                    Application.Run(window);
                    // 窗口已关闭，独立更新进程仍持有互斥锁，直到后台工作安全结束。
                    window.WaitForWorker();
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
