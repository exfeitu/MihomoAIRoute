const fs = require("node:fs");
const path = require("node:path");
const { Cron } = require("croner");
const { atomic, json } = require("./party");
const { healthRule } = require("./health-clock");

// 只在首次创建计划时使用。用户已经保存的时间从 schedule.json 读取。
const defaults = {
  full: { mode: "daily", value: "03:00" },
  check: { mode: "daily", value: "09:00" },
  top: { mode: "daily", value: "15:00" },
};
const units = { minutes: 1, hours: 60, days: 1440 };
const keys = ["full", "top", "check"]; // 同时到期时只执行范围最大的任务。

function normalize(input) {
  const mode = input?.mode;
  const value = String(input?.value ?? "")
    .trim()
    .replace(/\s+/g, " ");
  if (mode === "off") return { mode };
  if (mode === "daily") {
    if (!/^([01]?\d|2[0-3]):[0-5]\d$/.test(value))
      throw Error("请输入有效时间，例如 09:30。");
    return { mode, value: value.padStart(5, "0") };
  }
  if (mode === "interval") {
    const unit = input.unit;
    if (
      !Object.hasOwn(units, unit) ||
      !/^[1-9]\d{0,5}$/.test(value) ||
      +value * units[unit] > 525600
    )
      throw Error("间隔请填正整数，范围为 1 分钟至 365 天。");
    return { mode, value, unit };
  }
  if (mode === "cron") {
    if (
      value.length > 128 ||
      value.split(" ").length !== 5 ||
      !/^[\d*/,\- ]+$/.test(value)
    )
      throw Error("请填写五段 Cron，例如 0 9 * * 1-5。");
    return { mode, value };
  }
  throw Error("请选择计划类型。");
}

function upcoming(rule, since, count = 1) {
  if (rule.mode === "off") return [];
  if (rule.mode === "interval") {
    const period = +rule.value * units[rule.unit] * 60000;
    return Array.from({ length: count }, (_, i) => since + period * (i + 1));
  }
  const [hour, minute] = rule.value.split(":");
  const expression =
    rule.mode === "daily" ? minute + " " + hour + " * * *" : rule.value;
  let times;
  try {
    times = new Cron(expression).nextRuns(count, new Date(since));
  } catch {
    throw Error("Cron 格式有误，请检查各段范围和步长。");
  }
  if (!times.length) throw Error("该日期不会出现，请检查日期和月份。");
  return times.map(Number);
}

// Keep an interval aligned with its original start, even after sleep or slow scans.
// 间隔任务保留原来的节奏。例如每小时整点运行，休眠后 10:20 唤醒，下次仍是 11:00。
function anchor(rule, now) {
  if (rule.mode !== "interval") return now;
  const period = +rule.value * units[rule.unit] * 60000;
  return now - ((now - rule.since) % period);
}

class ScheduleBook {
  constructor(home, lastFull, now = Date.now()) {
    this.file = path.join(home, "schedule.json");
    const existing = fs.existsSync(this.file);
    const saved = existing ? json(this.file) : defaults;
    // 连通性按使用状态调度，不参与 full/top/check 的互斥和补跑。
    this.rules = { health: healthRule(saved.health ?? { mode: "adaptive" }) };
    for (const key of keys) {
      const rule = normalize(saved[key]);
      const since = existing
        ? saved[key].since
        : key === "full" && lastFull
          ? lastFull
          : now;
      if (!Number.isSafeInteger(since)) throw Error("无效的计划起点");
      this.rules[key] = { ...rule, since, nextAt: upcoming(rule, since)[0] };
    }
    if (!existing) this.write(this.rules);
  }

  write(rules) {
    atomic(this.file, JSON.stringify(rules, null, 2));
    this.rules = rules;
  }

  // 预览和保存共用计算逻辑。只有 save 为真且规则有变更时才写盘。
  configure(key, input, save, now = Date.now()) {
    if (key === "health") {
      const rule = healthRule(input);
      const old = this.rules.health;
      if (save && (rule.mode !== old.mode || rule.value !== old.value))
        this.write({ ...this.rules, health: rule });
      return [];
    }
    if (!keys.includes(key)) throw Error("未知监测任务");
    const rule = normalize(input);
    const old = this.rules[key];
    const same =
      old.mode === rule.mode &&
      old.value === rule.value &&
      old.unit === rule.unit;
    const times = upcoming(rule, same ? anchor(old, now) : now, 3);
    if (save && !same)
      this.write({
        ...this.rules,
        [key]: { ...rule, since: now, nextAt: times[0] },
      });
    return times;
  }

  next() {
    return Math.min(...keys.map((k) => this.rules[k].nextAt ?? Infinity));
  }

  // 绑定验证成功后，先把所有已到期的时间点一次结清，再开始探测。
  // 即使网络故障，下一次轮询也不会立刻重跑同一轮检测。
  take(now = Date.now()) {
    const due = keys.filter((k) => this.rules[k].nextAt <= now);
    if (due.length) {
      const next = { ...this.rules };
      for (const key of due) {
        const rule = this.rules[key];
        const since = anchor(rule, now);
        next[key] = { ...rule, since, nextAt: upcoming(rule, since)[0] };
      }
      this.write(next);
    }
    return due[0];
  }
}
module.exports = { ScheduleBook, normalize, upcoming, keys };
