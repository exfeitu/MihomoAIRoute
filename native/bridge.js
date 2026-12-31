// 只有随程序编译的规则能调用这些接口。Rust 持有文件、管道、SQLite 和子进程。
// JS 保留与旧版完全相同的策略函数、YAML 序列化、计划和流量报表口径。
function native(op, ...args) {
  const reply = JSON.parse(hostCall(op, JSON.stringify(args)));
  if (reply.error)
    throw Object.assign(Error(reply.error), { code: reply.error });
  return reply.value;
}
let seq = 0;
const pending = new Map();
function task(op, ...args) {
  return new Promise((resolve, reject) => {
    const id = ++seq;
    pending.set(id, { resolve, reject });
    hostTask(id, op, JSON.stringify(args));
  });
}
const timers = new Map();
Object.assign(globalThis, {
  setTimeout(fn, ms = 0, ...args) {
    const id = ++seq;
    timers.set(id, { at: Date.now() + ms, fn: () => fn(...args) });
    return id;
  },
  clearTimeout(id) {
    timers.delete(id);
  },
  console: {
    log(data) {
      hostOutput(String(data));
    },
    error() {},
    warn() {},
  },
  structuredClone(x) {
    return JSON.parse(JSON.stringify(x));
  },
});
function equal(x, y) {
  if (Object.is(x, y)) return true;
  if (
    !x ||
    !y ||
    typeof x !== "object" ||
    typeof y !== "object" ||
    Array.isArray(x) !== Array.isArray(y)
  )
    return false;
  const keys = Object.keys(x);
  return (
    keys.length === Object.keys(y).length &&
    keys.every((k) => Object.hasOwn(y, k) && equal(x[k], y[k]))
  );
}
const path = {
  join: (...parts) => native("join", ...parts),
  resolve: (p) => native("absolute", p),
  dirname: (p) => native("parent", p),
  basename: (p) => native("basename", p),
  isAbsolute: (p) => native("is_absolute", p),
};
const fs = {
  constants: { COPYFILE_EXCL: 1 },
  existsSync: (p) => native("exists", p),
  fileDigest: (p) => native("file_digest", p),
  readFileSync: (p, enc) =>
    enc ? native("text", p) : { binary: native("bytes", p) },
  writeFileSync: (p, data, opts) =>
    native("write", p, data, opts?.flag === "wx"),
  copyFileSync: (p, out, mode) => native("copy", p, out, mode === 1),
  renameSync: (a, b) => native("rename", a, b),
  unlinkSync: (p) => native("unlink", p),
  rmSync: (p, opts) => native("remove", p, !!opts?.recursive, !!opts?.force),
  mkdirSync: (p) => native("mkdir", p),
  mkdtempSync: (p) => native("tempdir", p),
  readdirSync: (p) => native("list", p),
  statSync: (p) => ({ mtimeMs: native("modified", p) }),
  lstatSync: (p) => ({ isDirectory: () => native("directory", p) }),
};
class DatabaseSync {
  constructor(file) {
    this.id = native("open", file);
  }
  exec(sql) {
    native("exec", this.id, sql);
  }
  close() {
    native("close", this.id);
  }
  prepare(sql) {
    const id = this.id;
    let arrays = false;
    return {
      get(...args) {
        return native("get", id, sql, args) ?? undefined;
      },
      run(...args) {
        return native("run", id, sql, args);
      },
      all(...args) {
        return native("all", id, sql, args);
      },
      setReturnArrays(v) {
        arrays = v;
      },
      *iterate(...args) {
        const cursor = native("cursor", id, sql, args, arrays);
        try {
          for (;;) {
            const rows = native("fetch", cursor);
            if (!rows.length) break;
            yield* rows;
          }
        } finally {
          native("end_cursor", cursor);
        }
      },
    };
  }
}
const hooks = {},
  input = {
    on(type, fn) {
      hooks[type] = fn;
      return this;
    },
  };
const env = native("env");
globalThis.process = {
  ...env,
  stdin: input,
  platform: "win32",
  exitCode: 0,
  on(type, fn) {
    hooks[type] = fn;
  },
  exit(code = 0) {
    this.exitCode = code;
    this.ended = true;
  },
  kill(pid) {
    if (!native("alive", pid))
      throw Object.assign(Error("dead"), { code: "ESRCH" });
  },
  get connected() {
    return env.parent > 0 && native("alive", env.parent);
  },
  send: (s) => hostOutput(s),
  disconnect() {},
};
const two = (n) => String(n).padStart(2, "0");
Date.prototype.toLocaleString = function () {
  return (
    this.getFullYear() +
    "-" +
    two(this.getMonth() + 1) +
    "-" +
    two(this.getDate()) +
    " " +
    two(this.getHours()) +
    ":" +
    two(this.getMinutes()) +
    ":" +
    two(this.getSeconds())
  );
};
globalThis.coreModules = {
  fs,
  path,
  sqlite: { DatabaseSync },
  util: { isDeepStrictEqual: equal },
  net: {
    isIPv4: (ip) =>
      typeof ip === "string" &&
      ip.split(".").length === 4 &&
      ip.split(".").every((x) => /^(0|[1-9]\d{0,2})$/.test(x) && +x < 256),
  },
  crypto: {
    createHash() {
      return { update: (data) => ({ digest: () => native("sha256", data) }) };
    },
    randomUUID: () => native("uuid"),
  },
  readline: { createInterface: () => input },
  child_process: {
    spawnSync: (exe, args, opts) => native("validate", exe, args, opts.timeout),
  },
  "timers/promises": {
    setTimeout: (ms) => new Promise((r) => setTimeout(r, ms)),
  },
  events: {},
  tls: {},
  http: {},
};
globalThis.routeNative = {
  resolvePorts: (p) => task("resolve", p),
  async request(pipe, url, data) {
    const result = await task("request", pipe, url, data);
    return result ? JSON.parse(result) : 204;
  },
  controller(hash) {
    const prefix = "\\\\.\\pipe\\";
    const names = fs
      .readdirSync(prefix)
      .filter((x) => /^MihomoParty\\mihomo-.+-\d+$/i.test(x));
    if (names.length !== 1) throw Error("pipe");
    const api = (url, data) => this.request(prefix + names[0], url, data);
    api.kernel = hash(names[0]);
    return api;
  },
  async verifyExit(call, port, host, selected, group) {
    const local = await task("tls", port, host);
    try {
      const { connections } = await call("/connections");
      const hit = connections?.find(
        (x) => x.metadata?.host === host && +x.metadata.sourcePort === local,
      );
      if (!hit?.chains.includes(group) || hit.chains[0] !== selected)
        throw Error("localExit");
    } finally {
      native("release_tls", local);
    }
  },
  async guard(folder) {
    const pid = await task("guard", folder);
    return () => {
      if (!native("alive", pid)) throw Error("localWatch");
    };
  },
  async scan(opts, rows, action, isolatedConfig, endpoints, classify) {
    const ports = native("ports", rows.length);
    const lines = rows.map((r, i) => ({
      ...r,
      port: ports[i],
      tag: "probe" + i,
    }));
    const config = JSON.stringify(isolatedConfig(lines));
    await task("isolate", opts.core, config, ports);
    try {
      return await action(lines, async (r, key, tlsOnly = false) => {
        if (tlsOnly) return task("probe_tls", r.port, r.tag, endpoints[key]);
        const result = await task("probe", r.port, r.tag, endpoints[key]);
        if (!result) return { ok: false, reason: "连接失败" };
        const { code, url, ms, body } = result;
        const match = /^(https:)\/\/([^/?#:]+)(?:\:\d+)?(\/[^?#]*)?/i.exec(url);
        if (!match) return { ok: false, reason: "跳转异常" };
        return classify(
          key,
          code,
          {
            protocol: match[1],
            hostname: match[2].toLowerCase(),
            pathname: match[3] || "/",
          },
          body,
          ms,
        );
      });
    } finally {
      native("stop_isolation");
    }
  },
};
const { cli } = require("../src/engine.js");
let done = false;
globalThis.receive = (id, value) => {
  if (id === 0) {
    if (value === null) hooks.close?.();
    else hooks.line?.(value);
    return;
  }
  const entry = pending.get(id);
  pending.delete(id);
  const reply = JSON.parse(value);
  if (reply.error) entry.reject(Error(reply.error));
  else entry.resolve(reply.value);
};
globalThis.step = () => {
  if (process.ended || done) {
    if (hooks.exit) {
      const fn = hooks.exit;
      delete hooks.exit;
      fn();
    }
    return -1 - process.exitCode;
  }
  let wait = 60000,
    now = Date.now();
  for (const [id, timer] of timers) {
    if (timer.at <= now) {
      timers.delete(id);
      timer.fn();
      return 0;
    }
    wait = Math.min(wait, timer.at - now);
  }
  return wait;
};
cli()
  .then(() => {
    done = env.argv[2] !== "watch";
  })
  .catch((e) => {
    if (env.debug)
      hostOutput(JSON.stringify({ error: String(e), stack: e.stack }));
    else
      hostOutput(
        JSON.stringify({ message: "后台初始化失败，请检查数据目录和运行锁。" }),
      );
    process.exitCode = 1;
    done = true;
  });
