//! Windows 用户会话、旧命令协议、首次绑定和通知。所有路径相对安装根目录。
use super::*;
use std::os::windows::fs::OpenOptionsExt;
use std::ptr::{null, null_mut};
use windows_sys::Win32::System::{Diagnostics::ToolHelp::*, Registry::*, Threading::*};
pub struct Handle(pub HANDLE);
impl Drop for Handle {
    fn drop(&mut self) {
        unsafe {
            CloseHandle(self.0);
        }
    }
}
pub struct Gate(Handle);
impl Drop for Gate {
    fn drop(&mut self) {
        unsafe {
            ReleaseMutex(self.0 .0);
        }
    }
}
pub fn gate(name: &str, ms: u32) -> Result<Gate> {
    let name = format!(
        r"Local\MihomoAIRoute.{}{}",
        name,
        if cfg!(feature = "sandbox") {
            ".Test"
        } else {
            ""
        }
    );
    unsafe {
        let h = Handle(CreateMutexW(null(), 0, wide(&name).as_ptr()));
        ensure!(
            !h.0.is_null()
                && matches!(WaitForSingleObject(h.0, ms), WAIT_OBJECT_0 | WAIT_ABANDONED),
            "另一条控制命令或更新仍在执行"
        );
        Ok(Gate(h))
    }
}
pub fn image(pid: u32) -> Option<PathBuf> {
    unsafe {
        let p = Handle(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid));
        if p.0.is_null() {
            return None;
        }
        let mut buf = vec![0; 32768];
        let mut n = buf.len() as u32;
        (QueryFullProcessImageNameW(p.0, 0, buf.as_mut_ptr(), &mut n) != 0)
            .then(|| PathBuf::from(unwide(&buf)))
    }
}
fn processes() -> Vec<(u32, String)> {
    unsafe {
        let snap = Handle(CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0));
        let mut e = PROCESSENTRY32W::default();
        e.dwSize = std::mem::size_of_val(&e) as u32;
        let mut ok = Process32FirstW(snap.0, &mut e);
        let mut items = Vec::new();
        while ok != 0 {
            let name = unwide(&e.szExeFile).to_lowercase();
            if name.contains("mihomo") || name.contains("clash") {
                items.push((e.th32ProcessID, name))
            }
            ok = Process32NextW(snap.0, &mut e)
        }
        items
    }
}
fn tray() -> Result<Option<u32>> {
    let target = root()
        .join("MihomoAIRoute.exe")
        .to_string_lossy()
        .to_lowercase();
    let session = |pid| {
        let mut n = 0;
        unsafe {
            ProcessIdToSessionId(pid, &mut n);
        }
        n
    };
    let current = session(std::process::id());
    let mut other = false;
    for (pid, name) in processes() {
        if name != "mihomoairoute.exe" || session(pid) != current {
            continue;
        }
        if let Some(file) = image(pid) {
            if file.to_string_lossy().to_lowercase() == target {
                return Ok(Some(pid));
            }
            other = true;
        }
    }
    ensure!(
        !other || cfg!(feature = "sandbox"),
        "当前会话有其他目录的实例，请在对应安装目录运行命令"
    );
    Ok(None)
}
#[link(name = "kernel32")]
extern "system" {
    fn ProcessIdToSessionId(pid: u32, id: *mut u32) -> i32;
}
const CMDS: [&str; 11] = [
    "status",
    "stop",
    "show",
    "hide",
    "traffic",
    "pause",
    "resume",
    "meter-pause",
    "meter-resume",
    "top",
    "full",
];
fn request(pid: u32, verb: &str) -> Result<V> {
    let index = CMDS
        .iter()
        .position(|s| *s == verb)
        .ok_or_else(|| anyhow!("未知命令"))? as u8;
    let (tx, rx) = std::sync::mpsc::channel();
    thread::spawn(move || {
        let run = || -> Result<V> {
            let name = format!(r"\\.\pipe\MihomoAIRoute.control.v1.{pid}");
            let mut f = fs::OpenOptions::new()
                .read(true)
                .write(true)
                .security_qos_flags(0x10000)
                .open(name)?;
            f.write_all(&[index + 1])?;
            let mut s = String::new();
            BufReader::new(f).read_line(&mut s)?;
            let v: V = serde_json::from_str(&s)?;
            ensure!(v["pid"] == pid, "无效控制响应");
            Ok(v)
        };
        let _ = tx.send(run());
    });
    let v = rx
        .recv_timeout(Duration::from_secs(4))
        .map_err(|_| anyhow!("控制管道无响应"))??;
    if let Some(msg) = v["error"].as_str() {
        bail!("{msg}")
    }
    Ok(v)
}
fn stop(pid: u32) -> Result<()> {
    let proc = Handle(unsafe { OpenProcess(0x100000, 0, pid) });
    ensure!(!proc.0.is_null(), "无法确认托盘进程");
    let ack = request(pid, "stop")?;
    ensure!(
        unsafe { WaitForSingleObject(proc.0, 60000) } == WAIT_OBJECT_0,
        "仍在等待后台安全退出"
    );
    let lock = fs::read_to_string(home().join("running.lock")).unwrap_or_default();
    ensure!(
        lock.trim() != num(&ack["workerPid"]).to_string(),
        "后台锁尚未释放"
    );
    Ok(())
}
fn control(verb: &str) -> Result<V> {
    let _mutex = gate("Cli", 5000)?;
    let _update = if verb == "restart" {
        Some(gate("Updater", 0)?)
    } else {
        None
    };
    let mut pid = tray()?;
    if matches!(verb, "restart" | "quit" | "stop") {
        if let Some(p) = pid.take() {
            stop(p)?
        }
        if verb != "restart" {
            return Ok(
                json!({"pid":0,"workerPid":0,"state":"stopped","visible":false,"paused":false,"busy":false}),
            );
        }
    }
    if matches!(verb, "start" | "restart") {
        let id = if let Some(p) = pid {
            p
        } else {
            hidden(root().join("MihomoAIRoute.exe"))
                .arg("--tray")
                .stdout(Stdio::null())
                .stderr(Stdio::null())
                .spawn()?
                .id()
        };
        let t = Instant::now();
        while t.elapsed() < Duration::from_secs(15) && image(id).is_some() {
            if let Ok(v) = request(id, "status") {
                ensure!(v["state"] != "offline", "后台未启动");
                if v["state"] != "starting" && v["state"] != "stopping" {
                    return Ok(v);
                }
            }
            thread::sleep(Duration::from_millis(150))
        }
        bail!("后台尚未就绪")
    }
    if let Some(id) = pid {
        return request(id, verb);
    }
    ensure!(verb == "status", "程序未运行，请先使用 airoute start");
    Ok(json!({"pid":0,"workerPid":0,"state":"stopped","visible":false,"paused":false,"busy":false}))
}
pub fn cli(args: &[String]) -> Result<i32> {
    let words = args.iter().filter(|a| *a != "--json").collect::<Vec<_>>();
    let verb = words
        .first()
        .map(|s| s.to_lowercase())
        .unwrap_or("help".into());
    let v = verb.as_str();
    if matches!(v, "help" | "-h" | "--help") {
        emit("airoute <command> [--json]\nstatus | start | stop | quit | restart\npause | resume | top | full | meter-pause | meter-resume\nshow | hide | traffic");
        return Ok(0);
    }
    let raw = args.iter().any(|a| a == "--json");
    if words.len() != 1 || !(CMDS.contains(&v) || matches!(v, "start" | "restart" | "quit")) {
        let msg = "无效命令，请使用 airoute --help";
        if raw {
            emit(&cli_json(&json!({"error":msg})))
        } else {
            emit(msg)
        }
        return Ok(2);
    }
    let reply = control(v)?;
    if raw {
        emit(&cli_json(&reply))
    } else if reply["pid"] == 0 {
        emit("Clash AI Route 已退出")
    } else {
        emit(&format!(
            "{NAME} v{}  {}  PID {}  后台 {}  流量记录 {}\n{} {}",
            txt(&reply["version"]),
            txt(&reply["state"]),
            reply["pid"],
            reply["workerPid"],
            txt(&reply["meter"]),
            txt(&reply["reason"]),
            txt(&reply["nextStep"])
        ));
    }
    Ok(0)
}
pub fn cores() -> Vec<PathBuf> {
    let mut out = Vec::new();
    let mut dirs = vec![];
    for (id, n) in processes() {
        if let Some(p) = image(id) {
            if matches!(
                n.as_str(),
                "mihomo.exe" | "mihomo-alpha.exe" | "mihomo-smart.exe"
            ) {
                if !out.contains(&p) {
                    out.push(p)
                }
            } else if n.contains("party") {
                if let Some(d) = p.parent() {
                    dirs.push(d.to_owned())
                }
            }
        }
    }
    if !out.is_empty() {
        return out;
    }
    for (k, s) in [
        ("LOCALAPPDATA", r"Programs\Clash Party"),
        ("ProgramFiles", "Clash Party"),
    ] {
        if let Some(v) = env::var_os(k) {
            dirs.push(PathBuf::from(v).join(s))
        }
    }
    dirs.push(PathBuf::from(r"D:\Apps\Clash Party"));
    for d in dirs {
        for key in ["mihomo.exe", "mihomo-alpha.exe", "mihomo-smart.exe"] {
            let p = d.join("resources/sidecar").join(key);
            if p.is_file() && !out.contains(&p) {
                out.push(p)
            }
        }
    }
    out
}
fn engine(args: &[&str]) -> Result<String> {
    let o = hidden(root().join("node.exe"))
        .env("MIHOMO_AI_ROUTE_HOME", home())
        .args(["--engine"])
        .args(args)
        .output()?;
    ensure!(o.status.success(), "请检查当前订阅和内核位置");
    Ok(String::from_utf8(o.stdout)?)
}
pub fn detect() -> Result<V> {
    Ok(serde_json::from_str(&engine(&["detect"])?)?)
}
pub fn prepare() -> Result<i32> {
    if root().join("updates/pending-install.json").exists() && gate("Updater", 0).is_ok() {
        update::launch(true, false)?;
        return Ok(20);
    }
    if home().join("state.json").exists() {
        return Ok(0);
    }
    fs::create_dir_all(home())?;
    if !cfg!(feature = "sandbox")
        && fs::read_dir(home())?.next().is_none()
        && reg_read(PREF, "LoginStartupInitialized").is_none()
        && reg_read(RUN, "MihomoAIRoute").is_none()
    {
        let _ = startup(true);
    }
    let cores = cores();
    if !cfg!(feature = "sandbox") && cores.len() == 1 {
        if let Ok(d) = detect() {
            let g = txt(&d["suggestedGroup"]);
            if !g.is_empty()
                && d["conflict"] != true
                && (d["profileName"] == g || list(&d["groups"]).len() == 1)
                && engine(&["init", &cores[0].to_string_lossy(), g]).is_ok()
            {
                return Ok(10);
            }
        }
    }
    Ok(0)
}
const RUN: &str = r"Software\Microsoft\Windows\CurrentVersion\Run";
const PREF: &str = r"Software\MihomoAIRoute";
fn reg_read(k: &str, n: &str) -> Option<String> {
    unsafe {
        let mut buf = vec![0u16; 32768];
        let mut len = 65536;
        (RegGetValueW(
            HKEY_CURRENT_USER,
            wide(k).as_ptr(),
            wide(n).as_ptr(),
            RRF_RT_ANY,
            null_mut(),
            buf.as_mut_ptr().cast(),
            &mut len,
        ) == 0)
            .then(|| unwide(&buf))
    }
}
fn set(k: &str, n: &str, value: Option<&str>) -> Result<()> {
    unsafe {
        let mut key = null_mut();
        ensure!(
            RegCreateKeyExW(
                HKEY_CURRENT_USER,
                wide(k).as_ptr(),
                0,
                null(),
                0,
                KEY_SET_VALUE,
                null(),
                &mut key,
                null_mut()
            ) == 0,
            "无法打开用户设置"
        );
        let name = wide(n);
        let r = if let Some(s) = value {
            let data = wide(s);
            RegSetValueExW(
                key,
                name.as_ptr(),
                0,
                REG_SZ,
                data.as_ptr().cast(),
                data.len() as u32 * 2,
            )
        } else {
            RegDeleteValueW(key, name.as_ptr())
        };
        RegCloseKey(key);
        ensure!(r == 0, "无法写入用户设置");
        Ok(())
    }
}
fn startup_line() -> String {
    format!("\"{}\" --tray", root().join("MihomoAIRoute.exe").display())
}
pub fn enabled() -> bool {
    reg_read(RUN, "MihomoAIRoute").is_some_and(|v| v.eq_ignore_ascii_case(&startup_line()))
}
pub fn startup(on: bool) -> Result<()> {
    ensure!(!cfg!(feature = "sandbox"), "测试版本不写入登录启动项");
    set(PREF, "LoginStartupInitialized", Some("1"))?;
    if on {
        set(RUN, "MihomoAIRoute", Some(&startup_line()))
    } else if enabled() {
        set(RUN, "MihomoAIRoute", None)
    } else {
        Ok(())
    }
}
pub fn notify(title: &str, body: &str) -> Result<()> {
    use windows::{core::HSTRING, Data::Xml::Dom::XmlDocument, UI::Notifications::*};
    ensure!(!cfg!(feature = "sandbox"));
    let id = "Exfeitu.ClashAIRoute";
    let reg = format!(r"Software\Classes\AppUserModelId\{id}");
    let color = crate::draw::palette();
    let bytes = crate::draw::frame(color, 128);
    let dir = home().join("notification-icons");
    fs::create_dir_all(&dir)?;
    let path = dir.join(format!("{}-{}.png", color, &update::hash(bytes)[..24]));
    if fs::read(&path).ok().as_deref() != Some(bytes) {
        fs::write(&path, bytes)?;
    }
    set(&reg, "DisplayName", Some(NAME))?;
    set(&reg, "IconUri", Some(&path.to_string_lossy()))?;
    let escape = |s: &str| {
        s.replace('&', "&amp;")
            .replace('<', "&lt;")
            .replace('>', "&gt;")
            .replace('"', "&quot;")
    };
    let xml = XmlDocument::new()?;
    xml.LoadXml(&HSTRING::from(format!(r#"<toast><visual><binding template="ToastGeneric"><image placement="appLogoOverride" src="file:///{}"/><text>{}</text><text>{}</text></binding></visual></toast>"#,escape(&path.to_string_lossy().replace('\\',"/")),escape(title),escape(body))))?;
    ToastNotificationManager::CreateToastNotifierWithId(&HSTRING::from(id))?
        .Show(&ToastNotification::CreateToastNotification(&xml)?)?;
    Ok(())
}
