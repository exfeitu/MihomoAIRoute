#![windows_subsystem = "windows"]
//! 托盘是独立的小进程。监测失败时菜单仍可用，关闭面板不停止账本。
mod control;
mod shell;
use serde_json::{json, Value};
use std::{
    env,
    io::{BufRead, BufReader, Write},
    os::windows::process::CommandExt,
    path::PathBuf,
    process::{Child, Command, Stdio},
    ptr::null_mut,
    sync::{
        mpsc::{self, Sender},
        OnceLock,
    },
    thread,
    time::{Duration, Instant},
};
use windows_sys::Win32::{
    Foundation::*, System::Threading::CreateMutexW, UI::WindowsAndMessaging::*,
};
static ROOT: OnceLock<PathBuf> = OnceLock::new();
enum Event {
    Action(&'static str),
    Menu(i32, i32),
    Cli(u8, Sender<String>),
    Line(bool, u32, String),
    Lost(bool, u32),
    Retry,
}
fn command(name: &str) -> Command {
    let root = ROOT.get().unwrap();
    let mut cmd = Command::new(root.join(name));
    cmd.current_dir(root)
        .creation_flags(0x08000000)
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .stderr(Stdio::null())
        .env("MIHOMO_AI_ROUTE_HOME", root.join("data"));
    cmd
}
fn launch(mut cmd: Command, panel: bool) -> std::io::Result<Child> {
    let mut p = cmd.spawn()?;
    let id = p.id();
    let out = p.stdout.take().unwrap();
    let tx = shell::EVENTS.get().unwrap().clone();
    thread::spawn(move || {
        for line in BufReader::new(out).lines().map_while(Result::ok) {
            if tx.send(Event::Line(panel, id, line)).is_err() {
                return;
            }
        }
        let _ = tx.send(Event::Lost(panel, id));
    });
    Ok(p)
}
fn send(p: &mut Option<Child>, line: &str) -> bool {
    p.as_mut()
        .and_then(|p| p.stdin.as_mut())
        .is_some_and(|s| writeln!(s, "{line}").is_ok())
}
fn pid(p: &Option<Child>) -> u32 {
    p.as_ref().map_or(0, Child::id)
}
fn units(n: &Value) -> String {
    let mut v = n.as_f64().unwrap_or(0.);
    for unit in ["B", "KiB", "MiB", "GiB", "TiB"] {
        if v < 1024. {
            return if unit == "B" {
                format!("{v:.0} B")
            } else {
                format!("{v:.1} {unit}")
            };
        }
        v /= 1024.;
    }
    format!("{v:.1} PiB")
}
struct App {
    hwnd: usize,
    worker: Option<Child>,
    panel: Option<Child>,
    visible: bool,
    stopping: bool,
    failures: u32,
    born: Instant,
    last_open: Instant,
    monitor: Value,
    meter: Value,
    settings: Value,
    paused: bool,
    meter_paused: bool,
}
impl App {
    fn post(&self, msg: u32) {
        unsafe {
            PostMessageW(self.hwnd as _, msg, 0, 0);
        }
    }
    fn start(&mut self) {
        if self.stopping || self.worker.is_some() {
            return;
        }
        let mut cmd = command("node.exe");
        cmd.args(["--no-warnings", "engine.cjs", "watch"])
            .env("AIROUTE_RESTORE_PAUSE", if self.paused { "1" } else { "0" })
            .env(
                "AIROUTE_RESTORE_METER_PAUSE",
                if self.meter_paused { "1" } else { "0" },
            );
        self.born = Instant::now();
        self.worker = launch(cmd, false).ok();
        if self.worker.is_none() {
            self.retry();
            return;
        }
        send(&mut self.panel, "@online");
        send(
            &mut self.worker,
            r#"{"cmd":"meter_settings_get","reqId":0}"#,
        );
    }
    fn retry(&mut self) {
        if self.born.elapsed() >= Duration::from_secs(300) {
            self.failures = 0
        }
        self.failures += 1;
        self.meter = Value::Null;
        self.monitor = json!({"paused":self.paused,"message":"后台中断，正在恢复"});
        send(&mut self.panel, "@offline");
        if self.failures > 5 {
            self.monitor["message"] = json!("后台恢复失败，请重启应用");
            return;
        }
        let delay = 1u64 << (self.failures - 1);
        thread::spawn(move || {
            thread::sleep(Duration::from_secs(delay));
            for _ in 0..12 {
                if !ROOT.get().unwrap().join("data/pending.json").exists() {
                    break;
                }
                thread::sleep(Duration::from_millis(500))
            }
            let _ = shell::EVENTS.get().unwrap().send(Event::Retry);
        });
    }
    fn ui(&mut self, s: &str) -> bool {
        if self.stopping {
            return false;
        }
        if self
            .panel
            .as_mut()
            .is_some_and(|c| c.try_wait().ok().flatten().is_some())
        {
            self.panel = None;
            self.visible = false
        }
        if self.panel.is_none() {
            if s == "@hide" {
                return true;
            }
            let mut cmd = command("airoute.exe");
            cmd.arg("--panel");
            self.panel = launch(cmd, true).ok();
            if self.panel.is_none() {
                return false;
            }
            for snapshot in [&self.settings, &self.monitor, &self.meter] {
                if !snapshot.is_null() {
                    send(&mut self.panel, &snapshot.to_string());
                }
            }
            if self.worker.is_none() {
                send(&mut self.panel, "@offline");
            }
        }
        if s.starts_with("@menu") || matches!(s, "@show" | "@traffic" | "@guide" | "@bind") {
            self.last_open = Instant::now();
            unsafe {
                AllowSetForegroundWindow(pid(&self.panel));
            }
        }
        send(&mut self.panel, s)
    }
    fn quit(&mut self) {
        if self.stopping {
            return;
        }
        self.stopping = true;
        send(&mut self.panel, "@close");
        if let Some(p) = self.panel.as_mut() {
            p.stdin.take();
        }
        send(&mut self.worker, "quit");
    }
    fn line(&mut self, s: String) {
        let Ok(v) = serde_json::from_str::<Value>(&s) else {
            return;
        };
        match v["type"].as_str() {
            None => {
                self.paused = v["paused"] == true;
                self.monitor = v;
            }
            Some("meter_status") => {
                self.meter_paused = v["paused"] == true;
                *shell::TIP.lock().unwrap() = format!(
                    "Clash AI Route\n↓{}/s ↑{}/s\n今日 {}",
                    units(&v["downSpeed"]),
                    units(&v["upSpeed"]),
                    units(&v["today"]["proxyTotal"])
                );
                self.post(shell::TOOLTIP);
                self.meter = v;
            }
            Some("meter_settings") => self.settings = v,
            Some("meter_alert") => {
                self.ui(&s);
                return;
            }
            _ => {}
        }
        send(&mut self.panel, &s);
    }
    fn cli(&mut self, c: u8) -> String {
        let mut error = None;
        let busy = self.monitor["busy"] == true;
        let waiting = self.monitor["rows"].is_null();
        match c {
            1 => {}
            2 => self.quit(),
            _ if self.stopping => error = Some("程序正在退出"),
            3..=5 => {
                if !self.ui(["@show", "@hide", "@traffic"][(c - 3) as usize]) {
                    error = Some("窗口启动失败")
                }
            }
            _ if self.worker.is_none() => error = Some("后台未运行"),
            10 | 11 if busy || self.paused || waiting => {
                error = Some("当前无法检测，请检查暂停、绑定和检测状态")
            }
            6..=11 => {
                send(
                    &mut self.worker,
                    [
                        "pause",
                        "resume",
                        "meter_pause",
                        "meter_resume",
                        "top",
                        "full",
                    ][(c - 6) as usize],
                );
            }
            _ => error = Some("未知命令"),
        }
        let state = if self.stopping {
            "stopping"
        } else if self.worker.is_none() {
            "offline"
        } else if self.meter.is_null() {
            "starting"
        } else if self.paused {
            "paused"
        } else if busy {
            "scanning"
        } else if waiting {
            "waiting"
        } else {
            "monitoring"
        };
        json!({"pid":std::process::id(),"workerPid":pid(&self.worker),"version":option_env!("AIROUTE_APP_VERSION").unwrap_or(env!("CARGO_PKG_VERSION")),"visible":self.visible,"bindingCode":self.monitor["bindingCode"],"reason":self.monitor["reason"],"nextStep":self.monitor["nextStep"],"state":state,"meter":self.meter["status"],"paused":self.paused,"busy":busy,"error":error}).to_string()
    }
    fn handle(&mut self, e: Event) {
        match e {
            Event::Action("quit") => self.quit(),
            Event::Action(_) => {
                self.ui("@show");
            }
            Event::Menu(x, y) => {
                self.ui(&format!("@menu {x} {y}"));
            }
            Event::Retry => self.start(),
            Event::Cli(c, out) => {
                let reply = self.cli(c);
                let _ = out.send(reply);
            }
            Event::Line(false, id, s) if id == pid(&self.worker) => self.line(s),
            Event::Line(true, id, s) if id == pid(&self.panel) => match s.as_str() {
                "@icon" => self.post(shell::REFRESH),
                "@visible" => self.visible = true,
                "@hidden" => self.visible = false,
                "@idle" => {
                    if !self.visible
                        && !self.stopping
                        && self.last_open.elapsed() > Duration::from_secs(1)
                    {
                        // 关闭握手由控制线程串行处理。先移走旧通道，后来的打开请求会获得新窗口。
                        send(&mut self.panel, "@close");
                        if let Some(mut p) = self.panel.take() {
                            p.stdin.take();
                            let _ = p.wait();
                        }
                    }
                }
                "quit" => self.quit(),
                _ if s.starts_with("@tip ") => {
                    *shell::TIP.lock().unwrap() = s[5..].into();
                    self.post(shell::TOOLTIP);
                }
                _ if !self.stopping => {
                    send(&mut self.worker, &s);
                }
                _ => {}
            },
            Event::Lost(false, id) if id == pid(&self.worker) => {
                if let Some(mut p) = self.worker.take() {
                    let _ = p.wait();
                }
                if !self.stopping {
                    self.retry()
                }
            }
            Event::Lost(true, id) if id == pid(&self.panel) => {
                if let Some(mut p) = self.panel.take() {
                    let _ = p.wait();
                }
                self.visible = false;
                if !self.stopping {
                    send(&mut self.worker, r#"{"cmd":"meter_view","active":false}"#);
                }
            }
            _ => {}
        }
    }
}
fn main() {
    let root = env::current_exe().unwrap().parent().unwrap().to_owned();
    ROOT.set(root.clone()).unwrap();
    let silent = env::args().any(|s| s == "--tray");
    let mutex = if cfg!(feature = "sandbox") {
        r"Local\MihomoAIRoute.Test"
    } else {
        r"Local\MihomoAIRoute"
    };
    let lock = unsafe { CreateMutexW(null_mut(), 1, shell::wide(mutex).as_ptr()) };
    if lock.is_null() || unsafe { GetLastError() } == ERROR_ALREADY_EXISTS {
        if !silent {
            let _ = command("airoute.exe").arg("show").spawn();
        }
        return;
    }
    let first = !root.join("data/state.json").exists();
    let mut generated = false;
    if first || root.join("updates/pending-install.json").exists() {
        let status = command("airoute.exe").arg("--prepare").status();
        match status.ok().and_then(|s| s.code()) {
            Some(0) => {}
            Some(10) => generated = true,
            _ => return,
        }
    }
    let (tx, rx) = mpsc::channel();
    shell::EVENTS.set(tx.clone()).ok().unwrap();
    let hwnd = unsafe { shell::create() } as usize;
    if hwnd == 0 {
        return;
    }
    thread::spawn(move || control::listen(tx));
    thread::spawn(move || {
        let mut a = App {
            hwnd,
            worker: None,
            panel: None,
            visible: false,
            stopping: false,
            failures: 0,
            born: Instant::now(),
            last_open: Instant::now(),
            monitor: Value::Null,
            meter: Value::Null,
            settings: Value::Null,
            paused: false,
            meter_paused: false,
        };
        a.start();
        if !silent {
            a.ui(if !first {
                "@show"
            } else if generated {
                "@guide"
            } else {
                "@bind"
            });
        }
        for e in rx {
            a.handle(e);
            if a.stopping && a.worker.is_none() && a.panel.is_none() {
                break;
            }
        }
        a.post(WM_APP);
    });
    unsafe {
        shell::pump();
        CloseHandle(lock);
    }
}
