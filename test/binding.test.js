const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs"),
  path = require("node:path"),
  os = require("node:os"),
  vm = require("node:vm");
const { once } = require("node:events");
const { spawn, spawnSync } = require("node:child_process");
const { createInterface } = require("node:readline");
const party = require("../src/party");
const {
  inventory,
  merge,
  proposed,
  scriptFor,
  withoutRoutes,
  managed,
} = require("../src/plan");

function setup(t, profile = "demo") {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), "binding-"));
  t.after(() =>
    fs.rmSync(home, { recursive: true, force: true, maxRetries: 5 }),
  );
  const opts = party.paths(home, path.join(home, "mihomo-party"));
  for (const dir of ["work", "profiles", "override"])
    fs.mkdirSync(path.join(opts.party, dir), { recursive: true });
  const group = "custom-" + profile;
  const base = {
    mode: "rule",
    proxies: ["JP-1", "SG-2", "US-3"].map((name, i) => ({
      name,
      type: "http",
      server: "example.invalid",
      port: 8000 + i,
    })),
    "proxy-groups": [
      { name: group, type: "select", proxies: ["DIRECT"] },
      { name: "Gemini·自动切换", type: "select", proxies: ["DIRECT"] },
    ],
    rules: [
      "DOMAIN-SUFFIX,steamserver.net,DIRECT",
      "DOMAIN-SUFFIX,cm.steampowered.com,DIRECT",
      "IP-CIDR,45.121.184.0/24,DIRECT",
      "DOMAIN,safebrowsing.googleapis.com,DIRECT",
      "DOMAIN,accounts.google.com,DIRECT",
      "DOMAIN-SUFFIX,claude.ai," + group,
      "MATCH," + group,
    ],
  };
  const write = (f, v) => party.atomic(f, JSON.stringify(v));
  const overrides = (items) => write(opts.overrides, { items });
  const profileFile = path.join(opts.party, "profiles", profile + ".yaml");
  write(opts.profiles, {
    current: profile,
    items: [{ name: group, id: profile }],
  });
  write(profileFile, base);
  write(opts.runtime, base);
  overrides([]);
  const choice = { profileId: profile, confirmed: true };
  const bind = (gpt) =>
    party.init(opts, process.execPath, group, true, { ...choice, gpt });
  const entry = { global: true, ext: "js", id: "sample" };
  const script = path.join(opts.party, "override", "sample.js");
  const local = path.join(home, "MihomoAIRoute.js");
  const read = () => party.json(opts.db);
  function apply() {
    overrides([entry]);
    fs.copyFileSync(local, script);
    const code = fs.readFileSync(script, "utf8");
    const cfg = vm.runInNewContext(code + "\n;main(input)", {
      input: structuredClone(base),
    });
    write(opts.runtime, cfg);
  }
  return {
    opts,
    group,
    base,
    bind,
    apply,
    entry,
    script,
    local,
    overrides,
    read,
    write,
    profileFile,
  };
}
test("binding reasons, confirmation, normalized text and runtime ownership", (t) => {
  const {
    opts,
    group,
    base,
    bind,
    apply,
    entry,
    script,
    local,
    overrides,
    read,
    write,
  } = setup(t);
  const snap = () => party.snapshot(opts, read());
  const reason = (code) =>
    assert.throws(snap, (e) => e.bindingCode === code || e.message === code);
  assert.throws(() => party.init(opts, process.execPath, group), /unbound/);
  assert.ok(!fs.existsSync(opts.db));
  bind();
  reason("not_imported");
  apply();
  assert.deepEqual(snap().base, base);
  const text = fs.readFileSync(script, "utf8");
  fs.writeFileSync(script, "\uFEFF" + text.replace(/\n/g, "\r\n") + " \n");
  snap();
  overrides([{ ...entry, global: false }]);
  reason("global_disabled");
  fs.copyFileSync(local, path.join(opts.party, "override", "second.js"));
  overrides([entry, { ...entry, id: "second" }]);
  reason("multiple_matches");
  fs.appendFileSync(
    path.join(opts.party, "override", "second.js"),
    "\n// custom version",
  );
  reason("group_conflict");
  overrides([entry]);
  const legacy = read();
  delete legacy.bindingId;
  write(opts.db, legacy);
  reason("legacy");
  fs.appendFileSync(script, "\n// edited");
  reason("script_mismatch");
  const edited = fs.readFileSync(script);
  const saved = fs.readFileSync(opts.db);
  assert.throws(
    () => party.init(opts, process.execPath, group, true),
    /unbound/,
  );
  assert.deepEqual(fs.readFileSync(opts.db), saved);
  bind(false);
  assert.deepEqual(fs.readFileSync(script), edited);
  reason("script_mismatch");
  apply();
  assert.equal(read().gpt, false);
  snap();
  const rt = party.json(opts.runtime);
  rt.rules.unshift("DOMAIN,unrelated.invalid,DIRECT");
  write(opts.runtime, rt);
  reason("sync");
  write(opts.profiles, { current: "another", items: [] });
  reason("inactive");
});
test(
  "first binding compiles available game categories into the standalone override",
  { skip: !process.env.ROUTE_TEST_CORE },
  (t) => {
    const { opts, group, base, read, apply } = setup(t);
    require("./game-sites.cjs")(path.join(opts.party, "work"));
    party.init(opts, process.env.ROUTE_TEST_CORE, group, true, {
      confirmed: true,
    });
    const state = read();
    assert.equal(state.localRules.groups.games, true);
    assert.equal(state.localOwned.length, 4);
    for (const category of ["category-games-cn", "category-games@cn"]) {
      const line = state.localOwned.find((s) =>
        s.includes("GEOSITE," + category + ")"),
      );
      assert.ok(line.endsWith(",DIRECT"));
      assert.match(line, /NOT,\(\(DOMAIN-SUFFIX,steamcommunity\.com/);
    }
    apply();
    assert.deepEqual(party.snapshot(opts, state).base, base);
    state.localRules.groups.games = false;
    assert.deepEqual(
      proposed(base, state).rules,
      party
        .json(opts.runtime)
        .rules.filter((rule) => !rule.includes("GEOSITE,")),
    );
  },
);
test("default Steam rules preserve pre-existing subscription and override ownership", (t) => {
  for (const fromOverride of [false, true]) {
    const { opts, profileFile, base, bind, apply, read, write } = setup(t);
    // 模拟订阅原有规则，以及仅由前一个覆写追加的规则。
    base.rules.unshift("DOMAIN,steampipe.akamaized.net,DIRECT");
    if (!fromOverride) write(profileFile, base);
    write(opts.runtime, base);
    bind();
    apply();
    const state = read();
    assert.deepEqual(state.localOwned, [
      "DOMAIN-SUFFIX,steamcontent.com,DIRECT",
    ]);
    const snap = party.snapshot(opts, state);
    assert.deepEqual(snap.base, base);
    bind();
    apply();
    assert.deepEqual(read().localOwned, state.localOwned);
    assert.deepEqual(party.snapshot(opts, read()).base, base);
    state.localRules.enabled = false;
    assert.deepEqual(
      proposed(snap.base, state).rules.slice(-base.rules.length),
      base.rules,
    );
  }
});
test("pre-existing rejections take priority over Steam defaults", (t) => {
  const { opts, profileFile, base, bind, apply, read, write } = setup(t);
  base.rules.unshift(
    "DOMAIN-SUFFIX,akamaized.net,REJECT",
    "DOMAIN,blocked.steamcontent.com,REJECT-DROP",
  );
  write(profileFile, base);
  write(opts.runtime, base);
  bind();
  apply();
  assert.deepEqual(read().localOwned, []);
  assert.deepEqual(party.snapshot(opts, read()).base, base);
});
test("two profile layouts keep Steam, DIRECT, custom AI groups and reject unverified exits", (t) => {
  for (const profile of ["first", "second"]) {
    const { opts, base, bind, apply, read } = setup(t, profile);
    bind();
    apply();
    const rows = inventory(base);
    const initial = read();
    const reject = party.json(opts.runtime);
    assert.deepEqual(reject["proxy-groups"].at(-1).proxies, ["REJECT"]);
    const state = merge(
      rows,
      initial,
      { rows, kind: "full" },
      rows.map((r, i) => ({
        id: r.id,
        loc: r.cc,
        ai: true,
        score: i + 1,
        rounds: i === 2 ? [1] : [1, 1, 1],
      })),
    );
    const run = (cfg, state) =>
      JSON.parse(
        JSON.stringify(
          vm.runInNewContext(scriptFor(state) + "\n;main(input)", {
            input: structuredClone(cfg),
          }),
        ),
      );
    const next = run(base, state);
    assert.deepEqual(next, proposed(base, state));
    assert.deepEqual(withoutRoutes(next, state), base);
    assert.deepEqual(next["proxy-groups"].at(-1).proxies, ["JP-1", "SG-2"]);
    const downloads = [
      "DOMAIN-SUFFIX,steamcontent.com,DIRECT",
      "DOMAIN,steampipe.akamaized.net,DIRECT",
    ];
    assert.deepEqual(initial.localOwned, downloads);
    assert.deepEqual(withoutRoutes(reject, initial), base);
    const prefix = next.rules.slice(0, -base.rules.length);
    assert.deepEqual(prefix.slice(-2), downloads);
    const added = prefix.slice(0, -2);
    assert.ok(added.every((r) => r.endsWith("," + managed[0])));
    for (const d of [
      "gemini.google.com",
      "antigravity.googleapis.com",
      "chatgpt.com",
      "api.openai.com",
    ])
      assert.ok(added.some((r) => r.includes("," + d + ",")));
    assert.ok(
      !added.some((r) =>
        /accounts\.google\.com|safebrowsing|DOMAIN-KEYWORD|steam|claude/.test(
          r,
        ),
      ),
    );
    assert.ok(
      added
        .filter((r) => r.includes("cloudcode-pa"))
        .every(
          (r) =>
            r.startsWith("AND,") && r.includes("PROCESS-NAME,Antigravity.exe"),
        ),
    );
    const changed = structuredClone(base);
    changed.proxies[0].password = "changed";
    changed.proxies[1].port++;
    assert.deepEqual(run(changed, state)["proxy-groups"].at(-1).proxies, [
      "REJECT",
    ]);
    const optOut = structuredClone(state);
    optOut.records[0].gpt = false;
    assert.ok(!run(base, optOut).rules.some((r) => /openai|chatgpt/.test(r)));
    const other = structuredClone(base);
    other["proxy-groups"][0].name = "unbound";
    assert.deepEqual(run(other, state), {
      ...other,
      rules: [...downloads, ...other.rules],
    });
  }
});
test(
  "real watch lock: decline, confirm, import, verify, save preference and restart",
  { skip: process.platform !== "win32", timeout: 25000 },
  async (t) => {
    const { opts, group, bind, apply, entry, script, overrides, read, write } =
      setup(t);
    bind();
    apply();
    fs.appendFileSync(script, "\n// custom Steam rules");
    const original = fs.readFileSync(script);
    const history = [{ time: "before" }];
    write(opts.db, { ...read(), history });
    const meter = path.join(opts.home, "meter.sqlite"),
      icon = path.join(opts.home, "icon-color.txt");
    for (const f of [meter, icon]) fs.writeFileSync(f, "keep");
    const { ScheduleBook } = require("../src/schedule");
    const book = new ScheduleBook(opts.home);
    book.configure("full", { mode: "off" }, true);
    const schedule = fs.readFileSync(book.file);
    // 真实 watch 子进程与真实文件锁。控制器、流量服务和探测全部隔离。
    const stub = path.join(opts.home, "stub.cjs");
    const modulePath = (name) =>
      JSON.stringify(require.resolve("../src/" + name));
    fs.writeFileSync(
      stub,
      "const p=require(" +
        modulePath("party") +
        ");\n" +
        "p.controller=()=>async u=>{const cfg=p.json(" +
        JSON.stringify(opts.runtime) +
        ');if(u==="/configs")return {mode:"rule"};if(u==="/proxies")return {proxies:Object.fromEntries(cfg["proxy-groups"].map(g=>[g.name,{all:g.proxies,now:g.proxies[0]}]))};if(u==="/rules")return {rules:cfg.rules.map(r=>({type:r.startsWith("AND,")?"AND":r.startsWith("DOMAIN-SUFFIX,")?"DomainSuffix":"Domain",proxy:r.split(",").at(-1),payload:r.split(",")[1]}))};throw Error("no writes")};\n' +
        "require(" +
        modulePath("meter_ipc") +
        ").connectMeter=()=>({meter:{stop(){}},handle(){}});require(" +
        modulePath("probe") +
        ').scan=()=>{throw Error("no network")};',
    );
    const env = {
      ...process.env,
      APPDATA: opts.home,
      MIHOMO_AI_ROUTE_HOME: opts.home,
    };
    const args = ["--require", stub, require.resolve("../src/engine")];
    const lock = path.join(opts.home, "running.lock");
    function launch() {
      const child = spawn(process.execPath, [...args, "watch"], {
        env,
        windowsHide: true,
      });
      const stream = createInterface({ input: child.stdout })[
        Symbol.asyncIterator
      ]();
      t.after(() => {
        if (child.exitCode === null) child.kill();
      });
      return {
        pid: child.pid,
        send: (msg) => child.stdin.write(JSON.stringify(msg) + "\n"),
        async next() {
          const row = await stream.next();
          assert.equal(row.done, false);
          return JSON.parse(row.value);
        },
        async stop() {
          const done = once(child, "exit");
          child.stdin.end("quit\n");
          await done;
          assert.ok(!fs.existsSync(lock));
        },
      };
    }
    const w = launch();
    const first = await w.next();
    assert.equal(first.bindingCode, "script_mismatch");
    assert.ok(first.nextStep);
    assert.doesNotMatch(
      JSON.stringify(first),
      /JP-1|Steam|custom-demo|example.invalid/,
    );
    const duplicate = spawnSync(
      process.execPath,
      [...args, "reinit", process.execPath, group],
      { env, windowsHide: true },
    );
    assert.equal(duplicate.status, 1);
    const request = {
      cmd: "route_bind",
      profileId: "demo",
      group,
      core: process.execPath,
      reqId: 4,
    };
    const before = fs.readFileSync(opts.db);
    w.send(request);
    assert.ok((await w.next()).error);
    assert.deepEqual(before, fs.readFileSync(opts.db));
    w.send({ ...request, confirmed: true });
    assert.equal((await w.next()).error, undefined);
    assert.equal((await w.next()).bindingCode, "script_mismatch");
    assert.equal(+fs.readFileSync(lock, "utf8"), w.pid);
    assert.deepEqual(fs.readFileSync(script), original);
    fs.renameSync(script, path.join(opts.party, "override", "saved.js"));
    apply();
    overrides([entry, { ...entry, id: "saved", global: false }]);
    w.send({ cmd: "route_recheck" });
    const ready = await w.next();
    assert.equal(ready.bindingCode, "verified");
    assert.ok(ready.rows);
    w.send({ cmd: "gemini_regions", reqId: 7, regions: ["SG"] });
    assert.equal((await w.next()).bindingCode, "verified");
    assert.equal((await w.next()).reqId, 7);
    await w.stop();
    const restarted = launch();
    assert.equal((await restarted.next()).bindingCode, "verified");
    await restarted.stop();
    assert.deepEqual(read().history, history);
    assert.deepEqual(read().geminiRegions, ["SG"]);
    assert.deepEqual(fs.readFileSync(book.file), schedule);
    for (const f of [meter, icon])
      assert.equal(fs.readFileSync(f, "utf8"), "keep");
  },
);
