const fs = require("node:fs");
const path = require("node:path");
const { DatabaseSync } = require("node:sqlite");

function localDay(sec) {
  const d = new Date(sec * 1000);
  const y = d.getFullYear();
  const m = String(d.getMonth() + 1).padStart(2, "0");
  const day = String(d.getDate()).padStart(2, "0");
  return `${y}-${m}-${day}`;
}

function openDb(dbPath) {
  fs.mkdirSync(path.dirname(dbPath), { recursive: true });
  const db = new DatabaseSync(dbPath);
  db.exec(`
    PRAGMA journal_mode = WAL;
    PRAGMA synchronous = NORMAL;
    PRAGMA busy_timeout = 10000;
    CREATE TABLE IF NOT EXISTS usage(
      day TEXT NOT NULL,
      slot INTEGER NOT NULL,
      sub TEXT NOT NULL,
      grp TEXT NOT NULL DEFAULT '',
      kind TEXT NOT NULL,
      app TEXT NOT NULL,
      host TEXT NOT NULL,
      node TEXT NOT NULL,
      mult REAL NOT NULL,
      d INTEGER NOT NULL,
      u INTEGER NOT NULL,
      PRIMARY KEY(day, slot, sub, grp, kind, app, host, node, mult)
    ) WITHOUT ROWID;
    CREATE TABLE IF NOT EXISTS coverage(
      day TEXT PRIMARY KEY,
      first INTEGER NOT NULL,
      last INTEGER NOT NULL,
      seconds INTEGER NOT NULL
    );
    CREATE TABLE IF NOT EXISTS meta(
      k TEXT PRIMARY KEY,
      v INTEGER NOT NULL
    );
  `);
  const nowSec = Math.floor(Date.now() / 1000);
  db.prepare("INSERT OR IGNORE INTO meta(k, v) VALUES('since', ?)").run(nowSec);
  return db;
}

function migrateLegacy(db, legacyPath, opts = {}) {
  const { backupDir = null, force = false } = opts;
  if (!legacyPath || !fs.existsSync(legacyPath)) {
    return { migrated: false, reason: "not_found", rows: 0 };
  }
  const done = db
    .prepare("SELECT v FROM meta WHERE k = 'migrated_legacy'")
    .get();
  if (done && done.v >= 1 && !force) {
    return { migrated: false, reason: "already_migrated", rows: 0 };
  }

  const tmpBase = backupDir || path.dirname(legacyPath);
  fs.mkdirSync(tmpBase, { recursive: true });
  const tmpDir = fs.mkdtempSync(path.join(tmpBase, "legacy-mig-"));
  let legacy = null;
  let backupFile = null;
  try {
    for (const ext of ["", "-wal", "-shm"]) {
      const f = legacyPath + ext;
      if (fs.existsSync(f)) {
        fs.copyFileSync(f, path.join(tmpDir, "meter.sqlite" + ext));
      }
    }
    legacy = new DatabaseSync(path.join(tmpDir, "meter.sqlite"));
    if (backupDir) {
      fs.mkdirSync(backupDir, { recursive: true });
      const stamp = new Date().toISOString().replace(/[:.]/g, "-");
      backupFile = path.join(backupDir, `legacy-meter-${stamp}.sqlite`);
      legacy.exec(`VACUUM INTO '${backupFile.replace(/'/g, "''")}'`);
    }

    const cols = legacy
      .prepare("PRAGMA table_info(usage)")
      .all()
      .map((c) => c.name);
    const hasGrp = cols.includes("grp");
    const usageRows = legacy
      .prepare(
        hasGrp
          ? "SELECT day, slot, sub, grp, kind, app, host, node, mult, d, u FROM usage"
          : "SELECT day, slot, sub, '' AS grp, kind, app, host, node, mult, d, u FROM usage",
      )
      .all();
    const covRows = legacy
      .prepare("SELECT day, first, last, seconds FROM coverage")
      .all();
    const sinceRow = legacy
      .prepare("SELECT v FROM meta WHERE k = 'since'")
      .get();

    const insUsage = db.prepare(
      force
        ? `INSERT INTO usage(day, slot, sub, grp, kind, app, host, node, mult, d, u)
           VALUES(?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
           ON CONFLICT(day, slot, sub, grp, kind, app, host, node, mult)
           DO UPDATE SET d = MAX(d, excluded.d), u = MAX(u, excluded.u)`
        : `INSERT OR IGNORE INTO usage(day, slot, sub, grp, kind, app, host, node, mult, d, u)
           VALUES(?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`,
    );
    const insCov = db.prepare(
      `INSERT INTO coverage(day, first, last, seconds)
       VALUES(?, ?, ?, ?)
       ON CONFLICT(day) DO UPDATE SET
         first = MIN(first, excluded.first),
         last = MAX(last, excluded.last),
         seconds = MAX(seconds, excluded.seconds)`,
    );

    db.exec("BEGIN");
    try {
      for (const r of usageRows) {
        insUsage.run(
          r.day,
          r.slot,
          r.sub,
          r.grp || "",
          r.kind,
          r.app,
          r.host,
          r.node,
          r.mult,
          r.d,
          r.u,
        );
      }
      for (const c of covRows) {
        insCov.run(c.day, c.first, c.last, c.seconds);
      }
      if (sinceRow && sinceRow.v > 0) {
        db.prepare(
          "UPDATE meta SET v = MIN(v, ?) WHERE k = 'since'",
        ).run(sinceRow.v);
      }
      db.prepare(
        "INSERT OR REPLACE INTO meta(k, v) VALUES('migrated_legacy', ?)",
      ).run(Math.floor(Date.now() / 1000));
      db.exec("COMMIT");
    } catch (err) {
      db.exec("ROLLBACK");
      throw err;
    }
    return {
      migrated: true,
      rows: usageRows.length,
      coverageRows: covRows.length,
      backupFile,
    };
  } finally {
    if (legacy) {
      try {
        legacy.close();
      } catch {}
    }
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
}

// usage 记录分组字节数，coverage 记录实际采样时长。放在同一个事务里，避免算日均时分子和分母不一致。
function flushPending(db, entries, spanSec, nowSec) {
  if (!entries.length && !(spanSec > 0)) return;
  const insUsage = db.prepare(
    `INSERT INTO usage(day, slot, sub, grp, kind, app, host, node, mult, d, u)
     VALUES(?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
     ON CONFLICT(day, slot, sub, grp, kind, app, host, node, mult)
     DO UPDATE SET d = d + excluded.d, u = u + excluded.u`,
  );
  const insCov = db.prepare(
    `INSERT INTO coverage(day, first, last, seconds)
     VALUES(?, ?, ?, ?)
     ON CONFLICT(day) DO UPDATE SET
       last = MAX(last, excluded.last),
       seconds = seconds + excluded.seconds`,
  );
  db.exec("BEGIN");
  try {
    for (const row of entries) {
      insUsage.run(
        row.day,
        row.slot,
        row.sub,
        row.grp,
        row.kind,
        row.app,
        row.host,
        row.node,
        row.mult,
        row.d,
        row.u,
      );
    }
    if (spanSec > 0) {
      const today = localDay(nowSec);
      insCov.run(
        today,
        Math.floor(nowSec - spanSec),
        Math.floor(nowSec),
        Math.round(spanSec),
      );
    }
    db.exec("COMMIT");
  } catch (err) {
    db.exec("ROLLBACK");
    throw err;
  }
}

function pruneDb(db, retentionDays = 90, nowSec = Math.floor(Date.now() / 1000)) {
  const days = Math.max(7, Math.min(3650, Number(retentionDays) || 90));
  const cutoff = localDay(nowSec - (days - 1) * 86400);
  db.exec("BEGIN");
  try {
    db.prepare("DELETE FROM usage WHERE day < ?").run(cutoff);
    db.prepare("DELETE FROM coverage WHERE day < ?").run(cutoff);
    db.exec("COMMIT");
  } catch (err) {
    db.exec("ROLLBACK");
    throw err;
  }
  return cutoff;
}

function getSince(db) {
  const r = db.prepare("SELECT v FROM meta WHERE k = 'since'").get();
  return r ? r.v : Math.floor(Date.now() / 1000);
}

function getTodaySummary(db, nowSec = Math.floor(Date.now() / 1000), sub = "") {
  const day = localDay(nowSec);
  const sql = sub
    ? "SELECT kind, SUM(d) AS d, SUM(u) AS u, SUM((d + u) * mult) AS bill FROM usage WHERE day = ? AND sub = ? GROUP BY kind"
    : "SELECT kind, SUM(d) AS d, SUM(u) AS u, SUM((d + u) * mult) AS bill FROM usage WHERE day = ? GROUP BY kind";
  const rows = sub ? db.prepare(sql).all(day, sub) : db.prepare(sql).all(day);
  const res = {
    proxyD: 0,
    proxyU: 0,
    proxyTotal: 0,
    billTotal: 0,
    directTotal: 0,
    unassignedTotal: 0,
  };
  for (const r of rows) {
    const d = Number(r.d) || 0;
    const u = Number(r.u) || 0;
    if (r.kind === "proxy") {
      res.proxyD += d;
      res.proxyU += u;
      res.proxyTotal += d + u;
      res.billTotal += Math.round(Number(r.bill) || 0);
    } else if (r.kind === "direct") {
      res.directTotal += d + u;
    } else {
      res.unassignedTotal += d + u;
    }
  }
  return res;
}

function getSubUsageInRange(db, sub, fromSec, toSec) {
  const row = db
    .prepare(
      `SELECT SUM(d) AS d, SUM(u) AS u, SUM((d + u) * mult) AS bill
       FROM usage
       WHERE kind = 'proxy' AND sub = ? AND slot >= ? AND slot < ?`,
    )
    .get(sub, Math.floor(fromSec), Math.floor(toSec));
  const d = Number(row?.d) || 0;
  const u = Number(row?.u) || 0;
  return {
    d,
    u,
    total: d + u,
    bill: Math.round(Number(row?.bill) || 0),
  };
}

// Use completed local dates with monitoring data. Idle subscriptions still count
// as zero on those dates. Never divide lifetime provider usage by days this month.
// 只看今天之前七天中有采样的日期。至少要有两天样本，避免把今天刚开始记录的流量外推成日均。
function recentSubRates(db, nowSec) {
  const start = new Date(nowSec * 1000);
  start.setDate(start.getDate() - 7);
  const from = localDay(start.getTime() / 1000);
  const to = localDay(nowSec);
  const { days } = db.prepare(
    "SELECT COUNT(*) AS days FROM coverage WHERE day >= ? AND day < ? AND seconds > 0",
  ).get(from, to);
  const rates = new Map();
  if (days >= 2) {
    const rows = db.prepare(
      `SELECT sub, SUM((d + u) * mult) AS bill FROM usage JOIN coverage USING(day)
       WHERE day >= ? AND day < ? AND seconds > 0 AND kind = 'proxy' GROUP BY sub`,
    ).all(from, to);
    for (const row of rows) rates.set(row.sub, row.bill / days);
  }
  return { rates, days };
}

function getKnownSubscriptions(db) {
  return db
    .prepare("SELECT DISTINCT sub FROM usage WHERE sub != '' ORDER BY sub")
    .all()
    .map((r) => r.sub);
}

const VALID_DIMS = new Set(["app", "host", "node", "sub", "grp"]);

// 查询区间是 [fromSec, toSec)，开始时间计入，结束时间留给下一段。单位为 Unix 秒。
// 先按订阅和时间算总量及趋势，再用应用、域名等筛选条件计算下方排行榜。
function queryReport(db, params = {}) {
  const nowSec = Math.floor(Date.now() / 1000);
  const fromSec = Math.floor(Number(params.fromSec) || nowSec - 86400);
  const toSec = Math.floor(Number(params.toSec) || nowSec + 300);
  const sub = typeof params.sub === "string" ? params.sub : "";
  const dim = VALID_DIMS.has(params.dim) ? params.dim : "app";
  const sortBy = ["total", "d", "u", "bill", "name"].includes(params.sortBy)
    ? params.sortBy
    : "total";
  const sortDir = params.sortDir === "asc" ? 1 : -1;
  const filters = params.filters && typeof params.filters === "object" ? params.filters : {};

  const where = ["slot >= ?", "slot < ?"];
  const args = [fromSec, toSec];
  if (sub) {
    where.push("sub = ?");
    args.push(sub);
  }
  const rows = db
    .prepare(
      `SELECT day, slot, sub, grp, kind, app, host, node, mult, d, u
       FROM usage WHERE ${where.join(" AND ")}`,
    )
    .all(...args);

  const summary = {
    proxyD: 0,
    proxyU: 0,
    proxyTotal: 0,
    billTotal: 0,
    directTotal: 0,
    unassignedTotal: 0,
  };
  const proxyRows = [];
  for (const r of rows) {
    const d = Number(r.d) || 0;
    const u = Number(r.u) || 0;
    const tot = d + u;
    if (r.kind === "direct") {
      summary.directTotal += tot;
    } else if (r.kind === "proxy") {
      summary.proxyD += d;
      summary.proxyU += u;
      summary.proxyTotal += tot;
      summary.billTotal += Math.round(tot * (Number(r.mult) || 1));
      proxyRows.push(r);
    } else {
      summary.unassignedTotal += tot;
    }
  }

  // Keep the number of columns readable, including for multi-year retention.
  const span = toSec - fromSec;
  const step = [300, 900, 1800, 3600, 10800].find(size => span <= size * 32)
    || 86400 * Math.max(1, Math.ceil(span / (32 * 86400)));
  const bins = [];
  const binMap = new Map();
  if (step >= 86400) {
    // Group calendar days in local time, even across a daylight-saving transition.
    const cur = new Date(fromSec * 1000);
    cur.setHours(0, 0, 0, 0);
    let day = 0;
    while (cur.getTime() < toSec * 1000) {
      const ts = Math.floor(cur.getTime() / 1000);
      const key = localDay(ts);
      if (day % (step / 86400) === 0) bins.push({ label: key.slice(5), ts, d: 0, u: 0 });
      binMap.set(key, bins[bins.length - 1]);
      cur.setDate(cur.getDate() + 1);
      day++;
    }
  } else {
    for (let ts = fromSec; ts < toSec; ts += step) {
      const dt = new Date(ts * 1000);
      const label = (span > 86400 ? localDay(ts).slice(5) + " " : "") + String(dt.getHours()).padStart(2, "0") + ":" + String(dt.getMinutes()).padStart(2, "0");
      const bin = { label, ts, d: 0, u: 0 };
      bins.push(bin);
      binMap.set(ts, bin);
    }
  }

  const detail = params.withTrendDetail && step > 300 ? new Map() : null;
  for (const r of proxyRows) {
    if (detail) {
      let slot = detail.get(r.slot);
      if (!slot) {
        slot = { ts: r.slot, d: 0, u: 0 };
        detail.set(r.slot, slot);
      }
      slot.d += Number(r.d) || 0;
      slot.u += Number(r.u) || 0;
    }
    const key = step >= 86400 ? r.day : fromSec + Math.floor((r.slot - fromSec) / step) * step;
    const b = binMap.get(key);
    if (b) {
      b.d += Number(r.d) || 0;
      b.u += Number(r.u) || 0;
    }
  }

  // Apply dimension filters for ranking table
  const filterEntries = Object.entries(filters).filter(
    ([k, v]) => VALID_DIMS.has(k) && typeof v === "string" && v.length > 0,
  );
  const filtered = proxyRows.filter((r) =>
    filterEntries.every(([k, v]) => (r[k] || "") === v),
  );

  const agg = new Map();
  let filteredTotal = 0;
  for (const r of filtered) {
    const rawKey = r[dim] || "";
    const name =
      rawKey ||
      (dim === "app"
        ? "未知应用"
        : dim === "host"
          ? "无域名"
          : dim === "grp"
            ? "未分组"
            : dim === "sub"
              ? "未识别订阅"
              : "未知节点");
    let item = agg.get(name);
    if (!item) {
      item = { name, raw: rawKey, d: 0, u: 0, total: 0, bill: 0, mults: new Set() };
      agg.set(name, item);
    }
    const d = Number(r.d) || 0;
    const u = Number(r.u) || 0;
    const tot = d + u;
    item.d += d;
    item.u += u;
    item.total += tot;
    item.bill += Math.round(tot * (Number(r.mult) || 1));
    item.mults.add(Number(r.mult) || 1);
    filteredTotal += tot;
  }

  const rankings = [...agg.values()]
    .map((x) => ({
      name: x.name,
      raw: x.raw,
      d: x.d,
      u: x.u,
      total: x.total,
      bill: x.bill,
      mult: x.mults.size === 1 ? [...x.mults][0] : 0,
      share: filteredTotal > 0 ? x.total / filteredTotal : 0,
    }))
    .sort((a, b) => {
      if (sortBy === "name") return sortDir * a.name.localeCompare(b.name);
      return sortDir * (a[sortBy] - b[sortBy]) || b.total - a.total;
    });

  return {
    since: getSince(db),
    step,
    summary,
    trend: bins,
    trendDetail: detail ? [...detail.values()] : undefined,
    filteredTotal,
    rankings,
    subscriptions: getKnownSubscriptions(db),
  };
}

function csvCell(x) {
  const s = String(x == null ? "" : x)
    .replace(/^[\s]*[=+@-]/, (m) => "'" + m)
    .replace(/"/g, '""');
  return `"${s}"`;
}

function buildCsv(db, params = {}) {
  const nowSec = Math.floor(Date.now() / 1000);
  const fromSec = Math.floor(Number(params.fromSec) || nowSec - 86400);
  const toSec = Math.floor(Number(params.toSec) || nowSec + 300);
  const sub = typeof params.sub === "string" ? params.sub : "";
  const filters = params.filters && typeof params.filters === "object" ? params.filters : {};

  const where = ["kind = 'proxy'", "slot >= ?", "slot < ?"];
  const args = [fromSec, toSec];
  if (sub) {
    where.push("sub = ?");
    args.push(sub);
  }
  const rows = db
    .prepare(
      `SELECT day, slot, sub, grp, app, host, node, mult, d, u
       FROM usage WHERE ${where.join(" AND ")} ORDER BY slot ASC`,
    )
    .all(...args);

  const filterEntries = Object.entries(filters).filter(
    ([k, v]) => VALID_DIMS.has(k) && typeof v === "string" && v.length > 0,
  );
  const filtered = rows.filter((r) =>
    filterEntries.every(([k, v]) => (r[k] || "") === v),
  );

  const header = [
    "时段开始",
    "订阅",
    "策略组",
    "应用",
    "域名",
    "节点",
    "倍率",
    "下载(字节)",
    "上传(字节)",
    "估算扣费(字节)",
  ];
  const lines = [header.map(csvCell).join(",")];
  for (const r of filtered) {
    const dt = new Date(r.slot * 1000);
    const ts = `${localDay(r.slot)} ${String(dt.getHours()).padStart(2, "0")}:${String(dt.getMinutes()).padStart(2, "0")}`;
    const bill = Math.round(((Number(r.d) || 0) + (Number(r.u) || 0)) * (Number(r.mult) || 1));
    lines.push(
      [ts, r.sub, r.grp, r.app, r.host, r.node, r.mult, r.d, r.u, bill]
        .map(csvCell)
        .join(","),
    );
  }
  return "\ufeff" + lines.join("\r\n");
}

module.exports = {
  localDay,
  openDb,
  migrateLegacy,
  flushPending,
  pruneDb,
  getSince,
  getTodaySummary,
  getSubUsageInRange,
  recentSubRates,
  getKnownSubscriptions,
  queryReport,
  buildCsv,
};
