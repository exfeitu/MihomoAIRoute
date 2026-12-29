const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const os = require("node:os");
const { setImmediate: settle } = require("node:timers/promises");
const { SamplingPace } = require("../src/meter_sampling");
const { loadSettings, sanitizeSettings } = require("../src/meter_alerts");
const source = require("../src/meter_source");
const { connectMeter } = require("../src/meter_ipc");

test("旧设置默认自适应，固定档只接受 0.5 至 5 秒的半秒步长", () => {
  for (const ms of [undefined, null, -1, 50, 750, 5500, "1000", Infinity]) {
    assert.equal(
      sanitizeSettings({ sampleIntervalMs: ms }).sampleIntervalMs,
      0,
    );
  }
  for (let ms = 0; ms <= 5000; ms += 500) {
    assert.equal(
      sanitizeSettings({ sampleIntervalMs: ms }).sampleIntervalMs,
      ms,
    );
  }
});

test("降频按持续时间判断，前台与固定间隔优先，活跃、计数器重置和休眠解除慢档", () => {
  const pace = new SamplingPace();
  for (let t = 1; t <= 30; t++) {
    pace.observe(t, 1, 4096);
    assert.equal(pace.delay(0), t < 30 ? 1000 : 3000);
  }
  for (let t = 33; t <= 90; t += 3) {
    pace.observe(t, 3, 0);
    assert.equal(pace.delay(0), t < 90 ? 3000 : 5000);
  }
  pace.viewing = true;
  assert.equal(pace.delay(0), 500);
  assert.equal(pace.delay(2500), 2500);
  pace.viewing = false;
  pace.observe(95, 5, 1);
  assert.equal(pace.delay(0), 3000);
  pace.observe(98, 3, 3 * 4096 + 1);
  assert.equal(pace.delay(0), 1000);
  for (const [elapsed, bytes] of [
    [16, 0],
    [1, null],
    [-2, 0],
  ]) {
    for (let t = 100; t <= 160; t++) pace.observe(t, 1, 0);
    assert.equal(pace.delay(0), 5000);
    pace.observe(160 + elapsed, elapsed, bytes);
    assert.equal(pace.delay(0), 1000);
  }
});

// 运行真实 IPC、调度和临时 SQLite，只替换时间与内核快照，避免读取本机连接。
function fixture(t) {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), "route-sampling-"));
  t.mock.timers.enable({ apis: ["Date", "setTimeout"], now: 1750000000000 });
  const snapshots = { downloadTotal: 0, uploadTotal: 0, connections: [] };
  const calls = [];
  t.mock.method(source, "findMihomoPipe", () => "mock");
  const fetch = t.mock.method(source, "fetchConnections", async () => {
    calls.push(Date.now());
    return snapshots;
  });
  const { meter, handle } = connectMeter(
    { home, party: home, legacyPath: path.join(home, "none") },
    () => {},
  );
  t.after(() => {
    meter.stop();
    fs.rmSync(home, { recursive: true, force: true });
  });
  return {
    calls,
    snapshots,
    meter,
    fetch,
    view: (active) => handle({ cmd: "meter_view", active }),
    set: (sampleIntervalMs) =>
      handle({ cmd: "meter_settings_set", settings: { sampleIntervalMs } }),
    tick: async (ms) => {
      t.mock.timers.tick(ms);
      await settle();
    },
  };
}

test("空闲时确实减少读取，切到前台、保存固定档和恢复自适应无需重启", async (t) => {
  const { calls, meter, snapshots, view, set, tick } = fixture(t);
  await tick(50);
  for (let i = 0; i < 30; i++) await tick(1000);
  for (let i = 0; i < 10; i++) await tick(3000);
  assert.equal(calls.length, 41);
  await tick(4999);
  assert.equal(calls.length, 41);
  // 只存在于两次采样之间的短连接应能唤醒快档，并归入未归属。
  snapshots.downloadTotal = 50000;
  await tick(1);
  await tick(999);
  assert.equal(calls.length, 42);
  await tick(1);
  assert.equal(calls.length, 43);
  view(true);
  await tick(500);
  assert.equal(calls.length, 44);
  set(5000);
  assert.equal(loadSettings(meter.settingsPath).sampleIntervalMs, 5000);
  view(false);
  view(true);
  await tick(4999);
  assert.equal(calls.length, 44);
  await tick(1);
  await tick(5000);
  assert.equal(calls.length, 46);
  set(0);
  await tick(500);
  assert.equal(calls.length, 47);
  assert.equal(loadSettings(meter.settingsPath).sampleIntervalMs, 0);
  meter.flush();
  assert.equal(
    meter.db.prepare("SELECT SUM(seconds) AS n FROM coverage").get().n,
    77,
  );
  assert.equal(
    meter.db
      .prepare("SELECT SUM(d) AS n FROM usage WHERE kind='unassigned'")
      .get().n,
    50000,
  );
});

test("暂停后到达的端口查询结果不会触发旧一轮提醒", async (t) => {
  const { meter, tick } = fixture(t);
  meter.updateSettings({ alertsEnabled: true });
  const record = t.mock.method(meter.alerts, "recordDelta");
  let finish;
  t.mock.method(meter.counter, "sample", async (snap, sub, now, opts) => {
    await new Promise((resolve) => {
      finish = resolve;
    });
    opts.onDelta("app", 10, 10, now * 1000);
    return 20;
  });
  await tick(50);
  meter.pause();
  finish();
  await tick(0);
  assert.equal(record.mock.callCount(), 0);
  assert.equal(meter.state, "paused");
});

test("慢读取、暂停恢复、断线重试均不会并发采样或接收过期快照", async (t) => {
  const { meter, fetch, view, set, tick } = fixture(t);
  await tick(50);
  let finish;
  fetch.mock.mockImplementationOnce(
    () =>
      new Promise((resolve) => {
        finish = resolve;
      }),
  );
  await tick(1000);
  view(true);
  set(500);
  meter.pause();
  meter.resume();
  await tick(1500);
  assert.equal(fetch.mock.callCount(), 2);
  finish({ downloadTotal: 900, uploadTotal: 0 });
  await tick(0);
  assert.equal(meter.counter.total, null);
  await tick(50);
  assert.equal(meter.state, "running");
  assert.equal(fetch.mock.callCount(), 3);
  fetch.mock.mockImplementationOnce(async () => {
    throw Error("pipe closed");
  });
  await tick(500);
  assert.equal(meter.state, "waiting");
  await tick(2999);
  assert.equal(fetch.mock.callCount(), 4);
  await tick(1);
  assert.equal(meter.state, "running");
  meter.pause();
  set(1000);
  await tick(6000);
  assert.equal(fetch.mock.callCount(), 5);
  meter.resume();
  await tick(50);
  await tick(1000);
  assert.equal(fetch.mock.callCount(), 7);
});
