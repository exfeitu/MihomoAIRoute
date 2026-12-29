using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal static class Airoute {
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Exe = Path.Combine(Root, "MihomoAIRoute.exe");
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static readonly int Session = Process.GetCurrentProcess().SessionId;
    static readonly string[] Commands = {
        "status", "stop", "show", "hide", "traffic", "pause", "resume",
        "meter-pause", "meter-resume", "top", "full", "start", "restart", "quit"
    };

    // 按当前 Windows 会话和可执行文件完整路径匹配，避免停止另一份便携安装。
    static Process FindTray() {
        foreach (var p in Process.GetProcessesByName("MihomoAIRoute")) {
            try {
                if (p.SessionId != Session || p.HasExited) continue;
                if (String.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) return p;
#if !SANDBOX
                throw new IOException("当前会话有其他目录的实例，请在对应安装目录运行命令");
#endif
            } catch (InvalidOperationException) { }
        }
        return null;
    }

    static RouteStatus Request(Process tray, RouteCommand command, int timeout = 2000) {
        using (var pipe = new NamedPipeClientStream(".", ControlPipe.Name(tray.Id), PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification)) {
            pipe.Connect(timeout);
            pipe.WriteByte((byte)command);
            using (var reader = new StreamReader(pipe, Encoding.UTF8)) {
                var response = reader.ReadLineAsync();
                if (!response.Wait(4000)) throw new TimeoutException();
                var status = Json.Deserialize<RouteStatus>(response.Result ?? "");
                if (status == null || status.pid != tray.Id) throw new IOException("控制通道返回无效状态");
                if (status.error != null) throw new IOException(status.error);
                return status;
            }
        }
    }

    static RouteStatus Start(Process tray) {
        if (tray == null) {
            tray = Process.Start(new ProcessStartInfo(Exe, "--tray") {
                // Do not let the long-lived tray inherit the CLI caller's redirected output handles.
                WorkingDirectory = Root, UseShellExecute = true
            });
        }
        var wait = Stopwatch.StartNew();
        while (wait.ElapsedMilliseconds < 15000 && !tray.HasExited) {
            try {
                var result = Request(tray, RouteCommand.Status, 300);
                if (result.state == "offline") throw new IOException("后台启动失败");
                if (result.state != "starting" && result.state != "stopping") return result;
            } catch (TimeoutException) { }
            Thread.Sleep(150);
        }
        throw new IOException("未能确认后台启动，请检查版本和进程状态");
    }

    // 收到回复后仍要等待进程退出和后台锁释放，之后更新程序才能安全替换文件。
    static void Stop(Process tray) {
        if (tray == null) return;
        var ack = Request(tray, RouteCommand.Stop);
        if (!tray.WaitForExit(60000)) throw new IOException("仍在等待后台退出，未强制结束进程");
        string file = Path.Combine(Root, "data", "running.lock");
        if (ack.workerPid != 0 && File.Exists(file) && File.ReadAllText(file).Trim() == ack.workerPid.ToString())
            throw new IOException("后台锁尚未释放，请勿覆盖文件");
    }

    static RouteStatus Run(string verb) {
        using (var tray = FindTray()) {
            if (verb == "start") return Start(tray);
            if (verb == "restart") {
                // 不允许手动重启插入更新器的 stop → 替换文件 → start 流程。
                bool first;
                using (var gate = new Mutex(true, ProductInfo.UpdateMutex, out first)) {
                    if (!first) throw new IOException("请先关闭更新窗口，或等待更新完成后再重启。");
                    Stop(tray);
                    return Start(null);
                }
            }
            if (verb == "stop" || verb == "quit") {
                Stop(tray);
                return new RouteStatus { state = "stopped" };
            }
            if (tray == null) {
                if (verb == "status") return new RouteStatus { state = "stopped" };
                throw new IOException("程序未运行，请先使用 airoute start");
            }
            var command = (RouteCommand)Enum.Parse(typeof(RouteCommand), verb.Replace("-", ""), true);
            return Request(tray, command);
        }
    }

    [STAThread]
    static int Main(string[] args) {
        if (args.Length == 1 && (args[0] == "--panel" || args[0] == "--prepare")) {
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
            return args[0] == "--panel" ? RouteTray.RunPanel() : RouteTray.Prepare();
        }
        Console.OutputEncoding = new UTF8Encoding(false);
        bool json = args.Contains("--json");
        var words = args.Where(s => s != "--json").ToArray();
        string verb = words.Length == 0 ? "help" : words[0].ToLowerInvariant();
        if (words.Length <= 1 && (verb == "help" || verb == "--help" || verb == "-h")) {
            Console.WriteLine("airoute <command> [--json]\n" +
                "  status | start | stop (quit) | restart   状态、托盘启动、安全退出、重启\n" +
                "  pause | resume | top | full              暂停、继续、复测优先节点、全量检测\n" +
                "  meter-pause | meter-resume               暂停、恢复流量记录\n" +
                "  show | hide | traffic                    显示、隐藏、打开流量统计");
            return 0;
        }
        bool valid = words.Length == 1 && Commands.Contains(verb);
        try {
            if (!valid) throw new ArgumentException("无效命令，请使用 airoute --help");
            RouteStatus result;
            using (var gate = new Mutex(false, @"Local\MihomoAIRoute.Cli")) {
                try {
                    if (!gate.WaitOne(5000)) throw new IOException("另一条控制命令仍在执行");
                } catch (AbandonedMutexException) { }
                try { result = Run(verb); } finally { gate.ReleaseMutex(); }
            }
            if (json) Console.WriteLine(Json.Serialize(result));
            else if (result.pid == 0) Console.WriteLine(ProductInfo.DisplayName + " 已退出");
            else if (verb == "status" || verb == "start" || verb == "restart")
                Console.WriteLine(ProductInfo.DisplayName + " v{0}  {1}  PID {2}  后台 {3}  流量记录 {4}",
                    result.version, result.state, result.pid, result.workerPid, result.meter);
            else Console.WriteLine("已发送 " + verb);
            if (!json && verb == "status" && !String.IsNullOrEmpty(result.reason))
                Console.WriteLine(result.reason + "。 " + result.nextStep);
            return 0;
        } catch (Exception e) {
            string message = e is TimeoutException ? "控制通道无响应，请确认程序支持 CLI 并已就绪" : e.GetBaseException().Message;
            if (json) Console.WriteLine(Json.Serialize(new { error = message }));
            else Console.Error.WriteLine(message);
            return valid ? 1 : 2;
        }
    }
}
