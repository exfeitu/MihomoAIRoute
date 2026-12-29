// 账本有两个数据来源：订阅文件提供套餐和节点别名，控制管道提供实时连接。
// ProfileReader 只读文件。修改分流配置的代码集中在 party.js。
const fs = require("node:fs");
const path = require("node:path");
const http = require("node:http");
const Y = require("yaml");
const { cleanLabel } = require("./meter_labels");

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
        const match = String(p?.name || "").match(
          /距离下次重置剩余\s*[:：]?\s*(\d{1,3})\s*天/,
        );
        if (match) {
          days = Number(match[1]);
          break;
        }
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
  const names = fs.readdirSync(prefix).filter((n) => {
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
  if (globalThis.routeNative) return routeNative.request(pipePath, "/connections");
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

module.exports = { ProfileReader, findMihomoPipe, fetchConnections };
