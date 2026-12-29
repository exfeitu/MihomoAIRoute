//! 侧栏、节点与历史使用同一套可缩放网格。只绘制视口中实际可见的行。
use super::{app::*, draw::*, *};
pub fn clean(s: &str) -> &str {
    s.trim_start_matches(|c: char| ('\u{1f1e6}'..='\u{1f1ff}').contains(&c) || c.is_whitespace())
}
pub fn value(n: &V) -> String {
    if num(n) > 0 {
        num(n).to_string()
    } else {
        "—".into()
    }
}
impl App {
    pub fn expanded(&self) -> bool {
        self.w >= 860 && self.collapsed != Some(true)
    }
    pub fn dashboard(&mut self, p: &mut Painter) {
        let (w, h, t) = (self.w, self.h, p.t);
        let full = self.expanded();
        let left = if full { 190 } else { 60 };
        p.rect(R(0, 0, left, h), t.side, 0);
        p.rect(R(left - 1, 0, 1, h), t.line, 0);
        p.image(R(17, 21, 26, 26), self.color);
        if full {
            p.text(R(51, 0, 138, 68), NAME, 14, t.ink, true, 0)
        }
        let all = list(&self.status["rows"]);
        for i in 0..3 {
            let r = R(11, 76 + i as i32 * 43, left - 22, 37);
            let hot = p.hit(r, format!("page:{i}"));
            let active = self.page == i;
            if hot || active {
                p.rect(r, if active { t.soft } else { t.hover }, 9)
            }
            p.text(
                R(11, r.1, 38, 37),
                ["\u{e968}", "\u{e81c}", "\u{e9d9}"][i],
                16,
                if active { t.accent } else { t.dim },
                false,
                1,
            );
            if full {
                p.text(
                    R(49, r.1, 105, 37),
                    PAGES[i],
                    14,
                    if active { t.ink } else { t.dim },
                    active,
                    0,
                );
                if i == 0 {
                    p.text(
                        R(142, r.1, 28, 37),
                        all.len().to_string(),
                        12,
                        t.dim,
                        false,
                        2,
                    )
                }
            }
        }
        if full && h > 455 {
            p.small(R(22, h - 226, 153, 22), "今日代理流量");
            p.text(
                R(22, h - 202, 164, 34),
                bytes(num(&self.meter["today"]["proxyTotal"])),
                21,
                t.ink,
                true,
                0,
            );
            for (i, k) in ["downSpeed", "upSpeed"].iter().enumerate() {
                let y = h - 167 + 23 * i as i32;
                p.text(
                    R(22, y, 72, 22),
                    ["↓  下载", "↑  上传"][i],
                    13,
                    [t.green, t.blue][i],
                    false,
                    0,
                );
                p.text(
                    R(80, y, 86, 22),
                    speed(num(&self.meter[k])),
                    12,
                    t.dim,
                    false,
                    2,
                )
            }
        }
        p.rect(R(20, h - 113, left - 40, 1), t.line, 0);
        for (i, (g, label, id)) in [
            (
                "\u{e708}",
                if self.dark {
                    "浅色模式"
                } else {
                    "深色模式"
                },
                "theme",
            ),
            ("\u{e713}", "监测设置", "settings"),
        ]
        .iter()
        .enumerate()
        {
            let r = R(11, h - 99 + i as i32 * 43, left - 22, 36);
            if p.hit(r, *id) {
                p.rect(r, t.hover, 8)
            }
            p.text(R(11, r.1, 38, 36), g, 16, t.dim, false, 1);
            if full {
                p.text(R(49, r.1, 121, 36), label, 14, t.dim, false, 0)
            }
        }
        let x = left + if w < 760 { 12 } else { 22 };
        let right = w - (x - left);
        let width = right - x;
        p.btn(R(x, 17, 32, 34), "\u{e700}", "collapse", 0);
        let show_title = width >= 555 || self.page != 2;
        if show_title {
            p.text(R(x + 40, 0, 108, 68), PAGES[self.page], 18, t.ink, true, 0)
        }
        let footer = h - 44;
        let busy = self.status["busy"] == true;
        let paused = self.status["paused"] == true;
        p.rect(R(x, footer, width, 1), t.line, 0);
        if busy && num(&self.status["total"]) > 0 {
            p.rect(
                R(
                    x,
                    footer,
                    width * num(&self.status["done"]) as i32 / num(&self.status["total"]) as i32,
                    3,
                ),
                t.accent,
                0,
            )
        }
        let state = if !self.online {
            "后台中断，正在恢复…"
        } else if self.status["message"].is_null() {
            "正在启动…"
        } else {
            txt(&self.status["message"])
        };
        let sc = if !self.online || !self.status["reason"].is_null() {
            t.red
        } else if paused || busy {
            t.accent
        } else {
            t.green
        };
        let fr = R(x, footer, width - if width >= 650 { 310 } else { 85 }, 44);
        p.hit(
            fr,
            if self.status["reason"].is_string() {
                "binding"
            } else {
                "settings"
            },
        );
        p.rect(R(x, footer + 18, 9, 9), sc, 5);
        p.text(fr.pad(16), state, 13, sc, false, 0);
        if width >= 650 {
            let date = txt(&self.status["updated"]);
            if !date.is_empty() {
                p.text(
                    R(right - 308, footer, 213, 44),
                    format!("上次完成  {date}"),
                    12,
                    t.dim,
                    false,
                    2,
                )
            }
        }
        p.btn(
            R(right - 78, footer + 6, 77, 32),
            if paused { "▷ 继续" } else { "Ⅱ  暂停" },
            if paused { "resume" } else { "pause" },
            if self.online { 0 } else { 5 },
        );
        if self.page == 2 {
            self.traffic_page(p, x, right, footer, show_title);
            return;
        }
        let ready = self.online && !busy && !paused && self.status["rows"].is_array();
        let compact = width < 610;
        let len = if compact { 75 } else { 125 };
        p.btn(
            R(right - 109, 17, 109, 34),
            if busy {
                "检测中…"
            } else {
                "↻ 全量检测"
            },
            "full",
            if ready { 2 } else { 5 },
        );
        p.btn(
            R(right - 118 - len, 17, len, 34),
            if compact {
                "复测"
            } else {
                "复测优先节点"
            },
            "top",
            if ready { 1 } else { 5 },
        );
        if self.page == 0 {
            p.btn(
                R(
                    right - 130 - len - if compact { 96 } else { 137 },
                    17,
                    if compact { 96 } else { 137 },
                    34,
                ),
                MODES[self.filter],
                "filters",
                4,
            )
        }
        if width >= 695 {
            p.small(R(x + 139, 0, width - 545, 68), txt(&self.status["profile"]))
        }
        let mut y = 68;
        if self.page == 0 {
            for (i, field) in ["gemini", "ai"].iter().enumerate() {
                let r = R(x + i as i32 * (width / 2 + 7), y, width / 2 - 7, 72);
                let name = txt(&self.status[field]);
                let same = self.status["gpt"] != false;
                let n = all
                    .iter()
                    .filter(|row| {
                        if i == 0 || same {
                            num(&row["rank"]) > 0
                        } else {
                            row["ai"] == true
                        }
                    })
                    .count();
                let hot = all
                    .iter()
                    .position(|row| row["name"] == name)
                    .is_some_and(|idx| p.hit(r, format!("node:{idx}")));
                p.frame(r, if hot { t.hover } else { t.bg }, t.line, 13);
                let offset = if compact { 12 } else { 60 };
                if !compact {
                    p.rect(
                        R(r.0 + 15, y + 20, 32, 32),
                        if i == 0 {
                            t.soft
                        } else if self.dark {
                            0x244539
                        } else {
                            0xe0f0e9
                        },
                        16,
                    );
                    p.text(
                        R(r.0 + 15, y + 20, 32, 32),
                        ["✦", "\u{e968}"][i],
                        17,
                        [t.accent, t.green][i],
                        false,
                        1,
                    )
                }
                let left = r.0 + offset;
                let avail = r.2 - offset - 23;
                let service = if i == 0 {
                    "Gemini / Antigravity"
                } else if same {
                    "GPT"
                } else {
                    "普通 AI"
                };
                p.small(
                    R(left, y + 10, avail + 15, 25),
                    format!("{service}   ·   {n} 个候选"),
                );
                self.named(
                    p,
                    R(left, y + 33, avail, 27),
                    if name.is_empty() { "—" } else { name },
                    true,
                );
                p.text(
                    R(r.0 + r.2 - 28, y, 23, 72),
                    "\u{e76c}",
                    12,
                    t.dim,
                    false,
                    1,
                )
            }
            y += 84;
        }
        let history = self.page == 1;
        let fields: &[&str] = if history {
            &["完成时间", "任务", "检测节点", "基础通过", "合格节点"]
        } else if compact {
            &["顺位", "节点", "延迟 ms", "评分 ms", "检测结果", ""]
        } else {
            &[
                "顺位",
                "节点",
                "地区",
                "基础检测",
                "延迟 ms",
                "评分 ms",
                "三轮耗时 ms",
                "检测结果",
                "详情",
            ]
        };
        let widths: &[i32] = if history {
            &[31, 20, 17, 16, 16]
        } else if compact {
            &[10, 35, 14, 14, 21, 6]
        } else {
            &[6, 23, 7, 10, 9, 9, 18, 13, 5]
        };
        let cols = columns(x, width - 11, widths);
        p.rect(R(x, y, width, 35), t.hover, 0);
        for (i, label) in fields.iter().enumerate() {
            let (l, n) = cols[i];
            p.text(
                R(l + 2, y, n - 4, 35),
                label,
                13,
                t.dim,
                false,
                if i == 1 && !history { 0 } else { 1 },
            )
        }
        y += 35;
        let rows = if history {
            list(&self.status["history"])
        } else {
            all
        };
        let ids: Vec<usize> = rows
            .iter()
            .enumerate()
            .filter(|(_, a)| {
                history
                    || match self.filter {
                        1 => num(&a["rank"]) > 0,
                        2 => a["ai"] == true && num(&a["rank"]) == 0,
                        3 => a["ai"] != true && num(&a["rank"]) == 0,
                        _ => true,
                    }
            })
            .map(|(i, _)| i)
            .collect();
        let r = R(x, y, width, footer - y);
        let shown = (r.3 / 40).max(1) as usize;
        if ids.is_empty() {
            let reason = txt(&self.status["reason"]);
            let label = if !reason.is_empty() {
                reason
            } else if history {
                "暂无检测历史"
            } else if self.filter != 0 {
                "当前筛选没有节点"
            } else {
                "等待节点检测结果"
            };
            p.text(R(x, y + r.3 / 2 - 45, width, 30), label, 16, t.ink, true, 1);
            p.text(
                R(x, y + r.3 / 2 - 10, width, 23),
                txt(&self.status["nextStep"]),
                13,
                t.dim,
                false,
                1,
            );
            if !reason.is_empty() {
                p.btn(
                    R(x + width / 2 - 72, y + r.3 / 2 + 19, 144, 34),
                    "查看绑定状态",
                    "binding",
                    1,
                )
            }
            return;
        }
        let start = self.region(
            p,
            r,
            if history { "history" } else { "nodes" },
            ids.len(),
            shown,
        );
        for (j, &idx) in ids.iter().skip(start).take(shown).enumerate() {
            let row = &self.status[if history { "history" } else { "rows" }][idx];
            let yy = y + j as i32 * 40;
            let rect = R(x, yy, width - 12, 39);
            if !history && p.hit(rect, format!("node:{idx}")) {
                p.rect(rect, t.hover, 6)
            }
            p.rect(R(x, yy + 39, width - 11, 1), t.line, 0);
            if history {
                for (i, key) in ["time", "kind", "count", "ai", "gemini"].iter().enumerate() {
                    let (l, n) = cols[i];
                    p.text(
                        R(l, yy, n, 40),
                        if i < 2 {
                            txt(&row[key]).to_string()
                        } else {
                            num(&row[key]).to_string()
                        },
                        13,
                        t.ink,
                        false,
                        1,
                    )
                }
                continue;
            }
            let pass = row["ai"] == true;
            let result = txt(&row["result"]);
            let rank = num(&row["rank"]) > 0;
            for (i, &col) in fields.iter().enumerate() {
                let (l, n) = cols[i];
                let cell = R(l + 2, yy, n - 4, 39);
                let mut c = t.ink;
                let s = match col {
                    "节点" => {
                        self.named(p, cell, txt(&row["name"]), false);
                        continue;
                    }
                    "顺位" => {
                        c = t.dim;
                        value(&row["rank"])
                    }
                    "地区" => txt(&row["loc"]).into(),
                    "基础检测" => {
                        c = if pass { t.green } else { t.dim };
                        if pass { "通过" } else { "—" }.into()
                    }
                    "延迟 ms" => value(&row["ms"]),
                    "评分 ms" => value(&row["score"]),
                    "三轮耗时 ms" => txt(&row["rounds"]).into(),
                    "检测结果" => {
                        c = if rank {
                            t.green
                        } else if result.contains("失败")
                            || result.contains("异常")
                            || result.contains("不符")
                        {
                            t.red
                        } else {
                            t.dim
                        };
                        result.into()
                    }
                    _ => {
                        c = t.dim;
                        "\u{e76c}".into()
                    }
                };
                if c == t.red {
                    p.rect(
                        R(l + 4, yy + 7, n - 8, 25),
                        if self.dark { 0x512828 } else { 0xf9e5df },
                        7,
                    )
                }
                p.text(cell, s, 13, c, false, 1)
            }
        }
    }
    fn named(&self, p: &mut Painter, mut r: R, name: &str, bold: bool) {
        let code: String = name
            .chars()
            .take(2)
            .filter(|c| ('\u{1f1e6}'..='\u{1f1ff}').contains(c))
            .map(|c| (b'A' + (c as u32 - 0x1f1e6) as u8) as char)
            .collect();
        if flag(&code).is_some() {
            p.image(R(r.0, r.1 + r.3 / 2 - 7, 18, 14), &code);
            r.0 += 25;
            r.2 -= 25
        }
        p.text(r, clean(name), if bold { 16 } else { 14 }, p.t.ink, bold, 0)
    }
    pub fn draw_menu(&mut self, p: &mut Painter) {
        let t = p.t;
        let w = self.w;
        let h = self.h;
        p.frame(R(0, 0, w, h), t.surface, t.line, 13);
        if self.submenu {
            for (i, c) in COLORS.iter().enumerate() {
                let y = 12 + i as i32 * ((h - 72) / 8).min(52);
                if p.hit(R(6, y, w - 12, 38), format!("color:{i}")) {
                    p.rect(R(6, y, w - 12, 38), t.hover, 7)
                }
                p.image(R(22, y + 7, 24, 24), c);
                p.label(R(60, y, 130, 38), LABELS[i]);
                if self.color == *c {
                    p.label(R(w - 42, y, 34, 38), "✓")
                }
            }
            p.btn(R(14, h - 51, w - 28, 37), "‹ 返回", "back", 1);
            return;
        }
        let pause = self.status["paused"] == true;
        let mp = self.meter["paused"] == true;
        let ready =
            self.online && !pause && self.status["busy"] != true && self.status["rows"].is_array();
        let items = [
            ("打开面板", "panel"),
            ("打开流量账本", "page:2"),
            ("", ""),
            ("今日代理", ""),
            ("当前网速", ""),
            ("当前订阅", ""),
            ("", ""),
            ("自动监测", if pause { "resume" } else { "pause" }),
            ("流量记录", if mp { "meter_resume" } else { "meter_pause" }),
            ("", ""),
            ("复测优先节点", "top"),
            ("全量检测", "full"),
            ("", ""),
            ("监测设置", "settings"),
            ("流量统计与预算", "budget"),
            ("Gemini 地区优先级", "regions"),
            ("图标配色", "colors"),
            ("", ""),
            ("检查更新", "update"),
            ("重启应用", "restart"),
            ("退出应用", "quit"),
        ];
        let step = (h - 16 - 5 * 12) / 16;
        let mut y = 8;
        for (i, (s, id)) in items.iter().enumerate() {
            if s.is_empty() {
                p.rect(R(0, y + 6, w, 1), t.line, 0);
                y += 12;
                continue;
            }
            let r = R(6, y, w - 12, step);
            let disabled = matches!(i, 10 | 11) && !ready;
            if !disabled && !id.is_empty() && p.hit(r, *id) {
                p.rect(r, t.hover, 7)
            }
            if (i == 7 && !pause) || (i == 8 && !mp) {
                p.text(R(6, y, 33, step), "\u{e73e}", 14, t.dim, false, 1)
            }
            p.text(
                R(41, y, w - 55, step),
                s,
                14,
                if disabled || id.is_empty() {
                    t.dim
                } else {
                    t.ink
                },
                false,
                0,
            );
            let more = match i {
                3 => {
                    let a = &self.meter["today"];
                    let b = bytes(num(&a["proxyTotal"]));
                    if a["billTotal"] != a["proxyTotal"] {
                        format!("{b} (估 {})", bytes(num(&a["billTotal"])))
                    } else {
                        b
                    }
                }
                4 => format!(
                    "↓{}  ↑{}",
                    speed(num(&self.meter["downSpeed"])),
                    speed(num(&self.meter["upSpeed"]))
                ),
                5 => {
                    let a = &self.meter["activeBudget"];
                    if num(&a["remainingBytes"]) > 0 {
                        format!(
                            "{} · 剩 {}",
                            txt(&a["name"]),
                            bytes(num(&a["remainingBytes"]))
                        )
                    } else {
                        txt(&self.meter["sub"]).into()
                    }
                }
                16 => "\u{e76c}".into(),
                _ => String::new(),
            };
            p.text(R(106, y, w - 125, step), more, 13, t.ink, false, 2);
            y += step
        }
    }
    pub fn draw_update(&mut self, p: &mut Painter) {
        let t = p.t;
        let w = self.w;
        let h = self.h;
        let waiting = self.draft["waiting"] == true;
        p.image(R(26, 26, 42, 42), self.color);
        p.text(R(82, 18, w - 110, 34), NAME, 20, t.ink, true, 0);
        p.small(
            R(82, 52, w - 100, 22),
            format!("当前版本  v{}", txt(&self.draft["current"])),
        );
        p.rect(R(23, 91, w - 46, 1), t.line, 0);
        for (i, line) in wrap(&self.msg, (w - 54) / 14).iter().take(4).enumerate() {
            p.label(R(27, 107 + i as i32 * 23, w - 54, 23), line)
        }
        let install = !txt(&self.draft["latest"]).is_empty();
        p.btn(R(w - 238, h - 59, 84, 36), "关闭", "back", 0);
        p.btn(
            R(w - 146, h - 59, 120, 36),
            if waiting {
                "请稍候…"
            } else if install {
                "一键更新"
            } else {
                "重新检查"
            },
            if install {
                "update.install"
            } else {
                "update.check"
            },
            if waiting || self.updated.is_some() {
                5
            } else {
                2
            },
        );
    }
}
pub fn columns(x: i32, w: i32, widths: &[i32]) -> Vec<(i32, i32)> {
    let sum: i32 = widths.iter().sum();
    let mut c = 0;
    widths
        .iter()
        .map(|a| {
            let left = w * c / sum;
            c += a;
            (x + left, w * c / sum - left)
        })
        .collect()
}
pub fn wrap(text: &str, n: i32) -> Vec<String> {
    let mut out = vec![];
    for l in text.lines() {
        let mut s = String::new();
        let mut count = 0;
        for ch in l.chars() {
            count += if ch.is_ascii() { 1 } else { 2 };
            if count > n * 2 {
                out.push(std::mem::take(&mut s));
                count = 2
            }
            s.push(ch)
        }
        out.push(s)
    }
    out
}
