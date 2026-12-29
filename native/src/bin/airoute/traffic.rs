//! 账本只发查询请求。按本地日历处理午夜，保留后台的左闭右开区间。
use super::{app::*, dashboard::columns, draw::*, *};
use std::time::{SystemTime, UNIX_EPOCH};
const RANGES: [&str; 7] = ["1小时", "今天", "昨天", "近7天", "近30天", "本月", "自定义"];
const DIM: [&str; 5] = ["app", "host", "node", "sub", "grp"];
const LABEL: [&str; 5] = ["应用", "域名", "节点", "订阅", "策略组"];
const SORT: [&str; 5] = ["name", "total", "d", "u", "bill"];
const DAY: i64 = 86400;
#[repr(C)]
#[derive(Default, Clone, Copy)]
struct Local {
    sec: i32,
    min: i32,
    hour: i32,
    day: i32,
    month: i32,
    year: i32,
    weekday: i32,
    yday: i32,
    dst: i32,
}
extern "C" {
    fn _localtime64_s(t: *mut Local, s: *const i64) -> i32;
    fn _mktime64(t: *mut Local) -> i64;
}
fn now() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_secs() as i64
}
fn local(s: i64) -> Local {
    let mut t = Local::default();
    unsafe {
        _localtime64_s(&mut t, &s);
    }
    t
}
fn midnight(mut t: Local, offset: i32) -> i64 {
    t.day += offset;
    t.dst = -1;
    t.hour = 0;
    t.min = 0;
    t.sec = 0;
    unsafe { _mktime64(&mut t) }
}
fn date(s: i64) -> String {
    let t = local(s);
    format!("{}-{:02}-{:02}", 1900 + t.year, t.month + 1, t.day)
}
fn parse_date(s: &str) -> Result<Local> {
    let a = s
        .trim()
        .split('-')
        .map(|v| v.parse::<i32>())
        .collect::<std::result::Result<Vec<_>, _>>()?;
    ensure!(
        a.len() == 3
            && (1971..=2999).contains(&a[0])
            && (1..=12).contains(&a[1])
            && (1..=31).contains(&a[2]),
        "请输入 YYYY-MM-DD 格式的日期"
    );
    let t = Local {
        year: a[0] - 1900,
        month: a[1] - 1,
        day: a[2],
        ..Default::default()
    };
    ensure!(date(midnight(t, 0)) == s.trim(), "日期无效");
    Ok(t)
}
pub struct Traffic {
    pub pending: Option<Instant>,
    pub from: i64,
    to: i64,
    range: usize,
    dim: usize,
    sort: usize,
    asc: bool,
    sub: String,
    filters: V,
    pub chart: R,
    pub days: i64,
}
impl Traffic {
    pub fn new() -> Self {
        let mut s = Self {
            from: 0,
            to: 0,
            range: 1,
            dim: 0,
            sort: 1,
            asc: false,
            sub: String::new(),
            filters: json!({}),
            pending: None,
            chart: R(0, 0, 0, 0),
            days: 90,
        };
        s.period(1);
        s
    }
    fn period(&mut self, i: usize) {
        self.range = i;
        let n = now();
        let t = local(n);
        self.to = midnight(t, 1);
        self.from = match i {
            0 => {
                self.to = n / 300 * 300 + 300;
                self.to - 3600
            }
            1 => midnight(t, 0),
            2 => {
                self.to = midnight(t, 0);
                midnight(t, -1)
            }
            3 => midnight(t, -6),
            4 => midnight(t, -29),
            5 => midnight(t, 1 - t.day),
            _ => self.from,
        }
    }
    fn params(&self) -> V {
        json!({"fromSec":self.from,"toSec":self.to,"dim":DIM[self.dim],"sortBy":SORT[self.sort],"sortDir":if self.asc{"asc"}else{"desc"},"sub":self.sub,"filters":self.filters})
    }
    fn shift(&mut self, start: i64, span: i64, pan: bool) {
        let span = span.clamp(900, self.days * DAY);
        // 放到完整保留期后仍能拖动，让历史边缘到达画面中央。日级区间跟随本地午夜。
        let limit = local(now());
        let pad = if pan && span >= DAY { span / 2 } else { 0 };
        let lo = midnight(limit, 1 - self.days as i32) - pad;
        let hi = midnight(limit, 1) + pad;
        let (start, end) = if span > 4 * DAY || (!pan && span >= DAY) {
            let days = ((span + DAY / 2) / DAY) as i32;
            let first = midnight(local(lo + DAY / 2), 0);
            let last = midnight(local(hi), -days);
            let start = midnight(local(start + DAY / 2), 0).clamp(first, last.max(first));
            (start, midnight(local(start), days))
        } else {
            let s = ((start + 150).div_euclid(300) * 300).clamp(lo, (hi - span).max(lo));
            (s, s + span)
        };
        if self.from == start && self.to == end {
            return;
        }
        self.from = start;
        self.to = end;
        self.range = 6;
        self.pending = Some(Instant::now())
    }
    pub fn wheel(&mut self, x: i32, delta: i32, horizontal: bool) {
        let span = self.to - self.from;
        let sign = delta.signum() as i64;
        if horizontal {
            self.shift(self.from + sign * (span / 10).max(300), span, true);
            return;
        }
        let stops = [
            15, 30, 60, 120, 240, 480, 720, 1440, 2880, 4320, 10080, 20160, 43200, 86400, 129600,
            259200, 525600, 1051200, 1576800, 2628000, 5256000,
        ]
        .map(|s| s * 60i64);
        let next = if delta > 0 {
            stops.into_iter().rev().find(|&s| s < span).unwrap_or(900)
        } else {
            stops
                .into_iter()
                .find(|&s| s > span)
                .unwrap_or(self.days * DAY)
        }
        .min(self.days * DAY);
        self.shift(
            self.from + (span - next) * (x - self.chart.0) as i64 / self.chart.2.max(1) as i64,
            next,
            false,
        )
    }
    pub fn pan(&mut self, start: i64, dx: i32) {
        let span = self.to - self.from;
        self.shift(
            start - dx as i64 * span / self.chart.2.max(1) as i64,
            span,
            true,
        )
    }
    fn caption(&self) -> String {
        if self.range < 6 {
            return RANGES[self.range].into();
        }
        if self.to - self.from >= DAY {
            return format!("{} 至 {}", &date(self.from)[5..], &date(self.to - 1)[5..]);
        }
        let a = local(self.from);
        let b = local(self.to);
        format!("{:02}:{:02} – {:02}:{:02}", a.hour, a.min, b.hour, b.min)
    }
}
impl App {
    pub fn query(&mut self) {
        let t = &mut self.traffic;
        if t.range < 6 {
            t.period(t.range)
        }
        t.days = num(&self.prefs["retentionDays"]);
        if !(7..=3650).contains(&t.days) {
            t.days = 90
        }
        t.pending = None;
        let params = t.params();
        self.req += 1;
        self.query = self.req;
        self.last = Instant::now();
        self.send(json!({"cmd":"meter_query","reqId":self.req,"params":params}));
    }
    pub fn traffic_assign(&mut self, key: &str, s: &str, i: usize) -> Result<()> {
        let t = &mut self.traffic;
        match key {
            "range" if i == 6 => {
                let text = format!("{} 至 {}", date(t.from), date(t.to - 1));
                self.edit("dates", "日期范围 · YYYY-MM-DD 至 YYYY-MM-DD", &text);
                return Ok(());
            }
            "range" => t.period(i),
            "dates" => {
                let (a, b) = s
                    .split_once('至')
                    .ok_or_else(|| anyhow!("请用「至」分隔两个日期"))?;
                let from = midnight(parse_date(a)?, 0);
                let to = midnight(parse_date(b)?, 1);
                ensure!(
                    to > from && to - from <= 3651 * DAY,
                    "结束日期不能早于开始日期，跨度不超过十年"
                );
                t.range = 6;
                t.from = from;
                t.to = to
            }
            "sub" => {
                t.filters = json!({});
                t.sub = if i == 0 { String::new() } else { s.into() }
            }
            _ => bail!("未知筛选条件"),
        }
        self.offsets.remove("rank");
        self.query();
        Ok(())
    }
    pub fn traffic_action(&mut self, arg: &str) -> Result<()> {
        let (key, n) = arg.split_once(':').unwrap_or((arg, "0"));
        let i = n.parse::<usize>()?;
        let t = &mut self.traffic;
        match key {
            "today" => t.period(1),
            "range" => {
                self.pick("range", "时间范围", RANGES.map(String::from).to_vec());
                return Ok(());
            }
            "sub" => {
                let mut a = vec!["全部订阅".into()];
                a.extend(
                    list(&self.report["subscriptions"])
                        .iter()
                        .map(|v| txt(v).into()),
                );
                self.pick("sub", "选择订阅", a);
                return Ok(());
            }
            "dim" => t.dim = i,
            "sort" => {
                t.asc = if t.sort == i { !t.asc } else { i == 0 };
                t.sort = i;
            }
            "row" => {
                let row = &self.report["rankings"][i];
                if txt(&row["raw"]).is_empty() {
                    return Ok(());
                }
                t.filters[DIM[t.dim]] = row["raw"].clone();
                t.dim = (0..5).find(|&n| t.filters[DIM[n]].is_null()).unwrap_or(0);
            }
            "clear" => {
                t.filters.as_object_mut().unwrap().remove(DIM[i]);
            }
            "auto" => {
                self.prefs["autoRefresh"] = json!(self.prefs["autoRefresh"] == false);
                self.save_prefs()
            }
            "csv" => {
                if let Some(path) = window::file(self.hwnd, "csv", true) {
                    self.req += 1;
                    self.send(json!({"cmd":"meter_export_csv","reqId":self.req,"params":self.traffic.params(),"path":path}))
                }
                return Ok(());
            }
            _ => {}
        }
        self.offsets.remove("rank");
        self.query();
        Ok(())
    }
    pub fn traffic_page(&mut self, p: &mut Painter, x: i32, right: i32, footer: i32, title: bool) {
        let w = right - x;
        let t = p.t;
        let s = &self.report["summary"];
        let tr = &self.traffic;
        let a = x + if title { 124 } else { 38 };
        let bw = if w >= 676 { 70 } else { 44 };
        let b = right - 4 * bw - 9;
        let cw = ((b - a - 6) / 2).min(162);
        p.btn(
            R(a, 17, cw, 34),
            if tr.sub.is_empty() {
                "全部订阅"
            } else {
                &tr.sub
            },
            "traffic:sub",
            4,
        );
        p.btn(R(a + cw + 5, 17, cw, 34), tr.caption(), "traffic:range", 4);
        for (i, (label, id)) in [
            ("自动", "traffic:auto"),
            ("刷新", "traffic:refresh"),
            ("导出", "traffic:csv"),
            (if w >= 676 { "预算设置" } else { "预算" }, "budget"),
        ]
        .iter()
        .enumerate()
        {
            p.btn(
                R(b + i as i32 * (bw + 3), 17, bw, 34),
                label,
                *id,
                if i == 0 && self.prefs["autoRefresh"] != false {
                    3
                } else if i == 3 {
                    1
                } else {
                    0
                },
            )
        }
        let total = num(&s["proxyTotal"]);
        let short = footer < 530;
        for (i, (k, label, c)) in [
            ("proxyTotal", "代理总流量", t.accent),
            ("proxyD", "下载", t.green),
            ("proxyU", "上传", t.blue),
            ("billTotal", "倍率估算", t.ink),
        ]
        .iter()
        .enumerate()
        {
            let l = x + i as i32 * w / 4;
            let q = l + if i == 0 { 0 } else { 11 };
            let ww = w / 4 - 13;
            if i != 0 {
                p.rect(R(l, 72, 1, if short { 43 } else { 60 }), t.line, 0)
            }
            let v = num(&s[k]);
            p.small(R(q, 64, ww, 22), label);
            p.text(
                R(q, 85, ww, 28),
                bytes(v),
                if ww > 148 { 21 } else { 16 },
                *c,
                true,
                0,
            );
            if !short {
                let note = match i {
                    0 => format!(
                        "↓{} ↑{}",
                        speed(num(&self.meter["downSpeed"])),
                        speed(num(&self.meter["upSpeed"]))
                    ),
                    3 => format!("差额 {}", bytes((v - total).abs())),
                    _ => format!("占代理 {:.1}%", 100. * v as f64 / total.max(1) as f64),
                };
                p.small(R(q, 114, ww, 22), note)
            }
        }
        let y = if short { 122 } else { 144 };
        let h = ((footer - y) * 38 / 100).clamp(116, 264);
        p.rect(R(x, y, w, 1), t.line, 0);
        let split = if w >= 650 { w * 57 / 100 } else { w };
        self.chart(p, R(x, y + 6, split - 10, h - 10));
        if split < w {
            let bx = x + split + 14;
            let bw = right - bx;
            p.rect(R(bx - 14, y + 9, 1, h - 18), t.line, 0);
            p.text(R(bx, y + 4, bw, 26), "订阅预算与预测", 14, t.ink, true, 0);
            let count = list(&self.report["budgets"]).len();
            let r = R(bx, y + 31, bw, h - 34);
            let row_height = if r.3 >= 150 { 75 } else { 60 };
            let rows = (r.3 / row_height).max(1) as usize;
            let first = self.region(p, r, "budgets", count, rows);
            for (j, v) in list(&self.report["budgets"])
                .iter()
                .enumerate()
                .skip(first)
                .take(rows)
            {
                let y = r.1 + (j - first) as i32 * row_height;
                let width = bw - 15;
                if p.hit(R(bx, y, width, 58), format!("budget:{j}")) {
                    p.rect(R(bx, y, width, 58), t.hover, 6)
                }
                let percent = v["percent"].as_f64().unwrap_or_default();
                let info = if v["usageKnown"] == false {
                    "用量未知".into()
                } else {
                    format!(
                        "{:.1} / {:.1} GiB ({percent:.0}%)",
                        num(&v["usedBytes"]) as f64 / 1073741824.,
                        num(&v["totalBytes"]) as f64 / 1073741824.
                    )
                };
                p.text(
                    R(bx, y, width - 151, 23),
                    txt(&v["name"]),
                    13,
                    if v["active"] == true { t.accent } else { t.ink },
                    false,
                    0,
                );
                p.text(R(bx + width - 151, y, 151, 23), info, 12, t.ink, false, 2);
                let color = if percent >= 90. {
                    t.red
                } else if percent >= 70. {
                    t.accent
                } else {
                    t.green
                };
                p.rect(R(bx, y + 25, width, 4), t.line, 2);
                p.rect(
                    R(
                        bx,
                        y + 25,
                        (width as f64 * percent.clamp(0., 100.) / 100.) as i32,
                        4,
                    ),
                    color,
                    2,
                );
                let details = budget_hint(v);
                let (first, second) = details.split_once('\n').unwrap_or((&details, ""));
                p.small(R(bx, y + 30, width, 21), first);
                if row_height == 75 {
                    p.small(R(bx, y + 50, width, 21), second)
                }
            }
        }
        let mut y = y + h;
        p.rect(R(x, y, w, 1), t.line, 0);
        y += 6;
        let tr = &self.traffic;
        for (i, label) in LABEL.iter().enumerate() {
            p.btn(
                R(x + 53 * i as i32, y, 53, 30),
                label,
                format!("traffic:dim:{i}"),
                if tr.dim == i { 3 } else { 0 },
            )
        }
        let rows = list(&self.report["rankings"]);
        p.text(
            R(x + 268, y, w - 270, 30),
            format!(
                "{} 项 · 合计 {}",
                rows.len(),
                bytes(num(&self.report["filteredTotal"]))
            ),
            12,
            t.dim,
            false,
            2,
        );
        y += 36;
        let keys = (0..5)
            .filter(|&k| !tr.filters[DIM[k]].is_null())
            .collect::<Vec<_>>();
        if !keys.is_empty() {
            let span = w / keys.len() as i32;
            for (j, i) in keys.into_iter().enumerate() {
                let v = txt(&tr.filters[DIM[i]]);
                p.btn(
                    R(x + j as i32 * span, y, span.min(236) - 3, 25),
                    format!("{} · {} ×", LABEL[i], v),
                    format!("traffic:clear:{i}"),
                    3,
                )
            }
            y += 29
        }
        let widths = if w < 650 {
            [33, 17, 16, 16, 0, 18]
        } else {
            [28, 15, 14, 14, 15, 14]
        };
        let cols = columns(x, w - 13, &widths);
        p.rect(R(x, y, w - 12, 32), t.side, 4);
        for (i, label) in [LABEL[tr.dim], "总流量", "下载", "上传", "倍率估算", "占比"]
            .iter()
            .enumerate()
        {
            let (l, c) = cols[i];
            if c == 0 {
                continue;
            }
            let r = R(l, y, c, 32);
            if i < 5 {
                p.hit(r, format!("traffic:sort:{i}"));
            }
            let arrow = if tr.sort == i {
                if tr.asc {
                    " ↑"
                } else {
                    " ↓"
                }
            } else {
                ""
            };
            p.text(
                r.pad(5),
                format!("{label}{arrow}"),
                12,
                t.dim,
                false,
                if i == 0 { 0 } else { 2 },
            )
        }
        y += 32;
        let len = rows.len();
        let visible = ((footer - y) / 35).max(1) as usize;
        let start = self.region(p, R(x, y, w, footer - y), "rank", len, visible);
        if len == 0 {
            p.text(
                R(x, y, w, footer - y),
                if self.report.is_null() {
                    "正在读取账本…"
                } else {
                    "此时间范围内暂无代理流量"
                },
                14,
                t.dim,
                false,
                1,
            )
        }
        for (i, v) in list(&self.report["rankings"])
            .iter()
            .enumerate()
            .skip(start)
            .take(visible)
        {
            let yy = y + (i - start) as i32 * 35;
            let r = R(x, yy, w - 13, 35);
            if p.hit(r, format!("traffic:row:{i}")) {
                p.rect(r, t.hover, 4)
            }
            let mult = v["mult"].as_f64().unwrap_or_default();
            let suffix = if self.traffic.dim == 2 && mult > 0. && mult != 1. {
                format!("  ×{mult}")
            } else {
                String::new()
            };
            let share = v["share"].as_f64().unwrap_or_default();
            for (j, label) in [
                format!(
                    "{}   {}{}",
                    i + 1,
                    dashboard::clean(txt(&v["name"])),
                    suffix
                ),
                bytes(num(&v["total"])),
                bytes(num(&v["d"])),
                bytes(num(&v["u"])),
                bytes(num(&v["bill"])),
                format!("{:.1}%", share * 100.),
            ]
            .iter()
            .enumerate()
            {
                let (l, c) = cols[j];
                let bar = if j == 5 && c > 94 { c - 62 } else { 0 };
                p.text(
                    R(l + 4, yy, c - 8 - bar, 34),
                    label,
                    if w < 720 { 12 } else { 13 },
                    [t.ink, t.ink, t.green, t.blue, t.ink, t.dim][j],
                    false,
                    if j == 0 { 0 } else { 2 },
                );
                if bar > 0 {
                    p.rect(R(l + c - bar, yy + 16, bar - 4, 4), t.line, 2);
                    p.rect(
                        R(l + c - bar, yy + 16, ((bar - 4) as f64 * share) as i32, 4),
                        t.accent,
                        2,
                    )
                }
            }
            p.rect(R(x, yy + 34, w - 13, 1), t.line, 0)
        }
    }
    fn chart(&mut self, p: &mut Painter, r: R) {
        let t = p.t;
        let R(x, y, w, h) = r;
        let bins = list(&self.report["trend"]);
        let n = bins.len() as i32;
        let step = num(&self.report["step"]);
        let unit = if step >= DAY {
            format!("{} 天", step / DAY)
        } else if step >= 3600 {
            format!("{} 小时", step / 3600)
        } else {
            format!("{} 分钟", step / 60)
        };
        p.text(
            R(x, y, w - 125, 23),
            format!("代理流量趋势 · 每 {unit}"),
            14,
            t.ink,
            true,
            0,
        );
        for (i, (c, s)) in [(t.down, "下载"), (t.up, "上传")].iter().enumerate() {
            let l = x + w - 115 + i as i32 * 58;
            p.rect(R(l, y + 7, 9, 9), *c, 0);
            p.small(R(l + 13, y, 40, 23), s)
        }
        let a = R(x + 3, y + 29, w - 8, h - 72);
        self.traffic.chart = r;
        p.hit(r, "chart");
        for j in 0..=2 {
            let yy = a.1 + j * a.3 / 2;
            if j == 2 {
                p.rect(R(a.0, yy, a.2, 1), t.dim, 0)
            } else {
                for z in (0..a.2).step_by(6) {
                    p.rect(R(a.0 + z, yy, 3, 1), t.line, 0)
                }
            }
        }
        if n == 0 {
            return;
        }
        let sum = |v: &V| num(&v["d"]) + num(&v["u"]);
        let peak = bins.iter().max_by_key(|v| sum(v)).unwrap();
        let max = sum(peak).max(1);
        let mut tip = None;
        for (i, v) in bins.iter().enumerate() {
            let i = i as i32;
            let l = a.0 + i * a.2 / n;
            let width = a.0 + (i + 1) * a.2 / n - l;
            let bw = (width * 63 / 100).clamp(1, 42);
            let left = l + (width - bw) / 2;
            let down = num(&v["d"]);
            let up = num(&v["u"]);
            let total = down + up;
            if R(l, a.1, width, a.3 + 18).has(p.mouse.0, p.mouse.1) {
                p.rect(R(l, a.1, width, a.3), t.hover, 3);
                tip = Some((l, v))
            }
            if total > 0 {
                let both = up > 0 && down > 0;
                let height = (a.3 as f64 * total as f64 / max as f64)
                    .round()
                    .max(if both { 3. } else { 1. }) as i32;
                let dh = if both {
                    ((down as f64 * height as f64 / total as f64).round() as i32)
                        .clamp(1, height - 2)
                } else if down > 0 {
                    height
                } else {
                    0
                };
                p.rect(R(left, a.1 + a.3 - dh, bw, dh), t.down, 0);
                p.rect(
                    R(left, a.1 + a.3 - height, bw, height - dh - i32::from(both)),
                    t.up,
                    0,
                )
            }
            if i == 0 || i == n / 2 || i == n - 1 {
                let label = txt(&v["label"]);
                let half = if label.len() > 5 { 39 } else { 19 };
                let center = (l + width / 2).clamp(x + half, x + w - half);
                p.text(
                    R(center - half, a.1 + a.3 + 1, half * 2, 20),
                    label,
                    11,
                    t.dim,
                    false,
                    1,
                )
            }
        }
        let s = &self.report["summary"];
        p.small(
            R(x, y + h - 22, w, 22),
            format!(
                "直连 {}  ·  未归属 {}  ·  峰值 {} {}",
                bytes(num(&s["directTotal"])),
                bytes(num(&s["unassignedTotal"])),
                txt(&peak["label"]),
                bytes(sum(peak))
            ),
        );
        if let Some((left, v)) = tip {
            let l = (left + 8).clamp(x, x + w - 272);
            p.rect(R(l, y + 26, 272, 29), t.ink, 7);
            p.text(
                R(l, y + 26, 272, 29),
                format!(
                    "{}   ↓ {}   ↑ {}",
                    txt(&v["label"]),
                    bytes(num(&v["d"])),
                    bytes(num(&v["u"]))
                ),
                12,
                t.bg,
                false,
                1,
            )
        }
    }
}
pub fn budget_hint(v: &V) -> String {
    let left = bytes(num(&v["remainingBytes"]));
    let deadline = txt(&v["deadlineDate"]);
    let exhaust = txt(&v["exhaustDate"]);
    let prefix = if v["expired"] == true {
        "已过期 · "
    } else if v["stale"] == true {
        "数据已过期 · "
    } else if v["localOnly"] == true {
        "本地估算 · "
    } else {
        ""
    };
    let mode = match txt(&v["billingMode"]) {
        "monthly" => "月付",
        "usage" => "按量",
        _ => "自动",
    };
    let hint = if !exhaust.is_empty() {
        format!("预计 {exhaust} 耗尽")
    } else if !deadline.is_empty() {
        format!(
            "{deadline} {} · 日均可用 {}",
            if v["deadlineIsExpiry"] == true {
                "到期"
            } else {
                "重置"
            },
            bytes(num(&v["dailyAllowanceBytes"]))
        )
    } else {
        "暂无预测".into()
    };
    let balance = if v["usageKnown"] == false {
        "已用量未知".into()
    } else if num(&v["totalBytes"]) <= 0 {
        "总额度未知".into()
    } else if num(&v["remainingBytes"]) <= 0 {
        "已用尽".into()
    } else {
        format!("剩 {left}")
    };
    let detail = if !deadline.is_empty() && !exhaust.is_empty() {
        format!(
            "{deadline} {} · {hint}",
            if v["deadlineIsExpiry"] == true {
                "到期"
            } else {
                "重置"
            }
        )
    } else {
        hint
    };
    let avg = if num(&v["dailyAvgBytes"]) > 0 {
        format!(" · 日均 {}", bytes(num(&v["dailyAvgBytes"])))
    } else {
        String::new()
    };
    format!("{prefix}{mode} · {balance}{avg}\n{detail}")
}
