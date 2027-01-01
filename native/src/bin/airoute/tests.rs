//! 无需唤起桌面或真实内核。使用真实 DirectWrite、D2D 和脚本消息格式进行回归。
use super::{app::App, draw::*, *};
use std::ptr::null_mut;
use windows_sys::Win32::Graphics::Gdi::*;
#[test]
fn cli_roundtrips_on_legacy_codepages() {
    let v = json!({"state":"未绑定订阅 🐈","name":"🇯🇵日本"});
    let line = cli_json(&v);
    assert!(line.is_ascii());
    assert_eq!(serde_json::from_str::<V>(&line).unwrap(), v);
}
fn sample() -> App {
    ROOT.get_or_init(|| env::temp_dir().join("airoute-ui-fixture"));
    let mut a = App::new(false, false);
    let names = [
        "🇯🇵日本·三网 | SAK-7",
        "🇺🇸美·洛杉矶 0.1 倍率 | 1",
        "🇸🇬新加坡 | GCP-3",
        "🇯🇵日本·三网 | SAK-8",
    ];
    let rows=(0..72).map(|i|json!({"name":names[i%4],"ai":true,"rank":i+1,"ms":324,"score":2234,"rounds":"1624 / 2133 / 2500","result":"三轮通过","loc":"JP"})).collect::<Vec<_>>();
    a.status = json!({"rows":rows,"gpt":true,"profile":"示例订阅","gemini":names[0],"ai":names[0],"message":"正在监测 · 每天 09:00 检查订阅变化","updated":"2026-12-25 14:00:00","geminiRegions":["JP","US"]});
    a.meter = json!({"today":{"proxyTotal":1572864000,"billTotal":1572864000},"downSpeed":23456,"upSpeed":9876});
    a.prefs = json!({"sampleIntervalMs":0,"retentionDays":90,"subscriptions":{"甲":{"billingMode":"usage"},"乙":{"resetDay":17,"billingMode":"monthly"}}});
    let bins=(0..24).map(|i|json!({"label":format!("{i:02}:00"),"u":if i%5==0{20971520*i}else{0},"d":if i%5==0{104857600}else{0}})).collect::<Vec<_>>();
    let ranks=["示例应用","curl","chrome-headless-shell","Firefox","Node.js","Code","其他"].iter().zip([48,20,12,9,6,4,1]).map(|(s,share)|json!({"name":s,"raw":s,"u":10485760*share,"d":5242880*share,"total":15728640*share,"bill":15728640*share,"share":share as f64/100.0})).collect::<Vec<_>>();
    a.report = json!({"summary":{"proxyTotal":1572864000,"proxyD":524288000,"proxyU":1048576000,"billTotal":1572864000,"directTotal":119229},"step":3600,"trend":bins,"filteredTotal":1572864000,"rankings":ranks,"subscriptions":["甲","乙"],"budgets":[{"active":true,"name":"甲","usageKnown":true,"usedBytes":75634521234i64,"totalBytes":107374182400i64,"remainingBytes":31739661166i64,"percent":70.4,"billingMode":"usage","exhaustDate":"2027-05-02"}]});
    a
}
fn render(a: &mut App, p: &mut Painter, name: &str, dpi: u32) {
    unsafe {
        let w = a.w * dpi as i32 / 96;
        let h = a.h * dpi as i32 / 96;
        let dc = CreateCompatibleDC(null_mut());
        let len = (w * h * 4) as usize;
        let info = BITMAPINFO {
            bmiHeader: BITMAPINFOHEADER {
                biSize: 40,
                biWidth: w,
                biHeight: h,
                biPlanes: 1,
                biBitCount: 32,
                biCompression: BI_RGB,
                ..Default::default()
            },
            ..Default::default()
        };
        let mut bits = null_mut();
        let bmp = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &mut bits, null_mut(), 0);
        assert!(!bmp.is_null());
        let old = SelectObject(dc, bmp);
        p.begin(dc, w, h, dpi, a.dark).unwrap();
        a.paint(p);
        p.end(dc).unwrap();
        GdiFlush();
        let data = std::slice::from_raw_parts(bits as *const u8, len);
        assert!(data.chunks_exact(4).any(|v| v[0] != data[0]), "blank image");
        for (r, key) in &p.hits {
            assert!(
                r.0 >= 0 && r.1 >= 0 && r.0 + r.2 <= a.w && r.1 + r.3 <= a.h,
                "{name} {key} {r:?}"
            );
        }
        if let Some(folder) = env::var_os("AIROUTE_TEST_IMAGES") {
            let mut out =
                fs::File::create(PathBuf::from(folder).join(format!("{name}.bmp"))).unwrap();
            out.write_all(b"BM").unwrap();
            for n in [54 + len as u32, 0, 54] {
                out.write_all(&n.to_le_bytes()).unwrap()
            }
            out.write_all(std::slice::from_raw_parts(
                (&info.bmiHeader as *const BITMAPINFOHEADER).cast(),
                40,
            ))
            .unwrap();
            out.write_all(data).unwrap();
        }
        SelectObject(dc, old);
        DeleteObject(bmp);
        DeleteDC(dc);
    }
}
#[test]
fn desktop_layout_and_hit_testing() {
    let mut a = sample();
    let mut p = Painter::new().unwrap();
    render(&mut a, &mut p, "ranking", 96);
    assert_eq!(p.target(60, 180), "page:2");
    a.activate("node:0");
    render(&mut a, &mut p, "details", 120);
    a.back();
    a.page = 1;
    render(&mut a, &mut p, "history", 144);
    a.page = 2;
    render(&mut a, &mut p, "traffic", 96);
    assert!(p.hits.iter().any(|x| x.1 == "chart"));
    a.dark = true;
    render(&mut a, &mut p, "night", 144);
    a.w = 590;
    a.h = 480;
    render(&mut a, &mut p, "narrow", 96);
    a.activate("budget:0");
    render(&mut a, &mut p, "budget", 120);
    a.back();
    a.draft["rules"] = json!({"top":{"mode":"daily","value":"15:00"},"check":{"mode":"daily","value":"09:00"},"full":{"mode":"daily","value":"03:00"}});
    a.open("settings");
    render(&mut a, &mut p, "settings", 96);
    a.activate("schedule:3");
    render(&mut a, &mut p, "adaptive", 120);
    a.assign("healthMode", "", 1).unwrap();
    a.assign("time", "120", 0).unwrap();
    assert_eq!(a.draft["rule"]["mode"], "interval");
    assert_eq!(a.draft["rule"]["value"], "120");
    render(&mut a, &mut p, "health-fixed", 144);
    a.assign("healthMode", "", 2).unwrap();
    assert_eq!(a.draft["rule"]["mode"], "off");
    a.back();
    a.back();
    a.activate("regions");
    render(&mut a, &mut p, "regions", 144);
    a.back();
    a.popup = true;
    a.w = 284;
    a.h = 596;
    render(&mut a, &mut p, "menu", 96);
    assert_eq!(p.target(85, 570), "quit");
    a.popup = false;
    a.update = true;
    a.w = 460;
    a.h = 270;
    render(&mut a, &mut p, "update", 96);
}
#[test]
fn editing_does_not_mutate_saved_values_until_confirmed() {
    let mut a = sample();
    a.activate("budget:0");
    a.assign("sample", "", 3).unwrap();
    a.assign("budgetGB", "10.5", 0).unwrap();
    assert_eq!(a.prefs["sampleIntervalMs"], 0);
    assert!(a.assign("retentionDays", "2", 0).is_err());
    a.activate("saveBudget");
    assert_eq!(a.prefs["sampleIntervalMs"], 1500);
    assert_eq!(a.prefs["subscriptions"]["乙"]["resetDay"], 17);
    a.activate("regions");
    a.activate("up:1");
    assert_eq!(a.status["geminiRegions"][0], "JP");
    a.activate("saveRegions");
    let id = a.req;
    a.receive(json!({"type":"gemini_regions","reqId":id-1}).to_string())
        .unwrap();
    assert!(a.busy.is_some());
    a.receive(json!({"type":"gemini_regions","reqId":id}).to_string())
        .unwrap();
    assert_eq!(a.status["geminiRegions"][0], "US");
    a.traffic_action("row:0").unwrap();
    a.traffic_action("clear:0").unwrap();
    assert!(a
        .traffic_assign("dates", "2025-02-29 至 2025-03-01", 0)
        .is_err());
    a.traffic_assign("dates", "2024-02-29 至 2024-03-01", 0)
        .unwrap();
    let t = &mut a.traffic;
    t.chart = R(0, 0, 600, 100);
    t.days = 3650;
    let start = t.from;
    t.wheel(300, 120, false);
    assert!(t.from > start);
    let start = t.from;
    t.pan(start, 100);
    assert!(t.from <= start);
}

#[test]
fn schedule_and_rule_previews_keep_their_revision() {
    let mut a = sample();
    a.reply(
        "schedule.get",
        &json!({"rules":{"check":{"mode":"daily","value":"09:00"}}}),
    )
    .unwrap();
    a.activate("schedule:0");
    a.assign("mode", "", 2).unwrap();
    a.assign("time", "0 9 * * 1-5", 0).unwrap();
    assert_eq!(a.draft["rules"]["check"]["mode"], "daily");
    a.activate("preview");
    let req = a.req;
    a.receive(json!({"type":"schedule","reqId":req,"times":["09:00"]}).to_string())
        .unwrap();
    assert_eq!(a.sheet(), "note");
    a.back();
    a.back();
    a.back();
    let local = json!({"profile":"demo","settings":{"version":1,"enabled":true,"groups":{"custom":true},"rows":[]}});
    a.reply("local.get", &json!({"local":local})).unwrap();
    a.activate("addRow");
    a.assign("ruleValue", "sample.invalid", 0).unwrap();
    a.activate("saveRow");
    assert_eq!(a.draft["local"]["settings"]["rows"][0]["scope"], "demo");
    a.activate("previewRules");
    let req = a.req;
    let mut review = a.draft["local"].clone();
    review["revision"] = json!("test-revision");
    review["summary"] = json!("预览");
    a.receive(json!({"type":"local_rules","local":review,"reqId":req}).to_string())
        .unwrap();
    assert_eq!(a.sheet(), "note");
    assert_eq!(a.draft["review"]["revision"], "test-revision");
    a.activate("back");
    assert!(a.busy.is_none());
    assert_eq!(a.sheet(), "rules");
}
#[test]
fn navigation_and_stale_report() {
    let mut a = sample();
    a.query();
    let old = a.query;
    a.traffic_action("dim:1").unwrap();
    a.receive(json!({"type":"meter_report","reqId":old,"data":{"stale":true}}).to_string())
        .unwrap();
    assert!(a.report["stale"].is_null());
    let today = a.traffic.from;
    a.traffic.chart = R(0, 0, 550, 180);
    for _ in 0..25 {
        a.traffic.wheel(220, -120, false)
    }
    let start = a.traffic.from;
    a.traffic.pan(start, 70);
    assert!(a.traffic.from < start);
    a.traffic_action("today").unwrap();
    assert_eq!(a.traffic.from, today);
}
