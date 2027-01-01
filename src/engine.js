// Rust 内嵌的策略入口，同时可在 Node 下做回归测试。阅读时从 cli 开始。
const fs = require("node:fs"),
  path = require("node:path");
const readline = require("node:readline");
const { isDeepStrictEqual: eq } = require("node:util");
const { managed, jobs, merge, reorderGemini, safeLabel } = require("./plan");
const {
  atomic,
  paths,
  detect,
  conflict,
  init,
  snapshot,
  verify,
  json,
  controller,
  commit,
  rollback,
} = require("./party");
const { scan } = require("./probe");
const antigravity = require("./antigravity");
const { HealthClock } = require("./health-clock");
const { ScheduleBook, keys } = require("./schedule");
const { connectMeter } = require("./meter_ipc");
// 对外只传稳定的原因码与固定文案，不能把路径、节点或脚本内容带入 CLI。
const guidance = {
  setup: ["尚未生成绑定脚本", "在监测设置中选择内核与当前订阅，生成独立覆写。"],
  confirmation: [
    "发现已有 AI 策略组或覆写",
    "可保留原状。要启用精准分流，请确认生成独立脚本。",
  ],
  inactive: ["当前订阅与绑定不一致", "切回原订阅，或为当前订阅重新绑定。"],
  not_imported: [
    "尚未导入覆写",
    "导入 data 目录的 MihomoAIRoute.js，启用全局并重新应用。",
  ],
  global_disabled: [
    "覆写未启用全局",
    "在 Clash Party 中启用该脚本的全局开关并重新应用。",
  ],
  script_mismatch: [
    "覆写内容不匹配",
    "保留原覆写，检查脚本来源。需要迁移时生成独立脚本。",
  ],
  multiple_matches: [
    "多个全局覆写匹配",
    "只保留一份匹配脚本全局启用，再重新应用。",
  ],
  group_conflict: [
    "独立策略组名称冲突",
    "请检查同名策略组，保留原配置或解除冲突后重试。",
  ],
  legacy: [
    "旧版覆写等待迁移",
    "可保留原状。要启用精准分流，请确认生成独立脚本。",
  ],
  sync: [
    "运行配置尚未同步",
    "请使用规则模式，将独立覆写放在最后执行并重新应用。",
  ],
  verify: [
    "内核尚未应用精准规则",
    "检查覆写顺序和策略组冲突，重新应用后再检查。",
  ],
  mode: ["当前不是规则模式", "切换到规则模式并重新应用配置。"],
  pipe: [
    "未连接到唯一的内核",
    "检查 Clash Party 是否已运行，且只有一个控制管道。",
  ],
  changed: ["检测期间配置已变更", "本次结果未写入，将重新核对绑定。"],
};
const errors = {
  regions: "地区顺序无效，请勿重复选择",
  stale: "节点已变更，请先检查订阅变化或执行全量检测",
  inactive: "未选中绑定订阅，监测暂停",
  unbound: "请先导入并全局启用生成的覆写，或检查覆写是否已被修改",
  sync: "等待客户端加载绑定配置及规则模式",
  changed: "配置在检测期间发生变化，结果已丢弃",
  localExit:
    "无法确认当前 AI 策略组、实际链路和 TLS 连接，请检查绑定或稍后重试",
  probeOutage: "检测端点异常 · 本批未更新，保留已验证配置，请稍后复测",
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
// 展示顺位来自已保存的候选序列，界面排序不会反过来修改分流策略。
function view(state, rows) {
  const data = new Map((state.results || []).map((x) => [x.id, x]));
  const record = state.records.find(
    (r) => r.groups.join("\n") === state.groups.join("\n"),
  );
  return {
    bindingCode: "verified",
    gpt: state.gpt !== false,
    profile: safeLabel(state.groups[0]),
    geminiRegions: state.geminiRegions ?? [],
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
// watch 驻留并接收托盘指令，其他运行命令只调用一次 tick。
// send 由入口传入，测试可在内存中收集消息，无需启动 Windows 窗口。
async function run(opts, command, send) {
  const health = antigravity.monitor();
  let clock, cached;
  function restartHealth() {
    health.reset();
    cached = undefined;
    clock = book && new HealthClock(book.rules.health);
  }
  // 仅连通性检查可命中缓存。每轮复核所有输入的摘要和实际内核状态。
  // 缓存不包含可提交的 base，故障切换还必须重新获取完整快照。
  function readSnapshot(state, healthOnly) {
    if (healthOnly && cached) {
      try {
        cached.guard();
        return cached;
      } catch {
        // 文件已变，丢弃旧证据，仍按期核验新快照。
        cached = undefined;
        clock.failures = 0;
        health.reset();
      }
    }
    return snapshot(opts, state);
  }
  let busy = false,
    closing = false,
    paused = command === "watch" && process.env.AIROUTE_RESTORE_PAUSE === "1",
    backoff = 0,
    display = {};
  let book,
    timer,
    refresh = true;
  const idle = () => {
    if (command !== "watch") return "检查完成";
    if (!book) return "监测计划读取失败，请检查 schedule.json";
    const time = book.next();
    if (!Number.isFinite(time))
      return clock?.rule.mode === "off"
        ? "正在监测 · 仅手动执行"
        : "正在监测 · Antigravity 检测";
    const task = keys.find((key) => book.rules[key].nextAt === time);
    const label = { full: "全量检测", top: "优先复测", check: "订阅检查" };
    return "正在监测 · 下次" + label[task] + " " + localTime(time).slice(5, 16);
  };
  // 只保留一个唤醒计时器。refresh 表示要重新读状态，backoff 是最早允许重试的时间。
  function arm() {
    clearTimeout(timer);
    if (!book || closing || paused || busy) return;
    const at = Math.max(
      backoff,
      refresh ? 0 : Math.min(book.next(), clock.next()),
    );
    if (Number.isFinite(at)) {
      // 最多等一分钟就重新看时钟，应对休眠或校时；tick 会先判断是否真的到期。
      timer = setTimeout(
        () => tick(),
        Math.max(0, Math.min(at - Date.now(), 60000)),
      );
    }
  }
  const emit = (message, extra = {}) =>
    send({ ...display, busy, paused, message, ...extra });
  // 检测主线：读取快照 → 选节点 → 隔离探测 → 合并结果 → 核验并提交。
  async function tick(manual = "", regionRequest = null) {
    if (busy || closing || (paused && !manual)) return;
    if (
      !manual &&
      (Date.now() < backoff ||
        (!refresh &&
          (!book || (book.next() > Date.now() && clock.next() > Date.now()))))
    ) {
      arm();
      return;
    }
    busy = true;
    try {
      if (!fs.existsSync(opts.db))
        throw Error(conflict(opts) ? "confirmation" : "setup");
      if (fs.existsSync(opts.pending)) await rollback(opts, controller());
      const state = json(opts.db);
      const snap = readSnapshot(
        state,
        !manual && !refresh && book && book.next() > Date.now(),
      );
      const api = controller();
      const ps = await verify(snap.runtime, api, state.localOwned);
      if (clock && clock.rule.mode !== "off" && !paused) {
        const { guard, runtime, rows } = snap;
        cached = { guard, runtime, rows };
      }
      const current = (name) =>
        ps[name]?.now === "REJECT"
          ? "无合格节点 · 已阻止"
          : safeLabel(ps[name]?.now || "—");
      display = {
        ...view(state, snap.rows),
        gemini: current(managed[0]),
        ai: state.gpt !== false ? current(managed[0]) : "GPT 未接管",
      };
      // 兼容两种入口：命令行 check 只读状态，界面“检查订阅变化”传 delta，
      // 交给 jobs 时才叫 check。自动计划在绑定验证成功后才消费到期时间。
      let task = manual;
      if (manual === "check" || regionRequest) task = null;
      else if (manual === "delta") task = "check";
      if (!manual && book) {
        task = book.take();
        if (refresh && !state.full && book.rules.full.mode !== "off")
          task = "full";
      }
      refresh = false;
      backoff = 0;
      const job = jobs(snap.rows, state, task);
      // v0.7.2 的历史顺序可能固定美国优先。只在监测模式下用有效缓存迁移一次。
      // 如果订阅已经变化，等待下一轮检测更新成绩，不能用旧成绩直接覆盖配置。
      const migrate =
        !manual &&
        !job &&
        state.geminiRegions === undefined &&
        state.results?.length &&
        !jobs(snap.rows, state, "check");
      if (regionRequest || migrate) {
        const order = regionRequest ? regionRequest.regions : [];
        const next = reorderGemini(snap.rows, state, order);
        if (eq(state.records, next.records)) {
          // 尚未检测或候选顺序不变时只保存偏好，不重载内核。
          snap.guard();
          atomic(opts.db, JSON.stringify(next));
          display.geminiRegions = order;
        } else {
          emit("正在应用 Gemini 地区顺序");
          await commit(opts, snap, next, api);
          display = view(next, snap.rows);
          refresh = true;
          backoff = Date.now() + 1500;
        }
        busy = false;
        emit(regionRequest ? "已更新 · Gemini 地区顺序" : idle());
        if (regionRequest)
          send({ type: "gemini_regions", reqId: regionRequest.reqId });
        return;
      }
      if (!job) {
        if (!manual && book && Date.now() >= clock.next()) {
          const now = Date.now();
          const currentClock = clock;
          currentClock.last = now;
          const cancel = () => closing || paused || currentClock !== clock;
          emit("正在检查 Antigravity 连通性");
          const change = await health.check({
            now,
            period: currentClock.period(now),
            opts,
            snap,
            state,
            api,
            ps,
            cancel,
          });
          if (!cancel()) currentClock.failures = health.failures();
          if (change && !cancel()) {
            const { next, selected, target, kind } = change;
            const full = snapshot(opts, state);
            snap.guard();
            emit("正在核验 Antigravity 备用出口");
            await commit(opts, full, next, api, undefined, {
              ...require("./local-guard"),
              switchTo: target,
              beforeSwitch: async () => {
                const current = await verify(
                  snap.runtime,
                  api,
                  state.localOwned,
                );
                if (
                  cancel() ||
                  current[managed[0]]?.now !== selected ||
                  current[target]?.alive === false
                )
                  throw Error("changed");
              },
            });
            display = {
              ...view(next, snap.rows),
              gemini: safeLabel(target),
              ai: next.gpt !== false ? safeLabel(target) : "GPT 未接管",
            };
            busy = false;
            emit("已更新 · Antigravity " + kind);
            return;
          }
        }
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
      // 暂停可能发生在最后一个请求等待期间，合并前还要再确认一次。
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
      restartHealth();
      busy = false;
      const key = e.bindingCode || e.message;
      const guide = Object.hasOwn(guidance, key) && guidance[key];
      if (guide) {
        refresh = true;
        display = { bindingCode: key, reason: guide[0], nextStep: guide[1] };
      }
      // 前置条件未满足时稍后重试；已经领取的任务不会因探测失败反复消耗流量。
      backoff =
        refresh || (book && book.next() <= Date.now()) ? Date.now() + 60000 : 0;
      const message = guide
        ? guide[0]
        : errors[key] || "检查失败，请检查配置和内核状态";
      emit(message);
      if (regionRequest)
        send({
          type: "gemini_regions",
          reqId: regionRequest.reqId,
          error: message,
        });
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
    // 读不到用户计划时保留原文件，只查状态，不能擅自套用默认频率。
    send({ message: idle() });
  }

  restartHealth();
  const { meter, handle: handleMeterMessage } = connectMeter(
    opts,
    send,
    (connection) => {
      if (!paused && !closing && clock?.observe(connection)) arm();
    },
  );

  async function localRequest(msg) {
    const reply = { type: "local_rules", reqId: msg.reqId };
    if (
      busy ||
      closing ||
      fs.existsSync(opts.pending) ||
      (paused && msg.action === "save")
    )
      return send({ ...reply, error: "正在检测、暂停或恢复中，请稍后再试。" });
    busy = true;
    try {
      const { localSettings } = require("./local-service");
      const local = await localSettings(opts, msg, emit);
      if (msg.action === "save") {
        refresh = true;
        backoff = 0;
      }
      send({ ...reply, local });
    } catch (e) {
      const key = e.bindingCode || e.message;
      const { reason } = require("./local-service");
      const index = /^localInvalid:(\d+)$/.exec(key);
      send({
        ...reply,
        error: index
          ? "第 " + index[1] + " 条规则的值或参数有误。"
          : reason[key] ||
            guidance[key]?.[0] ||
            errors[key] ||
            "读取或校验失败，请检查绑定和本地配置。",
      });
    } finally {
      busy = false;
      if (closing) process.exit();
      if (msg.action === "save") emit(idle());
      arm();
    }
  }

  function handleSchedule(msg) {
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
        reply.times = book.configure(msg.key, msg.rule, save).map(localTime);
        if (save) {
          if (book.rules.health !== clock.rule) restartHealth();
          arm();
          if (!busy && !paused && display.rows) emit(idle());
        }
      } else if (msg.action !== "get") throw Error("未知计划操作");
      reply.rules = book.rules;
    } catch (e) {
      reply.error = e.code ? "无法保存计划，请检查本地数据目录。" : e.message;
    }
    send(reply);
  }

  // watch 已持有 running.lock。通过已有输入通道串行生成，避免另起 reinit 抢锁。
  function bind(msg) {
    const reply = { type: "route_bind", reqId: msg.reqId };
    if (busy || closing || paused)
      return send({ ...reply, error: "请等待检测完成或恢复监测后再绑定。" });
    if (msg.confirmed !== true || !msg.profileId)
      return send({ ...reply, error: "未确认绑定，已保留原状。" });
    try {
      init(opts, msg.core, msg.group, true, {
        confirmed: true,
        profileId: msg.profileId,
        gpt: msg.gpt !== false,
      });
    } catch (e) {
      const code = e.bindingCode || e.message;
      return send({
        ...reply,
        error:
          guidance[code]?.[0] ||
          errors[code] ||
          "未能生成脚本，请检查目录权限。",
      });
    }
    display = {};
    refresh = true;
    backoff = 0;
    send(reply);
    tick();
  }

  // 正在探测时先通知 scan 取消；tick 的 finally 负责在清理后退出。
  const shutdown = () => {
    closing = true;
    clearTimeout(timer);
    meter.stop();
    if (!busy) process.exit();
  };

  // 单词命令控制生命周期；带参数的操作用单行 JSON。不要在 stdout 混入调试日志。
  const input = readline.createInterface({ input: process.stdin });
  input.on("line", (line) => {
    const cmd = line.trim();
    if (!cmd) return;
    if (cmd.startsWith("{")) {
      try {
        const msg = JSON.parse(cmd);
        if (msg.cmd === "local_rules") localRequest(msg);
        else if (msg.cmd === "schedule") handleSchedule(msg);
        else if (msg.cmd === "route_bind") bind(msg);
        else if (msg.cmd === "gemini_regions") {
          if (busy || paused || closing)
            send({
              type: "gemini_regions",
              reqId: msg.reqId,
              error: "请等待检测完成或恢复监测后再保存。",
            });
          else tick("regions", msg);
        } else if (msg.cmd === "route_recheck") {
          refresh = true;
          backoff = 0;
          tick();
        } else handleMeterMessage(msg);
      } catch {
        // 一行就是一条消息。坏消息不能让监测进程退出，后续行仍可正常处理。
      }
      return;
    }
    if (cmd === "quit") {
      shutdown();
      return;
    }
    if (cmd === "pause") {
      restartHealth();
      paused = true;
      clearTimeout(timer);
      emit("已暂停 · 当前检测结束后丢弃未应用结果");
      return;
    }
    if (cmd === "resume") {
      restartHealth();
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
  if (paused) {
    await tick("check");
    return;
  }
  await tick(book ? "" : "check");
}
// 进程入口：detect 与 verify-exit 只读，不和常驻后台争用运行锁。
async function cli() {
  const [command, core, group] = process.argv.slice(2);
  if (
    process.platform !== "win32" ||
    ![
      "watch",
      "full",
      "top",
      "init",
      "reinit",
      "check",
      "detect",
      "verify-exit",
      "local-guard",
    ].includes(command)
  )
    throw Error("setup");
  const home =
    process.env.MIHOMO_AI_ROUTE_HOME ||
    path.join(path.dirname(path.resolve(process.argv[1])), "data");
  const opts = paths(home, path.join(process.env.APPDATA, "mihomo-party"));
  if (command === "local-guard") {
    if (
      !process.send ||
      !process.connected ||
      !core ||
      path.dirname(core) !== home
    )
      throw Error("setup");
    const guard = require("./local-guard");
    process.send("ready");
    try {
      await guard.supervise(
        opts,
        core,
        () => process.connected,
        async () => {
          const api = controller();
          await rollback(opts, api);
          await guard.checkExit(api, json(opts.db));
        },
      );
    } finally {
      if (process.connected) process.disconnect();
    }
    return;
  }
  if (command === "verify-exit") {
    if (fs.existsSync(opts.pending)) throw Error("changed");
    const state = json(opts.db),
      snap = snapshot(opts, state),
      api = controller();
    await verify(snap.runtime, api, state.localOwned);
    await require("./local-guard").checkExit(api, state);
    snap.guard();
    if (fs.existsSync(opts.pending)) throw Error("changed");
    console.log(
      JSON.stringify({
        tls: true,
        shared: true,
        services: state.gpt === false ? 2 : 3,
      }),
    );
    return;
  }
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
    init(opts, core, group, command === "reinit", {
      confirmed: command === "reinit",
    });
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
module.exports = { run, view, cli };
