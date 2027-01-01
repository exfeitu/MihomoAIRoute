const fs = require("node:fs"),
  path = require("node:path"),
  Y = require("yaml");
const games = require("./game-sites");
const {
  active,
  compiledLine,
  clean,
  defaults,
  digest,
  key,
  lineOf,
  matches,
  parse,
  kernelMatch,
} = require("./local-rules");
const { proposed, addedRules, groups, managed, inventory } = require("./plan");
const read = (f) => fs.readFileSync(f, "utf8");
const yaml = (f) => Y.parse(read(f), { merge: true, logLevel: "silent" });
const steamDomains = new Set(
  defaults()
    .rows.filter((r) => r.kind.startsWith("DOMAIN"))
    .map((r) => r.value),
);
const steam = (r) => steamDomains.has(r.value.toLowerCase());
const sourcePath = (root, id, ext) => {
  if (!/^[\w-]+$/.test(id)) throw Error("localFormat");
  return path.join(root, id + "." + ext);
};
// 目录中的未注册文件只是线索。绝不执行外部 JS，未登记 YAML 只展示明确的 Steam 样例。
function inspect(opts, snap, state, live) {
  const profiles = yaml(opts.profiles),
    directory = path.join(opts.party, "override");
  const items = yaml(opts.overrides).items || [],
    known = new Set(items.map((x) => x.id + "." + x.ext));
  const watch = new Set([
    opts.overrides,
    opts.profiles,
    opts.runtime,
    path.join(opts.party, "work", "geosite.dat"),
    opts.db,
    snap.script,
  ]);
  const diagnostics = [],
    suggestions = [],
    profilesById = new Map();
  for (const item of profiles.items) {
    const f = sourcePath(path.join(opts.party, "profiles"), item.id, "yaml");
    watch.add(f);
    try {
      profilesById.set(item.id, yaml(f));
    } catch {
      diagnostics.push("有订阅读取失败，禁止清理来源。");
    }
  }
  const candidates = items.concat(
    fs
      .readdirSync(directory)
      .filter((n) => /^[\w-]+\.yaml$/.test(n) && !known.has(n))
      .map((n) => ({ id: n.slice(0, -5), ext: "yaml", orphan: true })),
  );
  for (const [i, item] of candidates.entries()) {
    if (!["yaml", "js"].includes(item.ext)) continue;
    const file = sourcePath(directory, item.id, item.ext);
    watch.add(file);
    const refs = profiles.items.filter((x) => x.override?.includes(item.id));
    const enabled = item.global === true || refs.some((x) => x.id === state.id);
    const scope =
      item.global || !refs.length
        ? "*"
        : refs.find((x) => x.id === state.id)?.id || refs[0].id;
    const origin =
      (item.orphan
        ? "未登记"
        : item.global
          ? "全局"
          : refs.length
            ? "订阅"
            : "未启用") +
      " #" +
      (i + 1);
    if (item.ext === "js") {
      diagnostics.push(
        origin +
          (file === snap.script ? " · 本程序绑定脚本" : " · 其他 JS，保留原件"),
      );
      continue;
    }
    let source;
    try {
      source = yaml(file);
      if (!source || typeof source !== "object") throw Error();
    } catch {
      if (!item.orphan) diagnostics.push(origin + " · 解析失败，保留原件");
      continue;
    }
    for (const k of ["+rules", "+ rules"]) {
      if (!Array.isArray(source[k])) continue;
      const list = source[k].map((x) => parse(x, origin, scope));
      const isSteam = list.some((r) => r && steam(r));
      if (item.orphan && !isSteam) continue;
      const loaded = list.filter(
        (r) => r && live.some((x) => kernelMatch(x, lineOf(r))),
      ).length;
      const wrong = k === "+ rules";
      const status = !enabled
        ? "未启用"
        : wrong
          ? "已启用但未生效"
          : loaded + "/" + list.length + " 条在内核中";
      const held =
        Object.keys(source).length !== 1 ||
        refs.length > 0 ||
        list.includes(null);
      diagnostics.push(
        origin +
          " · " +
          k +
          " · " +
          status +
          (held ? " · 混合或存在引用，保留" : " · 保留原件"),
      );
      for (const r of list) {
        if (!r) continue;
        const steamRule =
          isSteam &&
          (steam(r) ||
            r.kind === "IP-CIDR" ||
            (r.kind === "GEOSITE" && games.categories.includes(r.value)));
        if (item.orphan && !steamRule) continue;
        const row = parse(
          lineOf(r),
          origin + " " + status,
          scope,
          steamRule ? "steam" : "custom",
        );
        if (!row) continue;
        if (row.group === "community") {
          row.source += " · 原目标 " + row.target;
          row.target = "INHERIT";
        }
        try {
          clean({ ...defaults(), rows: [row] });
        } catch {
          continue;
        }
        const index = live.findIndex((x) => kernelMatch(x, lineOf(r)));
        suggestions.push({
          ...row,
          index: index < 0 || wrong || !enabled ? Infinity : index,
        });
      }
    }
  }
  suggestions.sort((a, b) => a.index - b.index);
  const available = games.available(opts, state.core);
  const preset = defaults(available);
  const missing = games.categories.filter((name) => !available.includes(name));
  if (missing.length)
    diagnostics.push(
      "国内游戏 · 本机缺少可用分类 " +
        missing.join("、") +
        "，可更新 geosite.dat 后恢复默认。",
    );
  // 新预设与已生效的预设分别合并建议。分类库变化不能偷偷改变当前开关。
  function withSuggestions(settings) {
    const rows = [],
      seen = new Set();
    for (const r of [
      ...settings.rows.filter((r) => r.enabled),
      ...suggestions,
      ...settings.rows.filter((r) => !r.enabled),
    ]) {
      const k = r.scope + " " + key(lineOf(r));
      if (seen.has(k)) continue;
      seen.add(k);
      const { index, ...row } = r;
      rows.push(row);
    }
    return { ...settings, rows: rows.slice(0, 400) };
  }
  const fingerprint = (exclude = []) =>
    digest(
      JSON.stringify(
        [...watch]
          .filter((f) => !exclude.includes(f))
          .map((f) =>
            fs.existsSync(f) ? (fs.fileDigest ? fs.fileDigest(f) : digest(fs.readFileSync(f))) : "missing",
          ),
      ),
    );
  const unchanged = [opts.overrides, opts.db, opts.runtime, snap.script];
  const inputs = fingerprint(unchanged);
  const checkSources = () => {
    if (fingerprint(unchanged) !== inputs) throw Error("changed");
  };
  const revision = fingerprint();
  const targets = groups(snap.base)
    .map((g) => g.name)
    .filter((n) => !/[,\r\n]/.test(n) && !managed.includes(n));
  return {
    profilesById,
    revision,
    checkSources,
    guard: () => {
      snap.guard();
      if (fingerprint() !== revision) throw Error("changed");
    },
    targets,
    diagnostics,
    available,
    baseline: withSuggestions(preset),
    saved: state.localRules?.preset
      ? withSuggestions(state.localRules)
      : state.localRules,
    profiles: profiles.items,
  };
}
function preview(opts, snap, state, live, request = {}) {
  const scan = inspect(opts, snap, state, live);
  // 首次保存前仍显示外部覆写建议。旧版无草稿时保持关闭，用户可选「恢复默认」。
  const settings = clean(
    request.settings ||
      scan.saved || {
        ...scan.baseline,
        enabled: false,
        groups: { ...scan.baseline.groups, servers: false, games: false },
        rows: scan.baseline.rows.map((r) => ({ ...r, enabled: false })),
      },
  );
  // 打开编辑器只读取草稿。策略组被删或数据文件缺失时仍能进入并修正。
  const editor = {
    settings,
    retired: !!state.localRetired,
    defaults: scan.baseline,
    targets: scan.targets,
    profile: state.id,
  };
  if (request.action === "get") return { reply: editor };
  const current = snap.runtime.rules;
  const lines = active(settings, state.id);
  if (lines.some((x) => !x.global)) {
    const known = new Set(state.records.flatMap((x) => x.known || []));
    if (scan.profilesById.size !== scan.profiles.length)
      throw Error("localScope");
    for (const [id, profile] of scan.profilesById) {
      if (
        id === state.id ||
        !state.groups.every((name) =>
          groups(profile).some((g) => g.name === name),
        )
      )
        continue;
      if (inventory(profile).some((x) => known.has(x.id)))
        throw Error("localScope");
    }
  }
  const enabled = settings.rows.filter(
    (r) =>
      settings.enabled &&
      settings.groups[r.group] &&
      r.enabled &&
      r.target !== "INHERIT",
  );
  const warnings = new Set();
  for (const r of enabled) {
    const global = r.scope === "*";
    if (!global && r.scope !== state.id) continue;
    if (
      r.target !== "DIRECT" &&
      (!scan.targets.includes(r.target) ||
        (global &&
          scan.profiles.some(
            (x) =>
              !groups(scan.profilesById.get(x.id) || {}).some(
                (g) => g.name === r.target,
              ),
          )))
    )
      throw Error("localGroup");
    if (r.kind === "IP-CIDR" && !r.noResolve)
      warnings.add("网段规则可能触发 DNS 查询。");
    if (r.kind === "GEOSITE") {
      if (!scan.available.includes(r.value)) throw Error("localGeo");
      warnings.add("国内游戏按本机 geosite.dat 的可用分类匹配。");
    }
    if (r.kind === "PROCESS-NAME" || r.kind === "DOMAIN-KEYWORD")
      warnings.add("进程与关键词匹配范围较广，AI 专用规则优先。");
  }
  const next = { ...state, localRules: settings };
  const transition = request.migrate
    ? require("./local-migration").migrate(
        opts,
        snap,
        next,
        scan,
        live,
        request.kernel,
      )
    : null;
  const base = transition?.base || snap.base;
  const planned = proposed(base, next);
  const added = addedRules(planned, base);
  const cfg = require("./direct-prefix").restore(planned, snap.prefix);
  next.localOwned = added;
  const hit = (list, r) => {
    const sample =
      r.kind === "DOMAIN-KEYWORD" && r.value.toLowerCase() === "steamcommunity"
        ? { kind: "DOMAIN", value: "steamcommunity.com" }
        : r;
    return list.findIndex((rule) => matches(rule, sample));
  };
  const label = (list, i) =>
    i < 0
      ? "未判定"
      : "#" +
        (i + 1) +
        " " +
        (list[i].startsWith("AND,")
          ? list[i].split(",").at(-1)
          : list[i].split(",")[list[i].startsWith("MATCH,") ? 1 : 2]
        )?.trim();
  const seen = new Set();
  const report = settings.rows.map((r, i) => {
    const old = hit(current, r),
      future = hit(cfg.rules, r),
      line = compiledLine(r),
      identity = key(line);
    const actual = live.findIndex((x) => kernelMatch(x, line));
    const inUse =
      enabled.includes(r) && (r.scope === "*" || r.scope === state.id);
    const reasons = [];
    if (actual >= 0) reasons.push("内核 #" + (actual + 1));
    if (!inUse) reasons.push("不注入");
    else {
      if (
        seen.has(identity) ||
        base.rules.some((x) => key(x) === identity || key(x) === key(lineOf(r)))
      )
        reasons.push("已有同条，去重");
      else if (!cfg.rules.some((x) => key(x) === identity))
        reasons.push("保留原直连或拒绝边界，未注入");
      if (future >= 0 && key(cfg.rules[future]) !== identity)
        reasons.push("样例受前序规则遮挡");
      seen.add(identity);
    }
    return (
      i +
      1 +
      ". " +
      r.value +
      "   " +
      label(current, old) +
      " → " +
      label(cfg.rules, future) +
      "   " +
      reasons.join(" · ")
    );
  });
  const revision = digest(
    JSON.stringify([
      scan.revision,
      settings,
      transition?.body,
      request.kernel,
      live.map((r) => [r.type, r.payload, r.proxy]),
    ]),
  );
  const summary = [
    ...(transition ? [transition.note] : []),
    "订阅 " +
      scan.profiles.length +
      " 个 · 原订阅 " +
      (scan.profilesById.get(state.id)?.rules?.length || 0) +
      " 条 · 本地注入 " +
      (state.localOwned?.length || 0) +
      " → " +
      added.length +
      " 条",
    ...scan.diagnostics,
    ...warnings,
    "首条静态匹配示例 · 不推断外部规则集、DNS 和复合条件",
    ...report,
  ].join("\r\n");
  return {
    next,
    base,
    transition,
    checkSources: scan.checkSources,
    guard: scan.guard,
    config: cfg,
    reply: { ...editor, revision, summary },
  };
}
module.exports = { preview, inspect };
