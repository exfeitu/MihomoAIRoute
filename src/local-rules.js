// 只把启用的规则编译进覆写。来源、开关和其他订阅的草稿留在本机。
const games = require("./game-sites");
const { isIPv4 } = require("node:net");
const { createHash } = require("node:crypto");
const digest = (s) => createHash("sha256").update(s).digest("hex");
const kinds = {
  DOMAIN: "Domain",
  "DOMAIN-SUFFIX": "DomainSuffix",
  "DOMAIN-KEYWORD": "DomainKeyword",
  "PROCESS-NAME": "ProcessName",
  "IP-CIDR": "IPCIDR",
  GEOSITE: "GeoSite",
};
const categories = ["servers", "ranges", "games", "community", "custom"];
const key = (s) =>
  s
    .split(",")
    .map((x) => x.trim())
    .map((v, i) => (i === 2 ? v : v.toLowerCase()))
    .join(",");
const matchKey = (s) => key(s).split(",").slice(0, 2).join(",");
function parse(line, source, scope, group = "custom") {
  const [kind, value, target, opt = "", ...more] = String(line)
    .split(",")
    .map((s) => s.trim());
  if (
    more.length ||
    !Object.hasOwn(kinds, kind) ||
    !value ||
    !target ||
    (opt && opt !== "no-resolve")
  )
    return null;
  if (kind === "IP-CIDR" && group === "steam") group = "ranges";
  if (group === "steam")
    group =
      kind === "GEOSITE"
        ? "games"
        : kind === "DOMAIN-KEYWORD"
          ? "community"
          : "servers";
  return {
    id: digest([source, scope, key(line)].join("\n")).slice(0, 22),
    source,
    scope,
    group,
    enabled: false,
    kind,
    value,
    target,
    noResolve: opt === "no-resolve",
  };
}
// 仅覆盖 Steam 内容分发域名。Akamai 的其他租户、商店和社区继续由订阅决定。
const steamDownloads = [
  "DOMAIN-SUFFIX,steamcontent.com,DIRECT",
  "DOMAIN,steampipe.akamaized.net,DIRECT",
];
function defaults(available = games.categories) {
  const rows = [
    ...steamDownloads,
    "DOMAIN-SUFFIX,steamserver.net,DIRECT",
    "DOMAIN-SUFFIX,cm.steampowered.com,DIRECT",
    ...games.categories.map((name) => "GEOSITE," + name + ",DIRECT"),
    "DOMAIN-KEYWORD,steamcommunity,INHERIT",
  ].map((line) => {
    const row = parse(line, "内置", "*", "steam");
    if (row.group === "games") {
      row.excludeSteam = true;
      row.enabled = available.includes(row.value);
    } else row.enabled = steamDownloads.includes(line);
    return row;
  });
  return {
    version: 1,
    enabled: true,
    groups: Object.fromEntries(
      categories.map((k) => [
        k,
        k === "servers" || (k === "games" && available.length > 0),
      ]),
    ),
    rows,
  };
}
function lineOf(r) {
  return (
    [r.kind, r.value, r.target].join(",") + (r.noResolve ? ",no-resolve" : "")
  );
}
function valid(r) {
  const v = r.value;
  if (
    !Object.hasOwn(kinds, r.kind) ||
    !v ||
    (r.noResolve && r.kind !== "IP-CIDR")
  )
    return false;
  if (r.kind === "IP-CIDR") {
    const m = v.match(/^([^/]+)\/([1-9]|[12]\d|3[0-2])$/);
    if (!m || !isIPv4(m[1])) return false;
    const ip = m[1].split(".").reduce((n, x) => n * 256 + Number(x), 0);
    return ip % 2 ** (32 - Number(m[2])) === 0;
  }
  if (r.kind === "PROCESS-NAME") return !/[\\/:*?"<>|]/.test(v);
  if (r.kind === "GEOSITE") return games.categories.includes(v);
  if (r.kind === "DOMAIN-KEYWORD") return /^[\w.-]+$/.test(v);
  return /^(?=.{1,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9][a-z0-9-]*$/i.test(
    v,
  );
}
function clean(input) {
  if (
    input?.version !== 1 ||
    typeof input.enabled !== "boolean" ||
    !Array.isArray(input.rows) ||
    input.rows.length > 400
  )
    throw Error("localFormat");
  const groups = {};
  for (const k of categories) {
    if (typeof input.groups?.[k] !== "boolean") throw Error("localFormat");
    groups[k] = input.groups[k];
  }
  const ids = new Set();
  const rows = input.rows.map((item, index) => {
    const r = {};
    for (const k of [
      "id",
      "source",
      "scope",
      "group",
      "kind",
      "value",
      "target",
    ]) {
      const v = item?.[k];
      if (
        typeof v !== "string" ||
        !v.trim() ||
        v.length > 255 ||
        /[\x00-\x1f,]/.test(v)
      )
        throw Error("localFormat");
      r[k] = v.trim();
    }
    if (
      !/^[\w-]{1,64}$/.test(r.id) ||
      ids.has(r.id) ||
      !categories.includes(r.group) ||
      !/^(\*|[\w-]+)$/.test(r.scope) ||
      typeof item.enabled !== "boolean" ||
      typeof item.noResolve !== "boolean"
    )
      throw Error("localFormat");
    ids.add(r.id);
    if (item.excludeSteam === true && r.kind === "GEOSITE")
      r.excludeSteam = true;
    r.enabled = item.enabled;
    r.noResolve = item.noResolve;
    if (!valid(r)) throw Error("localInvalid:" + (index + 1));
    return r;
  });
  return { version: 1, enabled: input.enabled, groups, rows };
}
// 仅新预设排除 Steam。旧草稿继续按保存时的规则生成，防止升级改变绑定。
function compiledLine(r) {
  return r.kind === "GEOSITE" && r.excludeSteam && r.target === "DIRECT"
    ? games.directRule(r.value)
    : lineOf(r);
}
function active(settings, id) {
  if (!settings?.enabled) return [];
  const out = [],
    seen = new Map();
  for (const r of settings.rows) {
    if (
      !r.enabled ||
      !settings.groups[r.group] ||
      r.target === "INHERIT" ||
      (r.scope !== "*" && r.scope !== id)
    )
      continue;
    const line = lineOf(r),
      k = matchKey(line);
    if (seen.has(k)) {
      const last = seen.get(k);
      if (key(last.line) !== key(line)) throw Error("localConflict");
      if (r.scope === "*") last.global = true;
      continue;
    }
    const entry = { global: r.scope === "*", line };
    if (r.excludeSteam) entry.compiled = compiledLine(r);
    seen.set(k, entry);
    out.push(entry);
  }
  return out;
}
// 仅比较可判定的静态条件。共享域名的进程条件和外部规则集不猜测。
function matches(line, r) {
  if (r.excludeSteam && line === compiledLine(r)) return true;
  const [type, value] = matchKey(line).split(","),
    v = r.value.toLowerCase();
  if (type === "match") return true;
  if (type === "ip-cidr" && r.kind === "IP-CIDR" && value) {
    const [a, b] = value.split("/"),
      ip = (x) => x.split(".").reduce((n, y) => n * 256 + Number(y), 0);
    return (
      Math.floor(ip(a) / 2 ** (32 - b)) ===
      Math.floor(ip(v.split("/")[0]) / 2 ** (32 - b))
    );
  }
  if (type === r.kind.toLowerCase() && value === v) return true;
  if (!r.kind.startsWith("DOMAIN") || !value) return false;
  if (r.kind === "DOMAIN-KEYWORD")
    return type === "domain-keyword" && v.includes(value);
  return (
    (type === "domain-suffix" && (v === value || v.endsWith("." + value))) ||
    (type === "domain-keyword" && v.includes(value))
  );
}
function kernelMatch(rule, line) {
  if (line.startsWith("AND,")) return games.kernelMatch(rule, line);
  const [kind, value, target] = line.split(",").map((s) => s.trim());
  return (
    rule?.type?.toLowerCase() === kinds[kind]?.toLowerCase() &&
    String(rule.payload).trim().toLowerCase() === value.toLowerCase() &&
    rule.proxy === target
  );
}
module.exports = {
  active,
  clean,
  compiledLine,
  defaults,
  digest,
  key,
  kinds,
  lineOf,
  matchKey,
  matches,
  parse,
  kernelMatch,
};
