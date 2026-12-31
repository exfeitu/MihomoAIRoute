const fs = require("node:fs");
const path = require("node:path");
const net = require("node:net");
const { spawn, execFile } = require("node:child_process");
const { setTimeout: sleep } = require("node:timers/promises");
const endpoints = {
  geo: "https://www.cloudflare.com/cdn-cgi/trace",
  app: "https://gemini.google.com/app?hl=zh-CN",
  login: "https://accounts.google.com/",
  static: "https://www.gstatic.com/generate_204",
  oauth: "https://oauth2.googleapis.com/",
  model: "https://daily-cloudcode-pa.googleapis.com/",
  gemini: "https://gemini.google.com/",
  antigravity: "https://antigravity.google/",
  gpt: "https://chatgpt.com/",
};
async function freePort(used) {
  for (;;) {
    const srv = net.createServer();
    const port = await new Promise((resolve, reject) =>
      srv
        .on("error", reject)
        .listen(0, "127.0.0.1", () => resolve(srv.address().port)),
    );
    await new Promise((resolve) => srv.close(resolve));
    if (!used.has(port)) {
      used.add(port);
      return port;
    }
  }
}
// 每个待测节点使用一个只监听本机的临时端口。请求从各自端口发出，不改用户正在使用的出口。
function isolatedConfig(lines) {
  return {
    mode: "rule",
    "log-level": "info",
    ipv6: false,
    "allow-lan": false,
    proxies: lines.map(({ p, tag }) => ({ ...p, name: tag })),
    listeners: lines.map(({ port, tag }) => ({
      name: "local-" + tag,
      port,
      type: "mixed",
      listen: "127.0.0.1",
      proxy: tag,
    })),
    rules: ["MATCH,REJECT"],
  };
}
// Keep only the target host and the test tag. Never forward core output.
async function isolated(opts, rows, action) {
  if (!rows.length) return [];
  if (globalThis.routeNative)
    return routeNative.scan(
      opts,
      rows,
      action,
      isolatedConfig,
      endpoints,
      classify,
    );
  const used = new Set(),
    lines = [];
  for (const [i, r] of rows.entries())
    lines.push({ ...r, tag: "probe" + i, port: await freePort(used) });
  const home = fs.mkdtempSync(path.join(opts.home, "probe-"));
  const file = path.join(home, "config.yaml");
  const trace = new Map(),
    ready = new Set();
  let child,
    failed = false,
    buffer = "";
  function stop() {
    if (child?.exitCode === null) child.kill();
    fs.rmSync(file, { force: true });
  }
  process.once("exit", stop);
  try {
    fs.writeFileSync(file, JSON.stringify(isolatedConfig(lines)), {
      mode: 0o600,
    });
    child = spawn(opts.core, ["-d", home, "-f", file], {
      windowsHide: true,
      stdio: ["ignore", "pipe", "ignore"],
    });
    child.on("error", () => (failed = true));
    child.stdout.on("data", (chunk) => {
      buffer += chunk.toString();
      const logs = buffer.split("\n");
      buffer = logs.pop().slice(-16384);
      for (const l of logs) {
        const port = l.match(/proxy listening.*127\.0\.0\.1:(\d+)/i);
        if (port) ready.add(+port[1]);
        if (/failed to listen|address already in use|bind: /i.test(l))
          failed = true;
        const hit = l.match(/([a-z0-9.-]+):443\b.*\busing (probe\d+)\b/i);
        if (hit)
          trace.set(
            hit[2] + "/" + hit[1],
            (trace.get(hit[2] + "/" + hit[1]) || 0) + 1,
          );
      }
    });
    for (
      let i = 0;
      i < 120 &&
      !failed &&
      child.exitCode === null &&
      ready.size < lines.length;
      i++
    )
      await sleep(100);
    fs.rmSync(file, { force: true });
    if (
      failed ||
      child.exitCode !== null ||
      lines.some((r) => !ready.has(r.port))
    )
      throw new Error("isolation");
    // 与 Rust 检测后台一样，监听日志出现后再等内核完成初始化。
    await sleep(500);
    const request = async (r, key, tlsOnly = false) => {
      if (failed || child.exitCode !== null || child.killed)
        throw new Error("stopped");
      const url = endpoints[key],
        id = r.tag + "/" + new URL(url).hostname;
      const start = trace.get(id) || 0;
      if (tlsOnly) {
        const result = await require("./local-guard").handshake(
          r.port,
          new URL(url).hostname,
        );
        await sleep(60);
        if ((trace.get(id) || 0) <= start || failed || child.exitCode !== null)
          return { ok: false };
        return result;
      }
      const args = [
        "-q",
        "--proxy",
        "http://127.0.0.1:" + r.port,
        "--noproxy",
        "none",
        "--proto",
        "=https",
        "--proto-redir",
        "=https",
        "--max-redirs",
        "5",
        "--location",
        "--max-time",
        "12",
        "--connect-timeout",
        "5",
        "--compressed",
        "--silent",
        "--cookie",
        "",
        "--user-agent",
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/144.0.0.0 Safari/537.36",
        "--write-out",
        "\n%{http_code} %{time_total} %{url_effective}",
        url,
      ];
      const output = await new Promise((resolve) =>
        execFile(
          path.join(process.env.SystemRoot, "System32", "curl.exe"),
          args,
          { windowsHide: true, timeout: 15000, maxBuffer: 10 * 1024 * 1024 },
          (err, out) => resolve(err ? null : out),
        ),
      );
      if (!output) return { ok: false, reason: "连接失败" };
      await sleep(60);
      if ((trace.get(id) || 0) <= start || failed || child.exitCode !== null)
        throw new Error("trace");
      const idx = output.lastIndexOf("\n"),
        [code, time, final] = output
          .slice(idx + 1)
          .trim()
          .split(" ");
      return classify(
        key,
        +code,
        new URL(final),
        output.slice(0, idx),
        Math.round(+time * 1000),
      );
    };
    return await action(lines, request);
  } finally {
    process.off("exit", stop);
    stop();
    if (child?.exitCode === null)
      await Promise.race([
        new Promise((resolve) => child.once("close", resolve)),
        sleep(1200),
      ]);
    fs.rmSync(home, {
      force: true,
      recursive: true,
      maxRetries: 4,
      retryDelay: 150,
    });
  }
}
function classify(k, code, url, body, ms) {
  const dest = url.hostname + url.pathname;
  if (url.protocol !== "https:") return { ok: false, reason: "跳转异常" };
  if (k === "geo") {
    const loc = body.match(/^loc=([A-Z]{2})\s*$/m)?.[1];
    return {
      ok: code === 200 && dest === "www.cloudflare.com/cdn-cgi/trace" && !!loc,
      loc,
      ms,
    };
  }
  if (k === "static")
    return {
      ok: code === 204 && dest === "www.gstatic.com/generate_204",
      ms,
      reason: "静态检查失败",
    };
  const title = body.match(/<title[^>]*>([^<]{1,200})<\/title>/i)?.[1] || "";
  const visible = body
    .replace(/<(script|style)\b[^>]*>[\s\S]*?<\/\1>/gi, " ")
    .replace(/<[^>]+>/g, " ")
    .replace(/\s+/g, " ");
  if (
    code === 429 ||
    dest.includes("/sorry") ||
    /unusual traffic|异常流量|人机身份验证|verify you are human|not a robot/i.test(
      visible,
    )
  )
    return { ok: false, reason: "流量验证" };
  if (
    /not (?:yet )?(?:available|supported) in (?:your|this)|(?:所在|当前|您所处).{0,8}(?:地区|国家).{0,18}(?:不支持|尚未|不可用|无法)|(?:尚未|不支持|无法使用).{0,10}(?:地区|国家)/i.test(
      visible,
    )
  )
    return { ok: false, reason: "地区限制" };
  if (k === "login")
    return {
      ok:
        code === 200 &&
        url.hostname === "accounts.google.com" &&
        /Google|sign in|登录|登入/i.test(title) &&
        /identifierId|ServiceLogin|signin|选择帐号/i.test(body),
      ms,
      reason: "登录入口失败",
    };
  if (/"(cn|com\.hk|com\.tw|hk|tw|mo)"/i.test(body))
    return { ok: false, doubt: true, reason: "地区线索异常" };
  const shell =
    /bard-shell|bard-app|<chat-app|<gemini-app|<app-root|<chat-window|<rich-textarea|BardChatUi/i.test(
      body,
    );
  return {
    ok:
      code === 200 &&
      /^gemini\.google\.com\/app\/?$/.test(dest) &&
      /gemini/i.test(title) &&
      shell,
    ms,
    reason: "应用页异常",
  };
}
// 一次测一个节点。提前返回时保留已获得的信息，例如登录页失败不一定取消普通 AI 资格。
async function measure(r, request) {
  const record = {
    id: r.id,
    at: Date.now(),
    rounds: [],
    ai: false,
    reason: "基础未通过",
  };
  // 网络抖动、上游 5xx 或页面格式变化可以再确认一次。验证码和地区限制直接判定。
  const get = async (k) => {
    const transient = (response) =>
      !response.ok &&
      !response.doubt &&
      !["流量验证", "地区限制", "跳转异常"].includes(response.reason);
    let response = await request(r, k);
    if (transient(response)) {
      await sleep(400);
      response = await request(r, k);
    }
    if (transient(response)) record.transient = k;
    return response;
  };
  for (let round = 0; round < 3; round++) {
    const geo = await get("geo");
    if (!geo.ok) {
      record.reason = "基础未通过";
      return record;
    }
    record.loc = geo.loc;
    if (!r.cc || geo.loc !== r.cc) {
      record.ai = false;
      record.reason = r.cc ? "地区不符" : "仅基础检查";
      return record;
    }
    if (!round) {
      const ping = await get("static");
      if (!ping.ok) {
        record.reason = "静态检查失败";
        return record;
      }
      record.ai = true;
      record.latency = ping.ms;
      if (!r.task) {
        record.reason = "仅基础通过";
        return record;
      }
    }
    const app = await get("app");
    if (!app.ok) {
      record.ai = !app.doubt;
      record.reason = app.reason;
      return record;
    }
    const login = await get("login");
    if (!login.ok) {
      record.reason = login.reason;
      return record;
    }
    const asset = await get("static");
    if (!asset.ok) {
      record.reason = asset.reason;
      return record;
    }
    record.rounds.push(app.ms + login.ms + asset.ms);
    if (round < 2) await sleep(550);
  }
  // 每轮耗时是应用页、登录入口、静态资源三次请求之和。平均值和最慢一轮各占一半，
  // 让偶尔严重卡顿的线路也付出代价。界面“延迟”列则是首轮单独的静态资源延迟。
  record.score = Math.round(
    (record.rounds.reduce((x, y) => x + y) / 3 + Math.max(...record.rounds)) /
      2,
  );
  record.reason = "三轮通过";
  return record;
}
// 三个 worker 共享队列。取消时不再取新节点，等手上的请求结束后整批作废。
async function scan(opts, rows, progress = () => {}, cancel = () => false) {
  return isolated(opts, rows, async (lines, request) => {
    const queue = lines.slice(),
      results = [];
    let error;
    async function worker() {
      while (queue.length && !error && !cancel()) {
        try {
          const result = await measure(queue.shift(), request);
          results.push(result);
          progress(results.length, rows.length);
        } catch (e) {
          error = e;
        }
      }
    }
    await Promise.all(Array.from({ length: 3 }, worker));
    if (error || cancel()) throw error || new Error("cancelled");
    return results;
  });
}
module.exports = { classify, isolatedConfig, isolated, measure, scan };
