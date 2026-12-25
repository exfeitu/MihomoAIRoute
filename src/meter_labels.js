// 把一条连接上的原始字段转换成账本维度。这里不读文件，也不累计流量。
// 比如“程序名”和“域名”分别用不同的规则归并，不能从访问的域名反推应用。
const APP_RULES = [
  ["antigravity", "Antigravity"],
  ["clash party", "Clash Party"],
  ["mihomo", "Mihomo"],
  ["visual studio code", "VS Code"],
  ["code.exe", "VS Code"],
  ["codex", "Codex"],
  ["chatgpt", "ChatGPT"],
  ["claude", "Claude"],
  ["cursor.exe", "Cursor"],
  ["windsurf", "Windsurf"],
  ["firefox", "Firefox"],
  ["msedgewebview2", "WebView2"],
  ["msedge.exe", "Edge"],
  ["chrome.exe", "Chrome"],
  ["brave.exe", "Brave"],
  ["arc.exe", "Arc"],
  ["opera.exe", "Opera"],
  ["steam.exe", "Steam"],
  ["steamwebhelper", "Steam"],
  ["workbuddy", "WorkBuddy"],
  ["discord.exe", "Discord"],
  ["telegram.exe", "Telegram"],
  ["wechat.exe", "WeChat"],
  ["weixin.exe", "WeChat"],
  ["qq.exe", "QQ"],
  ["node.exe", "Node.js"],
  ["python.exe", "Python"],
  ["pythonw.exe", "Python"],
  ["git.exe", "Git"],
  ["curl.exe", "curl"],
  ["baidunetdisk", "BaiduNetdisk"],
  ["adrive", "AliyunDrive"],
  ["fdm.exe", "FDM"],
  ["idm.exe", "IDM"],
];

function identifyApp(procPath) {
  if (!procPath) return "";
  const p = String(procPath).toLowerCase().replace(/\//g, "\\");
  for (const [part, name] of APP_RULES) {
    if (p.includes(part)) return name;
  }
  const base = p
    .split("\\")
    .pop()
    .replace(/\.exe$/i, "")
    .slice(0, 64);
  return base || "未知应用";
}

function normalizeDomain(host) {
  const s = String(host || "")
    .toLowerCase()
    .replace(/^\.+|\.+$/g, "");
  if (!/^[a-z0-9.-]{1,253}$/.test(s) || !s.includes(".") || /\d$/.test(s)) {
    return "无域名";
  }
  const a = s.split(".");
  if (
    s.endsWith(".googleapis.com") &&
    a.length >= 3 &&
    /^[a-z0-9-]{1,42}$/.test(a[a.length - 3])
  ) {
    return a.slice(-3).join(".");
  }
  if (
    s.endsWith(".google.com") &&
    a.length >= 3 &&
    [
      "gemini",
      "accounts",
      "aistudio",
      "drive",
      "play",
      "photos",
      "notebooklm",
      "mail",
      "docs",
      "meet",
      "youtube",
    ].includes(a[a.length - 3])
  ) {
    return a.slice(-3).join(".");
  }
  const tld = a[a.length - 1];
  const sld = a[a.length - 2];
  const n =
    tld.length === 2 &&
    ["com", "co", "net", "org", "gov", "edu", "ac"].includes(sld) &&
    a.length >= 3
      ? 3
      : 2;
  return a.slice(-n).join(".").slice(-90);
}

function parseMultiplier(name) {
  const s = String(name || "");
  let m = s.match(/(?<![\d.])(\d+(?:\.\d+)?)\s*(?:倍率|倍|[xX×](?![a-zA-Z]))/);
  if (!m) m = s.match(/(?:倍率|[xX×])\s*[:：]?\s*(\d+(?:\.\d+)?)/);
  if (!m) return 1.0;
  const val = parseFloat(m[1]);
  return Number.isFinite(val) && val >= 0 && val <= 100 ? val : 1.0;
}

function cleanLabel(s) {
  return String(s || "")
    .replace(
      /(?:[a-z]+:\/\/\S+|\b(?:\d{1,3}\.){3}\d{1,3}\b|\S+@\S+|[a-zA-Z0-9_=+-]{27,})/gi,
      "…",
    )
    .slice(0, 96);
}

function classifyRoute(conn, nodeAliases = null) {
  const chain = conn && Array.isArray(conn.chains) ? conn.chains : [];
  if (!chain.length) return { kind: "unassigned", node: "", grp: "" };
  const leaf = String(chain[0] || "");
  const upper = leaf.toUpperCase();
  if (upper === "DIRECT" || upper === "COMPATIBLE") {
    return { kind: "direct", node: "", grp: "" };
  }
  if (upper === "REJECT" || upper === "REJECT-DROP" || upper === "PASS") {
    return { kind: "unassigned", node: "", grp: "" };
  }
  const canonical =
    nodeAliases && nodeAliases.has(leaf) ? nodeAliases.get(leaf) : leaf;
  const grp = chain.length > 1 ? cleanLabel(chain[1]) : "";
  return { kind: "proxy", node: canonical, grp };
}

module.exports = {
  identifyApp,
  normalizeDomain,
  parseMultiplier,
  cleanLabel,
  classifyRoute,
};
