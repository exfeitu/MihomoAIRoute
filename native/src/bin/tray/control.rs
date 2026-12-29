//! 与 0.8.x CLI 保持同一个单字节请求、JSON 行响应协议。
use super::{shell::wide, Event, Sender};
use std::{
    fs::File,
    io::{Read, Write},
    os::windows::io::FromRawHandle,
    ptr::null_mut,
    sync::mpsc,
    thread,
    time::{Duration, Instant},
};
use windows_sys::Win32::{
    Foundation::*,
    Security::{Authorization::*, *},
    Storage::FileSystem::*,
    System::Pipes::*,
};
pub fn listen(tx: Sender<Event>) {
    unsafe {
        let name = wide(&format!(
            r"\\.\pipe\MihomoAIRoute.control.v1.{}",
            std::process::id()
        ));
        let mut sd = null_mut();
        if ConvertStringSecurityDescriptorToSecurityDescriptorW(
            wide("D:P(A;;GA;;;OW)").as_ptr(),
            1,
            &mut sd,
            null_mut(),
        ) == 0
        {
            return;
        }
        let sa = SECURITY_ATTRIBUTES {
            nLength: std::mem::size_of::<SECURITY_ATTRIBUTES>() as u32,
            lpSecurityDescriptor: sd,
            bInheritHandle: 0,
        };
        loop {
            let h = CreateNamedPipeW(
                name.as_ptr(),
                PIPE_ACCESS_DUPLEX | FILE_FLAG_FIRST_PIPE_INSTANCE,
                PIPE_REJECT_REMOTE_CLIENTS,
                1,
                8192,
                1024,
                0,
                &sa,
            );
            if h.is_null() || h == INVALID_HANDLE_VALUE {
                thread::sleep(Duration::from_millis(50));
                continue;
            }
            let mut f = File::from_raw_handle(h);
            if ConnectNamedPipe(h, null_mut()) == 0 && GetLastError() != ERROR_PIPE_CONNECTED {
                continue;
            }
            let t = Instant::now();
            let mut avail = 0;
            while PeekNamedPipe(h, null_mut(), 0, null_mut(), &mut avail, null_mut()) != 0
                && avail == 0
                && t.elapsed() < Duration::from_secs(2)
            {
                thread::sleep(Duration::from_millis(5))
            }
            let mut cmd = [0];
            if avail == 0 || f.read_exact(&mut cmd).is_err() {
                continue;
            }
            let (out, rx) = mpsc::channel();
            if tx.send(Event::Cli(cmd[0], out)).is_err() {
                break;
            }
            if let Ok(reply) = rx.recv_timeout(Duration::from_secs(4)) {
                let _ = writeln!(f, "{reply}");
            }
        }
        LocalFree(sd);
    }
}
