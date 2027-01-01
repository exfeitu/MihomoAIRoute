//! 表单和滚动列表均按 DIP 布局，鼠标命中范围来自实际绘制的行。
use super::*;
use crate::draw::{Painter, LABELS, R};

struct Field(String, String, String);
fn field(name: &str, value: impl ToString, id: impl ToString) -> Field {
    Field(name.into(), value.to_string(), id.to_string())
}
impl App {
    fn fields(&self) -> Vec<Field> {
        let d = &self.draft;
        let mut a = vec![];
        match self.sheet() {
            "details" => {
                let v = &d["node"];
                a.push(field("节点", dashboard::clean(txt(&v["name"])), ""));
                for (key, title) in [
                    ("rank", "顺位"),
                    ("loc", "地区"),
                    ("ms", "延迟 ms"),
                    ("score", "评分 ms"),
                    ("rounds", "三轮耗时 ms"),
                    ("result", "检测结果"),
                ] {
                    a.push(field(title, display(&v[key]), ""))
                }
                a.push(field(
                    "基础检测",
                    if v["ai"] == true {
                        "通过"
                    } else {
                        "未通过"
                    },
                    "",
                ))
            }
            "pick" => {
                for (i, s) in self.options.iter().enumerate() {
                    a.push(field(s, "", format!("choose:{i}")))
                }
            }
            "schedule" if TASK[num(&d["task"]) as usize] == "health" => {
                let v = &d["rule"];
                a.push(field(
                    "检测方式",
                    HEALTH_NAMES[index(&HEALTH, &v["mode"])],
                    "healthMode",
                ));
                match txt(&v["mode"]) {
                    "interval" => {
                        a.push(field("间隔秒数", txt(&v["value"]), "healthSeconds"));
                        a.push(field("允许范围", "30 至 86400 秒", ""));
                    }
                    "off" => a.push(field("已停用", "登录和模型接口探测", "")),
                    _ => {
                        a.push(field("空闲时", "每 30 分钟", ""));
                        a.push(field("近期有相关流量", "每 5 分钟", ""));
                        a.push(field("接口超时", "每 30 秒复核，最多两次", ""));
                    }
                }
                a.push(field("其他监测计划", "不受影响", ""));
            }
            "schedule" => {
                let v = &d["rule"];
                a.push(field("计划类型", MODES[index(&MODE, &v["mode"])], "mode"));
                if v["mode"] != "off" {
                    a.push(field(
                        if v["mode"] == "cron" {
                            "分 时 日 月 周"
                        } else if v["mode"] == "interval" {
                            "间隔"
                        } else {
                            "时间 HH:mm"
                        },
                        txt(&v["value"]),
                        "time",
                    ));
                    if v["mode"] == "interval" {
                        a.push(field("单位", UNITS[index(&UNIT, &v["unit"])], "unit"))
                    }
                    a.push(field("预览执行时间", "", "preview"))
                }
                a.push(field("立即运行一次", "使用当前任务", "run"))
            }
            "binding" => {
                for k in ["reason", "nextStep"] {
                    for l in dashboard::wrap(txt(&self.status[k]), 29) {
                        a.push(field(&l, "", ""))
                    }
                }
                if self.status["bindingCode"] == "verified" {
                    a.push(field("已绑定", txt(&self.status["profile"]), ""))
                }
                a.push(field("查看覆写说明", "", "guide"));
                a.push(field("重新检查", "", "recheck"));
                a.push(field("重新绑定订阅", "", "bind"))
            }
            "bind" => {
                let v = &d["bind"];
                a.push(field("当前订阅", txt(&v["profileName"]), ""));
                a.push(field("重新识别", "订阅和内核", "rescan"));
                a.push(field("策略组", txt(&v["group"]), "group"));
                a.push(field("GPT 共用合格出口", on(&v["gpt"]), "gpt"));
                if !list(&v["cores"]).is_empty() {
                    a.push(field(
                        "已识别的 Mihomo 内核",
                        format!("{} 个", list(&v["cores"]).len()),
                        "cores",
                    ));
                }
                a.push(field("选择内核文件", "浏览…", "core"));
                for l in dashboard::wrap(txt(&v["core"]), 29) {
                    a.push(field(&l, "", ""))
                }
                if v["conflict"] == true {
                    a.push(field("检测到已有覆写，请检查执行顺序", "", ""))
                }
            }
            "colors" => {
                for (i, c) in COLORS.iter().enumerate() {
                    a.push(field(
                        LABELS[i],
                        if self.color == *c { "已选" } else { "" },
                        format!("color:{i}"),
                    ))
                }
            }
            "regions" => {
                for (i, c) in region_order(&d["regions"]).iter().enumerate() {
                    let name = REGION.iter().find(|(k, _)| k == c).unwrap().1;
                    a.push(field(
                        &format!("{c}   {name}"),
                        if i < list(&d["regions"]).len() {
                            format!("优先 {}", i + 1)
                        } else {
                            "未指定".into()
                        },
                        format!("region:{i}"),
                    ))
                }
                a.push(field("清空优先级", "按检测结果排序", "resetRegions"))
            }
            "budget" => {
                let b = &d["budget"];
                let n = num(&b["sampleIntervalMs"]);
                a.push(field(
                    "采样间隔",
                    if n == 0 {
                        "自适应".into()
                    } else {
                        format!("{n} 毫秒")
                    },
                    "sample",
                ));
                a.push(field("保留天数", display(&b["retentionDays"]), "limit:0"));
                a.push(field(
                    "订阅",
                    if sub(d).is_empty() {
                        "选择订阅"
                    } else {
                        sub(d)
                    },
                    "subName",
                ));
                if !sub(d).is_empty() {
                    let v = budget(d);
                    if let Some(data) = list(&self.report["budgets"])
                        .iter()
                        .find(|v| v["name"] == sub(d))
                    {
                        for line in traffic::budget_hint(data).lines() {
                            a.push(field(line, "", ""))
                        }
                    }
                    a.push(field(
                        "计费方式",
                        BILL[index(&BILL_KEY, &v["billingMode"])],
                        "billing",
                    ));
                    a.push(field(
                        "流量预算 GiB",
                        if num(&v["budgetGB"]) == 0 && v["budgetGB"].as_f64().unwrap_or(0.) == 0. {
                            "沿用订阅".into()
                        } else {
                            display(&v["budgetGB"])
                        },
                        "budgetGB",
                    ));
                    if v["billingMode"] == "monthly" {
                        a.push(field(
                            "每月重置日",
                            if v["resetDay"].is_null() {
                                "自动识别".into()
                            } else {
                                display(&v["resetDay"])
                            },
                            "resetDay",
                        ))
                    }
                }
                a.push(field("流量提醒", on(&b["alertsEnabled"]), "alertsEnabled"));
                a.push(field(
                    "配额提醒 %",
                    list(&b["quotaThresholds"])
                        .iter()
                        .map(display)
                        .collect::<Vec<_>>()
                        .join(" / "),
                    "thresholds",
                ));
                for (i, (key, label, _, _)) in LIMITS.iter().enumerate().skip(1) {
                    a.push(field(label, display(&b[key]), format!("limit:{i}")))
                }
            }
            "rules" => {
                let v = &d["local"];
                let s = &v["settings"];
                a.push(field("本地分流总开关", on(&s["enabled"]), "master"));
                for (i, g) in GROUP.iter().enumerate() {
                    a.push(field(
                        GROUP_NAME[i],
                        on(&s["groups"][g]),
                        format!("category:{i}"),
                    ))
                }
                a.push(field(
                    if v["retired"] == true {
                        "移除已复核的旧登记"
                    } else {
                        "等价接管旧 YAML"
                    },
                    on(&d["migrate"]),
                    "migration",
                ));
                for (i, r) in list(&s["rows"]).iter().enumerate() {
                    let scope = if r["scope"] == "*" {
                        "全局"
                    } else if r["scope"] == v["profile"] {
                        "当前"
                    } else {
                        "其他"
                    };
                    a.push(field(
                        &format!(
                            "{}   {} · {}   {}",
                            i + 1,
                            on(&r["enabled"]),
                            scope,
                            txt(&r["kind"])
                        ),
                        format!("{}   →   {}", txt(&r["value"]), target(&r["target"])),
                        format!("row:{i}"),
                    ))
                }
            }
            "row" => {
                let v = &d["row"];
                a.push(field("启用", on(&v["enabled"]), "enabled"));
                a.push(field("来源", txt(&v["source"]), ""));
                a.push(field(
                    "分组",
                    GROUP_NAME[index(&GROUP, &v["group"])],
                    "ruleGroup",
                ));
                a.push(field(
                    "生效范围",
                    if v["scope"] == "*" {
                        "全局"
                    } else {
                        "当前订阅"
                    },
                    "scope",
                ));
                a.push(field("匹配类型", txt(&v["kind"]), "kind"));
                a.push(field("规则值", txt(&v["value"]), "ruleValue"));
                a.push(field("目标", target(&v["target"]), "dest"));
                if v["kind"] == "IP-CIDR" {
                    a.push(field("跳过 DNS 解析", on(&v["noResolve"]), "noResolve"))
                }
                if v["kind"] == "GEOSITE" {
                    a.push(field("排除 Steam", on(&v["excludeSteam"]), "excludeSteam"))
                }
                a.push(field("启用同范围的整组规则", "", "enableGroup"))
            }
            _ => {}
        }
        a
    }
    fn settings_panel(&self, p: &mut Painter) {
        let t = p.t;
        let h = (self.h - 30).min(594);
        let width = 510.min(self.w - 40);
        let x = (self.w - width) / 2;
        let y = (self.h - h) / 2;
        let l = x + 24;
        let w = width - 48;
        let r = R(x, y, width, h);
        p.cover(r);
        p.rect(R(x - 2, y + 2, width + 4, h + 2), t.line, 16);
        p.frame(r, t.bg, t.line, 16);
        p.text(R(l, y + 9, w - 36, 36), "监测设置", 18, t.ink, true, 0);
        p.btn(R(l + w - 30, y + 11, 32, 32), "×", "back", 0);
        p.small(
            R(l, y + 43, w, 20),
            "点击时间修改计划，执行一次会立即开始检测。",
        );
        let step = (h - 132) / 10;
        for (i, k) in TASK.iter().enumerate() {
            let yy = y + 69 + step * i as i32;
            p.label(R(l, yy, 134, step), NAMES[i]);
            if *k == "health" {
                let rule = &self.draft["rules"][k];
                let label = match txt(&rule["mode"]) {
                    "interval" => format!("每 {} 秒", txt(&rule["value"])),
                    "off" => "关闭".into(),
                    _ => "自适应 · 活跃 5 分钟 / 空闲 30 分钟".into(),
                };
                p.btn(
                    R(l + 132, yy + 3, w - 132, step - 6),
                    label,
                    format!("schedule:{i}"),
                    4,
                );
                continue;
            }
            p.btn(
                R(l + 132, yy + 3, w - 222, step - 6),
                rule_text(&self.draft["rules"][k]),
                format!("schedule:{i}"),
                4,
            );
            p.btn(
                R(l + w - 84, yy + 2, 84, step - 4),
                "执行一次",
                format!("runNow:{i}"),
                0,
            );
        }
        let line = y + 70 + step * TASK.len() as i32;
        p.rect(R(l, line, w, 1), t.line, 0);
        if p.hit(R(l, line + 1, w, step), "login") {
            p.rect(R(l, line + 1, w, step), t.hover, 8)
        }
        p.label(R(l, line, 182, step), "登录时启动");
        p.rect(
            R(l + w - 40, line + step / 2 - 10, 38, 20),
            if self.login { t.green } else { t.dim },
            10,
        );
        p.rect(
            R(
                l + w - if self.login { 20 } else { 38 },
                line + step / 2 - 8,
                16,
                16,
            ),
            t.surface,
            8,
        );
        let color = LABELS[COLORS.iter().position(|s| *s == self.color).unwrap_or(0)];
        for (i, (id, s, g)) in [
            ("regions", "Gemini 地区优先级", "✦"),
            ("rules", "本地分流规则", "\u{e8ab}"),
            ("folder", "打开本地数据目录", "\u{e8b7}"),
            ("colors", &format!("图标配色 · {color}"), "\u{e790}"),
            ("bind", "内核路径 / 重新绑定", "\u{e71b}"),
            ("binding", "绑定状态", "\u{e946}"),
            ("update", &format!("检查更新 · v{VERSION}"), "\u{e72c}"),
            ("budget", "流量统计与预算", "\u{e9d9}"),
        ]
        .iter()
        .enumerate()
        {
            let left = l + i as i32 % 2 * (w / 2 + 6);
            let yy = line + step * (1 + i as i32 / 2);
            let span = w / 2 - 6;
            let cell = R(left, yy, span, step - 2);
            if p.hit(cell, *id) {
                p.rect(cell, t.hover, 8)
            }
            p.text(R(left, yy, 27, step), g, 15, t.ink, false, 1);
            p.text(R(left + 30, yy, span - 49, step), s, 13, t.ink, false, 0);
            p.text(
                R(left + span - 19, yy, 19, step),
                "\u{e76c}",
                11,
                t.dim,
                false,
                1,
            )
        }
        p.btn(R(l, y + h - 55, 72, 36), "关于", "about", 0);
        p.btn(R(l + w - 108, y + h - 55, 108, 36), "完成", "back", 2);
    }
    pub fn draw_sheet(&mut self, p: &mut Painter) {
        if self.sheet() == "settings" {
            self.settings_panel(p);
            return;
        }

        let kind = self.sheet().to_owned();
        let k = kind.as_str();
        let t = p.t;
        let title = match k {
            "settings" => "监测设置",
            "schedule" => NAMES[num(&self.draft["task"]) as usize],
            "rules" => "本地分流规则",
            "row" => "编辑规则",
            "binding" => "绑定状态",
            "bind" => "订阅与内核",
            "details" => "节点详情",
            "budget" => "流量统计与预算",
            "regions" => "Gemini 地区优先级",
            "colors" => "图标配色",
            _ => &self.title,
        }
        .to_string();
        let width = if k == "rules" || k == "note" && self.action == "applyRules" {
            780
        } else if k == "input" {
            480
        } else {
            516
        }
        .min(self.w - 64);
        let lines = dashboard::wrap(&self.msg, (width - 64) / 14);
        let fields = self.fields();
        let count = if k == "note" {
            lines.len()
        } else {
            fields.len()
        };
        let line = if k == "note" { 24 } else { 40 };
        let h = if k == "input" {
            174
        } else {
            (count as i32 * line + 132).clamp(200, (self.h - 42).max(200))
        };
        let x = (self.w - width) / 2;
        let y = (self.h - h) / 2;
        let left = x + 20;
        let w = width - 40;
        let frame = R(x, y, width, h);
        p.cover(frame);
        p.rect(R(x - 3, y + 2, width + 6, h + 3), t.line, 18);
        p.frame(frame, t.surface, t.line, 16);
        p.text(R(left, y + 8, w - 38, 46), title, 17, t.ink, true, 0);
        p.btn(R(x + width - 48, y + 12, 32, 32), "×", "back", 0);
        let bottom = y + h - 54;
        let top = y + 60;
        if k != "input" {
            let r = R(left - 4, top, w + 10, h - 126);
            let visible = (r.3 / line).max(1) as usize;
            let first = self.region(p, r, k, count, visible);
            for i in first..(first + visible).min(count) {
                let yy = top + (i - first) as i32 * line;
                if k == "note" {
                    p.label(R(left, yy, w - 10, line), &lines[i]);
                    continue;
                }
                let Field(name, value, id) = &fields[i];
                let arrows = k == "regions" && i < list(&self.draft["regions"]).len();
                let span = w - if arrows { 86 } else { 11 };
                let button = R(left - 5, yy, span + 7, line - 1);
                if !id.is_empty() && p.hit(button, id) {
                    p.rect(button, t.hover, 7)
                }
                let mut l = left;
                if k == "colors" {
                    p.image(R(left, yy + 7, 25, 25), COLORS[i]);
                    l += 37
                }
                if arrows {
                    for (j, action) in ["up", "down"].iter().enumerate() {
                        p.btn(
                            R(left + span + 6 + j as i32 * 34, yy + 4, 31, 31),
                            if j == 0 { "↑" } else { "↓" },
                            format!("{action}:{i}"),
                            0,
                        )
                    }
                }
                let suffix = if id.is_empty() || arrows { 0 } else { 20 };
                let name_w = if value.is_empty() {
                    span - (l - left) - suffix
                } else if k == "rules" {
                    span / 2
                } else {
                    158
                };
                p.text(
                    R(l, yy, name_w, line),
                    name,
                    if k == "rules" { 13 } else { 14 },
                    t.ink,
                    false,
                    0,
                );
                if !value.is_empty() {
                    p.text(
                        R(l + name_w, yy, left + span - l - name_w - suffix, line),
                        value,
                        13,
                        if value == "开启" || value == "已选" {
                            t.accent
                        } else {
                            t.dim
                        },
                        false,
                        2,
                    )
                }
                if suffix > 0 {
                    p.text(
                        R(left + span - 14, yy, 16, line),
                        "\u{e76c}",
                        11,
                        t.dim,
                        false,
                        2,
                    )
                }
                p.rect(R(left, yy + line - 1, span, 1), t.line, 0);
            }
        }
        let (mut label, action) = match k {
            "note" if self.action == "folder" => ("打开目录", "ok"),
            "note" if self.action == "applyRules" => ("确认应用", "ok"),
            "note" => ("确定", "ok"),
            "input" => ("确定", "accept"),
            "bind" => ("确认绑定", "checkBind"),
            "schedule" => ("保存", "save"),
            "budget" => ("保存", "saveBudget"),
            "regions" => ("保存", "saveRegions"),
            "rules" => ("预览变化", "previewRules"),
            "row" => ("保存草稿", "saveRow"),
            _ => ("完成", "back"),
        };
        if k == "settings" {
            label = "完成"
        }
        if k == "rules" || k == "row" {
            let controls = if k == "rules" {
                [
                    ("新增", "addRow"),
                    ("导入", "importRules"),
                    ("导出", "exportRules"),
                    ("恢复预设", "resetRules"),
                ]
            } else {
                [
                    ("上移", "upRow"),
                    ("下移", "downRow"),
                    ("删除", "deleteRow"),
                    ("", ""),
                ]
            };
            if k == "rules"
                || (num(&self.draft["idx"]) as usize)
                    < list(&self.draft["local"]["settings"]["rows"]).len()
            {
                for (i, (title, id)) in controls.iter().enumerate() {
                    if !id.is_empty() {
                        p.btn(R(left + i as i32 * 70, bottom, 68, 35), title, *id, 0)
                    }
                }
            }
        } else if action != "back" && (k != "note" || !self.action.is_empty()) {
            p.btn(R(left + w - 187, bottom, 74, 36), "取消", "back", 0)
        }
        p.btn(R(left + w - 108, bottom, 108, 36), label, action, 2);
    }
}
