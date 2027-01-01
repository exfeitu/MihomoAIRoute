const fs = require("node:fs"),
  path = require("node:path"),
  http = require("node:http");
const { spawnSync } = require("node:child_process");
const { isDeepStrictEqual: eq } = require("node:util");
const { setTimeout: sleep } = require("node:timers/promises");
const Y = require("yaml");
const directPrefix = require("./direct-prefix");
const {
  groups,
  inventory,
  hash,
  proposed,
  addedRules,
  managed,
  scriptFor,
  withoutRoutes,
  merge,
  jobs,
} = require("./plan");
const { randomUUID } = require("node:crypto");
const read = (p) => fs.readFileSync(p, "utf8");
const yaml = (p) => Y.parse(read(p), { merge: true, logLevel: "silent" });
const json = (p) => JSON.parse(read(p).replace(/^\uFEFF/, ""));
// 临时文件和目标文件在同一目录，先写完再改名，避免其他进程读到一半的 JSON。
function atomic(p, data) {
  const temp = p + ".tmp-" + process.pid;
  try {
    fs.writeFileSync(temp, data, { mode: 0o600, flag: "wx" });
    fs.renameSync(temp, p);
  } finally {
    fs.rmSync(temp, { force: true });
  }
}
// 这里的 db 是检测状态 state.json。流量数据库 meter.sqlite 由 meter.js 单独管理。
function paths(home, party) {
  return {
    home,
    party,
    db: path.join(home, "state.json"),
    runtime: path.join(party, "work", "config.yaml"),
    profiles: path.join(party, "profile.yaml"),
    overrides: path.join(party, "override.yaml"),
    pending: path.join(home, "pending.json"),
  };
}
function file(dir, id, ext) {
  if (!/^[\w-]+$/.test(id)) throw Error("id");
  return path.join(dir, id + ext);
}
// 匹配只认已保存的摘要。组名和生成标记仅用于提示冲突，不构成写入授权。
function scripts(opts) {
  const items = fs.existsSync(opts.overrides)
    ? yaml(opts.overrides)?.items || []
    : [];
  return items
    .filter((x) => x?.ext === "js")
    .map((x) => {
      const script = file(path.join(opts.party, "override"), x.id, ".js");
      const text = fs.existsSync(script)
        ? read(script)
            .replace(/^\uFEFF/, "")
            .replace(/\r\n/g, "\n")
            .trim()
        : "";
      const decoded = text.replace(/\\u([\da-f]{4})/gi, (_, hex) =>
        String.fromCharCode(parseInt(hex, 16)),
      );
      return {
        script,
        global: x.global === true,
        digest: text && hash(text),
        direct: directPrefix.declared(text),
        shared: decoded.includes(managed[0]),
        related:
          /MihomoAIRoute|Gemini·自动切换|AI·避开港澳台|AI Route·统一出口/.test(
            decoded,
          ),
      };
    });
}
function unbound(code) {
  throw Object.assign(Error("unbound"), { bindingCode: code });
}
function conflict(opts) {
  const names = [...managed, "AI·避开港澳台", "Gemini·自动切换"];
  return (
    (fs.existsSync(opts.runtime) &&
      groups(yaml(opts.runtime)).some((g) => names.includes(g?.name))) ||
    scripts(opts).some((x) => x.global && x.related)
  );
}
function detect(opts) {
  const pf = yaml(opts.profiles);
  const id = pf?.current;
  const row = (pf?.items || []).find((x) => x && x.id === id);
  if (!row) throw Error("setup");
  const target = yaml(file(path.join(opts.party, "profiles"), id, ".yaml"));
  const excluded = new Set([...managed, "AI·避开港澳台", "Gemini·自动切换"]);
  const groupNames = groups(target)
    .map((g) => g && g.name)
    .filter((n) => typeof n === "string" && n && !excluded.has(n));
  const suggested =
    groupNames.find((n) => n === row.name) || groupNames[0] || "";
  return {
    id,
    conflict: conflict(opts),
    gpt: !fs.existsSync(opts.db) || json(opts.db).gpt !== false,
    profileName: row.name || "",
    groups: groupNames,
    suggestedGroup: suggested,
  };
}
function init(opts, core, group, force = false, choice = {}) {
  if (fs.existsSync(opts.pending)) throw Error("recover");
  if (!force && fs.existsSync(opts.db)) throw Error("exists");
  const pf = yaml(opts.profiles),
    id = pf.current;
  const row = pf.items.find((x) => x.id === id);
  if (!row || !fs.existsSync(core) || !path.isAbsolute(core))
    throw Error("setup");
  const target = yaml(file(path.join(opts.party, "profiles"), id, ".yaml"));
  const rows = inventory(target);
  if (choice.profileId != null && choice.profileId !== id)
    throw Error("inactive");
  const label = group || row.name;
  if (!label || !groups(target).some((x) => x.name === label))
    throw Error("group");
  if (groups(target).some((g) => managed.includes(g.name)))
    unbound("group_conflict");
  if (!choice.confirmed && (force || conflict(opts))) unbound("confirmation");
  const firstBinding = !fs.existsSync(opts.db);
  const old = firstBinding ? {} : json(opts.db);
  const same = old.id === id && eq(old.groups, [label]);
  // 生成独立导入文件，不编辑 Clash Party。每次确认都生成新标记，旧脚本不会被自动认领。
  const next = {
    id,
    groups: [label],
    core,
    scoped: true,
    ...(old.localRules
      ? {
          localRules: old.localRules,
          localRetired: old.localRetired,
          localOwned: same ? old.localOwned || [] : [],
        }
      : {}),
    bindingId: randomUUID(),
    gpt: choice.gpt !== false,
    geminiRegions: old.geminiRegions || [],
    history: old.history || [],
    records: (old.records || []).filter((r) => !eq(r.groups, [label])),
  };
  if (
    same &&
    old.results?.length &&
    old.revisions &&
    !jobs(rows, old, "check")
  ) {
    const fresh = merge(rows, next, { rows, kind: "full" }, old.results);
    Object.assign(next, {
      records: fresh.records,
      results: old.results,
      revisions: old.revisions,
      full: old.full,
      top: old.top,
      updated: old.updated,
    });
  } else {
    next.records.push({
      groups: [label],
      known: [],
      stamps: {},
      ai: [],
      priority: [],
      pageOK: [],
      noGemini: [],
      gpt: next.gpt,
    });
  }
  // 仅首次绑定采用内置预设。旧版未配置本地规则的用户在重新绑定时也保持原状。
  if (firstBinding)
    next.localRules = {
      ...require("./local-rules").defaults(
        require("./game-sites").available(opts, core),
      ),
      preset: true,
    };
  // 预设都是全局规则，同一绑定即使还没有检测结果也沿用原来的归属记录。
  if (
    next.localRules &&
    (!same || (!next.results && !next.localRules.preset))
  ) {
    // 首次导入前，其他覆写也可能已经提供下载直连。仅使用同一订阅、尚未注入
    // 本程序策略组的运行规则计算差集，避免关闭预设时移除外部规则。
    let base = target;
    if (firstBinding && fs.existsSync(opts.runtime)) {
      const runtime = yaml(opts.runtime);
      if (
        Array.isArray(runtime?.rules) &&
        eq(runtime.proxies, target.proxies) &&
        groups(runtime).some((g) => g.name === label) &&
        !groups(runtime).some((g) => managed.includes(g.name))
      )
        base = { ...target, rules: runtime.rules };
    }
    next.localOwned = addedRules(proposed(base, next), base);
  }
  const seed = scriptFor(next);
  next.scriptHash = hash(seed.trim());
  const local = path.join(opts.home, "MihomoAIRoute.js");
  const previous = fs.existsSync(local) ? fs.readFileSync(local) : null;
  if (previous)
    fs.copyFileSync(
      local,
      local + ".bak-" + next.bindingId,
      fs.constants.COPYFILE_EXCL,
    );
  atomic(local, seed);
  try {
    atomic(opts.db, JSON.stringify(next));
  } catch (e) {
    if (previous) atomic(local, previous);
    else fs.unlinkSync(local);
    throw e;
  }
}
// 节点检测可能持续几分钟。返回的 guard 会重新比对开始时的文件摘要，防止把旧结果写进新订阅。
function snapshot(opts, state) {
  const pf = yaml(opts.profiles);
  if (pf.current !== state.id || !pf.items.some((x) => x.id === state.id))
    throw Error("inactive");
  const profile = file(path.join(opts.party, "profiles"), state.id, ".yaml");
  const all = scripts(opts);
  const matching = all.filter((x) => x.digest && x.digest === state.scriptHash);
  const active = matching.filter((x) => x.global);
  if (active.length > 1) unbound("multiple_matches");
  if (!active.length) {
    if (matching.length) unbound("global_disabled");
    if (all.some((x) => x.related || (x.global && x.digest)))
      unbound("script_mismatch");
    unbound("not_imported");
  }
  if (!state.bindingId) unbound("legacy");
  const script = active[0].script;
  if (all.some((x) => x.global && x.script !== script && x.shared))
    unbound("group_conflict");
  const watched = [
    opts.profiles,
    profile,
    opts.overrides,
    script,
    opts.runtime,
    opts.db,
    ...all
      .filter((x) => x.global && x.digest && x.script !== script)
      .map((x) => x.script),
  ];
  const check = () => watched.map((p) => hash(fs.readFileSync(p)));
  const before = check();
  const cfg = yaml(profile),
    runtime = yaml(opts.runtime);
  if (
    runtime.mode !== "rule" ||
    !eq(cfg.proxies, runtime.proxies) ||
    !state.groups.every((n) => groups(cfg).some((g) => g.name === n))
  )
    throw Error("sync");
  if (groups(cfg).some((g) => managed.includes(g.name)))
    unbound("group_conflict");
  const { prefix, rest } = directPrefix.separate(runtime, all, active[0]);
  const base = withoutRoutes(rest, state);
  const guard = () => {
    try {
      if (eq(before, check()) && eq(all, scripts(opts))) return;
    } catch {
      /* 文件被删、移动或正在重写时同样不能提交 */
    }
    throw Error("changed");
  };
  guard();
  return { script, runtime, base, prefix, rows: inventory(cfg), guard };
}
function controller() {
  if (globalThis.routeNative) return routeNative.controller(hash);
  const prefix = "\\\\.\\pipe\\";
  const pipes = fs
    .readdirSync(prefix)
    .filter((n) => /^MihomoParty\\mihomo-.+-\d+$/i.test(n));
  if (pipes.length !== 1) throw Error("pipe");
  const call = (url, data) =>
    new Promise((resolve, reject) => {
      const req = http.request(
        {
          socketPath: prefix + pipes[0],
          path: url,
          method: data ? "PUT" : "GET",
          agent: false,
          headers: { "Content-Type": "application/json" },
          timeout: 8000,
        },
        (res) => {
          let body = "";
          res.on("data", (b) => (body += b));
          res.on("end", () => {
            try {
              if (res.statusCode >= 300) throw Error("http");
              resolve(body ? JSON.parse(body) : res.statusCode);
            } catch {
              reject(Error("pipe"));
            }
          });
        },
      );
      req.on("timeout", () => req.destroy());
      req.on("error", () => reject(Error("pipe")));
      req.end(data ? JSON.stringify(data) : undefined);
    });
  call.kernel = hash(pipes[0]);
  return call;
}
const reload = (opts, call) =>
  call("/configs?force=false", { path: opts.runtime });
async function verify(cfg, call, owned = []) {
  const ps = (await call("/proxies")).proxies;
  if ((await call("/configs")).mode !== "rule") throw Error("mode");
  for (const g of groups(cfg).filter((g) => managed.includes(g.name))) {
    if (!eq(ps[g.name]?.all, g.proxies) || !g.proxies.includes(ps[g.name]?.now))
      throw Error("verify");
  }
  const rules = (await call("/rules")).rules;
  const first = cfg.rules.findIndex((line) => line.endsWith("," + managed[0]));
  if (first < 0) throw Error("verify");
  directPrefix.verifyPrefix(cfg.rules.slice(0, first), rules);
  let start = first;
  for (let i = first; i < cfg.rules.length; i++) {
    const line = cfg.rules[i];
    const target = managed.find((n) => line.endsWith("," + n));
    if (!target) break;
    start = i + 1;
    const type = line.startsWith("AND,")
      ? "AND"
      : line.startsWith("DOMAIN-SUFFIX,")
        ? "DomainSuffix"
        : "Domain";
    if (
      rules[i]?.proxy !== target ||
      rules[i]?.type !== type ||
      (type !== "AND" && rules[i].payload !== line.split(",")[1])
    )
      throw Error("verify");
  }
  for (const [i, line] of owned.entries()) {
    if (
      cfg.rules[start + i] !== line ||
      !require("./local-rules").kernelMatch(rules[start + i], line)
    )
      throw Error("verify");
  }
  return ps;
}
function syntax(opts, core, body) {
  const dir = fs.mkdtempSync(path.join(opts.home, "check-"));
  try {
    for (const name of [
      "geoip.metadb",
      "geoip.dat",
      "geosite.dat",
      "country.mmdb",
      "ASN.mmdb",
    ]) {
      const from = path.join(opts.party, "work", name);
      if (fs.existsSync(from)) fs.copyFileSync(from, path.join(dir, name));
    }
    const f = path.join(dir, "config.yaml");
    fs.writeFileSync(f, body, { mode: 0o600 });
    const r = spawnSync(core, ["-t", "-d", dir, "-f", f], {
      windowsHide: true,
      timeout: 30000,
      stdio: "ignore",
    });
    if (r.status !== 0) throw Error("syntax");
  } finally {
    fs.rmSync(dir, { force: true, recursive: true, maxRetries: 3 });
  }
}
// 只恢复仍处于“原内容”或“本次写入内容”的文件。出现第三种内容说明可能有人改过，保留现场。
async function rollback(opts, call) {
  const { folder, script, id, expected, registry } = json(opts.pending);
  if (yaml(opts.profiles).current !== id) throw Error("recover");
  const files = [script, opts.runtime, opts.db];
  if (registry) files.push(opts.overrides);
  const originals = files.map((p) =>
    fs.readFileSync(path.join(folder, path.basename(p))),
  );
  for (const [i, p] of files.entries()) {
    const now = hash(fs.readFileSync(p));
    if (now !== expected[i] && now !== hash(originals[i]))
      throw Error("recover");
  }
  for (const [i, p] of files.entries()) {
    const now = hash(fs.readFileSync(p));
    if (now === hash(originals[i])) continue;
    if (now !== expected[i]) throw Error("recover");
    atomic(p, originals[i]);
  }
  await reload(opts, call);
  const cfg = yaml(opts.runtime);
  if (groups(cfg).some((g) => managed.includes(g.name)))
    await verify(cfg, call, json(opts.db).localOwned);
  fs.unlinkSync(opts.pending);
}
// 先校验，后写入。配置没有变化时仍需核对内核实际状态，但可以省去重载。
async function commit(
  opts,
  snap,
  state,
  call,
  validate = syntax,
  protection = null,
) {
  const planned = proposed(snap.base, state);
  if (state.localRules) state.localOwned = addedRules(planned, snap.base);
  const cfg = directPrefix.restore(planned, snap.prefix);
  const code = scriptFor(state);
  const body = Y.stringify(cfg, { lineWidth: 0 });
  if (!eq(cfg, Y.parse(body))) throw Error("yaml");
  state.scriptHash = hash(code.trim());
  const same =
    !snap.transition &&
    eq(cfg, snap.runtime) &&
    hash(read(snap.script).trim()) === state.scriptHash;
  if (!same) validate(opts, state.core, body);
  if ((await call("/configs")).mode !== "rule") throw Error("mode");
  if (same) {
    await verify(cfg, call, state.localOwned);
    snap.guard();
    atomic(opts.db, JSON.stringify(state));
    return;
  }
  // 普通本地规则保存必须保留出口。应急切换则核对原选中节点，写入后再验证目标链路。
  const expected =
    protection?.switchTo ??
    (protection ? await protection.checkExit(call, state) : null);
  snap.guard();
  const folder = fs.mkdtempSync(
    path.join(
      opts.home,
      (snap.transition ? "migration-" : "backup-") + Date.now() + "-",
    ),
  );
  const files = [snap.script, opts.runtime, opts.db];
  // 下面三个数组按相同顺序对应覆写、运行配置和检测状态。恢复时也要沿用此顺序。
  const contents = [code, body, JSON.stringify(state)];
  if (snap.transition) {
    files.push(opts.overrides);
    contents.push(snap.transition.body);
  }
  for (const p of files)
    fs.copyFileSync(p, path.join(folder, path.basename(p)));
  if (protection) {
    if (!snap.transition)
      fs.copyFileSync(opts.overrides, path.join(folder, "override.yaml"));
    else
      snap.transition.files.forEach((file, i) =>
        fs.copyFileSync(file, path.join(folder, "source-" + i + ".yaml")),
      );
    fs.copyFileSync(opts.profiles, path.join(folder, "profile.yaml"));
  }
  if (protection?.beforeSwitch) await protection.beforeSwitch();
  snap.guard();
  // 单个文件的原子替换无法保证三个文件同时成功。先记下备份位置和预期内容，
  // 写入过程中若意外退出，下次 tick 会先处理这份 pending.json。
  atomic(
    opts.pending,
    JSON.stringify({
      folder,
      id: state.id,
      registry: !!snap.transition,
      script: snap.script,
      expected: contents.map(hash),
    }),
  );
  try {
    const watchdog = protection ? await protection.arm(opts, folder) : () => {};
    if (json(opts.pending).folder !== folder) throw Error("recover");
    snap.guard();
    watchdog();
    for (const [i, p] of files.entries()) {
      if (
        hash(fs.readFileSync(p)) !==
        hash(fs.readFileSync(path.join(folder, path.basename(p))))
      )
        throw Error("changed");
      atomic(p, contents[i]);
    }
    await reload(opts, call);
    await sleep(1100);
    await verify(cfg, call, state.localOwned);
    if (protection && (await protection.checkExit(call, state)) !== expected)
      throw Error("localExit");
    if (snap.checkSources) snap.checkSources();
    watchdog();
    if (
      !files.every((p, i) => hash(fs.readFileSync(p)) === hash(contents[i])) ||
      json(opts.pending).folder !== folder
    )
      throw Error("changed");
    fs.unlinkSync(opts.pending);
  } catch {
    try {
      if (fs.existsSync(opts.pending) && json(opts.pending).folder === folder)
        await rollback(opts, call);
    } catch {
      throw Error("recover");
    }
    if (protection) {
      try {
        await protection.checkExit(call, json(opts.db));
      } catch {
        throw Error("localRestored");
      }
    }
    throw Error("rollback");
  }
  for (const old of fs
    .readdirSync(opts.home)
    .filter((x) => /^backup-\d{13}-\w{6}$/.test(x))
    .sort()
    .slice(0, -5)) {
    const dir = path.join(opts.home, old);
    if (fs.lstatSync(dir).isDirectory())
      fs.rmSync(dir, { recursive: true, force: true });
  }
}
module.exports = {
  atomic,
  paths,
  json,
  detect,
  conflict,
  init,
  snapshot,
  controller,
  verify,
  syntax,
  commit,
  rollback,
};
