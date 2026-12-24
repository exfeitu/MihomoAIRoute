const fs = require("node:fs");
const path = require("node:path");
const http = require("node:http");
const Y = require("yaml");
const {
  localDay,
  openDb,
  migrateLegacy,
  flushPending,
  pruneDb,
  getTodaySummary,
  queryReport,
  buildCsv,
} = require("./meter_db");
const {
  loadSettings,
  saveSettings,
  computeBudgets,
  AlertEngine,
} = require("./meter_alerts");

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
  const base = p.split("\\").pop().replace(/\.exe$/i, "").slice(0, 64);
  return base || "未知应用";
}

function normalizeDomain(host) {
  const s = String(host || "").toLowerCase().replace(/^\.+|\.+$/g, "");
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

class ProfileReader {
  constructor(partyDir) {
    this.partyDir = partyDir;
    this.profilePath = path.join(partyDir, "profile.yaml");
    this.name = "未识别订阅";
    this.currentId = "";
    this.quotas = [];
    this.nodeAliases = new Map();
    this.mtimeMs = 0;
    this.ok = false;
  }

  read() {
    try {
      const stat = fs.statSync(this.profilePath);
      if (this.mtimeMs === stat.mtimeMs && this.ok) return false;
      const doc = Y.parse(fs.readFileSync(this.profilePath, "utf8"), {
        logLevel: "silent",
      });
      const items = Array.isArray(doc?.items) ? doc.items : [];
      const active = items.find((i) => i && i.id === doc.current);
      this.currentId = active ? String(active.id || "") : "";
      this.name = active ? cleanLabel(active.name) : "未识别订阅";
      this.quotas = [];
      this.nodeAliases.clear();
      for (const it of items) {
        if (!it || !it.name) continue;
        const e = it.extra || {};
        const total = Number(e.total) || 0;
        const used = (Number(e.upload) || 0) + (Number(e.download) || 0);
        const expire = Number(e.expire) || 0;
        const updated = Number(it.updated) || 0;
        const resetInDays = this.readProfileHints(it.id, it === active);
        if (total > 0 || used > 0 || resetInDays != null) {
          this.quotas.push({
            name: cleanLabel(it.name),
            used,
            total,
            expire,
            updated,
            resetInDays,
          });
        }
      }
      this.mtimeMs = stat.mtimeMs;
      this.ok = true;
      return true;
    } catch {
      this.mtimeMs = 0;
      this.ok = false;
      this.name = "未识别订阅";
      this.quotas = [];
      this.nodeAliases.clear();
      return false;
    }
  }

  readProfileHints(profileId, active) {
    if (!profileId || !/^[\w-]+$/.test(profileId)) return;
    try {
      const pFile = path.join(this.partyDir, "profiles", profileId + ".yaml");
      if (!fs.existsSync(pFile)) return;
      const cfg = Y.parse(fs.readFileSync(pFile, "utf8"), {
        logLevel: "silent",
      });
      const proxies = Array.isArray(cfg?.proxies) ? cfg.proxies : [];
      let days;
      for (const p of proxies) {
        const match = String(p?.name || "").match(/距离下次重置剩余\s*[:：]?\s*(\d{1,3})\s*天/);
        if (match) { days = Number(match[1]); break; }
      }
      if (!active) return days;
      const firstByEndpoint = new Map();
      for (const p of proxies) {
        if (!p || !p.name || !p.server || !p.port || !p.type) continue;
        const key = `${p.type}|${p.server}|${p.port}`;
        if (!firstByEndpoint.has(key)) {
          firstByEndpoint.set(key, String(p.name));
        } else {
          this.nodeAliases.set(String(p.name), firstByEndpoint.get(key));
        }
      }
      return days;
    } catch {}
  }
}

function findMihomoPipe() {
  const prefix = "\\\\.\\pipe\\";
  const user = String(process.env.USERNAME || "").toLowerCase();
  const names = fs
    .readdirSync(prefix)
    .filter((n) => {
      const low = n.toLowerCase();
      return (
        low.startsWith("mihomoparty\\mihomo-") &&
        (!user || low.includes("-" + user + "-"))
      );
    });
  if (names.length !== 1) return null;
  return prefix + names[0];
}

function fetchConnections(pipePath) {
  return new Promise((resolve, reject) => {
    const req = http.request(
      {
        socketPath: pipePath,
        path: "/connections",
        method: "GET",
        agent: false,
        timeout: 4000,
      },
      (res) => {
        const chunks = [];
        let size = 0;
        res.on("data", (c) => {
          size += c.length;
          if (size <= 50 * 1024 * 1024) chunks.push(c);
        });
        res.on("end", () => {
          if (res.statusCode !== 200) {
            return reject(new Error("http_" + res.statusCode));
          }
          try {
            resolve(JSON.parse(Buffer.concat(chunks).toString("utf8")));
          } catch (e) {
            reject(e);
          }
        });
      },
    );
    req.on("timeout", () => req.destroy(new Error("timeout")));
    req.on("error", reject);
    req.end();
  });
}

class TrafficCounter {
  constructor() {
    this.prev = null; // Map<connId, { d, u, info }>
    this.total = null; // [downloadTotal, uploadTotal]
    this.pending = new Map(); // keyStr -> { day, slot, sub, grp, kind, app, host, node, mult, d, u }
    this.balance = [0, 0];
    this.lastSampleMs = 0;
    this.downSpeed = 0;
    this.upSpeed = 0;
  }

  add(row, dd, du) {
    if (dd <= 0 && du <= 0) return;
    const key = `${row.day}\0${row.slot}\0${row.sub}\0${row.grp}\0${row.kind}\0${row.app}\0${row.host}\0${row.node}\0${row.mult}`;
    let cur = this.pending.get(key);
    if (!cur) {
      cur = { ...row, d: 0, u: 0 };
      this.pending.set(key, cur);
    }
    cur.d += dd;
    cur.u += du;
  }

  async sample(snap, sub, nowSec, opts = {}) {
    const { nodeAliases = null, resolvePorts = null, onDelta = null } = opts;
    const nowMs = nowSec * 1000;
    const current = [
      Number(snap.downloadTotal) || 0,
      Number(snap.uploadTotal) || 0,
    ];
    const slot = Math.floor(nowSec / 300) * 300;
    const day = localDay(nowSec);

    const timeJump =
      this.lastSampleMs > 0 &&
      (nowMs < this.lastSampleMs || nowMs - this.lastSampleMs > 15000);
    const reset =
      this.total === null ||
      current[0] < this.total[0] ||
      current[1] < this.total[1];

    if (!reset && !timeJump && this.lastSampleMs > 0) {
      const dt = Math.max(0.1, (nowMs - this.lastSampleMs) / 1000);
      this.downSpeed = Math.round(Math.max(0, current[0] - this.total[0]) / dt);
      this.upSpeed = Math.round(Math.max(0, current[1] - this.total[1]) / dt);
    } else {
      this.downSpeed = 0;
      this.upSpeed = 0;
    }

    const conns = Array.isArray(snap.connections) ? snap.connections : [];

    // First pass: find connections that need port-to-process resolution
    const needTcp = [];
    const needUdp = [];
    const connMeta = [];
    for (const a of conns) {
      const id = a.id;
      const m = a.metadata || {};
      const d = Number(a.download) || 0;
      const u = Number(a.upload) || 0;
      const old = reset || !this.prev ? null : this.prev.get(id);
      let info;
      let beforeD = 0;
      let beforeU = 0;
      if (!old) {
        const { kind, node, grp } = classifyRoute(a, nodeAliases);
        info = {
          sub,
          grp: kind === "proxy" ? grp : "",
          kind,
          app: "",
          host: "",
          mult: 1.0,
          node: "",
        };
        if (kind === "proxy") {
          info.host = normalizeDomain(m.host || m.sniffHost || "");
          info.mult = parseMultiplier(node);
          info.node = /剩余流量|到期时间|距离下次重置/.test(node)
            ? "订阅信息条目"
            : cleanLabel(node);
        }
        beforeD = reset ? d : 0;
        beforeU = reset ? u : 0;
      } else {
        beforeD = old.d;
        beforeU = old.u;
        info = old.info;
        // Update subscription if user switched subscription mid-connection
        if (info.sub !== sub && info.kind === "proxy") {
          info = { ...info, sub };
        }
      }
      const dd = Math.max(0, d - beforeD);
      const du = Math.max(0, u - beforeU);
      let needLookup = null;
      if (info.kind === "proxy" && !info.app && (!old || dd + du > 0)) {
        const directPath = m.processPath || m.process || "";
        if (directPath) {
          info.app = identifyApp(directPath);
        } else if (
          resolvePorts &&
          ["127.0.0.1", "::1", "::ffff:127.0.0.1"].includes(m.sourceIP)
        ) {
          const srcPort = Number(m.sourcePort) || 0;
          const dstPort = Number(m.inboundPort) || 0;
          if (m.network === "tcp" && srcPort > 0 && dstPort > 0) {
            needTcp.push([srcPort, dstPort]);
            needLookup = { net: "tcp", key: `${srcPort}:${dstPort}` };
          } else if (m.network === "udp" && srcPort > 0) {
            needUdp.push(srcPort);
            needLookup = { net: "udp", key: String(srcPort) };
          }
        }
      }
      connMeta.push({ id, d, u, dd, du, info, needLookup });
    }

    let resolved = null;
    if (resolvePorts && (needTcp.length || needUdp.length)) {
      try {
        resolved = await resolvePorts({ tcp: needTcp, udp: needUdp });
      } catch {
        resolved = null;
      }
    }

    const fresh = new Map();
    let addedD = 0;
    let addedU = 0;
    for (const item of connMeta) {
      const { id, d, u, dd, du, info, needLookup } = item;
      if (needLookup && resolved) {
        const procPath =
          needLookup.net === "tcp"
            ? resolved.tcp?.[needLookup.key]
            : resolved.udp?.[needLookup.key];
        if (procPath) info.app = identifyApp(procPath);
      }
      fresh.set(id, { d, u, info });
      if (dd + du <= 0) continue;
      const appName = info.app || (info.kind === "proxy" ? "未知应用" : "");
      this.add(
        {
          day,
          slot,
          sub: info.sub,
          grp: info.grp,
          kind: info.kind,
          app: appName,
          host: info.host,
          node: info.node,
          mult: info.mult,
        },
        dd,
        du,
      );
      addedD += dd;
      addedU += du;
      if (onDelta && info.kind === "proxy") {
        onDelta(appName, dd, du, nowMs);
      }
    }

    if (!reset) {
      this.balance[0] += current[0] - this.total[0] - addedD;
      this.balance[1] += current[1] - this.total[1] - addedU;
    }
    this.prev = fresh;
    this.total = current;
    this.lastSampleMs = nowMs;
  }

  settle(sub, nowSec) {
    if (this.balance[0] > 0 || this.balance[1] > 0) {
      const gd = Math.max(0, this.balance[0]);
      const gu = Math.max(0, this.balance[1]);
      if (gd + gu > 0) {
        this.add(
          {
            day: localDay(nowSec),
            slot: Math.floor(nowSec / 300) * 300,
            sub,
            grp: "",
            kind: "unassigned",
            app: "",
            host: "",
            node: "",
            mult: 1.0,
          },
          gd,
          gu,
        );
        this.balance[0] -= gd;
        this.balance[1] -= gu;
      }
    }
  }

  drain() {
    const out = [...this.pending.values()];
    this.pending.clear();
    return out;
  }

  reset() {
    this.prev = null;
    this.total = null;
    this.balance = [0, 0];
    this.downSpeed = 0;
    this.upSpeed = 0;
    this.lastSampleMs = 0;
  }
}

class TrafficMeter {
  constructor(opts) {
    this.home = opts.home;
    this.party = opts.party;
    this.emit = opts.emit;
    this.resolvePorts = opts.resolvePorts || null;
    this.dbPath = path.join(this.home, "meter.sqlite");
    this.settingsPath = path.join(this.home, "meter_settings.json");
    this.legacyPath =
      opts.legacyPath ||
      path.join(
        process.env.LOCALAPPDATA || "",
        "ClashUsageMeter",
        "data",
        "meter.sqlite",
      );
    this.db = openDb(this.dbPath);
    this.settings = loadSettings(this.settingsPath);
    this.counter = new TrafficCounter();
    this.profile = new ProfileReader(this.party);
    this.alerts = new AlertEngine();
    this.paused = false;
    this.stopped = false;
    this.state = "waiting";
    this.pipe = null;
    this.spanSec = 0;
    this.prevOkSec = 0;
    this.lastSaveSec = 0;
    this.lastEmitSec = 0;
    this.lastProfileSec = 0;
    this.lastDay = localDay(Math.floor(Date.now() / 1000));
    this.timer = null;

    // Auto-migrate legacy database once if present
    try {
      migrateLegacy(this.db, this.legacyPath, {
        backupDir: path.join(this.home, "backups"),
      });
    } catch {}
    try {
      pruneDb(this.db, this.settings.retentionDays);
    } catch {}
  }

  start() {
    this.stopped = false;
    this.scheduleNext(50);
  }

  scheduleNext(delayMs) {
    if (this.stopped) return;
    if (this.timer) clearTimeout(this.timer);
    this.timer = setTimeout(() => this.loop(), delayMs);
  }

  async loop() {
    if (this.stopped) return;
    const nowSec = Date.now() / 1000;
    if (this.paused) {
      this.state = "paused";
      if (nowSec - this.lastEmitSec >= 3) {
        this.emitStatus(nowSec);
        this.lastEmitSec = nowSec;
      }
      this.scheduleNext(1000);
      return;
    }

    try {
      if (nowSec - this.lastProfileSec >= 2 || !this.profile.ok) {
        this.profile.read();
        this.lastProfileSec = nowSec;
      }
      if (!this.pipe) this.pipe = findMihomoPipe();
      if (!this.pipe) throw Object.assign(new Error("no_pipe"), { code: "ENOENT" });
      const snap = await fetchConnections(this.pipe);
      await this.counter.sample(snap, this.profile.name, nowSec, {
        nodeAliases: this.profile.nodeAliases,
        resolvePorts: this.resolvePorts,
        onDelta: (app, dd, du, ms) => this.alerts.recordDelta(app, dd, du, ms),
      });
      if (this.prevOkSec > 0 && nowSec > this.prevOkSec && nowSec - this.prevOkSec < 5) {
        this.spanSec += nowSec - this.prevOkSec;
      }
      this.prevOkSec = nowSec;
      this.state = "running";
    } catch (err) {
      this.state = err && (err.code === "ENOENT" || err.message === "no_pipe") ? "waiting" : "waiting";
      this.pipe = null;
      this.counter.reset();
      this.prevOkSec = 0;
    }

    const todayStr = localDay(nowSec);
    if (todayStr !== this.lastDay) {
      try {
        pruneDb(this.db, this.settings.retentionDays, nowSec);
      } catch {}
      this.lastDay = todayStr;
    }

    const saveInterval = this.state === "running" ? 8 : 15;
    if (nowSec - this.lastSaveSec >= saveInterval || nowSec < this.lastSaveSec) {
      this.flush(nowSec);
      this.lastSaveSec = nowSec;
    }

    if (nowSec - this.lastEmitSec >= 1.5 || nowSec < this.lastEmitSec) {
      this.emitStatus(nowSec);
      this.lastEmitSec = nowSec;
    }

    this.scheduleNext(this.state === "running" ? 500 : 3000);
  }

  flush(nowSec = Date.now() / 1000) {
    try {
      this.counter.settle(this.profile.name, nowSec);
      const entries = this.counter.drain();
      flushPending(this.db, entries, this.spanSec, nowSec);
      this.spanSec = 0;
    } catch {}
  }

  emitStatus(nowSec = Date.now() / 1000) {
    const today = getTodaySummary(this.db, Math.floor(nowSec));
    // Add in-memory pending proxy bytes for instant UI freshness
    for (const row of this.counter.pending.values()) {
      if (row.day !== localDay(nowSec)) continue;
      if (row.kind === "proxy") {
        today.proxyD += row.d;
        today.proxyU += row.u;
        today.proxyTotal += row.d + row.u;
        today.billTotal += Math.round((row.d + row.u) * row.mult);
      } else if (row.kind === "direct") {
        today.directTotal += row.d + row.u;
      } else {
        today.unassignedTotal += row.d + row.u;
      }
    }

    const budgets = computeBudgets(
      this.profile.quotas,
      this.profile.name,
      this.settings,
      this.db,
      nowSec * 1000,
    );
    const activeBudget = budgets.find((b) => b.active) || null;

    this.emit({
      type: "meter_status",
      status: this.state,
      paused: this.paused,
      sub: this.profile.ok ? this.profile.name : "",
      downSpeed: this.counter.downSpeed,
      upSpeed: this.counter.upSpeed,
      today,
      activeBudget,
      budgets,
      updatedAt: Math.floor(nowSec),
    });
  }

  pause() {
    if (this.paused) return;
    this.flush();
    this.counter.reset();
    this.paused = true;
    this.state = "paused";
    this.emitStatus();
  }

  resume() {
    if (!this.paused) return;
    this.paused = false;
    this.counter.reset();
    this.state = "waiting";
    this.scheduleNext(50);
  }

  query(params) {
    this.flush();
    const report = queryReport(this.db, params);
    const budgets = computeBudgets(
      this.profile.quotas,
      this.profile.name,
      this.settings,
      this.db,
    );
    return {
      ...report,
      budgets,
      activeSub: this.profile.ok ? this.profile.name : "",
      status: this.state,
      paused: this.paused,
      downSpeed: this.counter.downSpeed,
      upSpeed: this.counter.upSpeed,
      settings: this.settings,
    };
  }

  exportCsv(params) {
    this.flush();
    return buildCsv(this.db, params);
  }

  updateSettings(newSettings) {
    this.settings = saveSettings(this.settingsPath, { ...this.settings, ...newSettings });
    try {
      pruneDb(this.db, this.settings.retentionDays);
    } catch {}
    this.emitStatus();
    return this.settings;
  }

  stop() {
    this.stopped = true;
    if (this.timer) {
      clearTimeout(this.timer);
      this.timer = null;
    }
    this.flush();
    try {
      this.db.close();
    } catch {}
  }
}

module.exports = {
  identifyApp,
  normalizeDomain,
  parseMultiplier,
  cleanLabel,
  classifyRoute,
  ProfileReader,
  TrafficCounter,
  TrafficMeter,
};
