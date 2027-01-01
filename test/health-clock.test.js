const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const { HealthClock, healthRule } = require("../src/health-clock");
const {
  managed: [group],
} = require("../src/plan");
const { TrafficCounter } = require("../src/meter_counter");
const { ScheduleBook } = require("../src/schedule");

test("only new bytes on managed Gemini and Antigravity connections accelerate the clock", async () => {
  const clock = new HealthClock({ mode: "adaptive" }, 0);
  const counter = new TrafficCounter();
  let wakes = 0,
    sec = 0;
  const sample = async (
    download,
    host = "gemini.google.com",
    chain = group,
  ) => {
    const connection = {
      id: "a",
      chains: ["JP", chain],
      metadata: { host },
      download,
    };
    await counter.sample(
      { connections: [connection], downloadTotal: download },
      "test",
      ++sec,
      {
        onActivity: (c) => {
          if (clock.observe(c, sec * 1000)) wakes++;
        },
      },
    );
  };
  await sample(10);
  await sample(10);
  await sample(20, "gemini.google.com.example.org");
  await sample(30, "oauth2.googleapis.com", "DIRECT");
  await sample(40, "chatgpt.com");
  assert.equal(clock.next(5000), 1800000);
  await sample(50, "daily-cloudcode-pa.googleapis.com");
  await sample(60);
  assert.equal(wakes, 1);
  assert.equal(clock.next(7000), 300000);
  clock.last = 300000;
  assert.equal(clock.next(500000), 600000);
  assert.equal(clock.next(608000), 2100000);
});

test("adaptive confirmation is bounded and fixed or disabled modes ignore activity and retries", () => {
  const clock = new HealthClock({ mode: "adaptive" }, 100);
  for (const [n, ms] of [1800000, 30000, 30000, 300000, 300000].entries()) {
    clock.failures = n;
    assert.equal(clock.next(101), 100 + ms);
  }
  clock.failures = 0;
  assert.equal(clock.next(40), 1800040);
  for (const [rule, expected] of [
    [{ mode: "interval", value: "75" }, 75000],
    [{ mode: "off" }, Infinity],
  ]) {
    const fixed = new HealthClock(rule, 0);
    fixed.failures = 1;
    assert.equal(
      fixed.observe(
        { chains: [group], metadata: { host: "gemini.google.com" } },
        1,
      ),
      false,
    );
    assert.equal(fixed.next(1), expected);
  }
});

test("legacy schedules default to adaptive, persist independently and reject invalid changes", (t) => {
  const path = require("node:path");
  const dir = fs.mkdtempSync(
    path.join(require("node:os").tmpdir(), "health-rules-"),
  );
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  const off = { mode: "off", since: 1 };
  const original = { full: off, check: off, top: off };
  const file = path.join(dir, "schedule.json");
  fs.writeFileSync(file, JSON.stringify(original));
  const book = new ScheduleBook(dir);
  assert.equal(book.rules.health.mode, "adaptive");
  for (const value of ["", 0, 29, 86401, 1.5, "1e3", "30.1"])
    assert.throws(() =>
      book.configure("health", { mode: "interval", value }, true),
    );
  assert.throws(() => healthRule({ mode: "cron" }));
  assert.equal(fs.readFileSync(file, "utf8"), JSON.stringify(original));
  for (const rule of [
    { mode: "interval", value: "30" },
    { mode: "interval", value: "86400" },
    { mode: "off" },
    { mode: "adaptive" },
  ]) {
    book.configure("health", rule, true);
    const fresh = new ScheduleBook(dir);
    assert.deepEqual(fresh.rules.health, rule);
    assert.equal(fresh.next(), Infinity);
  }
});
