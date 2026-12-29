//! airoute.exe 兼容原 CLI，同一个二进制也负责按需打开窗口和独立更新器。
//! 凡会替换安装文件的操作，必须在安装目录外的更新助手进程中完成。
mod app;
mod dashboard;
mod draw;
mod sheets;
mod system;
mod traffic;
mod update;
mod window;
use anyhow::{anyhow, bail, ensure, Result};
use serde_json::{json, Value as V};
use std::{
    env, fs,
    io::{BufRead, BufReader, Write},
    os::windows::process::CommandExt,
    path::{Path, PathBuf},
    process::{Command, Stdio},
    sync::OnceLock,
    thread,
    time::{Duration, Instant},
};
use windows_sys::Win32::{Foundation::*, UI::WindowsAndMessaging::*};
const NAME: &str = "Clash AI Route";
const VERSION: &str = env!("CARGO_PKG_VERSION");
static ROOT: OnceLock<PathBuf> = OnceLock::new();
fn root() -> &'static Path {
    ROOT.get().unwrap()
}
fn home() -> PathBuf {
    root().join("data")
}
fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain([0]).collect()
}
fn unwide(s: &[u16]) -> String {
    String::from_utf16_lossy(s.split(|v| *v == 0).next().unwrap_or_default())
}
fn txt(v: &V) -> &str {
    v.as_str().unwrap_or("")
}
fn num(v: &V) -> i64 {
    v.as_i64()
        .unwrap_or_else(|| v.as_f64().unwrap_or(0.) as i64)
}
fn list(v: &V) -> &[V] {
    v.as_array().map(Vec::as_slice).unwrap_or_default()
}
fn hidden(exe: impl AsRef<std::ffi::OsStr>) -> Command {
    let mut c = Command::new(exe);
    c.creation_flags(0x08000000)
        .stdin(Stdio::null())
        .current_dir(root());
    c
}
// 后台的管道使用 UTF-8。外部命令的 JSON 还要兼容 Windows PowerShell 重定向时的本机代码页。
fn cli_json(v: &V) -> String {
    use std::fmt::Write;
    let mut out = String::new();
    for unit in v.to_string().encode_utf16() {
        if unit < 128 {
            out.push(unit as u8 as char);
        } else {
            write!(out, "\\u{unit:04x}").unwrap();
        }
    }
    out
}
fn emit(s: &str) {
    let mut w = std::io::stdout().lock();
    let _ = writeln!(w, "{s}");
    let _ = w.flush();
}
fn licenses() {
    emit(include_str!("../../../../LICENSE"));
    emit(include_str!("../../../../node_modules/flag-icons/LICENSE"));
    emit(include_str!("../../../../dist/node-LICENSE.txt"));
}
fn run(args: &[String]) -> Result<i32> {
    let exe = env::current_exe()?;
    let folder = exe.parent().unwrap();
    let helper = exe
        .file_name()
        .unwrap()
        .to_string_lossy()
        .eq_ignore_ascii_case("MihomoUpdate.exe");
    let embedded = helper && args.iter().any(|a| a == "--embedded");
    let install = if embedded {
        let parent = folder.parent().ok_or_else(|| anyhow!("更新目录错误"))?;
        ensure!(
            parent.ends_with("updates")
                && folder
                    .file_name()
                    .unwrap()
                    .to_string_lossy()
                    .starts_with("helper-"),
            "更新助手目录错误"
        );
        parent.parent().unwrap()
    } else {
        folder
    };
    ROOT.set(install.to_owned()).unwrap();
    unsafe {
        windows_sys::Win32::UI::HiDpi::SetProcessDpiAwarenessContext(
            windows_sys::Win32::UI::HiDpi::DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2,
        );
    }
    if helper {
        return update::entry(args, embedded);
    }
    if args.len() == 1 {
        match args[0].as_str() {
            "--panel" => {
                window::run(false, false)?;
                return Ok(0);
            }
            "--prepare" => return system::prepare(),
            "--license" => {
                licenses();
                return Ok(0);
            }
            _ => {}
        }
    }
    system::cli(args)
}
fn main() {
    // 不能让长驻进程继承调用者的重定向管道，否则命令返回后 PowerShell 仍等不到 EOF。
    unsafe {
        use windows_sys::Win32::System::Console::*;
        for which in [STD_INPUT_HANDLE, STD_OUTPUT_HANDLE, STD_ERROR_HANDLE] {
            let h = GetStdHandle(which);
            if !h.is_null() && h != INVALID_HANDLE_VALUE {
                SetHandleInformation(h, HANDLE_FLAG_INHERIT, 0);
            }
        }
    }
    let args = env::args().skip(1).collect::<Vec<_>>();
    let code = run(&args).unwrap_or_else(|e| {
        if args
            .iter()
            .any(|a| matches!(a.as_str(), "--json" | "--check" | "--install"))
        {
            emit(&cli_json(&json!({"error":e.to_string()})))
        } else {
            eprintln!("{e}")
        }
        1
    });
    std::process::exit(code)
}

#[cfg(test)]
mod tests;
