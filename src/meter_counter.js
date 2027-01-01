// 以连接 ID 对比相邻两次快照。d/u 是累计下载和上传字节数，dd/du 是本轮新增字节数。
// sample 更新内存，settle 补齐差额，drain 取走批次。实际写库由 TrafficMeter.flush 负责。
const { localDay } = require("./meter_db");
const {
  identifyApp,
  normalizeDomain,
  parseMultiplier,
  cleanLabel,
  classifyRoute,
} = require("./meter_labels");

const { MAX_GAP_SEC } = require("./meter_sampling");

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
      (nowMs < this.lastSampleMs || nowMs - this.lastSampleMs > MAX_GAP_SEC * 1000);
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

    // 第一遍先算字节差，收集缺少进程名的本机端口。一轮只向 Windows 查询一次。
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
        // 首次采样或内核计数回退时先记基线，避免把程序启动前的流量算进来。
        // 在两次正常采样之间新建的连接则从 0 起算。
        beforeD = reset ? d : 0;
        beforeU = reset ? u : 0;
      } else {
        beforeD = old.d;
        beforeU = old.u;
        info = old.info;
        // 长连接跨过订阅切换时，只调整此后增量的归属，已入账的数据保持原样。
        if (info.sub !== sub && info.kind === "proxy") {
          info = { ...info, sub };
        }
      }
      const dd = Math.max(0, d - beforeD);
      const du = Math.max(0, u - beforeU);
      if (dd || du) opts.onActivity?.(a);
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

    // 第二遍把端口查询结果合到增量中。查不到进程仍记账，应用归为“未知应用”。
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

    // 一些短连接在两次采样之间就消失了。用内核总量与逐连接增量的差额对账。
    if (!reset) {
      this.balance[0] += current[0] - this.total[0] - addedD;
      this.balance[1] += current[1] - this.total[1] - addedU;
    }
    // 空闲判定也要包含已结束的短连接。两个来源取较大值，仅用于调频，不重复入账。
    const bytes = reset ? null : Math.max(
      addedD + addedU,
      current[0] - this.total[0] + (current[1] - this.total[1]),
    );
    this.prev = fresh;
    this.total = current;
    this.lastSampleMs = nowMs;
    return bytes;
  }

  // 只把正差额记成“未归属”。负差额留给下一次抵扣，不能凭空扣某个应用的流量。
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

module.exports = { TrafficCounter };
