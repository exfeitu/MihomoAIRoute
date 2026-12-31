// 切换前后都用真实的本机代理新建 TLS 连接。只握手，不发送账户信息。
const net = require("node:net"),
  tls = require("node:tls"),
  fs = require("node:fs");
const { fork } = require("node:child_process");
const { once } = require("node:events");
const { setTimeout: sleep } = require("node:timers/promises");
const {
  managed: [group],
} = require("./plan");

async function probe(call, port, host, selected) {
  if (globalThis.routeNative)
    return routeNative.verifyExit(call, port, host, selected, group);
  return handshake(port, host, async (local) => {
    const rows = (await call("/connections")).connections || [];
    const hit = rows.find(
      (x) =>
        x.metadata?.host === host && Number(x.metadata.sourcePort) === local,
    );
    if (!hit?.chains.includes(group) || hit.chains[0] !== selected)
      throw Error("localExit");
  });
}
async function handshake(port, host, verify) {
  const socket = net.connect(port, "127.0.0.1");
  let secure;
  const abort = new AbortController();
  let timerExpired = false,
    timer = setTimeout(() => abort.abort(), 12000);
  socket.on("error", () => {});
  socket.once("close", () => abort.abort());
  const wait = (emitter, event) =>
    once(emitter, event, { signal: abort.signal });
  try {
    await wait(socket, "connect");
    const local = socket.localPort;
    socket.write(
      "CONNECT " + host + ":443 HTTP/1.1\r\nHost: " + host + ":443\r\n\r\n",
    );
    let head = "";
    while (!head.includes("\r\n\r\n")) {
      const [chunk] = await wait(socket, "data");
      head += chunk.toString("ascii");
      if (head.length > 8192) throw Error("localExit");
    }
    if (!/^HTTP\/1\.[01] 200 /.test(head)) throw Error("localExit");
    clearTimeout(timer);
    timer = setTimeout(() => {
      timerExpired = true;
      abort.abort();
    }, 8000);
    secure = tls.connect({
      socket,
      servername: host,
      rejectUnauthorized: true,
    });
    secure.on("error", () => {});
    secure.once("close", () => abort.abort());
    await wait(secure, "secureConnect");
    clearTimeout(timer);
    if (verify) await verify(local);
    return { ok: true };
  } catch (error) {
    if (verify) throw error;
    return { ok: false, timeout: timerExpired };
  } finally {
    clearTimeout(timer);
    secure?.destroy();
    socket.destroy();
  }
}
async function checkExit(call, state, connect = probe) {
  const ps = (await call("/proxies")).proxies,
    selected = ps[group]?.now;
  if (
    !selected ||
    ["REJECT", "DIRECT"].includes(selected) ||
    !ps[group].all.includes(selected) ||
    ps[selected]?.alive === false
  )
    throw Error("localExit");
  const cfg = await call("/configs"),
    port = cfg["mixed-port"] || cfg.port;
  if (!port || cfg.mode !== "rule") throw Error("localExit");
  const targets = ["gemini.google.com", "antigravity.google"];
  if (state.gpt !== false) targets.push("chatgpt.com");
  try {
    await Promise.all(targets.map((h) => connect(call, port, h, selected)));
  } catch {
    throw Error("localExit");
  }
  if ((await call("/proxies")).proxies[group]?.now !== selected)
    throw Error("localExit");
  return selected;
}

// 仅看护这一份事务。watch 进程消失或迟迟没有确认时，看护进程可独立恢复。
async function supervise(opts, folder, alive, restore, timeout = 50000) {
  const limit = Date.now() + timeout;
  while (fs.existsSync(opts.pending)) {
    let transaction;
    try {
      transaction = JSON.parse(fs.readFileSync(opts.pending, "utf8"));
    } catch (e) {
      if (e.code === "ENOENT") return;
      throw e;
    }
    if (transaction.folder !== folder) return;
    if (!alive() || Date.now() >= limit) {
      await restore();
      return;
    }
    await sleep(250);
  }
}
function arm(opts, folder) {
  if (globalThis.routeNative) return routeNative.guard(folder);
  return new Promise((resolve, reject) => {
    const child = fork(process.argv[1], ["local-guard", folder], {
      detached: true,
      windowsHide: true,
      stdio: ["ignore", "ignore", "ignore", "ipc"],
      env: { ...process.env, MIHOMO_AI_ROUTE_HOME: opts.home },
    });
    const timer = setTimeout(fail, 5000);
    function fail() {
      clearTimeout(timer);
      reject(Error("localWatch"));
    }
    child.once("error", fail);
    child.once("exit", fail);
    child.once("message", (msg) => {
      if (msg !== "ready") return fail();
      clearTimeout(timer);
      resolve(() => {
        if (!child.connected) throw Error("localWatch");
      });
    });
  });
}
module.exports = { arm, supervise, checkExit, handshake };
