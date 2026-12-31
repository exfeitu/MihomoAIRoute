//! 内核控制只经本机命名管道。探测内核与用户的常驻内核分开管理。
use crate::probe::Isolation;
use anyhow::{anyhow, bail, ensure, Result};
use native_tls::{TlsConnector, TlsStream};
use serde_json::{json, Value};
use std::{
    collections::HashMap,
    env, fs,
    io::{BufRead, BufReader, Read, Write},
    net::{TcpListener, TcpStream},
    os::windows::{io::AsRawHandle, process::CommandExt},
    process::{Command, Stdio},
    sync::{mpsc, Mutex},
    thread,
    time::{Duration, Instant},
};

#[derive(Default)]
pub struct Network {
    tls: Mutex<HashMap<u16, TlsStream<TcpStream>>>,
    probe: Mutex<Option<Isolation>>,
}
pub fn command(exe: impl AsRef<std::ffi::OsStr>) -> Command {
    let mut c = Command::new(exe);
    c.creation_flags(0x08000000)
        .stdin(Stdio::null())
        .stderr(Stdio::null())
        .stdout(Stdio::piped());
    c
}
pub fn capture(mut cmd: Command, timeout: u64) -> Result<Value> {
    let mut child = cmd.stderr(Stdio::piped()).spawn()?;
    fn drain(mut src: impl Read + Send + 'static) -> thread::JoinHandle<String> {
        thread::spawn(move || {
            let mut v = Vec::new();
            let _ = (&mut src).take(10 * 1024 * 1024 + 1).read_to_end(&mut v);
            String::from_utf8_lossy(&v).into_owned()
        })
    }
    let out = drain(child.stdout.take().unwrap());
    let err = drain(child.stderr.take().unwrap());
    let start = Instant::now();
    loop {
        if let Some(status) = child.try_wait()? {
            return Ok(
                json!({"status":status.code(),"stdout":out.join().unwrap_or_default(),"stderr":err.join().unwrap_or_default()}),
            );
        }
        if start.elapsed() > Duration::from_millis(timeout) {
            let _ = child.kill();
            let _ = child.wait();
            bail!("timeout")
        }
        thread::sleep(Duration::from_millis(20));
    }
}
// 多个探测同时连接时，内核可能来不及创建下一个管道实例。
// 只重试尚未连接的打开操作，不能重放已经写出的配置请求。
fn open_pipe_with_retry<T>(mut open: impl FnMut() -> std::io::Result<T>) -> std::io::Result<T> {
    let busy = windows_sys::Win32::Foundation::ERROR_PIPE_BUSY as i32;
    for delay in [5, 10, 20, 40, 80, 160, 160, 160] {
        match open() {
            Err(e) if e.raw_os_error() == Some(busy) => thread::sleep(Duration::from_millis(delay)),
            result => return result,
        }
    }
    open()
}

#[cfg(test)]
mod pipe_tests {
    use super::open_pipe_with_retry;
    use std::io::Error;
    use windows_sys::Win32::Foundation::{ERROR_ACCESS_DENIED, ERROR_PIPE_BUSY};

    #[test]
    fn transient_busy_recovers() {
        let mut attempts = 0;
        let result = open_pipe_with_retry(|| {
            attempts += 1;
            if attempts < 3 {
                Err(Error::from_raw_os_error(ERROR_PIPE_BUSY as i32))
            } else {
                Ok(42)
            }
        });
        assert_eq!(result.unwrap(), 42);
        assert_eq!(attempts, 3);
    }

    #[test]
    fn permanent_errors_are_bounded() {
        for (code, expected) in [(ERROR_ACCESS_DENIED, 1), (ERROR_PIPE_BUSY, 9)] {
            let mut attempts = 0;
            let err = open_pipe_with_retry(|| {
                attempts += 1;
                Err::<(), _>(Error::from_raw_os_error(code as i32))
            })
            .unwrap_err();
            assert_eq!(err.raw_os_error(), Some(code as i32));
            assert_eq!(attempts, expected);
        }
    }
}

fn request(a: &Value) -> Result<Value> {
    let pipe = a[0].as_str().unwrap_or("");
    let uri = a[1].as_str().unwrap_or("");
    ensure!(
        pipe.to_ascii_lowercase()
            .starts_with(r"\\.\pipe\mihomoparty\mihomo-")
            && !pipe.contains("..")
    );
    let (verb, data) = if a[2].is_null() {
        ensure!(matches!(
            uri,
            "/connections" | "/rules" | "/configs" | "/proxies"
        ));
        ("GET", String::new())
    } else {
        ensure!(uri == "/configs?force=false");
        ("PUT", a[2].to_string())
    };
    let mut f = open_pipe_with_retry(|| fs::OpenOptions::new().read(true).write(true).open(pipe))?;
    write!(f,"{verb} {uri} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: {}\r\n\r\n{data}",data.len())?;
    let mut reader = BufReader::new(f.take(64 * 1024 * 1024));
    let line = |r: &mut BufReader<_>| -> Result<String> {
        let mut s = String::new();
        ensure!(r.read_line(&mut s)? > 0);
        Ok(s.trim().into())
    };
    let status = line(&mut reader)?;
    ensure!(status.starts_with("HTTP/1.1 2") || status.starts_with("HTTP/1.0 2"));
    let mut chunked = false;
    let mut size = None;
    loop {
        let h = line(&mut reader)?.to_ascii_lowercase();
        if h.is_empty() {
            break;
        }
        if h == "transfer-encoding: chunked" {
            chunked = true
        }
        if let Some(s) = h.strip_prefix("content-length:") {
            size = Some(s.trim().parse::<u64>()?)
        }
    }
    let mut body = Vec::new();
    if chunked {
        loop {
            let chunk = line(&mut reader)?;
            let n = u64::from_str_radix(chunk.split(';').next().unwrap(), 16)?;
            if n == 0 {
                break;
            }
            ensure!((&mut reader).take(n).read_to_end(&mut body)? as u64 == n);
            ensure!(line(&mut reader)?.is_empty());
        }
    } else if let Some(n) = size {
        ensure!(reader.take(n).read_to_end(&mut body)? as u64 == n)
    } else if !status.contains(" 204 ") {
        reader.read_to_end(&mut body)?;
    }
    Ok(Value::String(String::from_utf8(body)?))
}
fn bounded<T: Send + 'static>(job: impl FnOnce() -> Result<T> + Send + 'static) -> Result<T> {
    let (tx, rx) = mpsc::channel();
    let worker = thread::spawn(move || {
        let _ = tx.send(job());
    });
    match rx.recv_timeout(Duration::from_secs(8)) {
        Ok(r) => r,
        Err(_) => {
            unsafe {
                windows_sys::Win32::System::IO::CancelSynchronousIo(worker.as_raw_handle());
            }
            bail!("timeout")
        }
    }
}

fn tunnel(port: u16, name: &str) -> Result<TcpStream> {
    ensure!(name
        .bytes()
        .all(|c| c.is_ascii_alphanumeric() || b".-".contains(&c)));
    let timeout = Duration::from_secs(8);
    let mut s = TcpStream::connect_timeout(&([127, 0, 0, 1], port).into(), timeout)?;
    s.set_read_timeout(Some(timeout))?;
    s.set_write_timeout(Some(timeout))?;
    write!(s, "CONNECT {name}:443 HTTP/1.1\r\nHost: {name}:443\r\n\r\n")?;
    let mut response = Vec::new();
    while !response.ends_with(b"\r\n\r\n") {
        ensure!(response.len() < 8192);
        let mut b = [0];
        s.read_exact(&mut b)?;
        response.push(b[0]);
    }
    ensure!(response.starts_with(b"HTTP/1.1 200") || response.starts_with(b"HTTP/1.0 200"));
    Ok(s)
}

// Schannel 会包装底层 I/O 错误。在读取握手数据时记录真正的套接字超时，
// 避免把证书拒绝、代理鉴权或连接被重置当成接口持续超时。
struct HandshakeSocket {
    stream: TcpStream,
    timeout: bool,
}
impl Read for HandshakeSocket {
    fn read(&mut self, buf: &mut [u8]) -> std::io::Result<usize> {
        let r = self.stream.read(buf);
        if let Err(e) = &r {
            self.timeout = matches!(
                e.kind(),
                std::io::ErrorKind::TimedOut | std::io::ErrorKind::WouldBlock
            );
        }
        r
    }
}
impl Write for HandshakeSocket {
    fn write(&mut self, b: &[u8]) -> std::io::Result<usize> {
        self.stream.write(b)
    }
    fn flush(&mut self) -> std::io::Result<()> {
        self.stream.flush()
    }
}
fn probe_tls(port: u16, name: &str) -> Result<Value> {
    let mut socket = HandshakeSocket {
        stream: tunnel(port, name)?,
        timeout: false,
    };
    let ok = TlsConnector::new()?.connect(name, &mut socket).is_ok();
    Ok(json!({"ok":ok,"timeout":!ok && socket.timeout}))
}

impl Network {
    pub fn sync(&self, op: &str, a: &Value) -> Result<Value> {
        match op {
            "ports" => {
                let sockets = (0..a[0].as_u64().unwrap_or(0))
                    .map(|_| TcpListener::bind(("127.0.0.1", 0)))
                    .collect::<std::io::Result<Vec<_>>>()?;
                return Ok(json!(sockets
                    .iter()
                    .map(|s| s.local_addr().unwrap().port())
                    .collect::<Vec<_>>()));
            }
            "release_tls" => {
                self.tls
                    .lock()
                    .unwrap()
                    .remove(&(a[0].as_u64().unwrap_or(0) as u16));
            }
            "validate" => {
                ensure!(a[1][0] == "-t");
                let mut c = command(a[0].as_str().unwrap_or(""));
                for x in a[1].as_array().unwrap() {
                    c.arg(x.as_str().unwrap_or(""));
                }
                return capture(c, a[2].as_u64().unwrap_or(30000));
            }
            "stop_isolation" => {
                self.probe.lock().unwrap().take();
            }
            _ => bail!("operation"),
        }
        Ok(Value::Null)
    }
    pub fn task(&self, op: &str, a: &Value) -> Result<Value> {
        let port = a[0].as_u64().unwrap_or(0) as u16;
        let name = a[1].as_str().unwrap_or("");
        match op {
            "request" => {
                let a = a.clone();
                bounded(move || request(&a)).map_err(|_| anyhow!("pipe"))
            }
            "resolve" => crate::ports::resolve(&a[0]),
            "tls" => {
                let s = tunnel(port, name)?;
                let local = s.local_addr()?.port();
                let tls = TlsConnector::new()?.connect(name, s)?;
                self.tls.lock().unwrap().insert(local, tls);
                Ok(json!(local))
            }
            "guard" => {
                let mut child = command(env::current_exe()?)
                    .arg("--guard")
                    .arg(std::process::id().to_string())
                    .arg(a[0].as_str().unwrap_or(""))
                    .spawn()?;
                let out = child.stdout.take().unwrap();
                bounded(move || {
                    let mut l = String::new();
                    BufReader::new(out).read_line(&mut l)?;
                    ensure!(l.trim() == "ready");
                    Ok(())
                })
                .map_err(|_| anyhow!("localWatch"))?;
                Ok(json!(child.id()))
            }
            "isolate" => {
                let iso = Isolation::start(a).map_err(|_| anyhow!("isolation"))?;
                *self.probe.lock().unwrap() = Some(iso);
                Ok(Value::Null)
            }
            "probe" | "probe_tls" => {
                let check = || {
                    self.probe
                        .lock()
                        .unwrap()
                        .as_mut()
                        .ok_or_else(|| anyhow!("trace"))?
                        .count(a)
                };
                let start = check()?;
                if op == "probe_tls" {
                    let host = a[2]
                        .as_str()
                        .unwrap_or("")
                        .trim_start_matches("https://")
                        .trim_end_matches('/');
                    let result = probe_tls(port, host).unwrap_or_else(|_| json!({"ok":false}));
                    thread::sleep(Duration::from_millis(60));
                    if check()? <= start {
                        return Ok(json!({"ok":false}));
                    }
                    return Ok(result);
                }
                let r =
                    crate::probe::fetch(port, a[2].as_str().unwrap_or("")).unwrap_or(Value::Null);
                if !r.is_null() {
                    thread::sleep(Duration::from_millis(60));
                    ensure!(check()? > start, "trace")
                }
                Ok(r)
            }
            _ => bail!("operation"),
        }
    }
}
