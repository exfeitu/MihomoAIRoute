// 流量账本的入口。沿 loop → sample → flush 看数据怎么写入，沿 query 看界面怎么取数。
const path = require("node:path");
const labels = require("./meter_labels");
const {
  ProfileReader,
  findMihomoPipe,
  fetchConnections,
} = require("./meter_source");
const { TrafficCounter } = require("./meter_counter");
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
    this.paused = process.env.AIROUTE_RESTORE_METER_PAUSE === "1";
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

    // 首次遇到旧版数据库时尝试迁移，已迁移的记录由 migrateLegacy 去重。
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

  // 等本轮读取和归属完成才安排下一轮，避免两次异步采样同时修改同一份基线。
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
      if (!this.pipe)
        throw Object.assign(new Error("no_pipe"), { code: "ENOENT" });
      const snap = await fetchConnections(this.pipe);
      await this.counter.sample(snap, this.profile.name, nowSec, {
        nodeAliases: this.profile.nodeAliases,
        resolvePorts: this.resolvePorts,
        onDelta: this.settings.alertsEnabled
          ? (app, dd, du, ms) => this.alerts.recordDelta(app, dd, du, ms)
          : null,
      });
      if (
        this.prevOkSec > 0 &&
        nowSec > this.prevOkSec &&
        nowSec - this.prevOkSec < 5
      ) {
        this.spanSec += nowSec - this.prevOkSec;
      }
      this.prevOkSec = nowSec;
      this.state = "running";
    } catch (err) {
      this.state =
        err && (err.code === "ENOENT" || err.message === "no_pipe")
          ? "waiting"
          : "waiting";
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
    if (
      nowSec - this.lastSaveSec >= saveInterval ||
      nowSec < this.lastSaveSec
    ) {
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
    // 首页需要即时数字，把内存里尚未写入 SQLite 的部分加到今天的统计上。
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
    // 只在采集中评估已开启的提醒，沿用 AlertEngine 的阈值和冷却时间。
    if (this.settings.alertsEnabled && !this.paused && this.state === "running") {
      for (const alert of this.alerts.evaluate(budgets, this.settings, nowSec * 1000))
        this.emit({ type: "meter_alert", alert });
    }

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

  // 报表和 CSV 都先把最新增量写入数据库，不能像首页那样再加一遍内存中的数据。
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
    const wasEnabled = this.settings.alertsEnabled;
    this.settings = saveSettings(this.settingsPath, {
      ...this.settings,
      ...newSettings,
    });
    if (wasEnabled && !this.settings.alertsEnabled) this.alerts = new AlertEngine();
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

// 保留原有导出，已有调用方仍可直接从 meter 导入这些函数和类。
module.exports = { ...labels, ProfileReader, TrafficCounter, TrafficMeter };
