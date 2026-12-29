//! 只解析本次请求涉及的端口，避免常驻 .NET 进程。
use anyhow::Result;
use serde_json::{json, Value};
use std::collections::HashMap;
use windows_sys::Win32::{Foundation::*, NetworkManagement::IpHelper::*, System::Threading::*};
fn image(pid: u32) -> Option<String> {
    unsafe {
        let h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if h.is_null() {
            return None;
        }
        let mut buf = vec![0u16; 32768];
        let mut len = buf.len() as u32;
        let ok = QueryFullProcessImageNameW(h, 0, buf.as_mut_ptr(), &mut len);
        CloseHandle(h);
        (ok != 0).then(|| String::from_utf16_lossy(&buf[..len as usize]))
    }
}
pub fn resolve(p: &Value) -> Result<Value> {
    let mut result = json!({"tcp":{},"udp":{}});
    let mut cache = HashMap::new();
    for (kind, af, size, local, remote, pid) in [
        ("tcp", 2, 6, 2, 4, 5),
        ("tcp", 23, 14, 5, 11, 13),
        ("udp", 2, 3, 1, 0, 2),
        ("udp", 23, 7, 5, 0, 6),
    ] {
        let Some(wanted) = p[kind].as_array().filter(|a| !a.is_empty()) else {
            continue;
        };
        let get = |ptr, n| unsafe {
            if kind == "tcp" {
                GetExtendedTcpTable(ptr, n, 0, af, 5, 0)
            } else {
                GetExtendedUdpTable(ptr, n, 0, af, 1, 0)
            }
        };
        let mut n = 0;
        get(std::ptr::null_mut(), &mut n);
        let mut buf = vec![0u32; n as usize / 4 + 1024];
        n = (buf.len() * 4) as u32;
        if get(buf.as_mut_ptr().cast(), &mut n) != 0 {
            continue;
        }
        for row in buf[1..].chunks_exact(size).take(buf[0] as usize) {
            let src = u16::from_be(row[local] as u16);
            let dst = u16::from_be(row[remote] as u16);
            let key = if kind == "tcp" {
                if !wanted.iter().any(|w| w[0] == src && w[1] == dst) {
                    continue;
                }
                format!("{src}:{dst}")
            } else {
                if !wanted.iter().any(|w| *w == src) {
                    continue;
                }
                src.to_string()
            };
            if let Some(path) = cache.entry(row[pid]).or_insert_with(|| image(row[pid])) {
                result[kind][key] = json!(path)
            }
        }
    }
    Ok(result)
}
