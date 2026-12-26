const test = require("node:test");
const assert = require("node:assert/strict");
const { measure } = require("../src/probe");
const { merge, inventory, proposed, managed, jobs } = require("../src/plan");

function fixture() {
  const cfg = {
    proxies: [1, 2].map((n) => ({
      name: "JP-" + n,
      type: "socks5",
      server: "test.invalid",
      port: 8000 + n,
    })),
    "proxy-groups": [{ name: "Group", type: "select", proxies: ["JP-1"] }],
    rules: ["MATCH,Group"],
  };
  const rows = inventory(cfg),
    job = { rows, kind: "full" };
  const pass = rows.map((r) => ({
    id: r.id,
    ai: true,
    loc: "JP",
    score: 30,
    rounds: [30, 30, 30],
  }));
  const previous = merge(rows, { groups: ["Group"], records: [] }, job, pass);
  const targets = (s) =>
    proposed(cfg, s)["proxy-groups"].find((g) => g.name === managed[0]).proxies;
  return { rows, job, pass, previous, targets };
}

for (const stage of ["app", "login", "static", "geo"])
  test(
    "shared " + stage + " outage cannot replace approved nodes",
    async () => {
      const { rows, job, previous, targets } = fixture();
      const calls = [0, 0];
      const failed = await Promise.all(
        rows.map((r, i) =>
          measure(r, async (_, k) => {
            if (k === stage) {
              calls[i]++;
              return { ok: false, reason: "连接失败" };
            }
            return { ok: true, loc: "JP", ms: 1 };
          }),
        ),
      );
      assert.deepEqual(calls, [2, 2]);
      assert.throws(
        () => merge(rows, previous, job, failed),
        stage === "geo" ? /offline/ : /probeOutage/,
      );
      assert.deepEqual(targets(previous), ["JP-1", "JP-2"]);
    },
  );
test("first scan, endpoint replacement, removal and partial success cannot recycle stale exits", () => {
  const { rows, job, previous, pass, targets } = fixture();
  const failed = rows.map((r) => ({
    id: r.id,
    loc: "JP",
    ai: true,
    transient: "app",
    rounds: [],
  }));
  assert.deepEqual(
    targets(merge(rows, { groups: ["Group"], records: [] }, job, failed)),
    ["REJECT"],
  );
  assert.deepEqual(targets(merge(rows, previous, job, [failed[0], pass[1]])), [
    "JP-2",
  ]);
  const changed = rows.map((r) => ({ ...r, revision: "new" }));
  assert.deepEqual(
    targets(merge(changed, previous, { ...job, rows: changed }, failed)),
    ["REJECT"],
  );
  assert.deepEqual(
    targets(
      merge(
        rows.slice(0, 1),
        previous,
        { ...job, rows: rows.slice(0, 1) },
        failed.slice(0, 1),
      ),
    ),
    ["REJECT"],
  );
  assert.equal(jobs(rows, previous, "check"), null);
});
test("explicit region and challenge failures are definitive, not outages", async () => {
  const { rows, job, previous, targets } = fixture();
  for (const reason of ["地区限制", "流量验证", "跳转异常"]) {
    let attempts = 0;
    const failed = await Promise.all(
      rows.map((r) =>
        measure(r, async (_, k) => {
          if (k === "app") {
            attempts++;
            return { ok: false, reason };
          }
          return { ok: true, ms: 1, loc: "JP" };
        }),
      ),
    );
    assert.equal(attempts, 2);
    assert.deepEqual(targets(merge(rows, previous, job, failed)), ["REJECT"]);
  }
});
test("one transient error still requires three completed rounds", async () => {
  const { rows } = fixture();
  let attempts = 0;
  const r = await measure(rows[0], async (_, k) =>
    k === "app" && attempts++ === 0
      ? { ok: false }
      : { ok: true, ms: 5, loc: "JP" },
  );
  assert.equal(r.rounds.length, 3);
  assert.equal(r.score, 15);
  assert.equal(attempts, 4);
  assert.equal(r.transient, undefined);
});
