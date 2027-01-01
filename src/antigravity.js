// 共享域名有进程条件。监测后台不能伪装成 Antigravity，也不能假定
// 从本机 mixed-port 请求 Google 就会走统一出口。按当前 now 复制同一节点到隔离监听器。
const { isDeepStrictEqual: eq } = require("node:util");
const {
  managed: [group],
  jobs,
  switchCooldown: cooldown,
} = require("./plan");
const { isolated } = require("./probe");
const { retry } = require("./health-clock");
const hosts = {
  oauth: "oauth2.googleapis.com",
  model: "daily-cloudcode-pa.googleapis.com",
};

function monitor() {
  let key,
    last,
    cursor = 0,
    counts = {};
  function reset() {
    key = null;
    counts = {};
    cursor = 0;
  }
  async function check({
    opts,
    snap,
    state,
    api,
    ps,
    cancel,
    now = Date.now(),
    period = retry,
    test = isolated,
  }) {
    const live = ps[group],
      selected = live?.now;
    const record = state.records.find((r) => eq(r.groups, state.groups));
    const byName = new Map(snap.rows.map((row) => [row.p.name, row]));
    const active = byName.get(selected);
    if (!active) {
      reset();
      return;
    }
    const targets = Object.keys(hosts).filter((k) =>
      snap.runtime.rules.some(
        (line) =>
          line.startsWith("AND,((DOMAIN," + hosts[k] + "),") &&
          line.endsWith("," + group),
      ),
    );
    const eligible = (row) =>
      row &&
      record?.priority.includes(row.id) &&
      state.revisions?.[row.id] === row.revision &&
      ps[row.p.name]?.alive !== false;
    if (
      !targets.length ||
      !eligible(active) ||
      jobs(snap.rows, state, "check") ||
      !live.all.includes(selected) ||
      cancel()
    ) {
      reset();
      return;
    }
    const identity = JSON.stringify([
      api.kernel,
      state.bindingId,
      state.scriptHash,
      active.revision,
      targets,
    ]);
    if (key !== identity || now - last > period * 2.5 || now < last) reset();
    if (key === identity && now - last < retry) return;
    key = identity;
    last = now;
    const alternatives = live.all
      .filter((n) => n !== selected)
      .map((n) => byName.get(n))
      .filter(eligible);
    // 只创建监听器，不向备用节点发请求，直到连续失败。每次最多复测三条，后续轮换。
    const batch = alternatives
      .slice(cursor)
      .concat(alternatives.slice(0, cursor))
      .slice(0, 3);
    let tested = 0;
    const result = await test(
      { ...opts, core: state.core },
      [active, ...batch],
      async ([current, ...others], request) => {
        const tls = async (row, k) => {
          try {
            return await request(row, k, true);
          } catch {
            return { ok: false };
          }
        };
        const checks = await Promise.all(targets.map((k) => tls(current, k)));
        if (cancel()) return;
        for (const [i, k] of targets.entries())
          counts[k] =
            checks[i].timeout === true && !checks[i].ok
              ? (counts[k] || 0) + 1
              : 0;
        const failed = targets.filter((k) => counts[k] >= 3);
        if (!failed.length || now - state.antigravitySwitch?.at < cooldown)
          return;
        const required = [...targets, "gemini", "antigravity"];
        if (state.gpt !== false) required.push("gpt");
        for (const row of others) {
          if (cancel()) return;
          cursor = (cursor + 1) % alternatives.length;
          tested++;
          const responses = await Promise.all(required.map((k) => tls(row, k)));
          if (!responses.every((r) => r.ok) || cancel()) continue;
          if (!(await request(row, "static")).ok) continue;
          // 复测耗时期间原线路可能已经恢复，提交前最后确认。
          const retry = await Promise.all(failed.map((k) => tls(current, k)));
          const reason = failed.find(
            (k, i) => retry[i].timeout === true && !retry[i].ok,
          );
          if (!reason) {
            reset();
            return;
          }
          return { row, reason };
        }
      },
    );
    if (cancel()) {
      reset();
      return;
    }
    snap.guard();
    const latest = (await api("/proxies")).proxies;
    if (
      latest[group]?.now !== selected ||
      !eq(latest[group].all, live.all) ||
      latest[selected]?.alive === false
    ) {
      reset();
      return;
    }
    if (!result || cancel()) return;
    const { row, reason } = result;
    if (latest[row.p.name]?.alive === false) return;
    const priority = [
      row.id,
      ...record.priority.filter((id) => id !== row.id && id !== active.id),
      active.id,
    ];
    if (eq(priority, record.priority)) return;
    const entry = {
      time: new Date(now).toLocaleString("sv-SE"),
      kind: reason === "oauth" ? "登录超时切换" : "模型超时切换",
      count: 1 + tested,
      host: hosts[reason],
      timeouts: counts[reason],
      ai: record.ai.length,
      gemini: priority.length,
    };
    const next = {
      ...state,
      records: state.records.map((r) =>
        r === record ? { ...r, priority, pageOK: priority } : r,
      ),
      antigravitySwitch: {
        at: now,
        from: active.id,
        to: row.id,
        host: hosts[reason],
        timeouts: counts[reason],
      },
      history: [entry, ...(state.history || [])].slice(0, 60),
    };
    reset();
    return { next, selected, target: row.p.name, kind: entry.kind };
  }
  return {
    check,
    reset,
    failures: () => Math.max(0, ...Object.values(counts)),
  };
}
module.exports = { monitor, cooldown };
