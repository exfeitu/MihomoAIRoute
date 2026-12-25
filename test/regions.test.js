const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const os = require("node:os");
const { EventEmitter } = require("node:events");
const party = require("../src/party");
const { merge } = require("../src/plan");

test("watch migrates US-first once and applies region changes without scheduling a probe", async (t) => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "route-order-"));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  const opts = party.paths(dir, dir);
  const input = new EventEmitter();
  const rows = ["US", "SG", "JP"].map((id) => ({
    id,
    revision: id,
    p: { name: id },
  }));
  const results = rows.map(({ id }, index) => ({
    id,
    loc: id,
    ai: true,
    rounds: [1, 2, 3],
    score: 30 - index * 10,
  }));
  const other = { groups: ["Other"], priority: ["earlier"] };
  const old = merge(
    rows,
    {
      groups: ["Test"],
      records: [other],
      geminiRegions: ["US"],
      history: [{ count: 3 }],
    },
    { rows, kind: "full" },
    results,
  );
  delete old.geminiRegions;
  const write = (state) => party.atomic(opts.db, JSON.stringify(state));
  const read = () => party.json(opts.db);
  write(old);
  const sent = [];
  t.mock.timers.enable({ apis: ["setTimeout"] });
  t.mock.method(require("node:readline"), "createInterface", () => input);
  t.mock.method(require("../src/meter"), "TrafficMeter", function () {
    return { start() {} };
  });
  t.mock.method(party, "controller", () => async () => ({ proxies: {} }));
  t.mock.method(party, "snapshot", () => ({ rows, guard() {} }));
  t.mock.method(party, "verify", async () => ({}));
  const commit = t.mock.method(party, "commit", async (opts, snap, state) =>
    write(state),
  );
  const scan = t.mock.method(require("../src/probe"), "scan", () =>
    assert.fail("unexpected probe"),
  );
  const { run } = require("../src/engine");
  await run(opts, "watch", (s) => sent.push(s));
  assert.deepEqual(read().records[1].priority, ["JP", "SG", "US"]);
  assert.deepEqual(read().geminiRegions, []);
  assert.equal(commit.mock.callCount(), 1);
  t.mock.timers.tick(1500);
  await new Promise((resolve) => setImmediate(resolve));
  assert.equal(commit.mock.callCount(), 1);

  let reqId = 0;
  async function save(regions) {
    input.emit(
      "line",
      JSON.stringify({ cmd: "gemini_regions", reqId: ++reqId, regions }),
    );
    await new Promise((resolve) => setImmediate(resolve));
    return sent.find((s) => s.type === "gemini_regions" && s.reqId === reqId);
  }
  assert.equal((await save(["IN"])).error, undefined);
  assert.equal(commit.mock.callCount(), 1);
  assert.deepEqual(read().geminiRegions, ["IN"]);
  assert.equal((await save(["SG", "US"])).error, undefined);
  const saved = read();
  assert.deepEqual(saved.records[1].priority, ["SG", "US", "JP"]);
  assert.deepEqual(saved.records[1].ai, old.records[1].ai);
  assert.deepEqual(saved.records[0], other);
  assert.deepEqual(saved.history, old.history);
  assert.equal(saved.updated, old.updated);
  assert.equal(saved.full, old.full);
  assert.equal(saved.top, old.top);
  assert.ok((await save(["JP", "JP"])).error);
  commit.mock.mockImplementation(async () => {
    throw Error("rollback");
  });
  assert.match((await save([])).error, /还原/);
  input.emit("line", "pause");
  assert.ok((await save([])).error);
  assert.deepEqual(read(), saved);
  assert.equal(scan.mock.callCount(), 0);
});
