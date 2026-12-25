const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs"),
  path = require("node:path"),
  os = require("node:os"),
  vm = require("node:vm");
const {
  inventory,
  render,
  jobs,
  merge,
  reorderGemini,
  proposed,
  safeLabel,
  hash,
} = require("../src/plan");
const { classify, measure, isolatedConfig } = require("../src/probe");
const { snapshot, init, commit, paths, atomic, json } = require("../src/party");
function fixture(names = ["Tokyo A", "JP-2", "HK 01", "DE"]) {
  return {
    mode: "rule",
    proxies: names.map((name, i) => ({
      name,
      type: "socks5",
      server: "example.invalid",
      port: 8000 + i,
    })),
    "proxy-groups": [{ name: "Example", type: "select", proxies: ["DIRECT"] }],
    rules: ["DOMAIN,example.org,DIRECT", "MATCH,Example"],
    dns: { enable: true },
  };
}
const seed = {
  groups: ["Example"],
  records: [],
  scoped: true,
  id: "test",
  gpt: true,
};
const ok = (r, n) => ({
  id: r.id,
  ai: true,
  loc: "JP",
  score: n,
  rounds: [n, n, n],
});
function plan(c = fixture()) {
  const rows = inventory(c);
  return merge(rows, seed, { rows, kind: "full" }, [
    ok(rows[0], 120),
    ok(rows[1], 90),
    { id: rows[2].id, loc: "HK" },
    { id: rows[3].id, ai: true, loc: "DE" },
  ]);
}
test("isolation binds one loopback listener to exactly one proxy", () => {
  const c = isolatedConfig(
    inventory(fixture()).map((r, i) => ({
      ...r,
      port: 10000 + i,
      tag: "probe" + i,
    })),
  );
  assert.deepEqual(c.rules, ["MATCH,REJECT"]);
  c.listeners.forEach((l, i) => {
    assert.equal(l.listen, "127.0.0.1");
    assert.equal(l.proxy, c.proxies[i].name);
  });
});
test("ambiguous labels, announcements, transit and pseudo nodes", () => {
  const c = fixture([
    "JP 🇭🇰",
    "东京 台北",
    "JP 台湾",
    "China Tokyo",
    "临时节点 日本",
    "JP US",
    "HKJP",
    "澳门 SG",
    "JP-NG",
    "🇨🇳 USA",
    "🇸🇬 Tokyo",
    "DE",
    "Korea",
    "IN",
    "印度尼西亚",
    "DIRECT",
    "剩余流量 日本",
    "SG",
  ]);
  c.proxies.at(-1)["dialer-proxy"] = "Group";
  const a = inventory(c);
  assert.deepEqual(
    a.filter((x) => x.cc).map((x) => x.cc),
    ["DE", "KR", "IN"],
  );
  assert.equal(a.length, 15);
});
test("standalone JS is idempotent, scoped and pinned to endpoints", () => {
  const cfg = fixture(),
    state = plan(cfg);
  const apply = (c) =>
    JSON.parse(
      JSON.stringify(
        vm.runInNewContext(render(state.records) + "\n;main(input)", {
          input: structuredClone(c),
        }),
      ),
    );
  const actual = apply(cfg);
  assert.deepEqual(actual, proposed(cfg, state));
  assert.deepEqual(actual, apply(actual));
  assert.deepEqual(actual["proxy-groups"].at(-1).proxies, ["JP-2", "Tokyo A"]);
  assert.equal(actual["proxy-groups"].length, cfg["proxy-groups"].length + 1);
  assert.equal(actual.rules[0], "DOMAIN,gemini.google.com,AI Route·统一出口");
  assert.deepEqual(actual.rules.slice(-2), cfg.rules);
  const second = fixture();
  second["proxy-groups"][0].name = "Other";
  assert.deepEqual(apply(second), second);
  for (const p of cfg.proxies) p.port++;
  const empty = apply(cfg);
  assert.deepEqual(empty["proxy-groups"].at(-1).proxies, ["REJECT"]);
  assert.ok(empty.rules.includes("DOMAIN,gemini.google.com,AI Route·统一出口"));
  assert.ok(!empty.rules.includes("DOMAIN-SUFFIX,google.com,Gemini·自动切换"));
});
test("new nodes, removal, priority and full scans are independently selected", () => {
  const cfg = fixture(),
    rows = inventory(cfg),
    state = plan(cfg);
  assert.equal(jobs(rows, state, "check"), null);
  const revised = fixture();
  revised.proxies[0].udp = true;
  assert.equal(jobs(inventory(revised), state, "check").rows.length, 1);
  const reversed = fixture();
  reversed.proxies.reverse();
  assert.deepEqual(
    inventory(reversed).map((r) => r.id),
    rows.map((r) => r.id).reverse(),
  );
  assert.equal(jobs(rows, state, "top").rows.length, 2);
  assert.equal(jobs(rows, state, "full").kind, "full");
  const changed = inventory(fixture(["Tokyo A", "new JP", "HK 01"]));
  const job = jobs(changed, state, "check");
  assert.equal(job.rows.length, 1);
  const next = merge(changed, state, job, [ok(job.rows[0], 50)]);
  assert.deepEqual(next.records[0].priority, [changed[1].id, changed[0].id]);
  assert.equal(next.results.length, 3);
  assert.throws(() => merge(changed, state, job, []), /partial/);
  assert.throws(
    () => merge(changed, state, job, [{ id: job.rows[0].id }]),
    /offline/,
  );
});
test("Gemini defaults to score and accepts a custom region order without changing ordinary AI", () => {
  const cfg = fixture(["JP-1", "US-1", "SG-1", "US-2", "US-3"]);
  const rows = inventory(cfg);
  const results = rows.map((r, i) => ({
    ...ok(r, [40, 300, 30, 200, 10][i]),
    loc: r.cc,
  }));
  results[4].rounds.pop();
  const original = merge(rows, seed, { rows, kind: "full" }, results);
  const names = (state) => proposed(cfg, state)["proxy-groups"].at(-1).proxies;
  assert.deepEqual(names(original), ["SG-1", "JP-1", "US-2", "US-1"]);
  const multi = reorderGemini(rows, original, ["CA", "JP", "US"]);
  assert.deepEqual(names(multi), ["JP-1", "US-2", "US-1", "SG-1"]);
  assert.deepEqual(reorderGemini(rows, multi, []), original);
  for (const invalid of [["US", "US"], ["ZZ"], "JP", null, undefined])
    assert.throws(() => reorderGemini(rows, original, invalid), /regions/);
  assert.throws(() => reorderGemini(rows.slice(1), original, []), /stale/);
  const first = reorderGemini(rows, multi, ["US"]);
  const groups = proposed(cfg, first)["proxy-groups"];
  assert.equal(groups.at(-1).type, "fallback");
  assert.equal(groups.at(-1).name, "AI Route·统一出口");
  assert.deepEqual(groups.at(-1).proxies, ["US-2", "US-1", "SG-1", "JP-1"]);
  assert.deepEqual(
    first.records[0].ai,
    rows.map((r) => r.id),
  );
  // 只复测一条美国线路时，其他节点保留历史成绩并一起参与排序。
  const retest = merge(rows, first, { rows: [rows[1]], kind: "delta" }, [
    { ...results[1], score: 100, rounds: [100, 100, 100] },
  ]);
  assert.deepEqual(proposed(cfg, retest)["proxy-groups"].at(-1).proxies, [
    "US-1",
    "US-2",
    "SG-1",
    "JP-1",
  ]);
  const failed = rows.filter((r) => r.cc === "US");
  const next = merge(
    rows,
    first,
    { rows: failed, kind: "delta" },
    failed.map((r) => ({ id: r.id, loc: r.cc, ai: false })),
  );
  assert.deepEqual(proposed(cfg, next)["proxy-groups"].at(-1).proxies, [
    "SG-1",
    "JP-1",
  ]);
});
test("no AI requests before matching geography", async () => {
  for (const cc of ["JP", ""]) {
    const requests = [];
    const result = await measure({ cc, task: true }, async (_, key) => {
      requests.push(key);
      return { ok: true, loc: "HK" };
    });
    assert.deepEqual(requests, ["geo"]);
    assert.equal(result.ai, false);
  }
});
test("200 alone is insufficient and verification pages are rejected", () => {
  const dest = new URL("https://gemini.google.com/app");
  const body = "<title>Google Gemini</title><chat-app>";
  const parse = (s, url = dest) => classify("app", 200, url, s, 300);
  assert.ok(parse(body).ok);
  assert.ok(!parse("<title>Google Gemini</title>").ok);
  assert.ok(parse(body + '"cn"').doubt);
  assert.ok(!parse(body + "unusual traffic").ok);
  assert.ok(!parse(body + "not available in your country").ok);
  assert.ok(!parse(body, new URL("https://example.org/app")).ok);
  assert.ok(
    !classify(
      "static",
      200,
      new URL("https://www.gstatic.com/generate_204"),
      "",
      1,
    ).ok,
  );
});
test("redaction", () => {
  for (const n of [
    "https://example.org",
    "a@example.org",
    "192.0.2.1",
    "token1234567890123456789",
  ])
    assert.equal(safeLabel(n), "已隐藏");
});
function setup(t) {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), "route-test-"));
  t.after(() => fs.rmSync(home, { force: true, recursive: true }));
  const opts = paths(home, home);
  for (const dir of ["profiles", "work", "override"])
    fs.mkdirSync(path.join(home, dir));
  const cfg = JSON.stringify(fixture());
  for (const [p, v] of [
    [
      opts.profiles,
      JSON.stringify({
        current: "test",
        items: [{ name: "Example", id: "test" }],
      }),
    ],
    [
      opts.overrides,
      JSON.stringify({ items: [{ id: "sample", ext: "js", global: true }] }),
    ],
    [path.join(home, "profiles", "test.yaml"), cfg],
    [opts.runtime, cfg],
  ])
    atomic(p, v);
  init(opts, process.execPath);
  atomic(opts.runtime, JSON.stringify(proposed(fixture(), json(opts.db))));
  fs.copyFileSync(
    path.join(home, "MihomoAIRoute.js"),
    path.join(home, "override", "sample.js"),
  );
  return opts;
}
test("manual changes during scan block all writes", async (t) => {
  const opts = setup(t),
    snap = snapshot(opts, json(opts.db));
  atomic(snap.script, "// user edit");
  await assert.rejects(
    commit(
      opts,
      snap,
      plan(),
      async () => ({ mode: "rule" }),
      () => {},
    ),
    /changed/,
  );
  assert.equal(fs.readFileSync(snap.script, "utf8"), "// user edit");
  assert.throws(() => snapshot(opts, json(opts.db)), /unbound/);
});
test("failed reload restores every original byte and retries original runtime", async (t) => {
  const opts = setup(t),
    snap = snapshot(opts, json(opts.db)),
    files = [opts.runtime, snap.script, opts.db];
  const before = files.map((p) => hash(fs.readFileSync(p)));
  let reloads = 0;
  const call = async (u) => {
    if (u === "/configs") return { mode: "rule" };
    if (u === "/proxies")
      return {
        proxies: { "AI Route·统一出口": { all: ["REJECT"], now: "REJECT" } },
      };
    if (u === "/rules")
      return {
        rules: json(opts.runtime).rules.map((line) => ({
          type: line.startsWith("AND,")
            ? "AND"
            : line.startsWith("DOMAIN-SUFFIX,")
              ? "DomainSuffix"
              : "Domain",
          proxy: line.split(",").at(-1),
          payload: line.split(",")[1],
        })),
      };
    if (++reloads === 1) throw Error("simulated");
    return 204;
  };
  await assert.rejects(
    commit(opts, snap, plan(), call, () => {}),
    /rollback/,
  );
  assert.equal(reloads, 2);
  assert.deepEqual(
    files.map((p) => hash(fs.readFileSync(p))),
    before,
  );
  assert.ok(!fs.existsSync(opts.pending));
});
