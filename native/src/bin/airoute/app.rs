//! 窗口只保存界面状态。命令带请求号，后台快照负责状态同步。
use super::*;
use draw::{Painter, R};
use std::{
    collections::HashMap,
    ptr::null_mut,
    sync::mpsc::{Receiver, Sender},
};
use traffic::Traffic;
pub const PAGES: [&str; 3] = ["节点排名", "检测历史", "流量统计"];
pub const MODES: [&str; 4] = ["全部节点", "统一出口候选", "仅基础通过", "其他节点"];
pub fn bytes(n: i64) -> String {
    let mut v = n.max(0) as f64;
    for unit in ["B", "KiB", "MiB", "GiB", "TiB", "PiB"] {
        if v < 1024. || unit == "PiB" {
            return if unit == "B" {
                format!("{} B", v as i64)
            } else if v >= 100. {
                format!("{v:.1} {unit}")
            } else {
                format!("{v:.2} {unit}")
            };
        }
        v /= 1024.;
    }
    String::new()
}
pub fn speed(n: i64) -> String {
    bytes(n).replace("iB", "") + "/s"
}
pub struct App {
    pub menu: HWND,
    pub submenu: bool,
    pub font: HANDLE,
    pub hwnd: HWND,
    pub w: i32,
    pub h: i32,
    pub dpi: u32,
    pub showing: bool,
    pub popup: bool,
    pub dark: bool,
    pub active: bool,
    pub update: bool,
    pub page: usize,
    pub collapsed: Option<bool>,
    pub filter: usize,
    pub color: &'static str,
    pub status: V,
    pub meter: V,
    pub prefs: V,
    pub report: V,
    pub traffic: Traffic,
    pub offsets: HashMap<String, usize>,
    pub scrolls: Vec<(R, String, usize, usize)>,
    pub stack: Vec<String>,
    pub draft: V,
    pub input: HWND,
    pub field: String,
    pub pick_key: String,
    pub options: Vec<String>,
    pub action: String,
    pub title: String,
    pub msg: String,
    pub busy: Option<(usize, String, Instant)>,
    pub req: usize,
    pub query: usize,
    pub last: Instant,
    pub idle: Instant,
    pub hover: String,
    pub focus: String,
    pub touch: Option<u16>,
    pub drag: Option<(String, i32, i32, i64)>,
    pub tx: Sender<String>,
    pub rx: Receiver<String>,
    pub task: Option<thread::JoinHandle<()>>,
    pub close: bool,
    pub online: bool,
    pub started: bool,
    pub login: bool,
    pub updated: Option<Instant>,
    pub meter_dirty: bool,
    pub meter_drawn: Instant,
}
impl App {
    pub fn new(update: bool, dark: bool) -> Self {
        let (tx, rx) = std::sync::mpsc::channel();
        Self {
            menu: null_mut(),
            submenu: false,
            font: null_mut(),
            hwnd: null_mut(),
            w: 1080,
            h: 740,
            dpi: 96,
            showing: false,
            popup: false,
            active: false,
            dark,
            update,
            page: 0,
            collapsed: None,
            filter: 0,
            color: draw::palette(),
            status: V::Null,
            meter: V::Null,
            prefs: json!({}),
            report: V::Null,
            traffic: Traffic::new(),
            offsets: HashMap::new(),
            scrolls: vec![],
            stack: vec![],
            draft: json!({}),
            input: null_mut(),
            field: String::new(),
            pick_key: String::new(),
            options: vec![],
            action: String::new(),
            title: String::new(),
            msg: String::new(),
            busy: None,
            req: 5,
            query: 0,
            last: Instant::now(),
            idle: Instant::now(),
            hover: String::new(),
            focus: String::new(),
            touch: None,
            drag: None,
            tx,
            rx,
            task: None,
            close: false,
            online: true,
            started: false,
            login: system::enabled(),
            updated: None,
            meter_dirty: false,
            meter_drawn: Instant::now(),
        }
    }
    pub fn sheet(&self) -> &str {
        self.stack.last().map(String::as_str).unwrap_or("")
    }
    pub fn view(&self) -> bool {
        self.showing && self.page == 2 && !self.popup && self.active
    }
    pub fn send(&self, v: V) {
        if !self.update {
            emit(&v.to_string())
        }
    }
    pub fn viewing(&self) {
        self.send(json!({"cmd":"meter_view","active":self.view()}))
    }
    pub fn ask(&mut self, mut v: V, op: &str) {
        if self.busy.is_some() {
            return;
        }
        self.req += 1;
        v["reqId"] = json!(self.req);
        self.busy = Some((self.req, op.into(), Instant::now()));
        self.send(v)
    }
    pub fn save_prefs(&mut self) {
        self.req += 1;
        self.send(json!({"cmd":"meter_settings_set","reqId":self.req,"settings":self.prefs}))
    }
    pub fn open(&mut self, id: &str) {
        self.focus.clear();
        self.hover.clear();
        self.stack.push(id.into());
        self.offsets.insert(id.into(), 0);
    }
    pub fn back(&mut self) {
        if self.busy.is_some() {
            return;
        }
        if !self.input.is_null() {
            self.destroy_editor()
        }
        if self.stack.pop().is_none() {
            self.hide()
        }
        self.focus.clear();
        self.idle = Instant::now();
    }
    pub fn note(&mut self, title: &str, body: &str) {
        self.confirm(title, body, "")
    }
    pub fn confirm(&mut self, title: &str, body: &str, action: &str) {
        self.title = title.into();
        self.msg = body.into();
        self.action = action.into();
        self.open("note")
    }
    pub fn pick(&mut self, key: &str, title: &str, options: Vec<String>) {
        self.pick_key = key.into();
        self.title = title.into();
        self.options = options;
        self.open("pick")
    }
    pub fn edit(&mut self, key: &str, title: &str, s: &str) {
        self.field = key.into();
        self.title = title.into();
        self.open("input");
        self.create_editor(s)
    }
    pub fn offset(&self, key: &str) -> usize {
        *self.offsets.get(key).unwrap_or(&0)
    }
    pub fn region(
        &mut self,
        p: &mut Painter,
        r: R,
        key: &str,
        total: usize,
        visible: usize,
    ) -> usize {
        let off = self.offset(key).min(total.saturating_sub(visible));
        self.offsets.insert(key.into(), off);
        self.scrolls.push((r, key.into(), total, visible));
        p.scroll(R(r.0 + r.2 - 11, r.1, 11, r.3), off, total, visible, key);
        off
    }
    pub fn scroll(&mut self, x: i32, y: i32, by: i32) {
        for (r, key, n, visible) in self.scrolls.iter().rev() {
            if r.has(x, y) {
                let off = self.offset(key);
                self.offsets.insert(
                    key.clone(),
                    (off as i32 + by).clamp(0, n.saturating_sub(*visible) as i32) as usize,
                );
                break;
            }
        }
    }
    pub fn page(&mut self, index: usize) {
        self.page = index;
        self.started = true;
        self.focus.clear();
        self.viewing();
        if index == 2 {
            self.query()
        }
    }
    pub fn receive(&mut self, s: String) -> Result<()> {
        if s.starts_with('@') {
            self.idle = Instant::now();
            match s.as_str() {
                "@close" => self.close = true,
                "@hide" => self.hide(),
                "@show" | "@bind" | "@guide" | "@traffic" => {
                    self.show();
                    if s == "@traffic" {
                        self.page(2)
                    } else if s == "@bind" {
                        self.bind()?
                    } else if s == "@guide" {
                        self.guide()
                    }
                }
                "@offline" => {
                    self.online = false;
                    self.busy = None;
                    self.status = json!({"message":"后台中断，正在恢复…"})
                }
                "@online" => {
                    self.online = true;
                    self.viewing();
                }
                _ if s.starts_with("@menu ") => {
                    let mut words = s.split_whitespace().skip(1);
                    let x = words.next().unwrap_or("0").parse()?;
                    let y = words.next().unwrap_or("0").parse()?;
                    self.menu_at(x, y);
                }
                _ => {}
            }
            return Ok(());
        }
        let v: V = serde_json::from_str(&s)?;
        let id = num(&v["reqId"]) as usize;
        match txt(&v["type"]) {
            "meter_status" => {
                self.online = true;
                self.meter_dirty |= self.meter != v;
                self.meter = v;
            }
            "meter_settings" => {
                self.prefs = v["settings"].clone();
                self.dark = self.prefs["darkMode"] == true;
            }
            "meter_report" => {
                if id == self.query {
                    self.report = v["data"].clone();
                }
            }
            "meter_alert" => {
                let title = txt(&v["alert"]["title"]);
                if system::notify(title, txt(&v["alert"]["body"])).is_err() {
                    emit(&format!(
                        "@tip {NAME} · {}",
                        title.replace(['\n', '\r'], " ")
                    ))
                }
            }
            "meter_csv" => {
                if v["ok"] == true {
                    self.note("导出成功", txt(&v["path"]))
                } else {
                    self.note("导出失败", txt(&v["error"]))
                }
            }
            "schedule" | "local_rules" | "route_bind" | "gemini_regions" => {
                if self.busy.as_ref().is_some_and(|x| x.0 == id) {
                    let op = self.busy.take().unwrap().1;
                    if let Some(e) = v["error"].as_str() {
                        self.note("未能完成", e)
                    } else {
                        self.reply(&op, &v)?
                    }
                }
            }
            "update" => {
                self.msg = txt(&v["message"]).into();
                if v["done"] == true {
                    self.draft["waiting"] = json!(false);
                    self.draft["latest"] = v["latest"].clone();
                    if v["updated"] == true {
                        self.updated = Some(Instant::now())
                    }
                }
            }
            "" => {
                if !self.popup
                    && !self.started
                    && v["rows"].is_null()
                    && v["busy"] != true
                    && v["reason"].is_null()
                    && self.showing
                {
                    self.page(2)
                }
                self.status = v;
            }
            _ => {}
        }
        Ok(())
    }
    pub fn tick(&mut self) -> bool {
        let mut redraw = false;
        while let Ok(s) = self.rx.try_recv() {
            if self.close {
                break;
            }
            let meter_only = s.starts_with('{') && s.contains("\"type\":\"meter_status\"");
            if let Err(e) = self.receive(s) {
                self.note("操作失败", &e.to_string());
                redraw = true
            }
            redraw |= !meter_only
        }
        // 界面网速每秒刷新，采集仍按用户的独立间隔运行。打开表单时不重复绘制背后的表格。
        if self.meter_dirty
            && (self.popup || self.stack.is_empty())
            && self.meter_drawn.elapsed() >= Duration::from_secs(1)
        {
            redraw = true
        }
        if redraw {
            self.meter_dirty = false;
            self.meter_drawn = Instant::now()
        }
        if self.update {
            if self.updated.is_some_and(|t| t.elapsed().as_millis() > 1600) {
                self.close = true
            }
            return redraw;
        }
        if self
            .busy
            .as_ref()
            .is_some_and(|b| b.2.elapsed().as_secs() > 120)
        {
            self.busy = None;
            self.note("未收到回复", "请重新打开设置核对保存结果。");
            redraw = true
        }
        if self.showing && !self.popup && self.page == 2 {
            if self.traffic.pending.is_some_and(|t| {
                t.elapsed().as_millis() >= 150
                    || self.drag.is_some() && self.last.elapsed().as_millis() >= 100
            }) {
                self.query()
            }
            if self.prefs["autoRefresh"] != false
                && self.last.elapsed().as_secs() >= 6
                && self.drag.is_none()
                && self.stack.is_empty()
            {
                self.query()
            }
        }
        if !self.showing
            && !self.popup
            && self.busy.is_none()
            && self.idle.elapsed().as_millis() > 1550
        {
            emit("@idle");
            self.idle = Instant::now()
        }
        redraw
    }
    pub fn activate(&mut self, id: &str) {
        if id.is_empty() || self.busy.is_some() {
            return;
        }
        if let Err(e) = self.act(id) {
            self.note("未能完成", &e.to_string())
        }
        self.focus.clear()
    }
    fn act(&mut self, id: &str) -> Result<()> {
        if self.update {
            match id {
                "update.check" => self.update_job(false),
                "update.install" => self.update_job(true),
                "back" => self.close = true,
                _ => {}
            }
            return Ok(());
        }
        if self.popup {
            if id == "colors" || id == "back" && self.submenu {
                self.submenu = !self.submenu;
                return Ok(());
            }
            self.dismiss();
            if id == "back" {
                return Ok(());
            }
            if matches!(id, "settings" | "regions" | "budget" | "page:2") {
                self.show();
                if !self.stack.is_empty() {
                    return Ok(());
                }
            }
        }
        let (key, arg) = id.split_once(':').unwrap_or((id, ""));
        let i = arg.parse::<usize>().unwrap_or_default();
        match key {
            "back" => self.back(),
            "panel" => self.show(),
            "page" => self.page(i),
            "collapse" => self.collapsed = Some(!self.expanded()),
            "theme" => {
                self.dark = !self.dark;
                self.prefs["darkMode"] = json!(self.dark);
                self.save_prefs()
            }
            "pause" | "resume" | "meter_pause" | "meter_resume" | "top" | "full" => {
                emit(id);
            }
            "quit" => {
                emit("quit");
                self.close = true
            }
            "restart" => {
                hidden(root().join("airoute.exe"))
                    .arg("restart")
                    .stdout(Stdio::null())
                    .spawn()?;
                self.hide()
            }
            "update" => {
                update::launch(false, self.dark)?;
            }
            "filters" => self.pick(
                "filter",
                "筛选节点",
                MODES.iter().map(|s| s.to_string()).collect(),
            ),
            "node" => {
                self.draft["node"] = self.status["rows"][i].clone();
                self.open("details")
            }
            "settings" => self.ask(json!({"cmd":"schedule","action":"get"}), "schedule.get"),
            "binding" => self.open("binding"),
            "recheck" => {
                self.back();
                self.send(json!({"cmd":"route_recheck"}))
            }
            "bind" => self.bind()?,
            "folder" => {
                hidden(PathBuf::from(env::var_os("SystemRoot").unwrap()).join("explorer.exe"))
                    .arg(home())
                    .spawn()?;
            }
            "regions" => {
                self.draft["regions"] = if self.status["geminiRegions"].is_array() {
                    self.status["geminiRegions"].clone()
                } else {
                    json!([])
                };
                self.open("regions")
            }
            "colors" => {
                if self.sheet() == "colors" {
                    self.back()
                } else {
                    self.open("colors")
                }
            }
            "color" => {
                if let Some(&c) = draw::COLORS.get(i) {
                    let tmp = home().join(format!("icon-{}.tmp", std::process::id()));
                    fs::write(&tmp, c)?;
                    fs::rename(tmp, home().join("icon-color.txt"))?;
                    self.color = c;
                    self.refresh_icon();
                    emit("@icon");
                    if self.popup {
                        self.dismiss()
                    }
                }
            }
            "choose" => {
                let choice = self.options.get(i).cloned().unwrap_or_default();
                let field = self.pick_key.clone();
                self.back();
                self.assign(&field, &choice, i)?
            }
            "accept" => {
                let input = self.read_editor();
                let field = self.field.clone();
                self.back();
                self.assign(&field, input.trim(), 0)?
            }
            "ok" => {
                let action = self.action.clone();
                self.back();
                if !action.is_empty() {
                    self.act(&action)?
                }
            }
            "traffic" => self.traffic_action(arg)?,
            _ => self.sheet_action(key, i, arg)?,
        }
        Ok(())
    }
    pub fn paint(&mut self, p: &mut Painter) {
        p.mouse = if self.hover == "outside" {
            (-1, -1)
        } else {
            p.mouse
        };
        p.focus = self.focus.clone();
        self.scrolls.clear();
        if self.update {
            self.draw_update(p);
            return;
        }
        if self.popup {
            self.draw_menu(p);
            return;
        }
        self.dashboard(p);
        if !self.stack.is_empty() {
            p.hits.clear();
            self.scrolls.clear();
            self.draw_sheet(p)
        }
        if self.busy.is_some() {
            let t = p.t;
            p.rect(R(self.w / 2 - 117, self.h - 44, 234, 34), t.ink, 16);
            p.text(
                R(self.w / 2 - 117, self.h - 44, 234, 34),
                "正在等待后台确认…",
                13,
                t.bg,
                false,
                1,
            );
        }
    }
    pub fn update_job(&mut self, apply: bool) {
        if self.draft["waiting"] == true {
            return;
        }
        self.draft["waiting"] = json!(true);
        self.msg = if apply {
            "正在下载更新…"
        } else {
            "正在检查 GitHub 正式版…"
        }
        .into();
        let tx = self.tx.clone();
        let v = txt(&self.draft["latest"]).to_string();
        self.task = Some(thread::spawn(move || {
            let report = |s: &str| {
                let _ = tx.send(json!({"type":"update","message":s}).to_string());
            };
            let result = (|| -> Result<(String, String)> {
                let cur = update::installed(root())?;
                if apply {
                    update::install(&v, &report)?;
                    Ok((v.clone(), format!("更新完成，已安装 v{v}")))
                } else {
                    let latest = update::latest()?;
                    let newer = update::newer(&latest, &cur)?;
                    Ok((
                        if newer { latest.clone() } else { String::new() },
                        if newer {
                            format!("发现新版本 v{latest}")
                        } else {
                            "已是最新正式版。".into()
                        },
                    ))
                }
            })();
            let success = result.is_ok() && apply;
            let (next, msg) = result.unwrap_or_else(|e| (String::new(), e.to_string()));
            let _ = tx.send(
                json!({"type":"update","message":msg,"latest":next,"done":true,"updated":success})
                    .to_string(),
            );
        }))
    }
}
