const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const os = require("node:os");
const { DatabaseSync } = require("node:sqlite");
const {
  identifyApp,
  normalizeDomain,
  parseMultiplier,
  cleanLabel,
  classifyRoute,
  TrafficCounter,
  ProfileReader,
} = require("../src/meter");
const {
  openDb,
  migrateLegacy,
  flushPending,
  pruneDb,
  queryReport,
  buildCsv,
  localDay,
} = require("../src/meter_db");
const {
  sanitizeSettings,
  computeBudgets,
  AlertEngine,
} = require("../src/meter_alerts");

test("app identification covers Antigravity, Codex, ChatGPT, browsers, Steam", () => {
  assert.equal(identifyApp("C:\\Program Files\\Antigravity\\Antigravity.exe"), "Antigravity");
  assert.equal(identifyApp("C:\\Users\\a\\AppData\\Local\\Codex\\codex.exe"), "Codex");
  assert.equal(identifyApp("C:\\Program Files\\ChatGPT\\ChatGPT.exe"), "ChatGPT");
  assert.equal(identifyApp("C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe"), "Chrome");
  assert.equal(identifyApp("C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe"), "Edge");
  assert.equal(identifyApp("C:\\Program Files\\Mozilla Firefox\\firefox.exe"), "Firefox");
  assert.equal(identifyApp("F:\\Steam\\steam.exe"), "Steam");
  assert.equal(identifyApp("F:\\Steam\\bin\\cef\\steamwebhelper.exe"), "Steam");
  assert.equal(identifyApp("C:\\Tools\\custom_app.exe"), "custom_app");
  assert.equal(identifyApp(""), "");
});

test("domain normalization and multiplier parsing", () => {
  assert.equal(normalizeDomain("gemini.google.com"), "gemini.google.com");
  assert.equal(normalizeDomain("aicode.googleapis.com"), "aicode.googleapis.com");
  assert.equal(normalizeDomain("api.github.com"), "github.com");
  assert.equal(normalizeDomain("sub.example.co.uk"), "example.co.uk");
  assert.equal(normalizeDomain("1.2.3.4"), "无域名");
  assert.equal(normalizeDomain(""), "无域名");

  assert.equal(parseMultiplier("日本 01 [0.1x]"), 0.1);
  assert.equal(parseMultiplier("香港 IPLC 2倍"), 2);
  assert.equal(parseMultiplier("美国高速 1.5倍率"), 1.5);
  assert.equal(parseMultiplier("新加坡 ×0.5"), 0.5);
  assert.equal(parseMultiplier("普通日本节点"), 1.0);
});

test("label redaction removes URLs, IPs, emails, and long tokens", () => {
  assert.ok(!cleanLabel("https://secret.example.com/sub?token=abc").includes("secret.example.com"));
  assert.ok(!cleanLabel("node 192.168.1.55").includes("192.168.1.55"));
  assert.ok(!cleanLabel("user@example.com").includes("user@example.com"));
  assert.ok(!cleanLabel("prefix_" + "A".repeat(32)).includes("A".repeat(27)));
});

test("route classification separates proxy, direct, unassigned, policy group, and aliases", () => {
  const aliases = new Map([["日本 01 备用显示", "日本 01"]]);
  assert.deepEqual(classifyRoute({ chains: ["DIRECT"] }, aliases), {
    kind: "direct",
    node: "",
    grp: "",
  });
  assert.deepEqual(classifyRoute({ chains: ["REJECT"] }, aliases), {
    kind: "unassigned",
    node: "",
    grp: "",
  });
  assert.deepEqual(
    classifyRoute({ chains: ["日本 01 备用显示", "Gemini·自动切换", "PROXY"] }, aliases),
    {
      kind: "proxy",
      node: "日本 01",
      grp: "Gemini·自动切换",
    },
  );
});

test("counter delta accounting, port lookup, direct separation, short-conn gap, sub switch, and core restart", async () => {
  const c = new TrafficCounter();
  const base = 1798034400; // aligned 5-min slot
  const resolvePorts = async ({ tcp, udp }) => {
    const out = { tcp: {}, udp: {} };
    for (const [s, d] of tcp) {
      if (s === 50001 && d === 7890) out.tcp["50001:7890"] = "C:\\Program Files\\Antigravity\\Antigravity.exe";
    }
    for (const s of udp) {
      if (s === 60001) out.udp["60001"] = "F:\\Steam\\steam.exe";
    }
    return out;
  };

  // Sample 1: initial baseline (existing bytes before start should NOT be counted)
  await c.sample(
    {
      downloadTotal: 10000,
      uploadTotal: 2000,
      connections: [
        {
          id: "c1",
          download: 5000,
          upload: 1000,
          chains: ["日本 2x", "Gemini·自动切换"],
          metadata: { network: "tcp", sourceIP: "127.0.0.1", sourcePort: 50001, inboundPort: 7890, host: "gemini.google.com" },
        },
        {
          id: "c2",
          download: 3000,
          upload: 500,
          chains: ["DIRECT"],
          metadata: { network: "tcp", sourceIP: "127.0.0.1", sourcePort: 50002, inboundPort: 7890, host: "baidu.com" },
        },
      ],
    },
    "SubA",
    base,
    { resolvePorts },
  );
  assert.equal(c.drain().length, 0);

  // Sample 2: c1 +1000 down / +200 up, c2 (direct) +500 down / +100 up, new UDP c3 +400 down / +50 up, plus 300B short-conn gap
  await c.sample(
    {
      downloadTotal: 10000 + 1000 + 500 + 400 + 300,
      uploadTotal: 2000 + 200 + 100 + 50,
      connections: [
        {
          id: "c1",
          download: 6000,
          upload: 1200,
          chains: ["日本 2x", "Gemini·自动切换"],
          metadata: { network: "tcp", sourceIP: "127.0.0.1", sourcePort: 50001, inboundPort: 7890, host: "gemini.google.com" },
        },
        {
          id: "c2",
          download: 3500,
          upload: 600,
          chains: ["DIRECT"],
          metadata: { network: "tcp", sourceIP: "127.0.0.1", sourcePort: 50002, inboundPort: 7890, host: "baidu.com" },
        },
        {
          id: "c3",
          download: 400,
          upload: 50,
          chains: ["美国 0.5x", "PROXY"],
          metadata: { network: "udp", sourceIP: "127.0.0.1", sourcePort: 60001, inboundPort: 7890, host: "steampowered.com" },
        },
      ],
    },
    "SubA",
    base + 1,
    { resolvePorts },
  );
  c.settle("SubA", base + 1);
  const rows = c.drain();
  const c1Row = rows.find((r) => r.app === "Antigravity");
  const c2Row = rows.find((r) => r.kind === "direct");
  const c3Row = rows.find((r) => r.app === "Steam");
  const gapRow = rows.find((r) => r.kind === "unassigned");

  assert.equal(c1Row.d, 1000);
  assert.equal(c1Row.u, 200);
  assert.equal(c1Row.mult, 2);
  assert.equal(c1Row.grp, "Gemini·自动切换");
  assert.equal(c2Row.d, 500);
  assert.equal(c2Row.u, 100);
  assert.equal(c3Row.d, 400);
  assert.equal(c3Row.u, 50);
  assert.equal(c3Row.mult, 0.5);
  assert.equal(gapRow.d, 300);

  // Sample 3: Subscription switch to SubB
  await c.sample(
    {
      downloadTotal: 12200 + 800,
      uploadTotal: 2350 + 100,
      connections: [
        {
          id: "c1",
          download: 6800,
          upload: 1300,
          chains: ["日本 2x", "Gemini·自动切换"],
          metadata: { network: "tcp", sourceIP: "127.0.0.1", sourcePort: 50001, inboundPort: 7890, host: "gemini.google.com" },
        },
      ],
    },
    "SubB",
    base + 2,
    { resolvePorts },
  );
  const switched = c.drain();
  assert.equal(switched.length, 1);
  assert.equal(switched[0].sub, "SubB");
  assert.equal(switched[0].d, 800);

  // Sample 4: Core restart (downloadTotal drops to 500) -> baseline resets, zero negative/spurious deltas
  await c.sample(
    {
      downloadTotal: 500,
      uploadTotal: 100,
      connections: [
        {
          id: "c_new",
          download: 500,
          upload: 100,
          chains: ["日本 2x", "PROXY"],
          metadata: { host: "openai.com", processPath: "C:\\ChatGPT\\ChatGPT.exe" },
        },
      ],
    },
    "SubB",
    base + 3,
  );
  assert.equal(c.drain().length, 0);
  assert.equal(c.downSpeed, 0);
});

test("legacy SQLite migration, queryReport, CSV export, and retention pruning", (t) => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "meter-test-"));
  let db = null;
  t.after(() => {
    if (db) try { db.close(); } catch {}
    fs.rmSync(dir, { recursive: true, force: true, maxRetries: 5 });
  });

  // Create legacy ClashUsageMeter 10-column SQLite DB
  const legacyPath = path.join(dir, "legacy.sqlite");
  const ldb = new DatabaseSync(legacyPath);
  const nowSec = Math.floor(Date.now() / 1000);
  const today = localDay(nowSec);
  const oldDay = localDay(nowSec - 120 * 86400);
  const slot = Math.floor(nowSec / 300) * 300;
  ldb.exec(`
    CREATE TABLE usage(day TEXT, slot INTEGER, sub TEXT, kind TEXT, app TEXT, host TEXT, node TEXT, mult REAL, d INTEGER, u INTEGER,
      PRIMARY KEY(day, slot, sub, kind, app, host, node, mult)) WITHOUT ROWID;
    CREATE TABLE coverage(day TEXT PRIMARY KEY, first INTEGER, last INTEGER, seconds INTEGER);
    CREATE TABLE meta(k TEXT PRIMARY KEY, v INTEGER);
  `);
  ldb.prepare("INSERT INTO meta VALUES('since', ?)").run(nowSec - 10000);
  ldb.prepare("INSERT INTO coverage VALUES(?, ?, ?, ?)").run(today, slot - 300, slot, 300);
  ldb.prepare("INSERT INTO usage VALUES(?, ?, ?, ?, ?, ?, ?, ?, ?, ?)").run(
    today, slot, "MySub", "proxy", "Antigravity", "gemini.google.com", "JP 0.5x", 0.5, 2000000, 500000,
  );
  ldb.prepare("INSERT INTO usage VALUES(?, ?, ?, ?, ?, ?, ?, ?, ?, ?)").run(
    oldDay, slot - 120 * 86400, "MySub", "proxy", "Chrome", "example.com", "JP 1x", 1.0, 1000, 1000,
  );
  ldb.close();

  db = openDb(path.join(dir, "meter.sqlite"));

  const mig = migrateLegacy(db, legacyPath, { backupDir: path.join(dir, "backups") });
  assert.equal(mig.migrated, true);
  assert.equal(mig.rows, 2);
  assert.ok(fs.existsSync(mig.backupFile));

  // Idempotent second migration
  const mig2 = migrateLegacy(db, legacyPath);
  assert.equal(mig2.migrated, false);

  // Add new record with policy group
  flushPending(
    db,
    [
      {
        day: today,
        slot,
        sub: "MySub",
        grp: "Gemini·自动切换",
        kind: "proxy",
        app: "Antigravity",
        host: "aicode.googleapis.com",
        node: "JP 0.5x",
        mult: 0.5,
        d: 1000000,
        u: 200000,
      },
      {
        day: today,
        slot,
        sub: "MySub",
        grp: "",
        kind: "direct",
        app: "",
        host: "",
        node: "",
        mult: 1.0,
        d: 9000000,
        u: 1000000,
      },
    ],
    10,
    nowSec,
  );

  // Prune records older than 90 days
  pruneDb(db, 90, nowSec);
  const remainingOld = db.prepare("SELECT count(*) c FROM usage WHERE day = ?").get(oldDay).c;
  assert.equal(remainingOld, 0);

  // Query report
  const rep = queryReport(db, { fromSec: slot - 3600, toSec: slot + 3600, dim: "app" });
  assert.equal(rep.summary.proxyD, 3000000);
  assert.equal(rep.summary.proxyU, 700000);
  assert.equal(rep.summary.proxyTotal, 3700000);
  assert.equal(rep.summary.billTotal, 1850000); // 0.5x multiplier
  assert.equal(rep.summary.directTotal, 10000000);
  assert.equal(rep.rankings[0].name, "Antigravity");

  assert.equal(rep.trendDetail, undefined);
  const zoom = queryReport(db, {
    fromSec: slot - 86400,
    toSec: slot + 86400,
    sub: "MySub",
    withTrendDetail: true,
  });
  assert.deepEqual(zoom.trendDetail, [{ ts: slot, d: 3000000, u: 700000 }]);
  assert.equal(zoom.summary.proxyTotal, rep.summary.proxyTotal);
  assert.deepEqual(queryReport(db, {
    fromSec: slot, toSec: slot + 86400, sub: "Missing", withTrendDetail: true,
  }).trendDetail, []);

  // Reverse lookup: filter by node -> dim = app
  const rev = queryReport(db, {
    fromSec: slot - 3600,
    toSec: slot + 3600,
    dim: "app",
    filters: { node: "JP 0.5x" },
  });
  assert.equal(rev.rankings.length, 1);
  assert.equal(rev.rankings[0].name, "Antigravity");

  // CSV export
  const csv = buildCsv(db, { fromSec: slot - 3600, toSec: slot + 3600 });
  assert.ok(csv.includes("Antigravity"));
  assert.ok(csv.includes("Gemini·自动切换"));
  assert.ok(!csv.includes("direct"));
});

test("流式报表按条件下钻，保留未知域名、混合倍率和未筛选趋势", (t) => {
  const db = openDb(":memory:");
  t.after(() => db.close());
  const start = 1750003200;
  const plan = "Plan 'A'";
  const base = { sub: plan, app: "浏览器", host: "", mult: 0.5, kind: "proxy", d: 1, u: 0 };
  const rows = [
    {}, {}, { mult: 2 }, { host: "a.example", app: "下载", d: 30 },
    { sub: "B", d: 50 }, { kind: "direct", d: 70 }, { kind: "unassigned", d: 90 },
  ].map((row, i) => {
    const slot = start + i * 300;
    return { ...base, ...row, day: localDay(slot), slot, node: "N", grp: "G" };
  });
  flushPending(db, rows, 0, start);
  const params = {
    fromSec: start, toSec: start + 86400, sub: plan, dim: "host",
    withTrendDetail: true, filters: { app: "浏览器", grp: "G", ignored: "x" },
  };
  const result = queryReport(db, params);
  assert.equal(result.summary.proxyTotal, 33);
  assert.equal(result.summary.billTotal, 19);
  assert.equal(result.summary.directTotal, 70);
  assert.equal(result.summary.unassignedTotal, 90);
  assert.equal(result.filteredTotal, 3);
  assert.equal(result.rankings.length, 1);
  assert.equal(result.rankings[0].name, "无域名");
  assert.equal(result.rankings[0].mult, 0);
  assert.equal(result.rankings[0].bill, 4);
  assert.equal(result.trendDetail.length, 4);
  const empty = queryReport(db, { ...params, filters: { app: "x' OR 1=1 --" } });
  assert.deepEqual(empty.rankings, []);
  assert.deepEqual(empty.trend, result.trend);
  assert.deepEqual(empty.summary, result.summary);
});

test("wheel ranges keep trend, summary, rankings and export on the same interval", (t) => {
  const db = openDb(":memory:");
  t.after(() => db.close());
  const end = new Date(2027, 0, 5).getTime() / 1000;
  for (const [days, expected] of [[7, 1], [30, 1], [90, 3], [730, 23], [3650, 115]]) {
    const start = new Date(2027, 0, 5 - days).getTime() / 1000;
    const rows = [start - 300, start, end - 300, end].map((slot, i) => ({
      slot, day: localDay(slot), kind: "proxy", sub: "S" + days, grp: "G", app: "app" + i,
      host: "", node: "", d: 2 ** i, u: 1, mult: 1,
    }));
    flushPending(db, rows, 0, end);
    const q = { fromSec: start, toSec: end, sub: "S" + days };
    const r = queryReport(db, q);
    assert.equal(r.step, expected * 86400);
    assert.ok(r.trend.length <= 32);
    assert.equal(r.trend[0].d, 2);
    assert.equal(r.trend.at(-1).d, 4);
    assert.equal(r.trend.reduce((n, bin) => n + bin.d + bin.u, 0), 8);
    assert.equal(r.summary.proxyTotal, 8);
    assert.equal(r.filteredTotal, 8);
    const csv = buildCsv(db, q);
    assert.match(csv, /app1/);
    assert.match(csv, /app2/);
    assert.doesNotMatch(csv, /app0|app3/);
  }
  const fine = queryReport(db, { fromSec: end - 900, toSec: end, sub: "S7" });
  assert.equal(fine.trend.length, 3);
  assert.equal(fine.trend[2].d, 4);
  const offset = queryReport(db, { fromSec: end - 14700, toSec: end - 300 });
  assert.equal(offset.trend[0].ts, end - 14700);
  assert.equal(offset.summary.proxyTotal, 0);
});

test("countdown is anchored to profile update, expiry is a separate limit", (t) => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "budget-profile-"));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  fs.mkdirSync(path.join(dir, "profiles"));
  const updated = new Date(2026, 11, 24, 10).getTime();
  const expire = new Date(2027, 0, 22, 20).getTime() / 1000;
  const item = { id: "a", name: "Monthly", updated, extra: { upload: 15, total: 315, expire } };
  fs.writeFileSync(path.join(dir, "profile.yaml"), JSON.stringify({ current: "a", items: [item] }));
  fs.writeFileSync(path.join(dir, "profiles/a.yaml"), JSON.stringify({
    proxies: [{ name: "距离下次重置剩余：30 天" }],
  }));
  const reader = new ProfileReader(dir);
  assert.equal(reader.read(), true);
  const [q] = reader.quotas;
  const read = (days, data = q) => computeBudgets([data], q.name, sanitizeSettings({}), null, updated + days * 86400000)[0];
  assert.equal(read(0).billingMode, "monthly");
  assert.equal(read(0).resetDate, "2027-01-23");
  assert.equal(read(1).resetDate, read(0).resetDate);
  assert.equal(read(0).deadlineDate, "2027-01-22");
  assert.equal(read(0).deadlineIsExpiry, true);
  assert.equal(read(0).dailyAllowanceBytes, 10);
  assert.equal(read(1).remainingDays, 29);
  assert.equal(read(30).expired, true);
  assert.equal(read(30, { ...q, expire: 0 }).stale, true);
  const unknown = read(0, { ...q, resetInDays: undefined });
  assert.equal(unknown.billingMode, "auto");
  assert.equal(unknown.dailyAllowanceBytes, 0);
  assert.equal(unknown.exhaustDate, "");
});

test("usage packages use recent local bills only and have no monthly allowance", (t) => {
  const db = openDb(":memory:");
  t.after(() => db.close());
  const settings = sanitizeSettings({ subscriptions: { A: { billingMode: "usage", resetDay: 22 } } });
  assert.equal(settings.subscriptions.A.resetDay, null);
  const now = new Date(2026, 11, 16, 12).getTime();
  const q = { name: "A", used: 990, total: 1000, resetInDays: 30, updated: now };
  const read = (data = q) => computeBudgets([data], "A", settings, db, now)[0];
  const record = (days, d, kind = "proxy") => {
    const slot = now / 1000 - days * 86400;
    flushPending(db, [{ day: localDay(slot), slot, sub: "A", grp: "", kind, app: "A", host: "", node: "", mult: 2, d, u: 0 }], 300, slot);
  };
  record(8, 500);
  record(0, 500);
  record(1, 2);
  assert.equal(read().exhaustDate, "");
  record(2, 500, "direct");
  const b = read();
  assert.equal(b.billingMode, "usage");
  assert.equal(b.sampleDays, 2);
  assert.equal(b.dailyAvgBytes, 2);
  assert.equal(b.remainingDays, 0);
  assert.equal(b.dailyAllowanceBytes, 0);
  assert.equal(b.exhaustDate, "2026-12-21");
  assert.equal(read({ ...q, expire: now / 1000 + 86400 }).exhaustDate, "");
  assert.equal(read({ ...q, total: 0 }).exhaustDate, "");
  assert.equal(read({ ...q, used: 0 }).usedBytes, 0);
  assert.equal(read({ ...q, used: 1000 }).remainingBytes, 0);
});

test("manual monthly reset handles short months, stale usage and dates beyond reset", () => {
  const settings = sanitizeSettings({ subscriptions: { A: { resetDay: 31 } } });
  const now = new Date(2028, 1, 20, 12).getTime();
  const read = updated => computeBudgets([{ name: "A", used: 10, total: 100, updated }], "A", settings, null, now)[0];
  assert.equal(read(now).billingMode, "monthly");
  assert.equal(read(now).deadlineDate, "2028-02-29");
  assert.equal(read(now).exhaustDate, "");
  assert.equal(read(new Date(2028, 0, 15).getTime()).usageKnown, false);
});

test("budget prediction and threshold / burst / upload alerts", () => {
  const GiB = 1024 * 1024 * 1024;
  const MiB = 1024 * 1024;
  const settings = sanitizeSettings({
    alertsEnabled: true,
    cooldownMinutes: 30,
    quotaThresholds: [80, 90, 95],
    appBurstMB: 100,
    appBurstMinutes: 10,
    uploadSpikeMB: 50,
    uploadSpikeMinutes: 10,
    subscriptions: {
      My120G: { budgetGB: 120, resetDay: 1 },
    },
  });
  const nowMs = new Date(2026, 11, 16, 12, 0, 0).getTime(); // 15.5 days into cycle
  const budgets = computeBudgets(
    [{ name: "My120G", used: 100 * GiB, total: 120 * GiB, expire: Math.floor(nowMs / 1000) + 20 * 86400 }],
    "My120G",
    settings,
    null,
    nowMs,
  );
  assert.equal(budgets.length, 1);
  assert.ok(budgets[0].percent > 83 && budgets[0].percent < 84);
  assert.ok(budgets[0].dailyAvgBytes > 5 * GiB);
  assert.ok(budgets[0].dailyAllowanceBytes > 1 * GiB);
  assert.ok(/^\d{4}-\d{2}-\d{2}$/.test(budgets[0].exhaustDate));

  const alerts = new AlertEngine();
  alerts.recordDelta("Steam", 120 * MiB, 60 * MiB, nowMs);
  const fired = alerts.evaluate(budgets, settings, nowMs);
  assert.equal(fired.length, 3); // 80% quota + app burst + upload spike
  assert.ok(fired.some((a) => a.key.startsWith("quota:My120G:80")));
  assert.ok(fired.some((a) => a.key === "app_burst:Steam"));
  assert.ok(fired.some((a) => a.key === "upload_spike"));

  // Cooldown prevents immediate duplicate alerts
  assert.equal(alerts.evaluate(budgets, settings, nowMs + 60000).length, 0);

  // Disabled alerts produce none
  assert.equal(alerts.evaluate(budgets, { ...settings, alertsEnabled: false }, nowMs + 7200000).length, 0);
});

test("traffic notifications require opt-in, active collection and a fresh threshold", (t) => {
  const { TrafficMeter } = require("../src/meter");
  const home = fs.mkdtempSync(path.join(os.tmpdir(), "airoute-alerts-"));
  const sent = [];
  const meter = new TrafficMeter({
    home, party: home, legacyPath: path.join(home, "absent.sqlite"),
    emit: (event) => { if (event.type === "meter_alert") sent.push(event.alert); },
  });
  t.after(() => { meter.stop(); fs.rmSync(home, {recursive:true, force:true}); });
  const now = Date.now() / 1000;
  meter.state = "running";
  meter.paused = false;
  meter.profile.quotas = [{name:"Test", used:96, total:100, updated:now}];
  meter.emitStatus(now);
  assert.equal(sent.length, 0);
  meter.paused = true;
  meter.updateSettings({alertsEnabled:true});
  assert.equal(sent.length, 0);
  meter.paused = false;
  meter.alerts.recordDelta("Test app", 600 * 1024 ** 2, 222 * 1024 ** 2, now*1000);
  meter.emitStatus(now);
  assert.deepEqual(sent.map((a) => a.key), ["quota:Test:95", "app_burst:Test app", "upload_spike"]);
  meter.emitStatus(now + 2);
  meter.updateSettings({alertsEnabled:false});
  meter.emitStatus(now + 3 * 3600);
  assert.equal(sent.length, 3);
});
