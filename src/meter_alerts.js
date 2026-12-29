const fs = require("node:fs");
const path = require("node:path");
const { sanitizeInterval } = require("./meter_sampling");
const { getSubUsageInRange, recentSubRates, localDay } = require("./meter_db");

const GiB = 1024 * 1024 * 1024;
const MiB = 1024 * 1024;

const DEFAULT_SETTINGS = {
  retentionDays: 90,
  sampleIntervalMs: 0,
  alertsEnabled: false,
  cooldownMinutes: 30,
  quotaThresholds: [80, 90, 95],
  appBurstMB: 500,
  appBurstMinutes: 10,
  uploadSpikeMB: 200,
  uploadSpikeMinutes: 10,
  darkMode: false,
  autoRefresh: true,
  subscriptions: {},
};

function sanitizeSettings(raw) {
  const s = { ...DEFAULT_SETTINGS, ...(raw && typeof raw === "object" ? raw : {}) };
  s.retentionDays = Math.max(7, Math.min(3650, Math.round(Number(s.retentionDays) || 90)));
  s.sampleIntervalMs = sanitizeInterval(s.sampleIntervalMs);
  s.alertsEnabled = Boolean(s.alertsEnabled);
  s.cooldownMinutes = Math.max(1, Math.min(1440, Math.round(Number(s.cooldownMinutes) || 30)));
  s.appBurstMB = Math.max(0, Math.min(102400, Math.round(Number(s.appBurstMB) ?? 500)));
  s.appBurstMinutes = Math.max(1, Math.min(120, Math.round(Number(s.appBurstMinutes) || 10)));
  s.uploadSpikeMB = Math.max(0, Math.min(102400, Math.round(Number(s.uploadSpikeMB) ?? 200)));
  s.uploadSpikeMinutes = Math.max(1, Math.min(120, Math.round(Number(s.uploadSpikeMinutes) || 10)));
  s.darkMode = Boolean(s.darkMode);
  s.autoRefresh = Boolean(s.autoRefresh);
  if (Array.isArray(s.quotaThresholds)) {
    s.quotaThresholds = [...new Set(s.quotaThresholds.map((x) => Math.round(Number(x))).filter((x) => x > 0 && x <= 100))].sort((a, b) => a - b);
  } else {
    s.quotaThresholds = [80, 90, 95];
  }
  const subs = {};
  if (s.subscriptions && typeof s.subscriptions === "object") {
    for (const [name, cfg] of Object.entries(s.subscriptions)) {
      if (!name || !cfg || typeof cfg !== "object") continue;
      const budgetGB = cfg.budgetGB != null && cfg.budgetGB !== "" ? Number(cfg.budgetGB) : null;
      const resetDay = cfg.resetDay != null && cfg.resetDay !== "" ? Math.round(Number(cfg.resetDay)) : null;
      const validReset = resetDay >= 1 && resetDay <= 31 ? resetDay : null;
      const billingMode = cfg.billingMode === "usage" ? "usage"
        : cfg.billingMode === "monthly" || validReset ? "monthly" : "auto";
      subs[name] = {
        billingMode,
        budgetGB: budgetGB && budgetGB > 0 ? Math.min(100000, budgetGB) : null,
        resetDay: billingMode === "monthly" ? validReset : null,
      };
    }
  }
  s.subscriptions = subs;
  return s;
}

function loadSettings(filePath) {
  try {
    if (fs.existsSync(filePath)) {
      const text = fs.readFileSync(filePath, "utf8").replace(/^\uFEFF/, "");
      return sanitizeSettings(JSON.parse(text));
    }
  } catch {}
  return sanitizeSettings({});
}

function saveSettings(filePath, settings) {
  const clean = sanitizeSettings(settings);
  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  const tmp = filePath + ".tmp-" + process.pid;
  fs.writeFileSync(tmp, JSON.stringify(clean, null, 2), { mode: 0o600 });
  fs.renameSync(tmp, filePath);
  return clean;
}

function billingCycle(resetDay, nowMs) {
  const now = new Date(nowMs);
  const y = now.getFullYear();
  const m = now.getMonth();
  const day = Math.max(1, Math.min(31, resetDay || 1));

  function makeDate(year, month, targetDay) {
    const maxDay = new Date(year, month + 1, 0).getDate();
    return new Date(year, month, Math.min(targetDay, maxDay), 0, 0, 0, 0);
  }

  let start = makeDate(y, m, day);
  let end;
  if (now < start) {
    end = start;
    start = makeDate(y, m - 1, day);
  } else {
    end = makeDate(y, m + 1, day);
  }
  const elapsedDays = Math.max(1, (nowMs - start.getTime()) / 86400000);
  const remainingDays = Math.max(0.1, (end.getTime() - nowMs) / 86400000);
  return {
    startSec: Math.floor(start.getTime() / 1000),
    endSec: Math.floor(end.getTime() / 1000),
    elapsedDays,
    remainingDays,
  };
}

function normalizeEpochSec(v) {
  const n = Number(v) || 0;
  if (n <= 0) return 0;
  return n > 1e12 ? Math.floor(n / 1000) : Math.floor(n);
}

// 月付要考虑本期重置或到期的时间，按量主要看剩余额度与近期用量。
// 本机采样可能只覆盖部分设备，服务商给出了已用量时优先使用它。
function computeBudgets(quotas, activeSub, settings, db, nowMs = Date.now()) {
  const nowSec = Math.floor(nowMs / 1000);
  const byName = new Map();
  for (const q of quotas || []) {
    byName.set(q.name, q);
  }
  for (const name of Object.keys(settings.subscriptions || {})) {
    if (!byName.has(name)) {
      byName.set(name, { name, used: 0, total: 0, expire: 0, updated: 0 });
    }
  }

  const recent = db ? recentSubRates(db, nowSec) : { rates: new Map(), days: 0 };
  const out = [];
  for (const q of byName.values()) {
    const custom = (settings.subscriptions || {})[q.name] || {};
    const expireSec = normalizeEpochSec(q.expire);
    const updatedSec = normalizeEpochSec(q.updated);
    const hasHint = Number.isInteger(q.resetInDays) && q.resetInDays >= 0 && q.resetInDays <= 31;
    const billingMode = custom.billingMode === "usage" ? "usage"
      : custom.billingMode === "monthly" || custom.resetDay || hasHint ? "monthly" : "auto";
    const monthly = billingMode === "monthly";
    const resetDay = monthly ? custom.resetDay || null : null;
    const cycle = resetDay ? billingCycle(resetDay, nowMs) : null;
    // Countdown belongs to the cached profile timestamp, not to each refresh of the UI.
    const hintedReset = monthly && hasHint && updatedSec ? updatedSec + q.resetInDays * 86400 : 0;
    const resetSec = cycle ? cycle.endSec : hintedReset;
    const expired = expireSec > 0 && expireSec <= nowSec;
    const stale = (cycle && updatedSec > 0 && updatedSec < cycle.startSec) ||
      (resetSec > 0 && resetSec <= nowSec);
    // 先到期就不能把剩余流量摊到更晚的重置日。
    const boundary = resetSec && (!expireSec || resetSec < expireSec) ? resetSec : expireSec;
    const remainingDays = monthly && resetSec && !stale && !expired
      ? Math.ceil((boundary - nowSec) / 86400) : 0;

    const providerUsed = Number(q.used) || 0;
    const providerTotal = Number(q.total) || 0;
    const budgetBytes = custom.budgetGB ? Math.round(custom.budgetGB * GiB) : providerTotal;
    const cycleLocal = db && cycle ? getSubUsageInRange(db, q.name, cycle.startSec, nowSec + 1)
      : { total: 0, bill: 0 };
    const localOnly = !providerTotal && !providerUsed;
    const usageKnown = !stale && (!localOnly || !!cycle);
    const usedBytes = localOnly ? cycleLocal.bill : providerUsed;
    const hasBalance = usageKnown && budgetBytes > 0;
    const remainingBytes = hasBalance ? Math.max(0, budgetBytes - usedBytes) : 0;
    const percent = hasBalance ? (usedBytes / budgetBytes) * 100 : 0;
    const dailyAllowanceBytes = remainingDays ? remainingBytes / remainingDays : 0;
    let dailyAvgBytes = 0;
    // 没有足够样本时保留空日期，避免把未知用量误报成确定的耗尽时间。
    let exhaustDate = "";
    if (hasBalance && !expired && (billingMode === "usage" || remainingDays)) {
      if (cycle) {
        const sampleSec = !localOnly && updatedSec ? Math.min(nowSec, updatedSec) : nowSec;
        const elapsed = (sampleSec - cycle.startSec) / 86400;
        if (elapsed >= 1) dailyAvgBytes = usedBytes / elapsed;
      } else {
        dailyAvgBytes = recent.rates.get(q.name) || 0;
      }
      if (remainingBytes > 0 && dailyAvgBytes > 0) {
        const estimate = nowSec + remainingBytes / dailyAvgBytes * 86400;
        if ((!boundary || estimate < boundary) && estimate <= nowSec + 365 * 86400) {
          exhaustDate = localDay(estimate);
        }
      }
    }

    out.push({
      billingMode,
      usageKnown,
      localOnly,
      expired,
      stale: !!stale,
      resetDate: resetSec > nowSec ? localDay(resetSec) : "",
      deadlineDate: remainingDays ? localDay(boundary) : "",
      deadlineIsExpiry: !!remainingDays && boundary === expireSec,
      sampleDays: cycle ? 0 : recent.days,
      name: q.name,
      active: q.name === activeSub,
      usedBytes,
      totalBytes: budgetBytes,
      providerTotalBytes: providerTotal,
      remainingBytes,
      percent: Math.round(percent * 10) / 10,
      expireSec,
      expireDate: expireSec > 0 ? localDay(expireSec) : "",
      updatedSec,
      resetDay: resetDay || 0,
      customBudgetGB: custom.budgetGB || 0,
      localCycleBytes: cycleLocal.total,
      localCycleBillBytes: cycleLocal.bill,
      dailyAvgBytes: Math.round(dailyAvgBytes),
      dailyAllowanceBytes: Math.round(dailyAllowanceBytes),
      remainingDays,
      exhaustDate,
    });
  }

  out.sort((a, b) => Number(b.active) - Number(a.active) || b.totalBytes - a.totalBytes);
  return out;
}

class AlertEngine {
  constructor() {
    this.buckets = []; // [{ ts, apps: Map<app, bytes>, upload: bytes }]
    this.cooldowns = new Map(); // key -> lastAlertMs
  }

  recordDelta(app, downBytes, upBytes, nowMs = Date.now()) {
    const sec = Math.floor(nowMs / 10000) * 10000;
    let bucket = this.buckets.length ? this.buckets[this.buckets.length - 1] : null;
    if (!bucket || bucket.ts !== sec) {
      bucket = { ts: sec, apps: new Map(), upload: 0 };
      this.buckets.push(bucket);
    }
    const tot = (downBytes || 0) + (upBytes || 0);
    if (app && tot > 0) {
      bucket.apps.set(app, (bucket.apps.get(app) || 0) + tot);
    }
    if (upBytes > 0) {
      bucket.upload += upBytes;
    }
    // Keep at most 2 hours of 10s buckets
    const cutoff = nowMs - 2 * 3600 * 1000;
    while (this.buckets.length && this.buckets[0].ts < cutoff) {
      this.buckets.shift();
    }
  }

  canFire(key, cooldownMin, nowMs) {
    const last = this.cooldowns.get(key) || 0;
    if (nowMs - last < cooldownMin * 60000) return false;
    this.cooldowns.set(key, nowMs);
    return true;
  }

  evaluate(budgets, settings, nowMs = Date.now()) {
    if (!settings.alertsEnabled) return [];
    const alerts = [];
    const cd = settings.cooldownMinutes || 30;

    // 1. Quota threshold alerts (80%, 90%, 95%)
    for (const b of budgets || []) {
      if (b.expired || !b.totalBytes || b.percent <= 0) continue;
      let highest = 0;
      for (const th of settings.quotaThresholds || []) {
        if (b.percent >= th) highest = th;
      }
      if (highest > 0) {
        const key = `quota:${b.name}:${highest}`;
        if (this.canFire(key, Math.max(cd, 120), nowMs)) {
          const usedG = (b.usedBytes / GiB).toFixed(1);
          const totG = (b.totalBytes / GiB).toFixed(1);
          alerts.push({
            key,
            level: highest >= 95 ? "error" : "warning",
            title: `订阅流量达到 ${highest}%`,
            body: `${b.name} 已用 ${usedG} / ${totG} GiB (${b.percent.toFixed(1)}%)` +
              (b.exhaustDate ? `，预计 ${b.exhaustDate} 耗尽` : ""),
          });
        }
      }
    }

    // 2. Single-app burst alert
    if (settings.appBurstMB > 0) {
      const winMs = (settings.appBurstMinutes || 10) * 60000;
      const since = nowMs - winMs;
      const appTotals = new Map();
      for (const bk of this.buckets) {
        if (bk.ts < since) continue;
        for (const [app, bytes] of bk.apps.entries()) {
          appTotals.set(app, (appTotals.get(app) || 0) + bytes);
        }
      }
      const limit = settings.appBurstMB * MiB;
      for (const [app, bytes] of appTotals.entries()) {
        if (bytes >= limit) {
          const key = `app_burst:${app}`;
          if (this.canFire(key, cd, nowMs)) {
            alerts.push({
              key,
              level: "warning",
              title: "应用代理流量突增",
              body: `${app} 在最近 ${settings.appBurstMinutes} 分钟内消耗 ${(bytes / MiB).toFixed(0)} MiB 代理流量`,
            });
          }
        }
      }
    }

    // 3. Abnormal upload spike alert
    if (settings.uploadSpikeMB > 0) {
      const winMs = (settings.uploadSpikeMinutes || 10) * 60000;
      const since = nowMs - winMs;
      let upTotal = 0;
      for (const bk of this.buckets) {
        if (bk.ts >= since) upTotal += bk.upload;
      }
      if (upTotal >= settings.uploadSpikeMB * MiB) {
        const key = "upload_spike";
        if (this.canFire(key, cd, nowMs)) {
          alerts.push({
            key,
            level: "warning",
            title: "代理上传流量异常",
            body: `最近 ${settings.uploadSpikeMinutes} 分钟代理上传 ${(upTotal / MiB).toFixed(0)} MiB，请检查是否有大文件同步或备份`,
          });
        }
      }
    }

    return alerts;
  }
}

module.exports = {
  DEFAULT_SETTINGS,
  sanitizeSettings,
  loadSettings,
  saveSettings,
  billingCycle,
  computeBudgets,
  AlertEngine,
};
