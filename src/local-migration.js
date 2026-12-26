const fs = require("node:fs"),
  path = require("node:path"),
  Y = require("yaml");
const { isDeepStrictEqual: eq } = require("node:util");
const { digest, key, kernelMatch, active, parse } = require("./local-rules");
const { main, managed } = require("./plan");
const read = (f) => fs.readFileSync(f, "utf8");
const yaml = (f) => Y.parse(read(f), { merge: true, logLevel: "silent" });

// 只接管能证明等价的本地 DIRECT 前缀。其他 JS 的语义未知，不能用执行脚本来猜测。
function migrate(opts, snap, state, scan, live, kernel) {
  const registry = yaml(opts.overrides),
    list = registry.items;
  const own = list.findIndex(
    (x) =>
      x.ext === "js" && x.global && path.basename(snap.script) === x.id + ".js",
  );
  if (
    !kernel ||
    own < 0 ||
    !scan.profiles.length ||
    scan.profilesById.size !== scan.profiles.length
  )
    throw Error("localHold");
  const retired = state.localRetired;
  const candidates = [],
    before = [];
  for (const [index, x] of list.entries()) {
    if (index === own) continue;
    const refs = scan.profiles.some((p) => p.override?.includes(x.id));
    if (refs) throw Error("localHold");
    if (!x.global && !retired?.ids.includes(x.id)) continue;
    if (
      x.ext !== "yaml" ||
      x.type !== "local" ||
      index > own ||
      !!retired === !!x.global ||
      !/^[\w-]+$/.test(x.id)
    )
      throw Error("localHold");
    const file = path.join(opts.party, "override", x.id + ".yaml"),
      d = yaml(file);
    if (
      Object.keys(d).length !== 1 ||
      !Array.isArray(d["+rules"]) ||
      !d["+rules"].length
    )
      throw Error("localHold");
    const lines = d["+rules"];
    if (lines.some((l) => parse(l, "", "*")?.target !== "DIRECT"))
      throw Error("localHold");
    before.unshift(...lines);
    candidates.push({ id: x.id, file, hash: digest(read(file)) });
  }
  const ids = candidates.map((x) => x.id);
  const signature = digest(
    JSON.stringify(candidates.map((x) => [x.id, x.hash])),
  );
  if (
    !ids.length ||
    new Set(ids).size !== ids.length ||
    new Set(list.map((x) => x.id)).size !== list.length
  )
    throw Error("localHold");
  const plan = active(state.localRules, state.id);
  if (
    plan.some((x) => !x.global) ||
    !eq(
      plan.map((x) => key(x.line)),
      before.map(key),
    )
  )
    throw Error("localHold");
  if (retired) {
    if (
      retired.signature !== signature ||
      retired.kernel === kernel ||
      fs.statSync(opts.runtime).mtimeMs <=
        Math.max(retired.appliedAt, fs.statSync(opts.overrides).mtimeMs)
    )
      throw Error("localRecheck");
  } else if (state.localOwned?.length) throw Error("localHold");
  const base = {
    ...snap.base,
    rules: retired ? snap.base.rules : snap.base.rules.slice(before.length),
  };
  if (
    !retired &&
    !eq(snap.base.rules.slice(0, before.length).map(key), before.map(key))
  )
    throw Error("localHold");
  const start = snap.runtime.rules.findIndex(
    (r) => !r.endsWith("," + managed[0]),
  );
  if (start < 0 || before.some((l, i) => !kernelMatch(live[start + i], l)))
    throw Error("localHold");
  // 每个订阅都要能在不依赖第三方覆写的情况下复现同一规则序列。
  const records = state.records.filter((x) => eq(x.groups, state.groups));
  for (const profile of scan.profilesById.values()) {
    if (
      !Array.isArray(profile.rules) ||
      !Array.isArray(profile.proxies) ||
      !Array.isArray(profile["proxy-groups"])
    )
      throw Error("localHold");
    const original = structuredClone(profile);
    original.rules = before.concat(original.rules);
    const a = main(original, records),
      b = main(structuredClone(profile), records, false, true, plan);
    if (
      !eq(a.rules.map(key), b.rules.map(key)) ||
      !eq(a["proxy-groups"], b["proxy-groups"])
    )
      throw Error("localHold");
  }
  if (retired) {
    registry.items = list.filter((x) => !ids.includes(x.id));
    delete state.localRetired;
  } else {
    for (const x of list) if (ids.includes(x.id)) x.global = false;
    state.localRetired = { ids, kernel, signature, appliedAt: Date.now() };
  }
  const body = Y.stringify(registry, { lineWidth: 0 });
  if (!eq(Y.parse(body), registry)) throw Error("localHold");
  return {
    base,
    body,
    files: candidates.map((x) => x.file),
    note:
      (retired
        ? "移除已停用登记，保留磁盘文件"
        : "仅停用旧登记，重新应用并重启客户端后方可移除") +
      " · " +
      ids.length +
      " 份 · " +
      before.length +
      " 条",
  };
}
module.exports = { migrate };
