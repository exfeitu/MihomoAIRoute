use crate::net::{capture, command};
use anyhow::{anyhow, bail, ensure, Result};
use serde_json::{json, Value};
use std::{
    collections::{HashMap, HashSet},
    env, fs,
    io::{BufRead, BufReader},
    os::windows::io::AsRawHandle,
    path::PathBuf,
    process::Child,
    sync::{Arc, Mutex},
    thread,
    time::Duration,
};
use windows_sys::Win32::{Foundation::CloseHandle, System::JobObjects::*};

#[derive(Default)]
struct Trace {
    failed: bool,
    ready: HashSet<u16>,
    hits: HashMap<String, u64>,
}
impl Trace {
    fn record(&mut self, l: &str) {
        if l.contains("failed to listen")
            || l.contains("address already in use")
            || l.contains("bind: ")
        {
            self.failed = true
        }
        if l.contains("proxy listening") {
            if let Some((_, s)) = l.split_once("127.0.0.1:") {
                if let Ok(p) = s
                    .split(|c: char| !c.is_ascii_digit())
                    .next()
                    .unwrap_or("")
                    .parse()
                {
                    self.ready.insert(p);
                }
            }
        }
        if let Some((left, right)) = l.split_once(":443") {
            if let Some((_, s)) = right.split_once("using probe") {
                let host = left
                    .rsplit(|c: char| !(c.is_ascii_alphanumeric() || c == '.' || c == '-'))
                    .next()
                    .unwrap_or("");
                let tag = s.split(|c: char| !c.is_ascii_digit()).next().unwrap_or("");
                *self.hits.entry(format!("probe{tag}/{host}")).or_default() += 1;
            }
        }
    }
}
// 任务对象只绑定新建的临时内核。宿主意外退出时 Windows 也会回收它。
pub struct Isolation {
    dir: PathBuf,
    child: Option<Child>,
    job: usize,
    trace: Arc<Mutex<Trace>>,
    ports: Vec<u16>,
}
impl Drop for Isolation {
    fn drop(&mut self) {
        if let Some(c) = self.child.as_mut() {
            let _ = c.kill();
            let _ = c.wait();
        }
        if self.job != 0 {
            unsafe {
                CloseHandle(self.job as _);
            }
        }
        let _ = fs::remove_dir_all(&self.dir);
    }
}
impl Isolation {
    pub fn start(a: &Value) -> Result<Self> {
        let dir = env::var_os("MIHOMO_AI_ROUTE_HOME")
            .map(PathBuf::from)
            .unwrap_or(env::current_exe()?.parent().unwrap().join("data"))
            .join(format!("probe-{}", crate::host::id()?));
        let ports = serde_json::from_value(a[2].clone())?;
        fs::create_dir(&dir)?;
        let mut iso = Self {
            dir,
            child: None,
            job: 0,
            trace: Default::default(),
            ports,
        };
        let file = iso.dir.join("config.yaml");
        fs::write(&file, a[1].as_str().unwrap_or(""))?;
        iso.child = Some(
            command(a[0].as_str().unwrap_or(""))
                .arg("-d")
                .arg(&iso.dir)
                .arg("-f")
                .arg(&file)
                .spawn()?,
        );
        let child = iso.child.as_mut().unwrap();
        unsafe {
            let h = CreateJobObjectW(std::ptr::null(), std::ptr::null());
            ensure!(!h.is_null());
            iso.job = h as usize;
            let mut limits: JOBOBJECT_EXTENDED_LIMIT_INFORMATION = std::mem::zeroed();
            limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            ensure!(
                SetInformationJobObject(
                    h,
                    JobObjectExtendedLimitInformation,
                    &limits as *const _ as _,
                    std::mem::size_of_val(&limits) as u32
                ) != 0
            );
            ensure!(AssignProcessToJobObject(h, child.as_raw_handle()) != 0);
        }
        let trace = iso.trace.clone();
        let logs = BufReader::new(child.stdout.take().unwrap());
        thread::spawn(move || {
            for l in logs.lines().map_while(Result::ok) {
                trace.lock().unwrap().record(&l.to_ascii_lowercase())
            }
        });
        for _ in 0..120 {
            ensure!(child.try_wait()?.is_none());
            let ready = {
                let t = iso.trace.lock().unwrap();
                ensure!(!t.failed);
                iso.ports.iter().all(|p| t.ready.contains(p))
            };
            if ready {
                fs::remove_file(file)?;
                // 端口日志早于 provider 初始化完成，给新进程留出启动缓冲。
                thread::sleep(Duration::from_millis(500));
                ensure!(child.try_wait()?.is_none());
                return Ok(iso);
            }
            thread::sleep(Duration::from_millis(100));
        }
        bail!("isolation")
    }
    pub fn count(&mut self, a: &Value) -> Result<u64> {
        let tag = a[1].as_str().unwrap_or("");
        let index = tag
            .strip_prefix("probe")
            .ok_or_else(|| anyhow!("trace"))?
            .parse::<usize>()?;
        let host = a[2]
            .as_str()
            .unwrap_or("")
            .strip_prefix("https://")
            .and_then(|s| s.split('/').next())
            .ok_or_else(|| anyhow!("trace"))?;
        let trace = self.trace.lock().unwrap();
        ensure!(
            !trace.failed
                && self.ports.get(index).is_some_and(|p| a[0] == *p)
                && self.child.as_mut().unwrap().try_wait()?.is_none(),
            "trace"
        );
        Ok(*trace.hits.get(&format!("{tag}/{host}")).unwrap_or(&0))
    }
}
pub fn fetch(port: u16, url: &str) -> Result<Value> {
    let mut cmd =
        command(PathBuf::from(env::var_os("SystemRoot").unwrap()).join("System32/curl.exe"));
    cmd.args(["-q","--proxy",&format!("http://127.0.0.1:{port}"),"--noproxy","none","--proto","=https","--proto-redir","=https","--max-redirs","5","--location","--max-time","12","--connect-timeout","5","--compressed","--silent","--cookie","","--user-agent","Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/144.0.0.0 Safari/537.36","--write-out","\n%{http_code} %{time_total} %{url_effective}",url]);
    let r = capture(cmd, 15000)?;
    ensure!(r["status"] == 0);
    let (body, tail) = r["stdout"]
        .as_str()
        .unwrap_or("")
        .rsplit_once('\n')
        .ok_or_else(|| anyhow!("curl"))?;
    let v: Vec<_> = tail.split_whitespace().collect();
    ensure!(v.len() == 3);
    Ok(
        json!({"url":v[2],"body":body,"ms":(v[1].parse::<f64>()?*1000.).round(),"code":v[0].parse::<u16>()?}),
    )
}
