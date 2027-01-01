// 只复用统计器已看到的流量。不保存域名、连接 ID，也不额外请求 /connections。
const {
  managed: [group],
} = require("./plan");
const minute = 60000;
const active = 5 * minute;
const idle = 30 * minute;
const retry = 30000;
// 与 policy.js 的精确目标对应。共享域名还必须经过统一出口，避免将普通 Google 登录算作活跃。
const domains = new Set([
  "gemini.google.com",
  "gemini.google",
  "gemini.gstatic.com",
  "geminiweb-pa.clients6.google.com",
  "geminiweb-pa.googleapis.com",
  "generativelanguage.googleapis.com",
  "antigravity.google",
  "antigravity.google.com",
  "antigravity.googleapis.com",
  "cloudcode-pa.googleapis.com",
  "daily-cloudcode-pa.googleapis.com",
  "oauth2.googleapis.com",
  "cloudaicompanion.googleapis.com",
  "aicode.googleapis.com",
  "aisandbox-pa.googleapis.com",
  "jetski-webchannel.googleapis.com",
]);

function healthRule(input) {
  const mode = input?.mode;
  if (mode === "adaptive" || mode === "off") return { mode };
  const value = String(input?.value ?? "").trim();
  if (
    mode === "interval" &&
    /^\d{2,5}$/.test(value) &&
    +value >= 30 &&
    +value <= 86400
  )
    return { mode, value: String(+value) };
  throw Error("检测间隔请填 30 至 86400 秒之间的整数。");
}

// 时间从上次探测算起，持续传输不会把截止时间不断向后推。
class HealthClock {
  constructor(rule, now = Date.now()) {
    this.rule = rule;
    this.last = now;
    this.activeUntil = 0;
    this.failures = 0;
  }
  observe(connection, now = Date.now()) {
    if (this.rule.mode !== "adaptive" || !connection.chains?.includes(group))
      return false;
    const m = connection.metadata || {};
    if (
      !domains.has(
        String(m.host || m.sniffHost || "")
          .toLowerCase()
          .replace(/\.$/, ""),
      )
    )
      return false;
    const wake = this.activeUntil <= now;
    this.activeUntil = now + 2 * active;
    return wake;
  }
  period(now) {
    if (this.rule.mode === "off") return Infinity;
    if (this.rule.mode === "interval") return Number(this.rule.value) * 1000;
    // 连续三次失败仍无可用备用时，退到五分钟，避免在断网期间不断拉起内核。
    if (this.failures) return this.failures < 3 ? retry : active;
    return now < this.activeUntil ? active : idle;
  }
  next(now = Date.now()) {
    if (now < this.last) {
      this.last = now;
      this.activeUntil = this.failures = 0;
    }
    return this.last + this.period(now);
  }
}
module.exports = { HealthClock, healthRule, retry };
