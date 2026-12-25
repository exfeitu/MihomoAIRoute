const fs = require("node:fs"),
  path = require("node:path");
const readline = require("node:readline");
const { jobs, merge, safeLabel } = require("./plan");
const {
  paths,
  detect,
  init,
  snapshot,
  json,
  controller,
  commit,
  rollback,
} = require("./party");
const { scan } = require("./probe");
const { ScheduleBook, keys } = require("./schedule");
const { TrafficMeter } = require("./meter");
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
  let book,
    timer,
    refresh = true;
  const idle = () => {
    if (command !== "watch") return "检查完成";
    if (!book) return "监测计划读取失败，请检查 schedule.json";
    const time = book.next();
    if (!Number.isFinite(time)) return "正在监测 · 仅手动执行";
    const task = keys.find((key) => book.rules[key].nextAt === time);
    const label = { full: "全量检测", top: "优先复测", check: "订阅检查" };
    return "正在监测 · 下次" + label[task] + " " + localTime(time).slice(5, 16);
  };
  function arm() {
    clearTimeout(timer);
    if (!book || closing || paused || busy) return;
    const at = Math.max(backoff, refresh ? 0 : book.next());
    if (Number.isFinite(at)) {
      // Wake after sleep/clock changes without opening the subscription on idle ticks.
      timer = setTimeout(
        () => tick(),
        Math.max(0, Math.min(at - Date.now(), 60000)),
      );
    }
  }
  const emit = (message, extra = {}) =>
    send({ ...display, busy, paused, message, ...extra });
  async function tick(manual = "") {
    if (busy || closing || (paused && !manual)) return;
    if (
      !manual &&
      (Date.now() < backoff ||
        (!refresh && (!book || book.next() > Date.now())))
    ) {
      arm();
      return;
    }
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
      let task =
        manual === "check" ? null : manual === "delta" ? "check" : manual;
      if (!manual && book) {
        task = book.take();
        if (refresh && !state.full && book.rules.full.mode !== "off")
          task = "full";
      }
      refresh = false;
      backoff = 0;
      const job = jobs(snap.rows, state, task);
      if (!job) {
        busy = false;
        emit(
          manual && task === "check"
            ? "正在监测 · 订阅无变化"
            : manual && task === "top"
              ? "正在监测 · 暂无优先节点"
              : idle(),
        );
        return;
      }
      const label = {
        full: "全量检测",
        top: "优先节点复测",
        delta: "增量检测",
      }[job.kind];
      emit(label, { total: job.rows.length, done: 0 });
      const results =
        job.rows.length === 0
          ? []
          : await scan(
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
      if (command === "watch") {
        refresh = true;
        backoff = Date.now() + 1500;
      }
    } catch (e) {
      busy = false;
      const key = e.message;
      if (["inactive", "unbound", "setup", "sync", "pipe"].includes(key))
        display = {};
      // Retry unavailable prerequisites. A completed attempt already consumed its slot.
      backoff =
        refresh || (book && book.next() <= Date.now()) ? Date.now() + 60000 : 0;
      emit(errors[key] || "检查失败，请检查配置和内核状态");
      if (command !== "watch") process.exitCode = 1;
    } finally {
      busy = false;
      if (closing) process.exit();
      arm();
    }
  }
  if (command !== "watch") return tick(command);

  try {
    book = new ScheduleBook(
      opts.home,
      fs.existsSync(opts.db) && json(opts.db).full,
    );
  } catch {
    // Never overwrite unreadable preferences or run automatic probes on guessed settings.
    send({ message: idle() });
  }

  // Port-to-process resolver via parent WinForms host over stdio IPC
  let nextPortReq = 1;
  const portWaiters = new Map();
  const resolvePorts = (payload) =>
    new Promise((resolve) => {
      const reqId = nextPortReq++;
      const timer = setTimeout(() => {
        portWaiters.delete(reqId);
        resolve(null);
      }, 250);
      portWaiters.set(reqId, (res) => {
        clearTimeout(timer);
        resolve(res);
      });
      send({
        type: "resolve_ports",
        reqId,
        tcp: payload.tcp,
        udp: payload.udp,
      });
    });

  const meter = new TrafficMeter({
    home: opts.home,
    party: opts.party,
    emit: send,
    resolvePorts,
  });
  meter.start();

  const shutdown = () => {
    closing = true;
    clearTimeout(timer);
    meter.stop();
    if (!busy) process.exit();
  };

  const input = readline.createInterface({ input: process.stdin });
  input.on("line", (line) => {
    const cmd = line.trim();
    if (!cmd) return;
    if (cmd.startsWith("{")) {
      try {
        const msg = JSON.parse(cmd);
        if (msg.cmd === "ports_resolved" && portWaiters.has(msg.reqId)) {
          const fn = portWaiters.get(msg.reqId);
          portWaiters.delete(msg.reqId);
          fn(msg);
          return;
        }
        if (msg.cmd === "schedule") {
          const reply = { type: "schedule", reqId: msg.reqId };
          try {
            if (!book) throw Error("无法读取计划，请检查 data/schedule.json。");
            if (msg.action === "run") {
              if (!keys.includes(msg.key) || busy || paused || closing)
                throw Error("当前正在检测或已暂停，请稍后再试。");
              if (!display.rows) throw Error("请先检查订阅绑定和内核状态。");
              tick(msg.key === "check" ? "delta" : msg.key);
            } else if (msg.action === "preview" || msg.action === "save") {
              const save = msg.action === "save";
              reply.times = book
                .configure(msg.key, msg.rule, save)
                .map(localTime);
              if (save) {
                arm();
                if (!busy && !paused && display.rows) emit(idle());
              }
            } else if (msg.action !== "get") throw Error("未知计划操作");
            reply.rules = book.rules;
          } catch (e) {
            reply.error = e.code
              ? "无法保存计划，请检查本地数据目录。"
              : e.message;
          }
          send(reply);
          return;
        }
        if (msg.cmd === "meter_query") {
          const data = meter.query(msg.params || {});
          send({ type: "meter_report", reqId: msg.reqId, data });
          return;
        }
        if (msg.cmd === "meter_export_csv") {
          try {
            const csv = meter.exportCsv(msg.params || {});
            fs.writeFileSync(msg.path, csv, "utf8");
            send({
              type: "meter_csv",
              reqId: msg.reqId,
              ok: true,
              path: msg.path,
            });
          } catch (err) {
            send({
              type: "meter_csv",
              reqId: msg.reqId,
              ok: false,
              error: err.message,
            });
          }
          return;
        }
        if (msg.cmd === "meter_settings_get") {
          send({
            type: "meter_settings",
            reqId: msg.reqId,
            settings: meter.settings,
          });
          return;
        }
        if (msg.cmd === "meter_settings_set") {
          const saved = meter.updateSettings(msg.settings || {});
          send({ type: "meter_settings", reqId: msg.reqId, settings: saved });
          return;
        }
        if (msg.cmd === "route_recheck") {
          refresh = true;
          backoff = 0;
          tick();
          return;
        }
      } catch {}
      return;
    }
    if (cmd === "quit") {
      shutdown();
      return;
    }
    if (cmd === "pause") {
      paused = true;
      clearTimeout(timer);
      emit("已暂停 · 当前检测结束后丢弃未应用结果");
      return;
    }
    if (cmd === "resume") {
      paused = false;
      refresh = true;
      backoff = 0;
      tick();
      return;
    }
    if (cmd === "meter_pause") {
      meter.pause();
      return;
    }
    if (cmd === "meter_resume") {
      meter.resume();
      return;
    }
    if (!paused && ["top", "full"].includes(cmd)) tick(cmd);
  });
  input.on("close", shutdown);
  await tick(book ? "" : "check");
}
async function cli() {
  const [command, core, group] = process.argv.slice(2);
  if (
    process.platform !== "win32" ||
    !["watch", "full", "top", "init", "reinit", "check", "detect"].includes(
      command,
    )
  )
    throw Error("setup");
  const home =
    process.env.MIHOMO_AI_ROUTE_HOME ||
    path.join(path.dirname(path.resolve(process.argv[1])), "data");
  const opts = paths(home, path.join(process.env.APPDATA, "mihomo-party"));
  if (command === "detect") {
    console.log(JSON.stringify(detect(opts)));
    return;
  }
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
  if (command === "init" || command === "reinit") {
    init(opts, core, group, command === "reinit");
    console.log("已生成 " + path.join(home, "MihomoAIRoute.js"));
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
