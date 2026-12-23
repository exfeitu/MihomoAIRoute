const main = require("./policy");
const { isDeepStrictEqual: eq } = require("node:util");
const { createHash } = require("node:crypto");
const hash = (body) => createHash("sha256").update(body).digest("hex");
const groups = (c) => c["proxy-groups"] || [];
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
function render(records, scoped = true) {
  return (
    "// MihomoAIRoute · generated\nfunction main(config) {\nreturn (" +
    main.toString().replace(/\r\n/g, "\n") +
    ")(config, " +
    JSON.stringify(records) +
    ", false, " +
    scoped +
    ");\n}\n"
  );
}
function cycle(date) {
  const d = new Date(date);
  d.setHours(3, 0, 0, 0);
  if (d > date) d.setDate(d.getDate() - 1);
  return +d;
}
function jobs(rows, state, manual = "", now = Date.now()) {
  const cache = new Map((state.results || []).map((r) => [r.id, r]));
  const needsTest = (r) =>
    !cache.has(r.id) ||
    (state.revisions && state.revisions[r.id] !== r.revision);
  const changed = rows.some(needsTest) || cache.size !== rows.length;
  if (manual === "full" || !state.full || state.full < cycle(now))
    return { kind: "full", rows };
  if (manual === "top" || !state.top || now - state.top >= 21600000) {
    const selected = rows.filter((x) => cache.get(x.id)?.score || needsTest(x));
    if (selected.length) return { kind: "top", rows: selected };
    return { kind: "full", rows };
  }
  if (changed) return { kind: "delta", rows: rows.filter(needsTest) };
  return null;
}
function merge(rows, state, job, updates, now = Date.now()) {
  if (
    updates.length !== job.rows.length ||
    !eq(new Set(updates.map((x) => x.id)), new Set(job.rows.map((x) => x.id)))
  )
    throw Error("partial");
  // Treat a complete loss of reachability as a monitoring outage.
  if (updates.length && !updates.some((x) => x.loc)) throw Error("offline");
  const map = new Map(
    [...(state.results || []), ...updates].map((x) => [x.id, x]),
  );
  const results = rows.map((r) => map.get(r.id));
  if (results.some((x) => !x)) throw Error("partial");
  const ids = (list) => list.map((x) => x.id);
  const ai = ids(results.filter((x) => x.ai));
  const priority = ids(
    results
      .filter((x) => x.ai && x.score && x.rounds.length === 3)
      .sort((x, y) => x.score - y.score),
  );
  const record = {
    groups: state.groups,
    known: ids(results),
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
    revisions: Object.fromEntries(rows.map((r) => [r.id, r.revision])),
    records,
    results,
    full: job.kind === "full" ? now : state.full,
    top: job.kind === "delta" ? state.top : now,
    updated: now,
  };
}
function proposed(runtime, state) {
  const record = state.records.find((x) => eq(x.groups, state.groups));
  const members = new Map(inventory(runtime).map((r) => [r.id, r.p.name]));
  const cfg = main(
    structuredClone(runtime),
    state.records,
    false,
    state.scoped,
  );
  if (!eq(cfg, main(structuredClone(cfg), state.records, false, state.scoped)))
    throw Error("repeat");
  const planned = groups(cfg).slice(-2);
  for (const [i, ids] of [record.priority, record.ai].entries()) {
    const expected = ids.length ? ids.map((id) => members.get(id)) : ["REJECT"];
    if (!eq(planned[i].proxies, expected)) throw Error("unexpected");
  }
  return cfg;
}
function safeLabel(n) {
  return typeof n === "string" &&
    !/https?:|@|[a-z0-9-]+\.[a-z]{2,}|(?:\d+\.){3}|[a-z0-9]{20}|[\r\n]/i.test(n)
    ? n.slice(0, 54)
    : "已隐藏";
}
module.exports = {
  main,
  hash,
  groups,
  inventory,
  render,
  jobs,
  merge,
  proposed,
  safeLabel,
};
