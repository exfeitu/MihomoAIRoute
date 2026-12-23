const fs = require("node:fs"),
  path = require("node:path");
const readline = require("node:readline");
const { jobs, merge, safeLabel } = require("./plan");
const {
  paths,
  init,
  snapshot,
  json,
  controller,
  commit,
  rollback,
} = require("./party");
const { scan } = require("./probe");
const errors = {
  inactive: "未选中绑定订阅，监测暂停",
  unbound: "请先导入并全局启用生成的覆写，或检查覆写是否已被修改",
  sync: "等待客户端加载绑定配置及规则模式",
  changed: "配置在检测期间发生变化，结果已丢弃",
  offline: "探测全部失败，保留上次结果",
  group: "需要指定订阅中独有的业务组名",
  inventory: "缺少可识别的内联节点，或节点数超限",
  syntax: "内核拒绝新配置，未应用",
  pipe: "未找到唯一可用的 Clash Party 控制管道",
  trace: "未确认隔离链路，未应用",
  isolation: "隔离内核未就绪，请检查路径和端口",
  recover: "恢复尚未完成，请核对 pending.json 和本地备份",
  rollback: "应用失败，已还原上次配置",
  setup: "请检查内核路径和当前订阅",
  exists: "已有绑定，未覆盖",
  cancelled: "检测已停止",
  mode: "请使用规则模式",
  verify: "运行配置与预期不符",
  unexpected: "候选名单与本机策略不一致，未应用",
};
const localTime = (stamp) =>
  stamp ? new Date(stamp).toLocaleString("sv-SE") : "—";
function view(state, rows) {
  const data = new Map((state.results || []).map((x) => [x.id, x]));
  const record = state.records.find(
    (r) => r.groups.join("\n") === state.groups.join("\n"),
  );
  return {
    profile: safeLabel(state.groups[0]),
    updated: localTime(state.updated),
    history: state.history || [],
    rows: rows
      .map((r) => {
        const x = data.get(r.id),
          rank = (record?.priority.indexOf(r.id) ?? -1) + 1;
        return {
          rank,
          name: safeLabel(r.p.name),
          loc: x?.loc || "—",
          ai: x?.ai || false,
          ms: x?.latency || 0,
          score: x?.score || 0,
          result: x?.reason || "待测",
          rounds: x?.rounds.join(" / ") || "—",
        };
      })
      .sort(
        (a, b) =>
          (a.rank || 999) - (b.rank || 999) ||
          Number(b.ai) - Number(a.ai) ||
          (a.ms || 99999) - (b.ms || 99999),
      ),
  };
}
async function run(opts, command, send) {
  let busy = false,
    closing = false,
    paused = false,
    backoff = 0,
    display = {};
  const emit = (message, extra = {}) =>
    send({ ...display, busy, paused, message, ...extra });
  async function tick(manual = "") {
    if (busy || closing || (paused && !manual)) return;
    if (!manual && Date.now() < backoff) return;
    busy = true;
    try {
      if (!fs.existsSync(opts.db)) throw Error("setup");
      const api = controller();
      if (fs.existsSync(opts.pending)) await rollback(opts, api);
      const state = json(opts.db);
      const snap = snapshot(opts, state);
      const ps = (await api("/proxies")).proxies;
      const current = (name) => safeLabel(ps[name]?.now || "—");
      display = {
        ...view(state, snap.rows),
        gemini: current("Gemini·自动切换"),
        ai: current("AI·避开港澳台"),
      };
      const job = manual === "check" ? null : jobs(snap.rows, state, manual);
      if (!job) {
        busy = false;
        emit("正在监测 · 每分钟检查订阅变化");
        return;
      }
      const label = {
        full: "全量检测",
        top: "优先节点复测",
        delta: "增量检测",
      }[job.kind];
      emit(label, { total: job.rows.length, done: 0 });
      const results = await scan(
        { ...opts, core: state.core },
        job.rows,
        (done, total) => emit(label, { done, total }),
        () => closing || paused,
      );
      if (closing || paused) throw Error("cancelled");
      const next = merge(snap.rows, state, job, results);
      const entry = {
        time: localTime(next.updated),
        kind: label,
        count: job.rows.length,
        ai: next.results.filter((r) => r.ai).length,
        gemini: next.results.filter((r) => r.score).length,
      };
      next.history = [entry, ...(state.history || [])].slice(0, 60);
      emit("正在核验配置");
      await commit(opts, snap, next, api);
      display = view(next, snap.rows);
      busy = false;
      backoff = 0;
      emit("已更新 · " + label);
      if (command === "watch") setTimeout(() => tick(), 1500);
    } catch (e) {
      busy = false;
      const key = e.message;
      if (["inactive", "unbound", "setup", "sync", "pipe"].includes(key))
        display = {};
      backoff =
        Date.now() +
        (["offline", "isolation", "trace", "syntax", "rollback"].includes(key)
          ? 30
          : 1) *
          60000;
      emit(errors[key] || "检查失败，请检查配置和内核状态");
      if (command !== "watch") process.exitCode = 1;
    } finally {
      busy = false;
      if (closing) process.exit();
    }
  }
  if (command !== "watch") return tick(command);
  const input = readline.createInterface({ input: process.stdin });
  input.on("line", (cmd) => {
    if (cmd === "quit") {
      closing = true;
      if (!busy) process.exit();
      return;
    }
    if (cmd === "pause") {
      paused = true;
      emit("已暂停 · 当前检测结束后丢弃未应用结果");
      return;
    }
    if (cmd === "resume") {
      paused = false;
      backoff = 0;
      tick();
      return;
    }
    if (!paused && ["top", "full"].includes(cmd)) tick(cmd);
  });
  input.on("close", () => {
    closing = true;
    if (!busy) process.exit();
  });
  setInterval(() => tick(), 60000);
  await tick();
}
async function cli() {
  const [command, core, group] = process.argv.slice(2);
  if (
    process.platform !== "win32" ||
    !["watch", "full", "top", "init", "check"].includes(command)
  )
    throw Error("setup");
  const home = path.join(process.env.LOCALAPPDATA, "MihomoAIRoute");
  const opts = paths(home, path.join(process.env.APPDATA, "mihomo-party"));
  fs.mkdirSync(home, { recursive: true });
  const lock = path.join(home, "running.lock");
  if (fs.existsSync(lock)) {
    const pid = Number(fs.readFileSync(lock, "utf8"));
    let alive = true;
    try {
      process.kill(pid, 0);
    } catch (e) {
      if (e.code === "ESRCH") alive = false;
    }
    if (alive) throw Error("exists");
    fs.unlinkSync(lock);
  }
  fs.writeFileSync(lock, String(process.pid), { flag: "wx" });
  process.on("exit", () => fs.rmSync(lock, { force: true }));
  if (command === "init") {
    init(opts, core, group);
    console.log("已生成 %LOCALAPPDATA%\\MihomoAIRoute\\MihomoAIRoute.js");
    return;
  }
  await run(opts, command, (status) => console.log(JSON.stringify(status)));
}
if (require.main === module)
  cli().catch((e) => {
    console.log(JSON.stringify({ message: errors[e.message] || "初始化失败" }));
    process.exitCode = 1;
  });
module.exports = { run, view };
