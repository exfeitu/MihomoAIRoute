//! 独立消息循环。应用退回托盘后整个绘图进程退出，常驻进程继续采样。
use super::{app::App, draw::*, *};
use std::{
    cell::RefCell,
    ptr::{null, null_mut},
};
use windows_sys::Win32::{
    Graphics::Gdi::*,
    System::{Com::*, LibraryLoader::GetModuleHandleW},
    UI::{Controls::Dialogs::*, HiDpi::*, Input::KeyboardAndMouse::*},
};
thread_local! {static STATE:RefCell<Option<(App,Painter,Painter)>>=const{RefCell::new(None)};}
fn px(v: i32, d: u32) -> i32 {
    (v * d as i32 + 48) / 96
}
fn dip(v: i32, d: u32) -> i32 {
    v * 96 / d.max(1) as i32
}
fn coords(l: isize, d: u32) -> (i32, i32) {
    (dip(l as i16 as _, d), dip((l >> 16) as i16 as _, d))
}
fn work(x: i32, y: i32) -> RECT {
    unsafe {
        let mut info = MONITORINFO {
            cbSize: size_of::<MONITORINFO>() as _,
            ..Default::default()
        };
        GetMonitorInfoW(
            MonitorFromPoint(POINT { x, y }, MONITOR_DEFAULTTONEAREST),
            &mut info,
        );
        info.rcWork
    }
}
fn redraw(h: HWND) {
    unsafe {
        InvalidateRect(h, null(), 0);
    }
}
pub fn file(h: HWND, kind: &str, save: bool) -> Option<PathBuf> {
    unsafe {
        let mut buf = [0u16; 4096];
        let ext = wide(kind);
        let filter = wide(&format!("{kind} 文件\0*.{kind}\0所有文件\0*.*\0"));
        let mut f = OPENFILENAMEW {
            lStructSize: size_of::<OPENFILENAMEW>() as _,
            hwndOwner: h,
            lpstrFilter: filter.as_ptr(),
            lpstrFile: buf.as_mut_ptr(),
            nMaxFile: buf.len() as _,
            lpstrDefExt: ext.as_ptr(),
            Flags: OFN_NOCHANGEDIR
                | OFN_PATHMUSTEXIST
                | if save {
                    OFN_OVERWRITEPROMPT
                } else {
                    OFN_FILEMUSTEXIST
                },
            ..Default::default()
        };
        let ok = if save {
            GetSaveFileNameW(&mut f)
        } else {
            GetOpenFileNameW(&mut f)
        };
        (ok != 0).then(|| PathBuf::from(unwide(&buf)))
    }
}
impl App {
    pub fn refresh_icon(&self) {
        unsafe {
            for (k, n) in [(ICON_SMALL, 16), (ICON_BIG, 32)] {
                let old = SendMessageW(
                    self.hwnd,
                    WM_SETICON,
                    k as _,
                    icon(self.color, px(n, self.dpi)) as _,
                );
                if old != 0 {
                    DestroyIcon(old as _);
                }
            }
        }
    }
    pub fn dismiss(&mut self) {
        if self.popup {
            self.popup = false;
            self.submenu = false;
            self.focus.clear();
            self.idle = Instant::now();
            unsafe {
                ShowWindow(self.menu, SW_HIDE);
            }
            self.viewing()
        }
    }
    pub fn hide(&mut self) {
        self.dismiss();
        self.showing = false;
        self.idle = Instant::now();
        unsafe {
            ShowWindow(self.hwnd, SW_HIDE);
        }
        if !self.update {
            emit("@hidden");
            self.viewing()
        }
    }
    pub fn show(&mut self) {
        unsafe {
            self.dismiss();
            self.showing = true;
            self.active = true;
            ShowWindow(
                self.hwnd,
                if IsIconic(self.hwnd) != 0 {
                    SW_RESTORE
                } else {
                    SW_SHOW
                },
            );
            SetForegroundWindow(self.hwnd);
            if !self.update {
                emit("@visible");
                self.viewing();
                if !self.started
                    && self.status.is_object()
                    && self.status["rows"].is_null()
                    && self.status["reason"].is_null()
                    && self.status["busy"] != true
                {
                    self.page(2)
                } else if self.page == 2 {
                    self.query()
                }
            }
        }
    }
    pub fn menu_at(&mut self, x: i32, y: i32) {
        unsafe {
            self.popup = true;
            self.submenu = false;
            self.drag = None;
            self.touch = None;
            self.focus.clear();
            let a = work(x, y);
            SetWindowPos(self.menu, HWND_TOPMOST, x, y, 1, 1, SWP_NOACTIVATE);
            let d = GetDpiForWindow(self.menu);
            let w = px(284, d);
            let h = px(596, d).min(a.bottom - a.top - 8);
            let left = (x - w / 2).min(a.right - w - 4).max(a.left + 4);
            let top = if y - h >= a.top {
                y - h
            } else {
                (a.bottom - h - 4).min(y).max(a.top + 4)
            };
            SetWindowRgn(
                self.menu,
                CreateRoundRectRgn(0, 0, w + 1, h + 1, px(22, d), px(22, d)),
                0,
            );
            SetWindowPos(self.menu, HWND_TOPMOST, left, top, w, h, SWP_SHOWWINDOW);
            SetForegroundWindow(self.menu);
            SetFocus(self.menu);
            self.viewing();
            redraw(self.menu)
        }
    }
    pub fn editor_rect(&self) -> R {
        let w = (self.w - 64).min(480);
        R((self.w - w) / 2 + 20, self.h / 2 - 16, w - 40, 33)
    }
    fn position_editor(&mut self) {
        unsafe {
            if self.input.is_null() {
                return;
            }
            let R(x, y, w, h) = self.editor_rect();
            let d = self.dpi;
            MoveWindow(self.input, px(x, d), px(y, d), px(w, d), px(h, d), 1);
            let old = self.font;
            self.font = CreateFontW(
                -px(16, d),
                0,
                0,
                0,
                400,
                0,
                0,
                0,
                1,
                0,
                0,
                5,
                0,
                wide("Microsoft YaHei UI").as_ptr(),
            );
            SendMessageW(self.input, WM_SETFONT, self.font as _, 1);
            if !old.is_null() {
                DeleteObject(old);
            }
        }
    }
    pub fn create_editor(&mut self, s: &str) {
        unsafe {
            self.destroy_editor();
            self.input = CreateWindowExW(
                WS_EX_CLIENTEDGE,
                wide("EDIT").as_ptr(),
                wide(s).as_ptr(),
                WS_CHILD | WS_VISIBLE | WS_TABSTOP | ES_AUTOHSCROLL as u32,
                0,
                0,
                1,
                1,
                self.hwnd,
                null_mut(),
                GetModuleHandleW(null()),
                null(),
            );
            if self.input.is_null() {
                self.back();
                self.note("无法编辑", "未能初始化输入框");
                return;
            }
            self.position_editor();
            SetFocus(self.input);
            SendMessageW(self.input, 0xb1, 0, -1);
        }
    }
    pub fn read_editor(&self) -> String {
        unsafe {
            let mut s = vec![0; GetWindowTextLengthW(self.input) as usize + 1];
            GetWindowTextW(self.input, s.as_mut_ptr(), s.len() as _);
            unwide(&s)
        }
    }
    pub fn destroy_editor(&mut self) {
        unsafe {
            if !self.input.is_null() {
                DestroyWindow(self.input);
                self.input = null_mut();
                DeleteObject(self.font);
                self.font = null_mut();
                SetFocus(self.hwnd);
            }
        }
    }
    fn close_requested(&mut self) {
        if self.popup {
            self.dismiss()
        } else if self.update {
            self.close = true
        } else if !self.stack.is_empty() && self.busy.is_none() {
            self.back()
        } else {
            self.hide()
        }
    }
    fn key(&mut self, k: u16, p: &Painter) {
        match k {
            VK_ESCAPE => self.close_requested(),
            VK_RETURN | VK_SPACE => self.activate(&self.focus.clone()),
            VK_TAB | VK_UP | VK_DOWN => {
                let prev = k == VK_UP || k == VK_TAB && unsafe { GetKeyState(VK_SHIFT as i32) } < 0;
                let ids = p
                    .hits
                    .iter()
                    .map(|h| &h.1)
                    .filter(|id| !id.starts_with("scroll:"))
                    .collect::<Vec<_>>();
                let n = ids.len();
                if n > 0 {
                    let i = ids
                        .iter()
                        .position(|id| **id == self.focus)
                        .map(|i| if prev { (i + n - 1) % n } else { (i + 1) % n })
                        .unwrap_or(if prev { n - 1 } else { 0 });
                    self.focus = ids[i].clone()
                }
            }
            VK_PRIOR | VK_NEXT => {
                if let Some((r, _, _, n)) = self.scrolls.last() {
                    self.scroll(r.0, r.1, *n as i32 * if k == VK_NEXT { 1 } else { -1 })
                }
            }
            _ => {}
        }
    }
    fn mouse(&mut self, h: HWND, p: &mut Painter, msg: u32, w: usize, l: isize) {
        let dpi = unsafe { GetDpiForWindow(h) };
        let (x, y) = coords(l, dpi);
        if matches!(msg, WM_MOUSEWHEEL | WM_MOUSEHWHEEL) {
            let mut pt = POINT {
                x: l as i16 as _,
                y: (l >> 16) as i16 as _,
            };
            unsafe {
                ScreenToClient(h, &mut pt);
            }
            let (x, y) = (dip(pt.x, dpi), dip(pt.y, dpi));
            let delta = (w >> 16) as i16 as i32;
            if self.page == 2 && self.stack.is_empty() && self.traffic.chart.has(x, y) {
                self.traffic
                    .wheel(x, delta, msg == WM_MOUSEHWHEEL || w & 4 != 0)
            } else {
                self.scroll(
                    x,
                    y,
                    -delta.signum() * if delta.abs() < 120 { 1 } else { 3 },
                )
            }
            return;
        }
        p.mouse = (x, y);
        self.hover.clear();
        let id = p.target(x, y);
        match msg {
            WM_LBUTTONDOWN => {
                unsafe {
                    SetCapture(h);
                }
                self.focus.clear();
                self.drag = Some((
                    id.clone(),
                    x,
                    y,
                    if id == "chart" {
                        self.traffic.from
                    } else {
                        self.offset(id.strip_prefix("scroll:").unwrap_or("")) as i64
                    },
                ))
            }
            WM_LBUTTONUP => {
                unsafe {
                    ReleaseCapture();
                }
                if let Some((key, _, _, _)) = self.drag.take() {
                    if key == id && !id.starts_with("scroll:") && id != "chart" {
                        self.activate(&id)
                    }
                }
            }
            WM_MOUSEMOVE => {
                unsafe {
                    let mut ev = TRACKMOUSEEVENT {
                        cbSize: size_of::<TRACKMOUSEEVENT>() as _,
                        dwFlags: TME_LEAVE,
                        hwndTrack: h,
                        dwHoverTime: 0,
                    };
                    TrackMouseEvent(&mut ev);
                }
                if let Some((key, sx, sy, start)) = &self.drag {
                    if key == "chart" {
                        self.traffic.pan(*start, x - *sx)
                    }
                    if let Some(id) = key.strip_prefix("scroll:") {
                        if let Some((r, _, n, v)) = self.scrolls.iter().find(|s| s.1 == id) {
                            let max = n.saturating_sub(*v) as i32;
                            let track =
                                (r.3 - (r.3 * *v as i32 / (*n as i32).max(1)).max(18)).max(1);
                            self.offsets.insert(
                                id.into(),
                                (*start as i32 + (y - *sy) * max / track).clamp(0, max) as usize,
                            );
                        }
                    }
                }
            }
            _ => {}
        }
    }
}
// Windows 在 SetFocus、调整大小等调用期间会同步重入。重入消息只走默认过程。
unsafe extern "system" fn proc(h: HWND, m: u32, w: usize, l: isize) -> isize {
    if m == WM_ERASEBKGND {
        return 1;
    }
    let handled = STATE.with(|cell| -> Option<isize> {
        let mut state = cell.try_borrow_mut().ok()?;
        let (a, main, menu) = state.as_mut()?;
        let pop = h == a.menu;
        let p = if pop { menu } else { main };
        let dpi = GetDpiForWindow(h).max(96);
        match m {
            WM_GETMINMAXINFO if !pop && !a.update => {
                (*(l as *mut MINMAXINFO)).ptMinTrackSize = POINT {
                    x: px(610, dpi),
                    y: px(530, dpi),
                };
                return Some(0);
            }
            WM_TIMER => {
                if a.tick() {
                    if a.showing {
                        redraw(a.hwnd)
                    }
                    if a.popup {
                        redraw(a.menu)
                    }
                }
                if a.close {
                    ShowWindow(a.hwnd, SW_HIDE);
                    PostQuitMessage(0);
                }
                return Some(0);
            }
            WM_PAINT => {
                let mut ps = PAINTSTRUCT::default();
                let dc = BeginPaint(h, &mut ps);
                let mut r = RECT::default();
                GetClientRect(h, &mut r);
                if r.right > 0 && r.bottom > 0 {
                    if !pop {
                        a.dpi = dpi;
                        a.w = dip(r.right, dpi);
                        a.h = dip(r.bottom, dpi);
                    }
                    if p.begin(dc, r.right, r.bottom, dpi, a.dark).is_ok() {
                        if pop {
                            let old = (a.w, a.h);
                            a.w = dip(r.right, dpi);
                            a.h = dip(r.bottom, dpi);
                            a.draw_menu(p);
                            (a.w, a.h) = old
                        } else {
                            let old = a.popup;
                            a.popup = false;
                            a.paint(p);
                            a.popup = old
                        }
                        if p.end(dc).is_err() {
                            if let Ok(new) = Painter::new() {
                                *p = new;
                                redraw(h)
                            }
                        }
                    }
                }
                EndPaint(h, &ps);
                return Some(0);
            }
            WM_SIZE if !pop => {
                let mut r = RECT::default();
                GetClientRect(h, &mut r);
                a.w = dip(r.right, dpi);
                a.h = dip(r.bottom, dpi);
                a.position_editor();
                a.active = w != SIZE_MINIMIZED as usize;
                a.viewing()
            }
            WM_DPICHANGED if !pop => {
                a.dpi = dpi;
                let r = &*(l as *const RECT);
                SetWindowPos(
                    h,
                    null_mut(),
                    r.left,
                    r.top,
                    r.right - r.left,
                    r.bottom - r.top,
                    SWP_NOACTIVATE | SWP_NOZORDER,
                );
                a.refresh_icon();
                a.position_editor();
            }
            WM_ACTIVATE => {
                if pop && w as u16 == 0 {
                    a.dismiss()
                } else if !pop {
                    a.active = w as u16 != 0;
                    a.viewing()
                }
                return None;
            }
            WM_CLOSE => a.close_requested(),
            WM_KEYDOWN => a.key(w as _, p),
            WM_CAPTURECHANGED => a.drag = None,
            0x02a3 => p.mouse = (-1, -1),
            // 触屏坐标是屏幕像素。只捕获图表内的那一根手指，其他控件沿用系统鼠标提升。
            WM_POINTERDOWN | WM_POINTERUPDATE | WM_POINTERUP | WM_POINTERCAPTURECHANGED
                if !pop && !a.update =>
            {
                let id = w as u16;
                let mut pt = POINT {
                    x: l as i16 as _,
                    y: (l >> 16) as i16 as _,
                };
                ScreenToClient(h, &mut pt);
                let x = dip(pt.x, dpi);
                let y = dip(pt.y, dpi);
                if m == WM_POINTERDOWN
                    && a.touch.is_none()
                    && a.page == 2
                    && a.stack.is_empty()
                    && a.traffic.chart.has(x, y)
                {
                    a.touch = Some(id);
                    a.drag = Some(("chart".into(), x, y, a.traffic.from))
                } else if a.touch == Some(id) {
                    if m != WM_POINTERCAPTURECHANGED {
                        if let Some((_, sx, _, from)) = &a.drag {
                            a.traffic.pan(*from, x - *sx)
                        }
                    }
                    if matches!(m, WM_POINTERUP | WM_POINTERCAPTURECHANGED) {
                        a.drag = None;
                        a.touch = None
                    }
                } else {
                    return None;
                }
            }
            WM_LBUTTONDBLCLK
                if !pop
                    && a.page == 2
                    && a.stack.is_empty()
                    && p.target(coords(l, dpi).0, coords(l, dpi).1) == "chart" =>
            {
                a.activate("traffic:today")
            }
            WM_LBUTTONDOWN | WM_LBUTTONUP | WM_MOUSEMOVE | WM_MOUSEWHEEL | WM_MOUSEHWHEEL => {
                if a.popup == pop && a.touch.is_none() {
                    let old = p.target(p.mouse.0, p.mouse.1);
                    a.mouse(h, p, m, w, l);
                    if m == WM_MOUSEMOVE
                        && a.drag.is_none()
                        && old != "chart"
                        && p.target(p.mouse.0, p.mouse.1) == old
                    {
                        return Some(0);
                    }
                }
            }
            WM_SETCURSOR if (l as u16) == HTCLIENT as u16 => {
                SetCursor(LoadCursorW(
                    null_mut(),
                    if !p.target(p.mouse.0, p.mouse.1).is_empty() {
                        IDC_HAND
                    } else {
                        IDC_ARROW
                    },
                ));
                return Some(1);
            }
            _ => return None,
        }
        if a.close {
            ShowWindow(a.hwnd, SW_HIDE);
            PostQuitMessage(0);
        }
        redraw(h);
        if pop && a.showing {
            redraw(a.hwnd)
        }
        Some(0)
    });
    handled.unwrap_or_else(|| DefWindowProcW(h, m, w, l))
}
pub fn run(update: bool, dark: bool) -> Result<()> {
    unsafe {
        CoInitializeEx(null(), COINIT_APARTMENTTHREADED as u32);
        let mut a = App::new(update, dark);
        let d = GetDpiForSystem();
        a.dpi = d;
        let mut cursor = POINT::default();
        GetCursorPos(&mut cursor);
        let r = work(cursor.x, cursor.y);
        let w = px(if update { 472 } else { 1096 }, d).min(r.right - r.left);
        let h = px(if update { 310 } else { 779 }, d).min(r.bottom - r.top);
        for pop in [false, true] {
            let class = wide(if pop {
                "ClashAIRoute.Menu"
            } else {
                "ClashAIRoute.Panel"
            });
            let wc = WNDCLASSW {
                style: if pop {
                    CS_DROPSHADOW
                } else {
                    CS_HREDRAW | CS_VREDRAW | CS_DBLCLKS
                },
                lpfnWndProc: Some(proc),
                hInstance: GetModuleHandleW(null()),
                hCursor: LoadCursorW(null_mut(), IDC_ARROW),
                lpszClassName: class.as_ptr(),
                ..Default::default()
            };
            ensure!(RegisterClassW(&wc) != 0, "窗口类初始化失败");
            let wnd = CreateWindowExW(
                if pop {
                    WS_EX_TOOLWINDOW | WS_EX_TOPMOST
                } else {
                    0
                },
                class.as_ptr(),
                wide(if pop {
                    ""
                } else if update {
                    "Clash AI Route · 检查更新"
                } else {
                    NAME
                })
                .as_ptr(),
                if pop {
                    WS_POPUP
                } else if update {
                    WS_CAPTION | WS_SYSMENU
                } else {
                    WS_OVERLAPPEDWINDOW | WS_CLIPCHILDREN
                },
                (r.left + r.right - w) / 2,
                (r.top + r.bottom - h) / 2,
                w,
                h,
                null_mut(),
                null_mut(),
                wc.hInstance,
                null(),
            );
            ensure!(!wnd.is_null(), "窗口初始化失败");
            if pop {
                a.menu = wnd
            } else {
                a.hwnd = wnd
            }
        }
        a.refresh_icon();
        let painter = Painter::new()?;
        let menu = Painter::new()?;
        if update {
            a.draft["current"] = json!(update::installed(root())?);
            a.show();
            a.update_job(false)
        } else {
            let tx = a.tx.clone();
            thread::spawn(move || {
                for line in std::io::stdin().lock().lines().map_while(|l| l.ok()) {
                    if tx.send(line).is_err() {
                        return;
                    }
                }
                let _ = tx.send("@close".into());
            });
        }
        let hwnd = a.hwnd;
        STATE.with(|s| s.replace(Some((a, painter, menu))));
        SetTimer(hwnd, 1, 65, None);
        redraw(hwnd);
        let mut msg = MSG::default();
        while GetMessageW(&mut msg, null_mut(), 0, 0) > 0 {
            if msg.hwnd != hwnd
                && msg.message == WM_KEYDOWN
                && matches!(msg.wParam as u16, VK_RETURN | VK_ESCAPE)
            {
                if STATE.with(|s| {
                    let mut state = s.borrow_mut();
                    let a = &mut state.as_mut().unwrap().0;
                    if a.input != msg.hwnd {
                        return false;
                    }
                    a.activate(if msg.wParam as u16 == VK_RETURN {
                        "accept"
                    } else {
                        "back"
                    });
                    redraw(hwnd);
                    true
                }) {
                    continue;
                }
            }
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        let (mut a, _, _) = STATE.with(|s| s.take()).unwrap();
        a.destroy_editor();
        DestroyWindow(a.menu);
        DestroyWindow(hwnd);
        if update {
            update::CANCEL.store(true, std::sync::atomic::Ordering::Relaxed);
            if let Some(t) = a.task.take() {
                let _ = t.join();
            }
        }
        CoUninitialize();
        Ok(())
    }
}
