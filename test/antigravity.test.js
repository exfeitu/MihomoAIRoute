const test = require("node:test");
const assert = require("node:assert/strict");
const { monitor, cooldown } = require("../src/antigravity");
const { retry: interval } = require("../src/health-clock");
const {
  merge,
  inventory,
  proposed,
  managed: [group],
} = require("../src/plan");

const timeout = { ok: false, timeout: true },
  ok = { ok: true };
function fixture({ gpt = true, rules = [], count = 2 } = {}) {
  const base = {
    mode: "rule",
    proxies: Array.from({ length: count }, (_, i) => ({
      name: "JP-" + (i + 1),
      type: "http",
      server: "127.0.0.1",
      port: 9000 + i,
    })),
    "proxy-groups": [{ name: "Fixture", type: "select", proxies: ["DIRECT"] }],
    rules: [...rules, "MATCH,REJECT"],
  };
  const rows = inventory(base),
    state = merge(
      rows,
      { groups: ["Fixture"], gpt, records: [] },
      { kind: "full", rows },
      rows.map((r, i) => ({
        id: r.id,
        ai: true,
        loc: "JP",
        score: i + 1,
        rounds: [1, 1, 1],
      })),
    );
  const runtime = proposed(base, state),
    snap = { rows, runtime, guard() {} };
  const ps = {
    [group]: { now: "JP-1", all: runtime["proxy-groups"].at(-1).proxies },
  };
  let now = Date.now(),
    cancelled = false;
  const log = [],
    health = monitor();
  const sample = async (result, extra = {}) => {
    now += interval;
    return health.check({
      state,
      snap,
      ps,
      now,
      api: async () => ({ proxies: ps }),
      cancel: () => cancelled,
      test: async (_, lines, action) =>
        action(lines, async (row, key, tls) => {
          log.push([row.p.name, key, tls]);
          assert.equal(!!tls, key !== "static");
          return typeof result === "function"
            ? result(row.p.name, key)
            : row.p.name === "JP-1" && key === result
              ? timeout
              : ok;
        }),
      ...extra,
    });
  };
  return {
    sample,
    ps,
    state,
    rows,
    snap,
    log,
    cancel() {
      cancelled = true;
    },
  };
}
test("only consecutive timeouts on the same endpoint and current node count", async () => {
  const { sample, ps, log } = fixture();
  for (const k of ["oauth", "model", "oauth", "oauth", null, "model", "model"])
    assert.equal(await sample(k), undefined);
  for (const code of [401, 403, 407, 429, 500])
    assert.equal(await sample(() => ({ ok: false, code })), undefined);
  await sample("model");
  await sample("model");
  ps[group].now = "JP-2";
  assert.equal(
    await sample((n, k) => (k === "model" ? timeout : ok)),
    undefined,
  );
  assert.ok(!log.some(([, k]) => k === "static"));
});
test("model timeout promotes a qualified shared exit and survives rescan during cooldown", async () => {
  const { sample, state, rows, log } = fixture();
  await sample("model");
  await sample("model");
  const d = await sample("model");
  assert.equal(d.target, "JP-2");
  assert.equal(
    d.next.antigravitySwitch.host,
    "daily-cloudcode-pa.googleapis.com",
  );
  assert.equal(d.next.history[0].timeouts, 3);
  assert.deepEqual(
    log.filter(([n]) => n === "JP-2").map(([, k]) => k),
    ["oauth", "model", "gemini", "antigravity", "gpt", "static"],
  );
  assert.deepEqual(d.next.records[0].priority, [rows[1].id, rows[0].id]);
  const at = d.next.antigravitySwitch.at;
  const scan = (t, results = state.results) =>
    merge(rows, d.next, { kind: "full", rows }, results, at + t).records[0]
      .priority;
  assert.deepEqual(scan(10), d.next.records[0].priority);
  assert.deepEqual(scan(cooldown + 1), state.records[0].priority);
  assert.deepEqual(
    scan(20, [state.results[0], { ...state.results[1], score: 0 }]),
    [rows[0].id],
  );
  for (let i = 0; i < 4; i++)
    assert.equal(
      await sample("model", { state: d.next, now: at + (i + 1) * interval }),
      undefined,
    );
});
test("no promotion if the spare fails any shared service, gstatic or both exits fail", async () => {
  for (const bad of [
    "model",
    "oauth",
    "gemini",
    "antigravity",
    "gpt",
    "static",
  ]) {
    const { sample } = fixture();
    for (let i = 0; i < 3; i++)
      assert.equal(
        await sample((name, k) =>
          (name === "JP-1" && k === "oauth") || (name === "JP-2" && k === bad)
            ? timeout
            : ok,
        ),
        undefined,
      );
  }
  const { sample } = fixture({ count: 1 });
  for (let i = 0; i < 4; i++) assert.equal(await sample("model"), undefined);
});
test("preserves explicit DIRECT, GPT opt-out and rotates unresponsive backups", async () => {
  const { sample, log } = fixture({
    gpt: false,
    count: 5,
    rules: ["DOMAIN,oauth2.googleapis.com,DIRECT"],
  });
  const check = (n, k) => (n !== "JP-5" && k === "model" ? timeout : ok);
  for (let i = 0; i < 3; i++) assert.equal(await sample(check), undefined);
  assert.equal((await sample(check)).target, "JP-5");
  assert.ok(!log.some(([, k]) => ["oauth", "gpt"].includes(k)));
});
test("current recovery, cancellation, stale revisions, binding drift and lost observations veto switches", async () => {
  for (const mode of [
    "recover",
    "cancel",
    "revision",
    "binding",
    "gap",
    "changed",
    "trace",
  ]) {
    const f = fixture();
    await f.sample("oauth");
    await f.sample("oauth");
    let count = 0;
    if (mode === "revision") f.state.revisions[f.rows[0].id] = "other";
    if (mode === "binding") f.state.bindingId = "new";
    const res = await f.sample(
      (name, k) => {
        if (mode === "cancel" && name === "JP-2") f.cancel();
        if (mode === "trace") throw Error("trace");
        if (name === "JP-1" && k === "oauth")
          return ++count === 2 && mode === "recover" ? ok : timeout;
        return ok;
      },
      mode === "gap"
        ? { now: Date.now() + interval * 20 }
        : mode === "changed"
          ? { api: async () => ({ proxies: { [group]: { now: "JP-2" } } }) }
          : {},
    );
    assert.equal(res, undefined, mode);
  }
});

test("watch wakes for health alone, resets on pause and commits once with a checked target", async (t) => {
  const fs = require("node:fs"),
    path = require("node:path"),
    party = require("../src/party");
  const home = fs.mkdtempSync(
    path.join(require("node:os").tmpdir(), "health-watch-"),
  );
  t.after(() => fs.rmSync(home, { recursive: true, force: true }));
  const opts = party.paths(home, home),
    { ps, snap, state } = fixture();
  const input = new (require("node:events").EventEmitter)(),
    sent = [];
  fs.writeFileSync(opts.db, JSON.stringify(state));
  const off = { mode: "off", since: Date.now() };
  fs.writeFileSync(
    path.join(home, "schedule.json"),
    JSON.stringify({ full: off, top: off, check: off }),
  );
  t.mock.method(require("node:readline"), "createInterface", () => input);
  let observe,
    revision = 1;
  t.mock.method(
    require("../src/meter_ipc"),
    "connectMeter",
    (_o, _send, fn) => {
      observe = fn;
      return { meter: {} };
    },
  );
  const snapshots = t.mock.method(party, "snapshot", () => {
    const version = revision;
    return {
      ...snap,
      guard() {
        if (revision !== version) throw Error("changed");
      },
    };
  });
  t.mock.method(party, "controller", () => async () => ({ proxies: ps }));
  t.mock.method(party, "verify", async () => ps);
  const commit = t.mock.method(
    party,
    "commit",
    async (_o, _s, next, _api, _syntax, guard) => {
      await guard.beforeSwitch();
      assert.equal(guard.switchTo, "JP-2");
      assert.equal(next.antigravitySwitch.timeouts, 3);
    },
  );
  const probe = t.mock.fn(async (_o, rows, act) =>
    act(rows, async (row, k) =>
      row.p.name === "JP-1" && k === "model" ? timeout : ok,
    ),
  );
  t.mock.method(require("../src/antigravity"), "monitor", () => {
    const worker = monitor();
    return { ...worker, check: (ctx) => worker.check({ ...ctx, test: probe }) };
  });
  const { run } = require("../src/engine");
  t.mock.timers.enable({ apis: ["Date", "setTimeout"], now: Date.now() });
  async function step(ms = interval) {
    t.mock.timers.tick(ms);
    await new Promise((r) => setImmediate(r));
  }
  await run(opts, "watch", (s) => sent.push(s));
  await step(120000);
  assert.equal(probe.mock.callCount(), 0);
  observe({ chains: ["JP-1", group], metadata: { host: "gemini.google.com" } });
  await step(180000);
  await step();
  assert.equal(snapshots.mock.callCount(), 1);
  input.emit("line", "pause");
  await step();
  assert.equal(probe.mock.callCount(), 2);
  input.emit("line", "resume");
  await new Promise((r) => setImmediate(r));
  await step(1800000);
  assert.equal(commit.mock.callCount(), 0);
  await step();
  await step();
  assert.equal(commit.mock.callCount(), 1);
  assert.equal(sent.at(-1).gemini, "JP-2");
  assert.equal(sent.at(-1).ai, "JP-2");
  assert.equal(sent.at(-1).busy, false);
  assert.equal(snapshots.mock.callCount(), 3); // 启动、恢复、切换前重读
  revision++;
  await step(1800000);
  assert.equal(snapshots.mock.callCount(), 4);
  // 第二次超时后，在第三轮仍等待响应时关闭。迟到的结果不能切换出口。
  await step();
  const pending = Promise.withResolvers();
  probe.mock.mockImplementationOnce(async (_opts, rows, act) => {
    await pending.promise;
    return act(rows, async (row, k) =>
      row.p.name === "JP-1" && k === "model" ? timeout : ok,
    );
  });
  await step();
  assert.equal(sent.at(-1).busy, true);
  const before = probe.mock.callCount();
  input.emit(
    "line",
    JSON.stringify({
      cmd: "schedule",
      action: "save",
      key: "health",
      rule: { mode: "off" },
    }),
  );
  pending.resolve();
  await step(0);
  assert.equal(commit.mock.callCount(), 1);
  await step(3600000);
  assert.equal(probe.mock.callCount(), before);
  assert.equal(snapshots.mock.callCount(), 4);
});
