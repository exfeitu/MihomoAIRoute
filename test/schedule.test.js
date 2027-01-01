const test = require("node:test");
const assert = require("node:assert/strict");
const path = require("node:path");
const os = require("node:os");
const fs = require("node:fs");
const { ScheduleBook, normalize, upcoming, keys } = require("../src/schedule");

function temp(t) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "route-clock-"));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  return dir;
}
const at = (day, hour, minute = 0) => +new Date(2026, 11, day, hour, minute);

test("daily defaults are independent, even after a full scan; no repeated checks", (t) => {
  const book = new ScheduleBook(temp(t), at(24, 3), at(24, 22));
  assert.equal(book.next(), at(25, 3));
  assert.equal(book.take(at(25, 3)), "full");
  assert.equal(book.take(at(25, 8, 59)), undefined);
  assert.equal(book.take(at(25, 9)), "check");
  assert.equal(book.take(at(25, 9, 1)), undefined);
  assert.equal(book.take(at(25, 15)), "top");
  assert.equal(book.take(at(25, 21)), undefined);
  assert.equal(book.next(), at(26, 3));
});

test("sleep/restart coalesces missed scans and persists a no-change subscription check", (t) => {
  const dir = temp(t);
  const book = new ScheduleBook(dir, at(22, 3), at(22, 4));
  assert.equal(book.take(at(25, 16)), "full");
  const resumed = new ScheduleBook(dir, at(22, 3), at(25, 17));
  assert.equal(resumed.take(at(25, 17)), undefined);
  assert.equal(resumed.take(at(26, 4)), "full");
  assert.equal(resumed.take(at(26, 9)), "check");
  assert.equal(new ScheduleBook(dir).next(), at(26, 15));
});

test("Cron preview is read-only; real save persists and only changes one timer", (t) => {
  const dir = temp(t),
    book = new ScheduleBook(dir, null, at(25, 1));
  const original = fs.readFileSync(book.file, "utf8");
  const cron = { mode: "cron", value: "  0 9  * * 1-5 " };
  const times = book.configure("check", cron, false, at(25, 10));
  assert.deepEqual(times, [at(28, 9), at(29, 9), at(30, 9)]);
  assert.equal(fs.readFileSync(book.file, "utf8"), original);
  book.configure("check", cron, true, at(25, 10));
  const loaded = new ScheduleBook(dir);
  assert.equal(loaded.rules.check.nextAt, at(28, 9));
  assert.equal(loaded.rules.top.nextAt, at(25, 15));
  assert.deepEqual(
    upcoming(
      normalize({ mode: "cron", value: "*/15 9,12 * * *" }),
      at(25, 9, 44),
      3,
    ),
    [at(25, 9, 45), at(25, 12), at(25, 12, 15)],
  );
});

test("disabled plans and fractional interval progress survive restart, preview and missed runs", (t) => {
  const dir = temp(t),
    book = new ScheduleBook(dir, null, at(24, 2));
  for (const key of keys) book.configure(key, { mode: "off" }, true, at(24, 2));
  assert.equal(book.next(), Infinity);
  assert.equal(book.take(at(27, 4)), undefined);
  const rule = { mode: "interval", value: "2", unit: "hours" };
  book.configure("top", rule, true, at(27, 4));
  const loaded = new ScheduleBook(dir);
  assert.equal(loaded.configure("top", rule, false, at(27, 5))[0], at(27, 6));
  assert.equal(loaded.take(at(27, 9, 12)), "top");
  assert.equal(loaded.next(), at(27, 10));
  assert.equal(new ScheduleBook(dir).next(), at(27, 10));
});

test("invalid times, impossible dates and malformed rules never replace a working plan", (t) => {
  const book = new ScheduleBook(temp(t), null, at(25, 10));
  const original = fs.readFileSync(book.file, "utf8");
  for (const input of [
    { mode: "daily", value: "24:00" },
    { mode: "daily", value: "13:60" },
    { mode: "interval", value: "0", unit: "hours" },
    { mode: "interval", value: "366", unit: "days" },
    ...[
      "0 9 * *",
      "* * * * * *",
      "0 0 31 2 *",
      "*/0 * * * *",
      "60 9 * * *",
      "0 25 * * 1-5",
    ].map((value) => ({ mode: "cron", value })),
  ])
    assert.throws(() => book.configure("full", input, true));
  assert.equal(fs.readFileSync(book.file, "utf8"), original);
  assert.equal(book.rules.full.nextAt, at(26, 3));
});

test("watch skips idle snapshots and responds immediately to IPC edits without real probes", async (t) => {
  const input = new (require("node:events").EventEmitter)();
  const party = require("../src/party");
  const dir = temp(t);
  const opts = party.paths(dir, dir);
  const rows = [
    { id: "a", p: { name: "Tokyo" } },
    { id: "b", p: { name: "Osaka" } },
  ];
  const results = [
    { id: "a", score: 50, ai: true, rounds: [40, 50, 60], loc: "JP" },
    { id: "b", loc: "JP", rounds: [] },
  ];
  fs.writeFileSync(
    opts.db,
    JSON.stringify({
      groups: ["Test"],
      records: [],
      geminiRegions: [],
      results,
      full: at(25, 3),
    }),
  );
  const sent = [],
    scans = [];
  t.mock.method(require("node:readline"), "createInterface", () => input);
  t.mock.method(require("../src/meter"), "TrafficMeter", function () {
    return { start() {} };
  });
  t.mock.method(party, "controller", () => async () => ({ proxies: {} }));
  t.mock.method(party, "verify", async () => ({}));
  const snapshot = t.mock.method(party, "snapshot", () => ({ rows }));
  t.mock.method(party, "commit", async () => {});
  t.mock.method(require("../src/probe"), "scan", async (opts, batch) => {
    scans.push(batch.length);
    return results.slice(0, batch.length);
  });
  const health = t.mock.fn(async () => undefined);
  t.mock.method(require("../src/antigravity"), "monitor", () => ({
    check: health,
    failures: () => 0,
    reset() {},
  }));
  const { run } = require("../src/engine");
  t.mock.timers.enable({ apis: ["Date", "setTimeout"], now: at(25, 8, 58) });
  const advance = async (ms) => {
    t.mock.timers.tick(ms);
    await new Promise((resolve) => setImmediate(resolve));
  };
  const send = (action, key, rule) => {
    input.emit(
      "line",
      JSON.stringify({ cmd: "schedule", action, key, rule, reqId: 1 }),
    );
    return sent.filter((x) => x.type === "schedule").at(-1);
  };
  await run(opts, "watch", (s) => sent.push(s));
  send("save", "health", { mode: "interval", value: "120" });
  assert.equal(snapshot.mock.callCount(), 1);
  await advance(60000);
  assert.equal(snapshot.mock.callCount(), 1);
  assert.equal(health.mock.callCount(), 0);
  await advance(60000);
  assert.equal(snapshot.mock.callCount(), 2);
  assert.equal(health.mock.callCount(), 1);
  assert.deepEqual(scans, []);
  const rule = { mode: "cron", value: "1 9 * * *" };
  assert.equal(send("preview", "top", rule).times.length, 3);
  assert.equal(send("get").rules.top.mode, "daily");
  assert.equal(send("save", "top", rule).rules.top.nextAt, at(25, 9, 1));
  await advance(60000);
  assert.deepEqual(scans, [1]);
  await advance(1500);
  input.emit("line", "pause");
  assert.ok(send("run", "full").error);
  send("save", "full", { mode: "interval", unit: "minutes", value: "1" });
  await advance(60000);
  assert.deepEqual(scans, [1]);
  assert.equal(health.mock.callCount(), 1);
  input.emit("line", "resume");
  await advance(0);
  assert.deepEqual(scans, [1, 2]);
  await advance(1500);
  const before = send("get").rules.full.nextAt;
  assert.equal(send("run", "full").error, undefined);
  await advance(0);
  assert.deepEqual(scans, [1, 2, 2]);
  assert.equal(send("get").rules.full.nextAt, before);
});
