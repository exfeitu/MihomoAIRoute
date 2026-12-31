const main = require("./policy");
const local = require("./local-rules");
const localPlan = (state) => local.active(state.localRules, state.id);
const { isDeepStrictEqual: eq } = require("node:util");
const { createHash } = require("node:crypto");
const hash = (body) => createHash("sha256").update(body).digest("hex");
const groups = (c) => c["proxy-groups"] || [];
const switchCooldown = 15 * 60000;
// 节点 id 用来对应历史成绩，revision 对整个节点配置取摘要。即使名字和地址没变，
// 只要配置有变化，旧成绩也要重新验证。
const inventory = (cfg) => {
  const rows = main(structuredClone(cfg), [], true);
  if (
    !rows.length ||
    rows.length > 500 ||
    new Set(rows.map((x) => x.id)).size !== rows.length ||
    new Set(rows.map((x) => x.p.name)).size !== rows.length
  )
    throw Error("inventory");
  return rows.map((r) => ({ ...r, revision: hash(JSON.stringify(r.p)) }));
};
// 这里把 policy.js 的 main 函数本身写进覆写脚本。函数内部不能依赖 Node 的 require 或外部变量。
function render(records, scoped = true, ticket = "", rules = []) {
  return (
    "// MihomoAIRoute · generated " +
    ticket +
    "\nfunction main(config) {\nreturn (" +
    main.toString().replace(/\r\n/g, "\n") +
    ")(config, " +
    JSON.stringify(records) +
    ", false, " +
    scoped +
    (rules.length ? ", " + JSON.stringify(rules) : "") +
    ");\n}\n"
  );
}
// full 测全部；top 测上次有评分的节点和新增、变更节点；check 只处理订阅变化。
// 只有删除时也要返回空批次，让 merge 移除失效候选。返回 null 才表示完全不用更新。
function jobs(rows, state, task) {
  if (!task) return null;
  const cache = new Map((state.results || []).map((r) => [r.id, r]));
  const needsTest = (r) =>
    !cache.has(r.id) ||
    (state.revisions && state.revisions[r.id] !== r.revision);
  const changed = rows.some(needsTest) || cache.size !== rows.length;
  if (task === "full") return { kind: "full", rows };
  if (task === "top") {
    const selected = rows.filter((x) => cache.get(x.id)?.score || needsTest(x));
    if (selected.length) return { kind: "top", rows: selected };
  }
  if (changed) return { kind: "delta", rows: rows.filter(needsTest) };
  return null;
}
// 地区偏好只影响已有候选的顺序，不放宽 policy.js 和 probe.js 的准入条件。
const { group, taskRegion: geminiRegions } = main({}, [], "catalog");
function rankGemini(results, order) {
  if (
    !Array.isArray(order) ||
    new Set(order).size !== order.length ||
    order.some((cc) => !geminiRegions.includes(cc))
  )
    throw Error("regions");
  // 未选地区共用最后一个优先级，空列表自然恢复为全部按分数排列。
  const tier = new Map(order.map((cc, index) => [cc, index]));
  const rank = (node) => tier.get(node.loc) ?? order.length;
  return results
    .filter(
      (x) =>
        x.ai === true &&
        geminiRegions.includes(x.loc) &&
        Number.isFinite(x.score) &&
        x.score > 0 &&
        Array.isArray(x.rounds) &&
        x.rounds.length === 3 &&
        x.rounds.every((ms) => Number.isFinite(ms) && ms > 0),
    )
    .sort((a, b) => rank(a) - rank(b) || a.score - b.score)
    .map((x) => x.id);
}

// 调整地区时不发起网络探测，不改检测时间、历史、普通 AI 或其他订阅的候选。
function reorderGemini(rows, state, order) {
  const priority = rankGemini(state.results || [], order);
  const records = state.records.map((record) => {
    if (!eq(record.groups, state.groups)) return record;
    if (
      (state.results?.length && jobs(rows, state, "check")) ||
      !eq(new Set(priority), new Set(record.priority))
    )
      throw Error("stale");
    return { ...record, priority, pageOK: priority };
  });
  const next = { ...state, geminiRegions: order, records };
  delete next.antigravitySwitch;
  return next;
}

// 探测是并发的，结果顺序不可靠。先验证批次完整，再按 id 覆盖缓存，最后按当前订阅取回仍存在的节点。
function merge(rows, state, job, updates, now = Date.now()) {
  if (
    updates.length !== job.rows.length ||
    !eq(new Set(updates.map((x) => x.id)), new Set(job.rows.map((x) => x.id)))
  )
    throw Error("partial");
  // 整批都读不到出口地区时，保留上轮结果，避免本机断网清空所有候选。
  if (updates.length && !updates.some((x) => x.loc)) throw Error("offline");
  const map = new Map(
    [...(state.results || []), ...updates].map((x) => [x.id, x]),
  );
  const results = rows.map((r) => map.get(r.id));
  if (results.some((x) => !x)) throw Error("partial");
  const ids = (list) => list.map((x) => x.id);
  const ai = ids(results.filter((x) => x.ai));
  const order = state.geminiRegions ?? [];
  const priority = rankGemini(results, order);
  // 后台复测可能紧跟应急切换。冷却期内只保留仍合格、配置未变的目标节点。
  const recent = state.antigravitySwitch;
  if (
    recent &&
    now >= recent.at &&
    now - recent.at < switchCooldown &&
    priority.includes(recent.to) &&
    rows.some(
      (r) => r.id === recent.to && state.revisions?.[r.id] === r.revision,
    )
  ) {
    priority.splice(priority.indexOf(recent.to), 1);
    priority.unshift(recent.to);
  }
  // 公共探针同时异常时，拒绝用一个不可信的批次清空已有候选。
  // 只保护配置完全相同的已验证节点。明确的地区限制、验证码或节点变更不能借此放行。
  const previous =
    state.records.find((r) => eq(r.groups, state.groups))?.priority || [];
  if (!priority.length && previous.length) {
    const revisions = new Map(rows.map((r) => [r.id, r.revision]));
    const byId = new Map(updates.map((r) => [r.id, r]));
    const uncertain = previous.every((id) => {
      const r = byId.get(id);
      return (
        r?.transient &&
        revisions.has(id) &&
        revisions.get(id) === state.revisions?.[id]
      );
    });
    if (uncertain) throw Error("probeOutage");
  }
  const record = {
    groups: state.groups,
    known: ids(results),
    stamps: Object.fromEntries(rows.map((r) => [r.id, r.stamp])),
    gpt: state.gpt !== false,
    ai,
    priority,
    pageOK: priority,
    noGemini: ids(results.filter((x) => !priority.includes(x.id))),
  };
  const records = state.records
    .filter((r) => !eq(r.groups, state.groups))
    .concat(record);
  return {
    ...state,
    geminiRegions: order,
    revisions: Object.fromEntries(rows.map((r) => [r.id, r.revision])),
    records,
    results,
    full: job.kind === "full" ? now : state.full,
    top: job.kind === "delta" ? state.top : now,
    updated: now,
  };
}
// 每台机器的导入文件只管理当前绑定的订阅，不携带其他订阅的历史候选。
const managed = [group];
const activeRecords = (state) =>
  state.records.filter((x) => eq(x.groups, state.groups));
const scriptFor = (state) =>
  render(activeRecords(state), true, state.bindingId, localPlan(state));

// 只移除能够由上次已验证记录完整复现的部分，保留其余规则、顺序和策略组。
function withoutRoutes(runtime, state) {
  const own = groups(runtime).filter((g) => managed.includes(g.name));
  const rules = runtime.rules || [];
  const n = rules.findIndex(
    (r) => !managed.some((name) => String(r).endsWith("," + name)),
  );
  // 只有本次提交实际新增的连续前缀可移除。与原订阅重复的规则始终归原来源所有。
  const start = n === -1 ? rules.length : n;
  const owned = state.localOwned || [];
  if (!eq(rules.slice(start, start + owned.length), owned)) throw Error("sync");
  const base = {
    ...runtime,
    "proxy-groups": groups(runtime).filter((g) => !managed.includes(g.name)),
    rules: rules.slice(start + owned.length),
  };
  if (
    !own.length ||
    !eq(
      main(
        structuredClone(base),
        activeRecords(state),
        false,
        true,
        localPlan(state),
      ),
      runtime,
    )
  )
    throw Error("sync");
  return base;
}

// 提交前先在副本上运行覆写。重复运行必须得到相同配置，成员和顺序也必须与计划一致。
function proposed(runtime, state) {
  const record = state.records.find((x) => eq(x.groups, state.groups));
  const members = new Map(inventory(runtime).map((r) => [r.id, r.p.name]));
  const cfg = main(
    structuredClone(runtime),
    activeRecords(state),
    false,
    state.scoped,
    localPlan(state),
  );
  if (
    !eq(
      cfg,
      main(
        structuredClone(cfg),
        activeRecords(state),
        false,
        state.scoped,
        localPlan(state),
      ),
    )
  )
    throw Error("repeat");
  const planned = groups(cfg).filter((g) => managed.includes(g.name));
  const expectedLists = [record.priority];
  if (planned.length !== expectedLists.length) throw Error("unexpected");
  for (const [i, ids] of expectedLists.entries()) {
    const expected = ids.length ? ids.map((id) => members.get(id)) : ["REJECT"];
    if (planned[i].name !== managed[i] || !eq(planned[i].proxies, expected))
      throw Error("unexpected");
  }
  return cfg;
}
function addedRules(cfg, base) {
  return cfg.rules
    .slice(0, cfg.rules.length - (base.rules || []).length)
    .filter((x) => !x.endsWith("," + managed[0]));
}
function safeLabel(n) {
  return typeof n === "string" &&
    !/https?:|@|[a-z0-9-]+\.[a-z]{2,}|(?:\d+\.){3}|[a-z0-9]{20}|[\r\n]/i.test(n)
    ? n.slice(0, 54)
    : "已隐藏";
}
module.exports = {
  switchCooldown,
  addedRules,
  managed,
  scriptFor,
  withoutRoutes,
  main,
  hash,
  groups,
  inventory,
  render,
  jobs,
  reorderGemini,
  merge,
  proposed,
  safeLabel,
};
