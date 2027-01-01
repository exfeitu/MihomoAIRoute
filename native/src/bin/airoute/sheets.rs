//! 表单的草稿、提交和后台回执分开处理。预览不写入规则，保存必须带回同一版 revision。
use super::{app::*, draw::COLORS, *};
const TASK: [&str; 4] = ["check", "top", "full", "health"];
const NAMES: [&str; 4] = [
    "检查订阅变化",
    "复测优先节点",
    "全量检测",
    "Antigravity 检测",
];
const HEALTH: [&str; 3] = ["adaptive", "interval", "off"];
const HEALTH_NAMES: [&str; 3] = ["自适应", "固定间隔", "关闭"];
const MODES: [&str; 4] = ["每天", "固定间隔", "高级 Cron", "关闭"];
const MODE: [&str; 4] = ["daily", "interval", "cron", "off"];
const UNITS: [&str; 3] = ["分钟", "小时", "天"];
const UNIT: [&str; 3] = ["minutes", "hours", "days"];
const BILL: [&str; 3] = ["自动识别", "按量", "月付"];
const BILL_KEY: [&str; 3] = ["auto", "usage", "monthly"];
const GROUP: [&str; 5] = ["servers", "ranges", "games", "community", "custom"];
const GROUP_NAME: [&str; 5] = ["Steam 下载", "下载网段", "国内游戏", "Steam 社区", "自定义"];
const KIND: [&str; 6] = [
    "DOMAIN",
    "DOMAIN-SUFFIX",
    "DOMAIN-KEYWORD",
    "PROCESS-NAME",
    "IP-CIDR",
    "GEOSITE",
];
const REGION: [(&str, &str); 8] = [
    ("JP", "日本"),
    ("SG", "新加坡"),
    ("US", "美国"),
    ("KR", "韩国"),
    ("CA", "加拿大"),
    ("AU", "澳大利亚"),
    ("NZ", "新西兰"),
    ("IN", "印度"),
];
const LIMITS: [(&str, &str, i64, i64); 6] = [
    ("retentionDays", "保留天数", 7, 3650),
    ("cooldownMinutes", "通知冷却分钟", 1, 1440),
    ("appBurstMB", "应用突增 MiB", 0, 102400),
    ("appBurstMinutes", "应用观察分钟", 1, 120),
    ("uploadSpikeMB", "上传突增 MiB", 0, 102400),
    ("uploadSpikeMinutes", "上传观察分钟", 1, 120),
];
fn on(v: &V) -> &'static str {
    if *v == true {
        "开启"
    } else {
        "关闭"
    }
}
fn toggle(v: &mut V) {
    *v = json!(*v != true)
}
fn strings(a: &V) -> Vec<String> {
    list(a).iter().map(|v| txt(v).into()).collect()
}
fn opts(a: &[&str]) -> Vec<String> {
    a.iter().map(|s| s.to_string()).collect()
}
fn index(a: &[&str], v: &V) -> usize {
    a.iter().position(|s| v == *s).unwrap_or(0)
}
fn target(v: &V) -> &str {
    match txt(v) {
        "INHERIT" => "沿用订阅",
        "DIRECT" => "直连",
        s => s,
    }
}
fn rule_text(v: &V) -> String {
    let s = txt(&v["value"]);
    match txt(&v["mode"]) {
        "interval" => format!("每 {s} {}", UNITS[index(&UNIT, &v["unit"])]),
        "daily" => format!("每天 {s}"),
        "cron" => format!("Cron  {s}"),
        _ => "关闭".into(),
    }
}
fn display(v: &V) -> String {
    match v {
        V::Null => String::new(),
        V::String(s) => s.clone(),
        _ => v.to_string(),
    }
}
fn region_order(v: &V) -> Vec<&'static str> {
    let mut a = vec![];
    for r in list(v) {
        if let Some((key, _)) = REGION.iter().find(|(k, _)| r == *k) {
            if !a.contains(key) {
                a.push(*key)
            }
        }
    }
    for (k, _) in REGION {
        if !a.contains(&k) {
            a.push(k)
        }
    }
    a
}
fn sub(v: &V) -> &str {
    txt(&v["subName"])
}
fn budget(v: &V) -> &V {
    &v["budget"]["subscriptions"][sub(v)]
}
fn config(v: &mut V) -> &mut V {
    let key = sub(v).to_string();
    &mut v["budget"]["subscriptions"][key]
}
impl App {
    pub fn bind(&mut self) -> Result<()> {
        // 识别失败时仍然能选文件和重新扫描，但不能提交缺少订阅 ID 的绑定。
        let mut v = system::detect().unwrap_or_else(|_| {
            json!({
                "profileName":"请先在 Clash Party 选择订阅","groups":[],"gpt":true
            })
        });
        v["group"] = v["suggestedGroup"].clone();
        let cores = system::cores();
        v["core"] = json!(cores.first());
        v["cores"] = json!(cores);
        self.draft["bind"] = v;
        if self.sheet() != "bind" {
            self.open("bind")
        }
        Ok(())
    }
    pub fn guide(&mut self) {
        self.confirm(
            "启用全局覆写",
            &format!(
                "在 Clash Party 的覆写管理中导入本机脚本\n{}\n\n设置为全局启用，放在其他覆写之后执行。切换回面板，点击重新检查。请勿导入其他配置或删除自己的规则。",
                home().join("MihomoAIRoute.js").display()
            ),
            "folder",
        )
    }
    pub fn reply(&mut self, op: &str, v: &V) -> Result<()> {
        match op {
            "schedule.get" => {
                self.draft["rules"] = v["rules"].clone();
                self.login = system::enabled();
                self.open("settings")
            }
            "schedule.preview" => self.note("接下来三次执行时间", &strings(&v["times"]).join("\n")),
            "schedule.save" => {
                self.draft["rules"] = v["rules"].clone();
                self.back()
            }
            "schedule.run" => self.note("已开始", "可以在节点排名中查看检测进度。"),
            "bind" => {
                self.stack.clear();
                self.guide()
            }
            "regions" => {
                self.status["geminiRegions"] = self.draft["regions"].clone();
                self.back()
            }
            "local.get" => {
                self.draft["local"] = v["local"].clone();
                self.draft["migrate"] = json!(false);
                self.open("rules")
            }
            "local.preview" => {
                self.draft["review"] = v["local"].clone();
                self.confirm("核对分流变化", txt(&v["local"]["summary"]), "applyRules")
            }
            "local.import" => {
                self.draft["local"]["settings"] = v["local"]["settings"].clone();
                self.offsets.remove("rules");
                self.note("已导入草稿", "请检查规则和顺序，预览并确认后才会应用。")
            }
            "local.save" => {
                self.back();
                self.note("本地分流规则", "后台已确认保存。")
            }
            _ => {}
        }
        Ok(())
    }
    pub fn assign(&mut self, key: &str, s: &str, i: usize) -> Result<()> {
        let d = &mut self.draft;
        match key {
            "filter" => {
                self.filter = i;
                self.offsets.clear()
            }
            "sub" | "range" | "dates" => return self.traffic_assign(key, s, i),
            "healthMode" => {
                if d["rule"]["mode"] != HEALTH[i] {
                    d["rule"] = json!({"mode": HEALTH[i], "value": "300"})
                }
            }
            "mode" => {
                if d["rule"]["mode"] != MODE[i] {
                    d["rule"] = json!({"mode":MODE[i],"unit":"hours","value":(["09:00","6","0 9 * * 1-5",""][i])})
                }
            }
            "unit" => d["rule"]["unit"] = json!(UNIT[i]),
            "time" => d["rule"]["value"] = json!(s),
            "group" => d["bind"]["group"] = json!(s),
            "cores" => d["bind"]["core"] = json!(s),
            "billing" => {
                config(d)["billingMode"] = json!(BILL_KEY[i]);
                if i != 2 {
                    config(d)["resetDay"] = V::Null
                }
            }
            "subName" => d["subName"] = json!(s),
            "budgetGB" => {
                let n = if s.is_empty() { 0. } else { s.parse::<f64>()? };
                ensure!(n.is_finite() && n >= 0., "请输入非负流量");
                config(d)["budgetGB"] = json!(n)
            }
            "resetDay" => {
                let n = if s.is_empty() { 0 } else { s.parse::<i32>()? };
                ensure!((0..=31).contains(&n), "重置日为 1 到 31，留空自动识别");
                config(d)["resetDay"] = if n == 0 { V::Null } else { json!(n) }
            }
            "sample" => d["budget"]["sampleIntervalMs"] = json!(i * 500),
            "thresholds" => {
                let a = s
                    .split([',', '，'])
                    .map(|v| v.trim().parse::<u32>())
                    .collect::<std::result::Result<Vec<_>, _>>()?;
                ensure!(
                    a.iter().all(|v| (1..=100).contains(v)),
                    "请用逗号分隔 1 到 100 的整数"
                );
                d["budget"]["quotaThresholds"] = json!(a)
            }
            "ruleGroup" => d["row"]["group"] = json!(GROUP[i]),
            "scope" => {
                d["row"]["scope"] = if i == 0 {
                    d["local"]["profile"].clone()
                } else {
                    json!("*")
                }
            }
            "kind" => {
                d["row"]["kind"] = json!(s);
                if s != "IP-CIDR" {
                    d["row"]["noResolve"] = json!(false)
                }
                if s != "GEOSITE" {
                    d["row"]["excludeSteam"] = json!(false)
                }
            }
            "dest" => {
                d["row"]["target"] = json!(match i {
                    0 => "INHERIT",
                    1 => "DIRECT",
                    _ => s,
                })
            }
            "ruleValue" => d["row"]["value"] = json!(s),
            _ => {
                if let Some((_, _, lo, hi)) = LIMITS.iter().find(|t| t.0 == key) {
                    let n = s.parse::<i64>()?;
                    ensure!(n >= *lo && n <= *hi, "请输入 {lo} 到 {hi} 的整数");
                    d["budget"][key] = json!(n)
                }
            }
        }
        Ok(())
    }
    fn local(&mut self, action: &str, settings: V, op: &str) {
        self.ask(
            json!({"cmd":"local_rules","action":action,"settings":settings,"revision":self.draft["review"]["revision"],"migrate":self.draft["migrate"]==true}),
            op,
        )
    }
    pub fn sheet_action(&mut self, k: &str, i: usize, arg: &str) -> Result<()> {
        let d = &mut self.draft;
        match k {
            "login" => {
                system::startup(!self.login)?;
                self.login = system::enabled()
            }
            "guide" => self.guide(),
            "about" => self.note(NAME, &format!("版本  v{VERSION}\n\n使用 Mihomo 内核提供代理服务。\n项目及第三方许可见安装目录中的 LICENSE.txt 和 yaml-LICENSE.txt。")),
            "runNow" => self.ask(json!({"cmd":"schedule","action":"run","key":TASK[i]}), "schedule.run"),
            "schedule" => {
                d["task"] = json!(i);
                d["rule"] = d["rules"][TASK[i]].clone();
                self.open("schedule")
            }
            "healthMode" => self.pick(k, "检测方式", opts(&HEALTH_NAMES)),
            "healthSeconds" => {
                let s = txt(&d["rule"]["value"]).to_owned();
                self.edit("time", "间隔秒数（30 至 86400）", &s)
            }
            "mode" => self.pick(k, "计划类型", opts(&MODES)),
            "unit" => self.pick(k, "间隔单位", opts(&UNITS)),
            "time" => {
                let s = txt(&d["rule"]["value"]).to_owned();
                self.edit(k, "执行时间或表达式", &s)
            }
            "preview" | "run" | "save" => {
                let a = json!({"cmd":"schedule","action":k,"key":TASK[num(&d["task"])as usize],"rule":d["rule"]});
                self.ask(a, &format!("schedule.{k}"))
            }
            "group" => {
                let a = strings(&d["bind"]["groups"]);
                self.pick(k, "订阅策略组", a)
            }
            "rescan" => self.bind()?,
            "cores" => {
                let choices = strings(&d["bind"]["cores"]);
                self.pick("cores","已识别的 Mihomo 内核", choices)
            }
            "core" => {
                if let Some(path) = window::file(self.hwnd, "exe", false) {
                    d["bind"]["core"] = json!(path)
                }
            }
            "gpt" => toggle(&mut d["bind"]["gpt"]),
            "checkBind" => {
                let v = &d["bind"];
                ensure!(!txt(&v["id"]).is_empty(),"请先选择订阅，再重新识别");
                ensure!(!txt(&v["group"]).is_empty() && Path::new(txt(&v["core"])).is_file(), "请选择策略组及本机 Mihomo 内核");
                let msg = format!(
                    "订阅  {}\n策略组  {}\n内核  {}\nGPT 共用出口  {}\n\n将重新生成本机 AI Route 覆写。确认后请在 Clash Party 核对启用状态。",
                    txt(&v["profileName"]),
                    txt(&v["group"]),
                    txt(&v["core"]),
                    on(&v["gpt"])
                );
                self.confirm("确认重新绑定", &msg, "applyBind")
            }
            "applyBind" => {
                let v = &d["bind"];
                let q = json!({"cmd":"route_bind","confirmed":true,"core":v["core"],"profileId":v["id"],"group":v["group"],"gpt":v["gpt"]});
                self.ask(q, "bind")
            }
            "region" | "up" | "down" => {
                let code = region_order(&d["regions"])[i];
                let a = d["regions"].as_array_mut().unwrap();
                if let Some(j) = a.iter().position(|r| r == code) {
                    match k {
                        "up" if j > 0 => a.swap(j, j - 1),
                        "down" if j + 1 < a.len() => a.swap(j, j + 1),
                        "region" => {
                            a.remove(j);
                        }
                        _ => {}
                    }
                } else if k == "region" {
                    a.push(json!(code))
                }
            }
            "resetRegions" => d["regions"] = json!([]),
            "saveRegions" => {
                let q = json!({"cmd":"gemini_regions","regions":d["regions"]});
                self.ask(q, "regions")
            }
            "budget" => {
                d["budget"] = self.prefs.clone();
                let mut names = strings(&self.report["subscriptions"]);
                for b in list(&self.report["budgets"]).iter().chain(list(&self.meter["budgets"])) {
                    let name = txt(&b["name"]).to_string();
                    if !names.contains(&name) {
                        names.push(name)
                    }
                }
                if let Some(s) = self.prefs["subscriptions"].as_object() {
                    for name in s.keys() {
                        if !names.contains(name) {
                            names.push(name.clone())
                        }
                    }
                }
                let current = if !arg.is_empty() { txt(&self.report["budgets"][i]["name"]) } else { txt(&self.meter["sub"]) };
                if !current.is_empty() && !names.iter().any(|v| v == current) {
                    names.push(current.into())
                }
                d["subName"] = json!(if current.is_empty() { names.first().cloned().unwrap_or_default() } else { current.into() });
                d["subs"] = json!(names);
                self.open("budget");
                self.query()
            }
            "subName" => {
                let mut a = strings(&d["subs"]);
                for name in strings(&self.report["subscriptions"]) {
                    if !a.contains(&name) {
                        a.push(name)
                    }
                }
                self.pick(k, "选择订阅", a)
            }
            "budgetGB" | "resetDay" => {
                let s = display(&budget(d)[k]);
                self.edit(k, if k == "budgetGB" { "预算 GiB · 留空沿用订阅" } else { "每月重置日 · 留空自动识别" }, &s)
            }
            "billing" => self.pick(k, "计费方式", opts(&BILL)),
            "sample" => {
                let mut a = vec!["自适应".into()];
                a.extend((1..=10).map(|n| format!("{} 毫秒", n * 500)));
                self.pick(k, "采样间隔", a)
            }
            "alertsEnabled" => toggle(&mut d["budget"][k]),
            "thresholds" => {
                let s = list(&d["budget"]["quotaThresholds"]).iter().map(display).collect::<Vec<_>>().join(",");
                self.edit(k, "配额提醒百分比 · 用逗号分隔", &s)
            }
            "limit" => {
                let (key, label, lo, hi) = LIMITS[i];
                let s = display(&d["budget"][key]);
                self.edit(key, &format!("{label} · {lo} 至 {hi}"), &s)
            }
            "saveBudget" => {
                if num(&d["budget"]["retentionDays"]) < num(&self.prefs["retentionDays"]) {
                    self.confirm("缩短保留期限", "超期账本将被清理，无法撤销。是否继续？", "applyBudget")
                } else {
                    self.sheet_action("applyBudget", 0, "")?
                }
            }
            "applyBudget" => {
                self.prefs = d["budget"].clone();
                self.save_prefs();
                self.back();
                self.query()
            }
            "rules" => self.ask(json!({"cmd":"local_rules","action":"get"}), "local.get"),
            "master" => toggle(&mut d["local"]["settings"]["enabled"]),
            "category" => toggle(&mut d["local"]["settings"]["groups"][GROUP[i]]),
            "migration" => toggle(&mut d["migrate"]),
            "resetRules" => self.confirm("恢复预设", "将用预设替换当前草稿。预览并确认之前不会写入。", "resetDraft"),
            "resetDraft" => d["local"]["settings"] = d["local"]["defaults"].clone(),
            "exportRules" => {
                if let Some(path) = window::file(self.hwnd, "json", true) {
                    fs::write(path, serde_json::to_vec_pretty(&d["local"]["settings"])?)?
                }
            }
            "importRules" => {
                if let Some(path) = window::file(self.hwnd, "json", false) {
                    ensure!(path.metadata()?.len() <= 524288, "文件过大");
                    let raw = fs::read_to_string(path)?;
                    let v = serde_json::from_str(raw.trim_start_matches('\u{feff}'))?;
                    self.local("preview", v, "local.import")
                }
            }
            "previewRules" => {
                let v = d["local"]["settings"].clone();
                self.local("preview", v, "local.preview")
            }
            "applyRules" => {
                let v = d["review"]["settings"].clone();
                self.local("save", v, "local.save")
            }
            "row" | "addRow" => {
                let data = &d["local"];
                let rows = list(&data["settings"]["rows"]);
                let add = k == "addRow";
                let row = if add {
                    json!({"id":format!("user_{}",std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH)?.as_nanos()),"source":"自定义","scope":data["profile"],"group":"custom","kind":"DOMAIN-SUFFIX","target":"DIRECT","value":"","enabled":true,"noResolve":false})
                } else {
                    rows[i].clone()
                };
                ensure!(row["scope"] == "*" || row["scope"] == data["profile"], "请在对应订阅中编辑这条规则");
                let idx = if add { rows.len() } else { i };
                d["idx"] = json!(idx);
                d["row"] = row;
                self.open("row")
            }
            "ruleGroup" => self.pick(k, "分组", opts(&GROUP_NAME)),
            "kind" => self.pick(k, "匹配方式", opts(&KIND)),
            "scope" => self.pick(k, "生效范围", opts(&["当前订阅", "全局"])),
            "dest" => {
                let mut a = opts(&["沿用订阅", "直连"]);
                a.extend(strings(&d["local"]["targets"]));
                self.pick(k, "目标策略组", a)
            }
            "ruleValue" => {
                let s = display(&d["row"]["value"]);
                self.edit(k, "规则值", &s)
            }
            "enabled" | "noResolve" | "excludeSteam" => toggle(&mut d["row"][k]),
            "enableGroup" => {
                let r = d["row"].clone();
                for v in d["local"]["settings"]["rows"].as_array_mut().unwrap() {
                    if v["scope"] == r["scope"] && v["group"] == r["group"] {
                        v["enabled"] = json!(true)
                    }
                }
                d["row"]["enabled"] = json!(true)
            }
            "deleteRow" => self.confirm("删除规则", "从本次草稿中删除这条规则？", "dropRow"),
            "dropRow" | "saveRow" | "upRow" | "downRow" => {
                let row = d["row"].clone();
                let j = num(&d["idx"]) as usize;
                let rows = d["local"]["settings"]["rows"].as_array_mut().unwrap();
                if k == "dropRow" {
                    rows.remove(j);
                } else {
                    ensure!(!txt(&row["value"]).is_empty(), "请填写规则值");
                    if j == rows.len() {
                        rows.push(row)
                    } else {
                        rows[j] = row
                    }
                    let n = match k {
                        "upRow" => j.saturating_sub(1),
                        "downRow" => (j + 1).min(rows.len() - 1),
                        _ => j,
                    };
                    rows.swap(j, n);
                }
                self.back()
            }
            _ => {}
        }
        Ok(())
    }
}

mod forms;
