using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

// 界面借用子进程的标准输入输出。只有 Rust 宿主持有托盘图标、运行锁与控制管道。
// 关闭最后一个窗口后，短暂等待菜单及模态框结束，再释放整个 CLR 和绘图缓存。
partial class RouteTray {
    bool remote;
    readonly object outputLock = new object();
    StreamWriter output;
    DateTime lastAction;
    void Post(string line) {
        lock (outputLock) {
            try { output.WriteLine(line); }
            catch (IOException) { Application.ExitThread(); }
        }
    }

    internal static int Prepare() {
        try {
            if (UpdateLauncher.RecoverIfInterrupted()) return 20;
            if (File.Exists(Path.Combine(Home, "state.json"))) return 0;
            Directory.CreateDirectory(Home);
            using (var view = new RouteTray(false)) {
                try { view.loginStartup.ApplyFirstRunDefault(Home); }
                catch (Exception ex) { if (!LoginStartup.IsAccessError(ex)) throw; }
                return view.TryAutoBind() ? 10 : 0;
            }
        } catch { return 1; }
    }

    internal static int RunPanel() {
        using (var view = new RouteTray(false))
        using (var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) {AutoFlush = true})
        using (var idle = new System.Windows.Forms.Timer { Interval = 350 }) {
            view.remote = true;
            view.output = writer;
            var handle = view.Handle;
            // Application.Run() 没有指定主窗体。若系统直接销毁窗口，也必须结束消息循环。
            view.FormClosed += (s,e) => Application.ExitThread();
            view.lastAction = DateTime.UtcNow;
            view.VisibleChanged += (s,e) => view.Post(view.Visible ? "@visible" : "@hidden");
            view.Resize += (s,e) => {if (view.Visible) view.Post(view.WindowState == FormWindowState.Minimized ? "@hidden" : "@visible");};
            view.tray.Closed += (s,e) => view.lastAction = DateTime.UtcNow;
            idle.Tick += (s,e) => {
                if (view.Visible || view.tray.Visible || view.paletteMenu.Visible ||
                    Application.OpenForms.Cast<Form>().Any(f=>f.Visible) ||
                    view.settingsRequests.Count != 0 || UpdateLauncher.Active) {
                    view.lastAction = DateTime.UtcNow;
                } else if ((DateTime.UtcNow-view.lastAction).TotalSeconds > 1.5) {
                    view.Post("@idle");
                    view.lastAction = DateTime.UtcNow;
                }
            };
            idle.Start();
            ThreadPool.QueueUserWorkItem(_ => {
                using (var reader = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8)) {
                    try {
                        for (;;) {
                            string line = reader.ReadLine();
                            if (line == null) break;
                            view.BeginInvoke((Action)(()=>view.ReceivePanel(line)));
                        }
                    } catch (IOException) { } catch (InvalidOperationException) { }
                    try { view.BeginInvoke((Action)Application.ExitThread); } catch (InvalidOperationException) { }
                }
            });
            Application.Run();
        }
        return 0;
    }

    void ReceivePanel(string line) {
        if (line.StartsWith("@")) lastAction = DateTime.UtcNow;
        switch (line) {
            case "@show": tray.Close(); OpenPanel(); break;
            case "@online": stopped=false; SyncTrafficView(true); break;
            case "@traffic": OpenTrafficLedger(); break;
            case "@bind": OpenPanel(); Rebind(); break;
            case "@guide": OpenPanel(); ImportGuide(); break;
            case "@hide": Hide(); break;
            case "@close": exitRequested=true; Application.ExitThread(); break;
            case "@offline":
                foreach (var pending in settingsRequests.Values.ToArray())
                    pending.TrySetResult(new SettingsReply { error="后台已中断，请恢复后重新核对设置。" });
                Stopped("后台中断，请稍后重试。");
                break;
            default:
                if (line.StartsWith("@menu ")) {
                    var xy = line.Split(' ');
                    tray.OpenAt(new System.Drawing.Point(Int32.Parse(xy[1]),Int32.Parse(xy[2])));
                } else {
                    if (line.Contains("\"type\":\"meter_status\"")) stopped=false;
                    HandleEngineLine(line, null);
                }
                break;
        }
    }
}
