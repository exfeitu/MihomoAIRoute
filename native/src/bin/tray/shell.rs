//! Win32 消息循环仅负责图标和用户输入，耗时操作交给控制线程。
use super::{Event, Sender, ROOT};
use std::{
    cell::RefCell,
    fs,
    mem::{size_of, zeroed},
    ptr::null_mut,
    sync::OnceLock,
};
use windows_sys::Win32::{
    Foundation::*,
    System::LibraryLoader::GetModuleHandleW,
    UI::{Shell::*, WindowsAndMessaging::*},
};
pub fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain([0]).collect()
}
pub static EVENTS: OnceLock<Sender<Event>> = OnceLock::new();
static RECREATE: OnceLock<u32> = OnceLock::new();
const CALLBACK: u32 = WM_APP + 1;
pub const REFRESH: u32 = WM_APP + 2;
pub const TOOLTIP: u32 = WM_APP + 3;
pub static TIP: std::sync::Mutex<String> = std::sync::Mutex::new(String::new());
thread_local! {static ICON:RefCell<NOTIFYICONDATAW>=RefCell::new(unsafe{zeroed()});}
// 双击后 Windows 还会发送一次抬键。直接消费它，避免两个定时器同时到期又弹出菜单。
thread_local! {static DOUBLE_CLICK:std::cell::Cell<bool>=const{std::cell::Cell::new(false)};}
unsafe fn image() -> HICON {
    let color =
        fs::read_to_string(ROOT.get().unwrap().join("data/icon-color.txt")).unwrap_or_default();
    macro_rules! frame {
        ($id:literal) => {
            include_bytes!(concat!("../../../../build/icons/", $id, ".ico"))
        };
    }
    let ico: &[u8] = match color.trim() {
        "clay" => frame!("clay"),
        "cream" => frame!("cream"),
        "sky" => frame!("sky"),
        "night" => frame!("night"),
        "mint" => frame!("mint"),
        "rose" => frame!("rose"),
        "lilac" => frame!("lilac"),
        _ => include_bytes!("../../../../build/tray.ico"),
    };
    let px = GetSystemMetrics(SM_CXSMICON);
    let entry = ico[6..]
        .chunks_exact(16)
        .take(u16::from_le_bytes([ico[4], ico[5]]) as usize)
        .min_by_key(|e| ((if e[0] == 0 { 256 } else { e[0] as i32 }) - px).abs())
        .unwrap();
    let len = u32::from_le_bytes(entry[8..12].try_into().unwrap());
    let offset = u32::from_le_bytes(entry[12..].try_into().unwrap()) as usize;
    CreateIconFromResourceEx(ico[offset..].as_ptr(), len, 1, 0x30000, px, px, 0)
}
unsafe fn update(hwnd: HWND, add: bool, refresh: bool) {
    ICON.with(|cell| {
        let mut d = cell.borrow_mut();
        let old = d.hIcon;
        if refresh {
            d.hIcon = image();
        }
        d.cbSize = size_of::<NOTIFYICONDATAW>() as u32;
        d.hWnd = hwnd;
        d.uID = 1;
        d.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        d.uCallbackMessage = CALLBACK;
        let tip = TIP.lock().unwrap();
        let mut buf = [0u16; 128];
        for (a, b) in buf[..127].iter_mut().zip(tip.encode_utf16()) {
            *a = b
        }
        d.szTip = buf;
        Shell_NotifyIconW(if add { NIM_ADD } else { NIM_MODIFY }, &*d);
        if refresh && !old.is_null() {
            DestroyIcon(old);
        }
    });
}
unsafe extern "system" fn handler(hwnd: HWND, msg: u32, w: usize, l: isize) -> isize {
    let event = |s| {
        let _ = EVENTS.get().unwrap().send(Event::Action(s));
    };
    let menu = || {
        let mut p = POINT::default();
        GetCursorPos(&mut p);
        let _ = EVENTS.get().unwrap().send(Event::Menu(p.x, p.y));
    };
    match msg {
        CALLBACK => match l as u32 {
            WM_LBUTTONDOWN => DOUBLE_CLICK.set(false),
            WM_LBUTTONUP => {
                if !DOUBLE_CLICK.replace(false) {
                    SetTimer(hwnd, 1, GetDoubleClickTime(), None);
                }
            }
            WM_LBUTTONDBLCLK => {
                KillTimer(hwnd, 1);
                DOUBLE_CLICK.set(true);
                event("show")
            }
            WM_RBUTTONUP => {
                KillTimer(hwnd, 1);
                menu()
            }
            _ => {}
        },
        WM_TIMER => {
            KillTimer(hwnd, w);
            if w == 1 && !DOUBLE_CLICK.get() {
                menu()
            }
        }
        REFRESH | WM_DISPLAYCHANGE | WM_DPICHANGED => update(hwnd, false, true),
        TOOLTIP => update(hwnd, false, false),
        WM_CLOSE => event("quit"),
        WM_ENDSESSION if w != 0 => event("quit"),
        WM_APP => {
            ICON.with(|cell| {
                let d = cell.borrow();
                Shell_NotifyIconW(NIM_DELETE, &*d);
                DestroyIcon(d.hIcon);
            });
            DestroyWindow(hwnd);
            PostQuitMessage(0);
        }
        m if Some(&m) == RECREATE.get() => update(hwnd, true, true),
        _ => return DefWindowProcW(hwnd, msg, w, l),
    }
    0
}
pub unsafe fn create() -> HWND {
    let class = wide("ClashAIRoute.Notification");
    let h = GetModuleHandleW(null_mut());
    let wc = WNDCLASSW {
        lpfnWndProc: Some(handler),
        hInstance: h,
        lpszClassName: class.as_ptr(),
        ..zeroed()
    };
    RegisterClassW(&wc);
    let _ = RECREATE.set(RegisterWindowMessageW(wide("TaskbarCreated").as_ptr()));
    let hwnd = CreateWindowExW(
        0,
        class.as_ptr(),
        class.as_ptr(),
        0,
        0,
        0,
        0,
        0,
        null_mut(),
        null_mut(),
        h,
        null_mut(),
    );
    if !hwnd.is_null() {
        *TIP.lock().unwrap() = "Clash AI Route".into();
        update(hwnd, true, true)
    }
    hwnd
}
pub unsafe fn pump() {
    let mut msg = zeroed();
    while GetMessageW(&mut msg, null_mut(), 0, 0) > 0 {
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }
}

#[link(name = "user32")]
extern "system" {
    fn GetDoubleClickTime() -> u32;
}
