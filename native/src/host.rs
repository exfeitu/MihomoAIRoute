//! Rust 与内置策略的同步边界。实际配置的文件名、绑定 ID 和备份格式保持不变。
use crate::{ledger::Ledger, net::Network};
use anyhow::{anyhow, bail, Result};
use serde_json::{json, Value};
use sha2::{Digest, Sha256};
use std::{
    env, fs,
    io::Write,
    path::{Path, PathBuf},
    process,
    sync::Arc,
    time::UNIX_EPOCH,
};
use windows_sys::Win32::{Foundation::*, System::Threading::*};

pub struct Host {
    pub info: Value,
    pub net: Arc<Network>,
    pub db: Ledger,
}

pub fn alive(pid: u32) -> bool {
    if pid == 0 {
        return false;
    }
    unsafe {
        let h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if h.is_null() {
            return GetLastError() != ERROR_INVALID_PARAMETER;
        }
        let mut code = 0;
        let active = GetExitCodeProcess(h, &mut code) == 0 || code == 259;
        CloseHandle(h);
        active
    }
}

pub fn id() -> Result<String> {
    let mut b = [0u8; 16];
    if unsafe {
        windows_sys::Win32::Security::Cryptography::BCryptGenRandom(
            std::ptr::null_mut(),
            b.as_mut_ptr(),
            16,
            2,
        )
    } != 0
    {
        bail!("entropy")
    }
    b[6] = b[6] & 15 | 64;
    b[8] = b[8] & 63 | 128;
    let n = u128::from_be_bytes(b);
    let s = format!("{n:032x}");
    Ok(format!(
        "{}-{}-{}-{}-{}",
        &s[..8],
        &s[8..12],
        &s[12..16],
        &s[16..20],
        &s[20..]
    ))
}
fn bytes(data: &Value) -> Result<Vec<u8>> {
    if let Some(s) = data.as_str() {
        Ok(s.as_bytes().to_owned())
    } else {
        Ok(data["binary"]
            .as_str()
            .ok_or_else(|| anyhow!("bytes"))?
            .as_bytes()
            .chunks_exact(2)
            .map(|pair| Ok(u8::from_str_radix(std::str::from_utf8(pair)?, 16)?))
            .collect::<Result<Vec<_>>>()?)
    }
}
pub fn reply(res: Result<Value>) -> String {
    match res {
        Ok(value) => json!({"value":value}).to_string(),
        Err(e) => {
            // 不将订阅、路径、系统错误和原始响应回传给窗口或命令行。
            let code = match e.to_string().as_str() {
                "trace" => "trace",
                "isolation" => "isolation",
                "localExit" => "localExit",
                "pipe" => "pipe",
                "localWatch" => "localWatch",
                _ => match e.downcast_ref::<std::io::Error>().map(|e| e.kind()) {
                    Some(std::io::ErrorKind::NotFound) => "ENOENT",
                    Some(std::io::ErrorKind::AlreadyExists) => "EEXIST",
                    _ => "runtime",
                },
            };
            json!({"error":code}).to_string()
        }
    }
}
impl Host {
    pub fn call(&mut self, op: &str, raw: &str) -> Result<Value> {
        let a: Value = serde_json::from_str(raw)?;
        let first = a[0].as_str().unwrap_or("");
        let p = Path::new(first);
        let dest = Path::new(a[1].as_str().unwrap_or(""));
        let pid = a[0].as_u64().unwrap_or(0) as u32;
        match op {
            "env" => return Ok(self.info.clone()),
            "alive" => return Ok(json!(alive(pid))),
            "uuid" => return Ok(json!(id()?)),
            "join" => {
                let mut out = PathBuf::new();
                for part in a.as_array().unwrap() {
                    out.push(part.as_str().ok_or_else(|| anyhow!("path"))?)
                }
                return Ok(json!(out));
            }
            "absolute" => return Ok(json!(std::path::absolute(p)?)),
            "parent" => return Ok(json!(p.parent())),
            "basename" => return Ok(json!(p.file_name().and_then(|v| v.to_str()))),
            "is_absolute" => return Ok(json!(p.is_absolute())),
            "exists" => return Ok(json!(p.try_exists()?)),
            "text" => return Ok(json!(fs::read_to_string(p)?)),
            "bytes" => {
                return Ok(json!(fs::read(p)?
                    .iter()
                    .map(|b| format!("{b:02x}"))
                    .collect::<String>()))
            }
            "sha256" => return Ok(json!(format!("{:x}", Sha256::digest(bytes(&a[0])?)))),
            "file_digest" => {
                let mut hash = Sha256::new();
                std::io::copy(&mut fs::File::open(p)?, &mut hash)?;
                return Ok(json!(format!("{:x}", hash.finalize())));
            }
            "list" => {
                let names: Vec<String> = fs::read_dir(p)?
                    .map(|x| x.map(|e| e.file_name().to_string_lossy().into_owned()))
                    .collect::<std::io::Result<_>>()?;
                return Ok(json!(names));
            }
            "modified" => {
                return Ok(json!(
                    fs::metadata(p)?
                        .modified()?
                        .duration_since(UNIX_EPOCH)?
                        .as_secs_f64()
                        * 1000.0
                ))
            }
            "directory" => return Ok(json!(fs::symlink_metadata(p)?.is_dir())),
            "mkdir" => fs::create_dir_all(p)?,
            "tempdir" => {
                let name = id()?.replace('-', "");
                let dir = format!("{}{}", first, &name[..6]);
                fs::create_dir(&dir)?;
                return Ok(json!(dir));
            }
            "rename" => fs::rename(p, dest)?,
            "copy" => {
                if a[2] == true {
                    let mut src = fs::File::open(p)?;
                    let mut out = fs::File::create_new(dest)?;
                    std::io::copy(&mut src, &mut out)?;
                } else {
                    fs::copy(p, dest)?;
                }
            }
            "write" => {
                let data = bytes(&a[1])?;
                let mut f = if a[2] == true {
                    fs::File::create_new(p)?
                } else {
                    fs::File::create(p)?
                };
                f.write_all(&data)?;
            }
            "unlink" => fs::remove_file(p)?,
            "remove" => {
                let r = if a[1] == true {
                    // 递归操作限于由本程序创建的临时目录。
                    let leaf = p.file_name().and_then(|n| n.to_str()).unwrap_or("");
                    if !["legacy-mig-", "backup-", "games-", "check-", "probe-"]
                        .iter()
                        .any(|pre| leaf.starts_with(pre))
                    {
                        bail!("directory")
                    }
                    fs::remove_dir_all(p)
                } else {
                    fs::remove_file(p)
                };
                if let Err(e) = r {
                    if a[2] != true || e.kind() != std::io::ErrorKind::NotFound {
                        return Err(e.into());
                    }
                }
            }
            "open" | "close" | "run" | "exec" | "get" | "all" | "cursor" | "fetch"
            | "end_cursor" => return self.db.call(op, &a),
            _ => return self.net.sync(op, &a),
        }
        Ok(Value::Null)
    }
}
pub fn info(args: &[String], parent: u32) -> Result<Value> {
    let root = env::current_exe()?.parent().unwrap().to_owned();
    let mut vars = json!({});
    for key in [
        "APPDATA",
        "LOCALAPPDATA",
        "USERNAME",
        "MIHOMO_AI_ROUTE_HOME",
        "AIROUTE_RESTORE_PAUSE",
        "AIROUTE_RESTORE_METER_PAUSE",
        "SystemRoot",
    ] {
        if let Ok(v) = env::var(key) {
            vars[key] = json!(v);
        }
    }
    let mut argv = vec![
        String::from("route-host"),
        root.join("engine.cjs").display().to_string(),
    ];
    argv.extend_from_slice(args);
    Ok(
        json!({"pid":process::id(),"parent":parent,"argv":argv,"env":vars,"debug":cfg!(debug_assertions)}),
    )
}
