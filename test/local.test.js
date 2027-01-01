const test = require("node:test"),
  assert = require("node:assert/strict");
const fs = require("node:fs"),
  path = require("node:path"),
  os = require("node:os"),
  vm = require("node:vm"),
  Y = require("yaml");
const p = require("../src/party"),
  plan = require("../src/plan"),
  local = require("../src/local-rules"),
  { preview } = require("../src/local-preview"),
  { supervise, checkExit } = require("../src/local-guard");
const write = (f, obj) => fs.writeFileSync(f, JSON.stringify(obj));
const read = (f) => Y.parse(fs.readFileSync(f, "utf8"));
const rule = (line) => {
  const [k, v, t] = line.split(",").map((x) => x.trim());
  return k === "AND"
    ? { type: "AND", proxy: plan.managed[0], payload: "" }
    : {
        type: k === "IP-CIDR6" ? "IPCIDR" : local.kinds[k] || "Match",
        payload: v.toLowerCase(),
        proxy: t || v,
      };
};
const live = (cfg) => cfg.rules.map(rule);
const direct = [
  ...Array.from(
    { length: 5 },
    (_, i) => "DOMAIN-KEYWORD, Sample" + i + " ,DIRECT",
  ),
  ...Array.from(
    { length: 3 },
    (_, i) => "PROCESS-NAME, Tool" + i + ".exe,DIRECT",
  ),
  "DOMAIN-SUFFIX, example.test ,DIRECT",
  "DOMAIN-SUFFIX, demo.test ,DIRECT",
];
const steam = [
  "DOMAIN-SUFFIX,steamserver.net,DIRECT",
  "DOMAIN-SUFFIX,cm.steampowered.com,DIRECT",
  "DOMAIN-KEYWORD,steamcommunity,Proxy",
  "GEOSITE,category-games@cn,DIRECT",
  ...Array.from(
    { length: 23 },
    (_, i) => "IP-CIDR,192.0.2." + i + "/32,DIRECT",
  ),
];
const downloads = [
  "DOMAIN-SUFFIX,steamcontent.com,DIRECT",
  "DOMAIN,steampipe.akamaized.net,DIRECT",
];
function setup(t, { other = true, legacy = false } = {}) {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), "route-local-"));
  t.after(() => fs.rmSync(home, { recursive: true, force: true }));
  const opts = p.paths(home, home);
  for (const d of ["work", "override", "profiles"])
    fs.mkdirSync(path.join(home, d));
  const base = {
    mode: "rule",
    proxies: [
      { type: "socks5", name: "JP-1", server: "example.invalid", port: 9000 },
    ],
    "proxy-groups": [{ name: "Proxy", type: "select", proxies: ["DIRECT"] }],
    rules: ["DOMAIN-SUFFIX,steamcommunity.com,Proxy", "MATCH,Proxy"],
  };
  const profiles = Array.from({ length: 5 }, (_, i) => ({
    id: "p" + i,
    name: "Proxy",
    override: [],
  }));
  write(opts.profiles, { current: "p0", items: profiles });
  profiles.forEach((x, i) =>
    write(path.join(home, "profiles", x.id + ".yaml"), {
      ...base,
      "proxy-groups": [
        { ...base["proxy-groups"][0], name: i ? "Other" + i : "Proxy" },
      ],
    }),
  );
  const items = [{ id: "app", global: true, ext: "js", type: "local" }];
  const source = (id, body) => {
    items.unshift({ id, global: true, ext: "yaml", type: "local" });
    write(path.join(home, "override", id + ".yaml"), body);
  };
  source("a", { "+rules": direct.slice(0, 5) });
  source("b", { "+rules": direct.slice(5, 8) });
  source("c", { "+rules": direct.slice(8) });
  if (other) source("steam", { "+ rules": steam });
  write(opts.overrides, { items });
  p.init(opts, process.execPath);
  const s = p.json(opts.db),
    rows = plan.inventory(base);
  const state = plan.merge(rows, s, { kind: "full", rows }, [
    { id: rows[0].id, ai: true, loc: "JP", score: 1, rounds: [1, 1, 1] },
  ]);
  if (legacy) {
    delete state.localRules;
    delete state.localOwned;
  }
  const code = plan.scriptFor(state);
  state.scriptHash = plan.hash(code.trim());
  write(opts.db, state);
  fs.writeFileSync(path.join(home, "override", "app.js"), code);
  const loaded = { ...base, rules: direct.concat(base.rules) };
  write(opts.runtime, plan.proposed(loaded, state));
  const open = (request = {}) => {
    const st = p.json(opts.db),
      snap = p.snapshot(opts, st);
    return preview(opts, snap, st, live(snap.runtime), {
      kernel: "k1",
      ...request,
    });
  };
  let reloads = 0;
  const call = async (url) => {
    const cfg = read(opts.runtime);
    if (url === "/rules") return { rules: live(cfg) };
    if (url === "/configs") return { mode: "rule" };
    if (url === "/proxies")
      return { proxies: { [plan.managed[0]]: { all: ["JP-1"], now: "JP-1" } } };
    assert.equal(url, "/configs?force=false");
    reloads++;
    return 204;
  };
  const commit = (z, guard = null) =>
    p.commit(
      opts,
      {
        ...p.snapshot(opts, p.json(opts.db)),
        guard: z.guard,
        transition: z.transition,
        base: z.base,
      },
      z.next,
      call,
      () => {},
      guard,
    );
  return { opts, loaded, open, commit, call, reloads: () => reloads };
}

test("later Tailnet override stays first across verification, preview, save and rescan", async (t) => {
  const { opts, open, commit, call, loaded } = setup(t);
  const registry = read(opts.overrides);
  const script = path.join(opts.party, "override", "tail.js");
  const prefix = [
    "IP-CIDR,100.64.0.0/10,DIRECT,no-resolve",
    "IP-CIDR6,fd7a:115c:a1e0::/48,DIRECT,no-resolve",
    "DOMAIN-SUFFIX,ts.net,DIRECT",
    "DOMAIN,other-machine,DIRECT",
  ];
  const source = (lines) =>
    "// Tailnet\nfunction main(config) {\nconst first = " +
    JSON.stringify(lines) +
    ";\nconst existing = config.rules || [];\nconfig.rules = first.concat(existing.filter(rule => first.indexOf(rule) < 0));\nreturn config; }";
  fs.writeFileSync(script, source(prefix));
  const entry = { global: true, id: "tail", ext: "js", type: "local" };
  registry.items.push(entry);
  write(opts.overrides, registry);
  const cfg = read(opts.runtime);
  cfg.tun = {
    "route-exclude-address": ["100.64.0.0/10", "fd7a:115c:a1e0::/48"],
  };
  cfg.rules.unshift(...prefix);
  write(opts.runtime, cfg);
  const state = p.json(opts.db);
  const snap = p.snapshot(opts, state);
  assert.deepEqual(snap.prefix, prefix);
  assert.deepEqual(snap.base.rules, loaded.rules);
  await p.verify(cfg, call, state.localOwned);
  const settings = local.defaults([]);
  settings.groups.custom = true;
  settings.rows.push({
    ...local.parse("DOMAIN,extra.invalid,DIRECT", "user", "p0"),
    enabled: true,
  });
  const z = open({ settings });
  assert.deepEqual(z.config.rules.slice(0, 4), prefix);
  assert.deepEqual(z.next.localOwned, [
    ...downloads,
    "DOMAIN,extra.invalid,DIRECT",
  ]);
  await commit(z);
  const after = read(opts.runtime);
  assert.deepEqual(after, z.config);
  assert.deepEqual(after.tun, cfg.tun);
  assert.deepEqual(after.rules.slice(-loaded.rules.length), loaded.rules);
  assert.deepEqual(p.snapshot(opts, p.json(opts.db)).prefix, prefix);
  for (const index of [0, 1, 2, 3, 4, after.rules.indexOf(downloads[0])]) {
    const changed = live(after);
    changed[index].proxy = "wrong";
    await assert.rejects(
      p.verify(
        after,
        (url) => (url === "/rules" ? { rules: changed } : call(url)),
        z.next.localOwned,
      ),
      /verify/,
    );
  }
  const stale = p.snapshot(opts, p.json(opts.db));
  fs.appendFileSync(script, "\n// changed");
  assert.throws(stale.guard, /changed/);
  const reject = () =>
    assert.throws(() => p.snapshot(opts, p.json(opts.db)), /sync/);
  for (const line of [
    "DOMAIN,gemini.google.com,DIRECT",
    "MATCH,DIRECT",
    "DOMAIN,private,Proxy",
    "DOMAIN-SUFFIX,com,DIRECT",
    prefix[3],
  ]) {
    const wrong = [...prefix.slice(0, 3), line];
    if (line === prefix[3]) wrong.reverse();
    fs.writeFileSync(script, source(wrong));
    write(opts.runtime, {
      ...after,
      rules: wrong.concat(after.rules.slice(4)),
    });
    reject();
  }
  fs.writeFileSync(script, source(prefix));
  reject();
  write(opts.runtime, after);
  entry.global = false;
  write(opts.overrides, registry);
  reject();
  entry.global = true;
  registry.items.unshift(registry.items.pop());
  write(opts.overrides, registry);
  reject();
});
const checked = { arm: async () => () => {}, checkExit: async () => "JP-1" };
test("new bindings and reset enable only Steam downloads while keeping community and imported suggestions", async (t) => {
  const { opts, open, commit } = setup(t);
  const state = p.json(opts.db);
  assert.deepEqual(state.localOwned, downloads);
  const before = read(opts.runtime);
  const { reply, config } = open();
  assert.deepEqual(config, before);
  assert.deepEqual(reply.settings, reply.defaults);
  assert.deepEqual(
    local.active(reply.settings, "p0").map((r) => r.line),
    downloads,
  );
  assert.equal(
    reply.settings.rows.find((r) => r.group === "community").target,
    "INHERIT",
  );
  assert.match(reply.summary, /steamcommunity +#\d+ Proxy → #\d+ Proxy/);
  assert.ok(
    reply.settings.rows.some((r) => r.group === "custom" && !r.enabled),
  );
  const settings = reply.settings;
  settings.groups.servers = false;
  await commit(open({ settings }), checked);
  const disabled = open();
  assert.deepEqual(disabled.next.localOwned, []);
  assert.equal(disabled.reply.settings.groups.servers, false);
  assert.deepEqual(open({ settings: disabled.reply.defaults }).config, before);
  const saved = p.json(opts.db);
  p.init(opts, process.execPath, undefined, true, { confirmed: true });
  assert.deepEqual(p.json(opts.db).localRules, saved.localRules);
  assert.deepEqual(p.json(opts.db).localOwned, []);
});
test(
  "domestic game categories are optional and never inferred from a filename",
  { skip: !process.env.ROUTE_TEST_CORE },
  (t) => {
    const { opts, open } = setup(t);
    const state = p.json(opts.db);
    state.core = process.env.ROUTE_TEST_CORE;
    write(opts.db, state);
    const dir = path.join(opts.party, "work");
    const writeSites = require("./game-sites.cjs");
    const enabled = () =>
      open({ action: "get" })
        .reply.defaults.rows.filter((r) => r.enabled && r.group === "games")
        .map((r) => r.value);
    assert.deepEqual(enabled(), []);
    writeSites(dir, false, true);
    assert.deepEqual(enabled(), ["category-games@cn"]);
    writeSites(dir, true, false);
    assert.deepEqual(enabled(), ["category-games-cn"]);
    writeSites(dir);
    const { settings, defaults } = open({ action: "get" }).reply;
    assert.equal(settings.groups.games, false);
    assert.equal(defaults.groups.games, true);
    const reset = open({ settings: defaults });
    assert.equal(reset.next.localOwned.length, 4);
    assert.match(reset.reply.summary, /category-games-cn .*DIRECT/);
    defaults.groups.servers = false;
    const onlyGames = open({ settings: defaults });
    assert.equal(onlyGames.next.localOwned.length, 2);
    assert.ok(
      onlyGames.next.localOwned.every((line) =>
        line.includes("GEOSITE,category-games"),
      ),
    );
    writeSites(dir, false, false);
    assert.throws(reset.guard, /changed/);
    assert.deepEqual(enabled(), []);
    assert.throws(() => open({ settings: defaults }), /localGeo/);
  },
);
test("an identical downloaded suggestion does not disable or duplicate the preset", (t) => {
  const { opts, open } = setup(t);
  write(path.join(opts.party, "override", "steam.yaml"), {
    "+rules": downloads,
  });
  const { reply, next } = open();
  assert.deepEqual(next.localOwned, downloads);
  for (const line of downloads)
    assert.equal(
      reply.settings.rows.filter((r) => local.lineOf(r) === line).length,
      1,
    );
});
test("legacy bindings without a saved draft stay opt-in until reset", (t) => {
  const { opts, open } = setup(t, { legacy: true });
  const { reply, config } = open();
  assert.deepEqual(config, read(opts.runtime));
  assert.equal(reply.settings.enabled, false);
  assert.deepEqual(
    open({ settings: reply.defaults }).next.localOwned,
    downloads,
  );
  p.init(opts, process.execPath, undefined, true, { confirmed: true });
  assert.equal(p.json(opts.db).localRules, undefined);
});
test("27 typo rules and ten effective entries remain read-only until explicit opt-in", (t) => {
  const { opts, open } = setup(t, { legacy: true });
  const before = fs.readFileSync(opts.runtime);
  const { reply, config } = open();
  assert.equal(reply.settings.rows.length, 40);
  assert.equal(reply.settings.enabled, false);
  assert.match(reply.summary, /已启用但未生效/);
  assert.match(reply.summary, /steamcommunity +#\d+ Proxy → #\d+ Proxy/);
  assert.match(reply.summary, /5\/5/);
  assert.match(reply.summary, /3\/3/);
  assert.match(reply.summary, /2\/2/);
  assert.deepEqual(
    reply.settings.rows.slice(2, 12).map(local.lineOf),
    direct.map((s) =>
      s
        .split(",")
        .map((x) => x.trim())
        .join(","),
    ),
  );
  assert.deepEqual(config, read(opts.runtime));
  const settings = reply.settings;
  settings.enabled = true;
  for (const r of settings.rows) r.enabled = true;
  settings.groups.servers = true;
  const z = open({ settings });
  assert.deepEqual(z.next.localOwned, [...downloads, ...steam.slice(0, 2)]);
  assert.equal(
    z.config.rules[0],
    "DOMAIN,gemini.google.com," + plan.managed[0],
  );
  assert.deepEqual(
    z.config.rules.slice(-12),
    direct.concat(["DOMAIN-SUFFIX,steamcommunity.com,Proxy", "MATCH,Proxy"]),
  );
  settings.groups.ranges = true;
  assert.match(open({ settings }).reply.summary, /DNS/);
  settings.groups.games = true;
  assert.throws(() => open({ settings }), /localGeo/);
  assert.equal(
    open({ settings, action: "get" }).reply.settings.groups.games,
    true,
  );
  settings.groups.games = false;
  settings.groups.community = true;
  const community = settings.rows.find((r) => r.group === "community");
  assert.equal(community.target, "INHERIT");
  community.target = "Proxy";
  assert.throws(() => open({ settings }), /localGroup/);
  community.scope = "p0";
  assert.ok(
    open({ settings }).config.rules.includes(
      "DOMAIN-KEYWORD,steamcommunity,Proxy",
    ),
  );
  assert.deepEqual(before, fs.readFileSync(opts.runtime));
});
test("scoped values, IP options, conflict handling, no duplicate rules across saves and rescans", async (t) => {
  const { opts, open, commit, reloads } = setup(t);
  const settings = local.defaults([]);
  settings.groups.servers = false;
  settings.enabled = settings.groups.custom = true;
  function add(line, scope = "p0") {
    settings.rows.push({ ...local.parse(line, "user", scope), enabled: true });
  }
  add("IP-CIDR,192.0.2.0/24,DIRECT,no-resolve");
  add("DOMAIN-KEYWORD,Sample0,DIRECT", "*");
  add("DOMAIN,gemini.google.com,DIRECT");
  add("DOMAIN-SUFFIX,another.test,DIRECT", "*");
  const z = open({ settings });
  assert.equal(z.next.localOwned.length, 3);
  assert.match(z.reply.summary, /去重/);
  assert.match(z.reply.summary, /遮挡/);
  await commit(z, checked);
  const snap = p.snapshot(opts, p.json(opts.db));
  assert.deepEqual(snap.base, z.base);
  await commit(open({ settings }), checked);
  assert.equal(reloads(), 1);
  const st = p.json(opts.db),
    fresh = plan.reorderGemini(snap.rows, st, ["JP"]);
  assert.deepEqual(plan.proposed(snap.base, fresh), snap.runtime);
  const other = structuredClone(snap.base);
  other["proxy-groups"][0].name = "Other";
  const apply = (input) =>
    JSON.parse(
      JSON.stringify(
        vm.runInNewContext(plan.scriptFor(st) + "\n;main(input)", { input }),
      ),
    );
  assert.deepEqual(apply(apply(structuredClone(snap.base))), snap.runtime);
  const foreign = apply(other);
  assert.ok(foreign.rules.includes("DOMAIN-SUFFIX,another.test,DIRECT"));
  assert.ok(!foreign.rules.includes(z.next.localOwned[0]));
  settings.enabled = false;
  await commit(open({ settings }), checked);
  assert.deepEqual(
    read(opts.runtime),
    plan.proposed(snap.base, { ...st, localRules: settings }),
  );
  settings.enabled = true;
  add("DOMAIN,gemini.google.com,Proxy");
  assert.throws(() => open({ settings }), /localConflict/);
});
test("all profiles must be equivalent before disabling sources; cleanup requires another core", async (t) => {
  const { opts, open, commit } = setup(t, { other: false, legacy: true });
  const settings = open().reply.settings;
  settings.groups.custom = settings.enabled = true;
  for (const r of settings.rows) r.enabled = true;
  const request = { settings, migrate: true };
  const z = open(request);
  assert.equal(z.transition.files.length, 3);
  await commit(z, checked);
  assert.deepEqual(
    read(opts.overrides).items.map((x) => x.global),
    [false, false, false, true],
  );
  assert.throws(() => open(request), /localRecheck/);
  fs.utimesSync(opts.runtime, new Date(), new Date(Date.now() + 2000));
  const next = open({ ...request, kernel: "k2" });
  await commit(next, checked);
  assert.deepEqual(
    read(opts.overrides).items.map((x) => x.id),
    ["app"],
  );
  assert.ok(fs.existsSync(path.join(opts.party, "override", "a.yaml")));
  p.snapshot(opts, p.json(opts.db));
});
test("mixed, referenced and malformed overrides, stale previews, and injection attempts fail closed", (t) => {
  const { opts, open } = setup(t, { other: false, legacy: true });
  const settings = open().reply.settings;
  settings.enabled = settings.groups.custom = true;
  for (const r of settings.rows) r.enabled = true;
  const saved = open({ settings });
  const profiles = read(opts.profiles);
  profiles.items[3].override = ["a"];
  write(opts.profiles, profiles);
  assert.throws(() => saved.guard(), /changed/);
  assert.throws(() => open({ settings, migrate: true }), /localHold/);
  profiles.items[3].override = [];
  write(opts.profiles, profiles);
  write(path.join(opts.home, "override", "a.yaml"), {
    "+rules": direct.slice(0, 5),
    dns: { enable: false },
  });
  assert.throws(() => open({ settings, migrate: true }), /localHold/);
  for (const value of ["x,DIRECT", "x\nMATCH", "x\u0000"]) {
    settings.rows[0].value = value;
    assert.throws(() => open({ settings }), /localFormat/);
  }
});
test("network failure after reload restores settings, registry, YAML and script", async (t) => {
  const { opts, open, commit, reloads } = setup(t, {
    other: false,
    legacy: true,
  });
  const settings = open().reply.settings;
  settings.enabled = settings.groups.custom = true;
  for (const r of settings.rows) r.enabled = true;
  const files = [
    opts.overrides,
    opts.runtime,
    opts.db,
    path.join(opts.home, "override", "app.js"),
  ];
  const hashes = () => files.map((f) => local.digest(fs.readFileSync(f))),
    original = hashes();
  let checks = 0;
  await assert.rejects(
    commit(open({ settings, migrate: true }), {
      ...checked,
      checkExit: async () => (++checks === 1 ? "JP-1" : "other"),
    }),
    /rollback/,
  );
  assert.equal(reloads(), 2);
  assert.deepEqual(hashes(), original);
});
test("watchdog handles timeout, disconnection, interrupted writes and concurrent edits", async (t) => {
  const { opts, call } = setup(t),
    st = p.json(opts.db),
    snap = p.snapshot(opts, st),
    folder = fs.mkdtempSync(path.join(opts.home, "txn-"));
  const files = [snap.script, opts.runtime, opts.db],
    expected = files.map(() => local.digest("partial"));
  files.forEach((f) => fs.copyFileSync(f, path.join(folder, path.basename(f))));
  const pending = () =>
    write(opts.pending, { folder, expected, id: st.id, script: snap.script });
  for (const connected of [false, true]) {
    pending();
    fs.writeFileSync(snap.script, "partial");
    await supervise(
      opts,
      folder,
      () => connected,
      () => p.rollback(opts, call),
      0,
    );
    assert.ok(!fs.existsSync(opts.pending));
    p.snapshot(opts, p.json(opts.db));
  }
  pending();
  fs.writeFileSync(snap.script, "user edit");
  await assert.rejects(p.rollback(opts, call), /recover/);
  assert.equal(fs.readFileSync(snap.script, "utf8"), "user edit");
});
test("reject wrong local kernel order and disallow unqualified exits", async (t) => {
  const { open, call } = setup(t);
  const settings = local.defaults([]);
  settings.rows.find((r) => r.value === "steamserver.net").enabled = true;
  const z = open({ settings });
  await assert.rejects(p.verify(z.config, call, z.next.localOwned), /verify/);
  await assert.rejects(
    checkExit(
      async () => ({
        proxies: { [plan.managed[0]]: { now: "REJECT", all: ["REJECT"] } },
      }),
      {},
    ),
    /localExit/,
  );
});

test("existing reject and direct boundaries survive domain and network overlap", (t) => {
  const { opts, open } = setup(t);
  const settings = local.defaults([]);
  settings.groups.servers = false;
  settings.enabled = settings.groups.custom = true;
  for (const line of [
    "DOMAIN,foo.demo.test,Proxy",
    "DOMAIN-KEYWORD,blocked,DIRECT",
    "IP-CIDR,192.0.2.0/24,DIRECT,no-resolve",
  ]) {
    settings.rows.push({ ...local.parse(line, "user", "p0"), enabled: true });
  }
  const runtime = read(opts.runtime);
  runtime.rules.splice(
    -1,
    0,
    "DOMAIN,blocked.test,REJECT",
    "IP-CIDR,192.0.2.0/25,REJECT",
  );
  write(opts.runtime, runtime);
  const z = open({ settings });
  assert.deepEqual(z.next.localOwned, []);
  assert.match(z.reply.summary, /保留原直连/);
  fs.copyFileSync(
    path.join(opts.home, "profiles", "p0.yaml"),
    path.join(opts.home, "profiles", "p1.yaml"),
  );
  assert.throws(() => open({ settings }), /localScope/);
});
