// 可选集成测试。只在指定了独立测试内核路径时运行，两个本地 HTTP 代理只回显编号，不转发请求。
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const http = require("node:http");
const path = require("node:path");
const os = require("node:os");
const { spawn } = require("node:child_process");
const { once } = require("node:events");
const { setTimeout: sleep } = require("node:timers/promises");
const { inventory, merge, proposed, managed } = require("../src/plan");
const host = "127.0.0.1";
async function endpoint(label) {
  let healthy = true;
  const server = http.createServer((req, res) => {
    if (!healthy) req.socket.destroy();
    else if (req.url.includes("/test")) res.writeHead(204).end();
    else res.end(label);
  });
  server.on("connect", (req, socket) => {
    socket.write("HTTP/1.1 200 Connection established\r\n\r\n");
    server.emit("connection", socket);
  });
  server.listen(0, host);
  await once(server, "listening");
  return {
    port: server.address().port,
    fail: () => {
      healthy = false;
    },
    stop: () => {
      server.closeAllConnections();
      server.close();
    },
  };
}
function request(port, target) {
  return new Promise((resolve, reject) => {
    const req = http.get(
      {
        host,
        port,
        path: "http://" + target + "/sample",
        headers: { Host: target },
        agent: false,
        timeout: 2500,
      },
      (res) => {
        let data = "";
        res.on("data", (b) => (data += b));
        res.on("end", () => resolve(data));
      },
    );
    req.on("timeout", () => req.destroy(Error("timeout")));
    req.on("error", reject);
  });
}
const core = process.env.ROUTE_TEST_CORE;
test(
  "isolated Mihomo sends all three services to A and switches all to B",
  { skip: !core, timeout: 35000 },
  async (t) => {
    const home = fs.mkdtempSync(path.join(os.tmpdir(), "route-exits-"));
    const servers = await Promise.all(["A", "B", "port", "api"].map(endpoint));
    const [a, b, listener, api] = servers;
    listener.stop();
    api.stop();
    const base = {
      mode: "rule",
      "mixed-port": listener.port,
      "external-controller": host + ":" + api.port,
      secret: require("node:crypto").randomUUID(),
      "allow-lan": false,
      ipv6: false,
      proxies: [a, b].map((s, i) => ({
        name: "JP-" + (i + 1),
        type: "http",
        server: host,
        port: s.port,
      })),
      "proxy-groups": [{ name: "Test", type: "select", proxies: ["REJECT"] }],
      rules: ["MATCH,REJECT"],
    };
    const rows = inventory(base);
    const state = merge(
      rows,
      { groups: ["Test"], records: [] },
      { rows, kind: "full" },
      rows.map((r, i) => ({
        id: r.id,
        loc: "JP",
        score: i + 1,
        ai: true,
        rounds: [1, 1, 1],
      })),
    );
    base["proxy-groups"].push({
      name: "Local",
      type: "select",
      proxies: ["JP-2"],
    });
    const local = require("../src/local-rules");
    state.localRules = local.defaults();
    state.localRules.enabled = state.localRules.groups.custom = true;
    state.localRules.rows = [
      "DOMAIN-SUFFIX,steamserver.net,Local",
      "DOMAIN-SUFFIX,cm.steampowered.com,Local",
      "IP-CIDR,192.0.2.0/24,Local,no-resolve",
      "DOMAIN-KEYWORD,chatgpt,Local",
      "PROCESS-NAME,UnusedExample.exe,Local",
    ].map((line) => ({ ...local.parse(line, "test", "*"), enabled: true }));
    const cfg = proposed(base, state);
    const owned = require("../src/plan").addedRules(cfg, base);
    // 用本次测试进程代替 Antigravity 访问一个共享接口。其他主机保留原进程条件。
    const shared = "daily-cloudcode-pa.googleapis.com";
    cfg.rules = cfg.rules.map((line) =>
      line.includes("," + shared + ")")
        ? line.replace(
            "PROCESS-NAME,Antigravity.exe",
            "PROCESS-NAME," + path.basename(process.execPath),
          )
        : line,
    );
    const group = cfg["proxy-groups"].at(-1);
    assert.equal(group.name, managed[0]);
    Object.assign(group, {
      url: "http://health.invalid/test",
      interval: 1,
      timeout: 500,
    });
    const config = path.join(home, "config.yaml");
    fs.writeFileSync(config, JSON.stringify(cfg));
    const child = spawn(core, ["-d", home, "-f", config], {
      cwd: home,
      windowsHide: true,
      stdio: ["ignore", "pipe", "pipe"],
    });
    let log = "";
    for (const pipe of [child.stdout, child.stderr])
      pipe.on("data", (s) => (log = (log + s).slice(-1600)));
    t.after(async () => {
      if (child.exitCode === null) {
        const done = once(child, "exit");
        child.kill();
        await done;
      }
      a.stop();
      b.stop();
      fs.rmSync(home, { recursive: true, force: true, maxRetries: 4 });
    });
    const targets = [
      "gemini.google.com",
      "antigravity.googleapis.com",
      "chatgpt.com",
      "api.openai.com",
      shared,
    ];
    async function verify(label) {
      for (let n = 0; n < 12; n++) {
        if (child.exitCode !== null) assert.fail(log);
        const result = await Promise.all(
          targets.map((d) => request(listener.port, d).catch(() => null)),
        );
        if (result.every((r) => r === label)) {
          console.log(targets.join(", "), "->", result.join(", "));
          return;
        }
        await sleep(180);
      }
      assert.fail("Missing exit " + label + ": " + log);
    }
    await verify("A");
    // 只读取测试内核的状态，确保实际 /rules 和 /proxies 格式也通过绑定检查。
    const call = async (url) => {
      const response = await fetch("http://" + host + ":" + api.port + url, {
        headers: { Authorization: "Bearer " + base.secret },
      });
      assert.ok(response.ok);
      return response.json();
    };
    const check = () => require("../src/party").verify(cfg, call, owned);
    assert.equal((await check())[managed[0]].now, "JP-1");
    for (const name of [
      "cdn.steamserver.net",
      "cm.steampowered.com",
      "192.0.2.9",
    ]) {
      assert.equal(await request(listener.port, name), "B");
    }
    for (const domain of [
      "198.51.100.4",
      "games.invalid",
      "store.steampowered.com",
      "www.google.com",
      "accounts.google.com",
      "cloudcode-pa.googleapis.com",
      "steamcommunity.com",
      "claude.ai",
    ]) {
      const result = await request(listener.port, domain).catch(() => null);
      assert.ok(
        !["A", "B"].includes(result),
        "unrelated host captured: " + domain,
      );
    }
    a.fail();
    await sleep(2600);
    await verify("B");
    assert.equal((await check())[managed[0]].now, "JP-2");
  },
);
