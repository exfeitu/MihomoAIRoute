const fs = require("node:fs"),
  path = require("node:path"),
  http = require("node:http");
const { spawnSync } = require("node:child_process");
const { isDeepStrictEqual: eq } = require("node:util");
const { setTimeout: sleep } = require("node:timers/promises");
const Y = require("yaml");
const { groups, inventory, render, hash, proposed } = require("./plan");
const read = (p) => fs.readFileSync(p, "utf8");
const yaml = (p) => Y.parse(read(p), { merge: true, logLevel: "silent" });
const json = (p) => JSON.parse(read(p).replace(/^\uFEFF/, ""));
// 临时文件和目标文件在同一目录，先写完再改名，避免其他进程读到一半的 JSON。
function atomic(p, data) {
  const temp = p + ".tmp-" + process.pid;
  try {
    fs.writeFileSync(temp, data, { mode: 0o600, flag: "wx" });
    fs.renameSync(temp, p);
  } finally {
    fs.rmSync(temp, { force: true });
  }
}
// 这里的 db 是检测状态 state.json。流量数据库 meter.sqlite 由 meter.js 单独管理。
function paths(home, party) {
  return {
    home,
    party,
    db: path.join(home, "state.json"),
    runtime: path.join(party, "work", "config.yaml"),
    profiles: path.join(party, "profile.yaml"),
    overrides: path.join(party, "override.yaml"),
    pending: path.join(home, "pending.json"),
  };
}
function file(dir, id, ext) {
  if (!/^[\w-]+$/.test(id)) throw Error("id");
  return path.join(dir, id + ext);
}
function detect(opts) {
  const pf = yaml(opts.profiles);
  const id = pf?.current;
  const row = (pf?.items || []).find((x) => x && x.id === id);
  if (!row) throw Error("setup");
  const target = yaml(file(path.join(opts.party, "profiles"), id, ".yaml"));
  const managed = new Set(["AI·避开港澳台", "Gemini·自动切换"]);
  const groupNames = groups(target)
    .map((g) => g && g.name)
    .filter((n) => typeof n === "string" && n && !managed.has(n));
  const suggested =
    groupNames.find((n) => n === row.name) || groupNames[0] || "";
  return {
    id,
    profileName: row.name || "",
    groups: groupNames,
    suggestedGroup: suggested,
  };
}
function init(opts, core, group, force = false) {
  if (!force && fs.existsSync(opts.db)) throw Error("exists");
  const pf = yaml(opts.profiles),
    id = pf.current;
  const row = pf.items.find((x) => x.id === id);
  if (!row || !fs.existsSync(core) || !path.isAbsolute(core))
    throw Error("setup");
  const target = yaml(file(path.join(opts.party, "profiles"), id, ".yaml"));
  inventory(target);
  const label = group || row.name;
  if (!label || !groups(target).some((x) => x.name === label))
    throw Error("group");
  const seed = render([]);
  atomic(path.join(opts.home, "MihomoAIRoute.js"), seed);
  atomic(
    opts.db,
    JSON.stringify({
      id,
      groups: [label],
      core,
      scoped: true,
      records: [],
      scriptHash: hash(seed.trim()),
      history: [],
    }),
  );
}
// 节点检测可能持续几分钟。返回的 guard 会重新比对开始时的文件摘要，防止把旧结果写进新订阅。
function snapshot(opts, state) {
  const pf = yaml(opts.profiles);
  if (pf.current !== state.id || !pf.items.some((x) => x.id === state.id))
    throw Error("inactive");
  const profile = file(path.join(opts.party, "profiles"), state.id, ".yaml");
  const active = (yaml(opts.overrides)?.items || [])
    .filter((x) => x.global && x.ext === "js")
    .map((x) => file(path.join(opts.party, "override"), x.id, ".js"))
    .filter(
      (p) =>
        fs.existsSync(p) &&
        hash(
          read(p)
            .replace(/^\uFEFF/, "")
            .replace(/\r\n/g, "\n")
            .trim(),
        ) === state.scriptHash,
    );
  if (active.length !== 1) throw Error("unbound");
  const script = active[0];
  const watched = [
    opts.profiles,
    profile,
    opts.overrides,
    script,
    opts.runtime,
    opts.db,
  ];
  const check = () => watched.map((p) => hash(fs.readFileSync(p)));
  const before = check();
  const cfg = yaml(profile),
    runtime = yaml(opts.runtime);
  if (
    runtime.mode !== "rule" ||
    !eq(cfg.proxies, runtime.proxies) ||
    !state.groups.every((n) => groups(cfg).some((g) => g.name === n))
  )
    throw Error("sync");
  const guard = () => {
    if (!eq(before, check())) throw Error("changed");
  };
  guard();
  return { script, runtime, rows: inventory(cfg), guard };
}
function controller() {
  const prefix = "\\\\.\\pipe\\";
  const pipes = fs
    .readdirSync(prefix)
    .filter((n) => /^MihomoParty\\mihomo-.+-\d+$/i.test(n));
  if (pipes.length !== 1) throw Error("pipe");
  return (url, data) =>
    new Promise((resolve, reject) => {
      const req = http.request(
        {
          socketPath: prefix + pipes[0],
          path: url,
          method: data ? "PUT" : "GET",
          agent: false,
          headers: { "Content-Type": "application/json" },
          timeout: 8000,
        },
        (res) => {
          let body = "";
          res.on("data", (b) => (body += b));
          res.on("end", () => {
            try {
              if (res.statusCode >= 300) throw Error("http");
              resolve(body ? JSON.parse(body) : res.statusCode);
            } catch {
              reject(Error("pipe"));
            }
          });
        },
      );
      req.on("timeout", () => req.destroy());
      req.on("error", () => reject(Error("pipe")));
      req.end(data ? JSON.stringify(data) : undefined);
    });
}
const reload = (opts, call) =>
  call("/configs?force=false", { path: opts.runtime });
async function verify(cfg, call) {
  const ps = (await call("/proxies")).proxies;
  if ((await call("/configs")).mode !== "rule") throw Error("mode");
  for (const g of groups(cfg).slice(-2)) {
    if (!eq(ps[g.name]?.all, g.proxies) || !g.proxies.includes(ps[g.name]?.now))
      throw Error("verify");
  }
  const rules = (await call("/rules")).rules;
  if (
    !rules.length ||
    rules[0].proxy !== "Gemini·自动切换" ||
    rules[0].payload !== cfg.rules[0].split(",")[1]
  )
    throw Error("verify");
}
function syntax(opts, core, body) {
  const dir = fs.mkdtempSync(path.join(opts.home, "check-"));
  try {
    for (const name of [
      "geoip.metadb",
      "geoip.dat",
      "geosite.dat",
      "country.mmdb",
      "ASN.mmdb",
    ]) {
      const from = path.join(opts.party, "work", name);
      if (fs.existsSync(from)) fs.copyFileSync(from, path.join(dir, name));
    }
    const f = path.join(dir, "config.yaml");
    fs.writeFileSync(f, body, { mode: 0o600 });
    const r = spawnSync(core, ["-t", "-d", dir, "-f", f], {
      windowsHide: true,
      timeout: 30000,
      stdio: "ignore",
    });
    if (r.status !== 0) throw Error("syntax");
  } finally {
    fs.rmSync(dir, { force: true, recursive: true, maxRetries: 3 });
  }
}
// 只恢复仍处于“原内容”或“本次写入内容”的文件。出现第三种内容说明可能有人改过，保留现场。
async function rollback(opts, call) {
  const { folder, script, id, expected } = json(opts.pending);
  if (yaml(opts.profiles).current !== id) throw Error("recover");
  const files = [script, opts.runtime, opts.db];
  const originals = files.map((p) =>
    fs.readFileSync(path.join(folder, path.basename(p))),
  );
  for (const [i, p] of files.entries()) {
    const now = hash(fs.readFileSync(p));
    if (now !== expected[i] && now !== hash(originals[i]))
      throw Error("recover");
  }
  files.forEach((p, i) => atomic(p, originals[i]));
  await reload(opts, call);
  const cfg = yaml(opts.runtime);
  if (groups(cfg).some((g) => g.name === "Gemini·自动切换"))
    await verify(cfg, call);
  fs.unlinkSync(opts.pending);
}
// 先校验，后写入。配置没有变化时仍需核对内核实际状态，但可以省去重载。
async function commit(opts, snap, state, call, validate = syntax) {
  const cfg = proposed(snap.runtime, state);
  const code = render(state.records, state.scoped);
  const body = Y.stringify(cfg, { lineWidth: 0 });
  if (!eq(cfg, Y.parse(body))) throw Error("yaml");
  state.scriptHash = hash(code.trim());
  const same =
    eq(cfg, snap.runtime) &&
    hash(read(snap.script).trim()) === state.scriptHash;
  if (!same) validate(opts, state.core, body);
  if ((await call("/configs")).mode !== "rule") throw Error("mode");
  if (same) {
    await verify(cfg, call);
    snap.guard();
    atomic(opts.db, JSON.stringify(state));
    return;
  }
  snap.guard();
  const folder = fs.mkdtempSync(
    path.join(opts.home, "backup-" + Date.now() + "-"),
  );
  const files = [snap.script, opts.runtime, opts.db];
  // 下面三个数组按相同顺序对应覆写、运行配置和检测状态。恢复时也要沿用此顺序。
  const contents = [code, body, JSON.stringify(state)];
  for (const p of files)
    fs.copyFileSync(p, path.join(folder, path.basename(p)));
  snap.guard();
  // 单个文件的原子替换无法保证三个文件同时成功。先记下备份位置和预期内容，
  // 写入过程中若意外退出，下次 tick 会先处理这份 pending.json。
  atomic(
    opts.pending,
    JSON.stringify({
      folder,
      id: state.id,
      script: snap.script,
      expected: contents.map(hash),
    }),
  );
  try {
    files.forEach((p, i) => atomic(p, contents[i]));
    await reload(opts, call);
    await sleep(1100);
    await verify(cfg, call);
    fs.unlinkSync(opts.pending);
  } catch {
    try {
      await rollback(opts, call);
    } catch {
      throw Error("recover");
    }
    throw Error("rollback");
  }
  for (const old of fs
    .readdirSync(opts.home)
    .filter((x) => /^backup-\d{13}-\w{6}$/.test(x))
    .sort()
    .slice(0, -5)) {
    const dir = path.join(opts.home, old);
    if (fs.lstatSync(dir).isDirectory())
      fs.rmSync(dir, { recursive: true, force: true });
  }
}
module.exports = {
  atomic,
  paths,
  json,
  detect,
  init,
  snapshot,
  controller,
  verify,
  syntax,
  commit,
  rollback,
};
