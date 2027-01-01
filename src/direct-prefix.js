// Clash Party 后执行的 Tailscale 覆写会把专网直连放在 AI 规则之前。
// 仅识别专网、MagicDNS 和单标签主机名，不能授权任意域名、兜底或代理规则。
const { isDeepStrictEqual: eq } = require("node:util");
const networks = [
  "IP-CIDR,100.64.0.0/10,DIRECT,no-resolve",
  "IP-CIDR6,fd7a:115c:a1e0::/48,DIRECT,no-resolve",
  "DOMAIN-SUFFIX,ts.net,DIRECT",
];
function supported(lines) {
  return (
    lines.length >= networks.length &&
    eq(lines.slice(0, networks.length), networks) &&
    new Set(lines).size === lines.length &&
    lines
      .slice(networks.length)
      .every((line) =>
        /^DOMAIN,[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?,DIRECT$/.test(
          line,
        ),
      )
  );
}

// 只读取静态 JSON 声明，不执行第三方 JS。最终仍须与磁盘、内核逐条核对。
function declared(text) {
  const body = text.replace(/^(?:[ \t]*\/\/[^\n]*\n)+/, "").trimStart();
  const match =
    /^function\s+main\s*\(config\)\s*\{\s*const\s+first\s*=\s*(\[[^\]]*\])\s*;/.exec(
      body,
    );
  if (!match) return null;
  const prepend = body.slice(match[0].length).replace(/\s/g, "");
  if (
    !prepend.startsWith(
      "constexisting=config.rules||[];config.rules=first.concat(existing.filter(rule=>first.indexOf(rule)<0));",
    )
  )
    return null;
  try {
    const lines = JSON.parse(match[1]);
    return supported(lines) ? lines : null;
  } catch {
    return null;
  }
}

function separate(runtime, scripts, owner) {
  const sources = scripts
    .slice(scripts.indexOf(owner) + 1)
    .filter((s) => s.global && s.direct);
  if (!sources.length) return { prefix: [], rest: runtime };
  const prefix = sources[0].direct;
  const rules = runtime.rules.slice(prefix.length);
  if (
    sources.length !== 1 ||
    !eq(runtime.rules.slice(0, prefix.length), prefix) ||
    rules.some((rule) => prefix.includes(rule))
  )
    throw Error("sync");
  return { prefix, rest: { ...runtime, rules } };
}

function restore(cfg, prefix = []) {
  if (!prefix.length) return cfg;
  if (cfg.rules.some((rule) => prefix.includes(rule))) throw Error("sync");
  return { ...cfg, rules: prefix.concat(cfg.rules) };
}

function verifyPrefix(lines, live) {
  if (!lines.length) return;
  if (!supported(lines)) throw Error("verify");
  const kinds = {
    "IP-CIDR": "IPCIDR",
    "IP-CIDR6": "IPCIDR",
    DOMAIN: "Domain",
    "DOMAIN-SUFFIX": "DomainSuffix",
  };
  for (const [i, line] of lines.entries()) {
    const [kind, value, target] = line.split(",");
    const rule = live[i];
    if (
      rule?.type !== kinds[kind] ||
      rule.payload !== value ||
      rule.proxy !== target
    )
      throw Error("verify");
  }
}
module.exports = { declared, separate, restore, verifyPrefix };
