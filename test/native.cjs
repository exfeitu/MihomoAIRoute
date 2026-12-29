// 在临时目录中用同一份账本驱动 JS 参考实现和实际 Rust EXE。
// 从不把真实 data 交给 watch，不访问外部控制管道。可传入离线 SQLite 备份。
const fs = require("node:fs"),
  os = require("node:os"),
  path = require("node:path");
const { spawnSync } = require("node:child_process"),
  assert = require("node:assert/strict");
const root = fs.mkdtempSync(path.join(os.tmpdir(), "route-test-"));
const backup = process.argv[2];
if (!backup)
  require("../src/meter_db").openDb(path.join(root, "empty.sqlite")).close();
const end = Math.floor(Date.now() / 1000) + 60;
const params = { fromSec: end - 90 * 86400, toSec: end, withTrendDetail: true };
const commands = [
  { cmd: "meter_settings_get" },
  { cmd: "meter_settings_set", settings: { sampleIntervalMs: 2000 } },
  {
    cmd: "schedule",
    action: "preview",
    key: "top",
    rule: { mode: "cron", value: "12 17 * * *" },
  },
  ...["app", "host", "node", "grp", "sub"].map((dim) => ({
    cmd: "meter_query",
    params: { ...params, dim },
  })),
  { cmd: "meter_export_csv", params },
];
function run(native) {
  const home = path.join(root, native ? "rust" : "reference");
  fs.mkdirSync(home);
  if (!backup)
    fs.copyFileSync(
      path.join(root, "empty.sqlite"),
      path.join(home, "meter.sqlite"),
    );
  if (backup)
    for (const f of ["meter.sqlite", "meter_settings.json"])
      fs.copyFileSync(path.join(backup, f), path.join(home, f));
  const csv = path.join(home, "report.csv");
  const input = commands
    .map((q, reqId) => JSON.stringify({ ...q, reqId, path: csv }))
    .concat("pause", "meter_pause", "quit", "")
    .join("\n");
  const p = spawnSync(
    native ? "dist/node.exe" : process.execPath,
    ["--no-warnings", native ? "engine.cjs" : "src/engine.js", "watch"],
    {
      input,
      encoding: "utf8",
      timeout: 60000,
      windowsHide: true,
      maxBuffer: 64 * 1024 * 1024,
      env: {
        ...process.env,
        USERNAME: "no-pipe-" + path.basename(root),
        MIHOMO_AI_ROUTE_HOME: home,
        LOCALAPPDATA: home,
        APPDATA: home,
        AIROUTE_RESTORE_METER_PAUSE: "1",
      },
    },
  );
  assert.equal(p.status, 0, "watch failed " + p.status + " " + p.error);
  assert(!fs.existsSync(path.join(home, "running.lock")));
  const lines = p.stdout
    .trim()
    .split(/\r?\n/)
    .map((x) => JSON.parse(x));
  const replies = lines.filter((x) => x.reqId != null);
  assert.equal(replies.length, commands.length);
  for (const rule of Object.values(replies[2].rules)) delete rule.since;
  assert(replies[2].times?.length, "cron preview " + replies[2].error);
  assert(replies.at(-1).ok);
  assert(lines.some((x) => x.paused && !x.type));
  console.log(
    native ? "Rust" : "Node",
    replies[3].data.summary.proxyTotal,
    "bytes",
  );
  delete replies.at(-1).path;
  return { replies, csv: fs.readFileSync(csv) };
}
try {
  const a = run(false),
    b = run(true);
  for (let i = 0; i < a.replies.length; i++) {
    if (!require("node:util").isDeepStrictEqual(a.replies[i], b.replies[i])) {
      const diff = Object.keys(a.replies[i].data || {}).filter(
        (k) =>
          !require("node:util").isDeepStrictEqual(
            a.replies[i].data[k],
            b.replies[i].data[k],
          ),
      );
      throw Error(
        "Mismatch at " + commands[i].cmd + " " + i + " " + diff.join(","),
      );
    }
  }
  assert(a.csv.equals(b.csv), "CSV mismatch");
  console.log(
    "Native parity passed: settings, cron, 5 reports, CSV, pause, shutdown",
  );
} finally {
  fs.rmSync(root, { recursive: true, force: true });
}
