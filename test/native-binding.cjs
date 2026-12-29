// 隔离订阅，不导入本机覆写。用旧版同一套规则验证 Rust 生成的导入文件。
const assert = require("node:assert/strict");
const path = require("node:path"),
  fs = require("node:fs"),
  os = require("node:os"),
  vm = require("node:vm");
const { spawnSync } = require("node:child_process");
const { paths } = require("../src/party");
const root = fs.mkdtempSync(path.join(os.tmpdir(), "route-绑定-"));
const home = path.join(root, "data");
const env = {
  ...process.env,
  APPDATA: root,
  LOCALAPPDATA: root,
  MIHOMO_AI_ROUTE_HOME: home,
  USERNAME: "fixture-" + path.basename(root),
};
const opts = paths(home, path.join(root, "mihomo-party"));
const group = "测试订阅";
const base = {
  mode: "rule",
  proxies: ["JP-1", "US-2"].map((name, i) => ({
    name,
    type: "http",
    server: "example.invalid",
    port: 2345 + i,
  })),
  "proxy-groups": [{ name: group, type: "select", proxies: ["DIRECT"] }],
  rules: [
    "DOMAIN-SUFFIX,steamcommunity.com," + group,
    "DOMAIN,example.com,DIRECT",
    "MATCH," + group,
  ],
};
const call = (...args) =>
  spawnSync("dist/node.exe", ["--no-warnings", "engine.cjs", ...args], {
    env,
    encoding: "utf8",
    windowsHide: true,
    timeout: 15000,
  });
try {
  for (const name of ["profiles", "work", "override"])
    fs.mkdirSync(path.join(opts.party, name), { recursive: true });
  const put = (p, v) => fs.writeFileSync(p, JSON.stringify(v));
  put(opts.runtime, base);
  put(opts.profiles, { current: "demo", items: [{ id: "demo", name: group }] });
  put(opts.overrides, { items: [] });
  put(path.join(opts.party, "profiles", "demo.yaml"), base);
  assert.equal(JSON.parse(call("detect").stdout).suggestedGroup, group);
  const init = call("init", process.execPath, group);
  assert.equal(init.status, 0, init.stdout);
  const local = path.join(home, "MihomoAIRoute.js");
  const script = fs.readFileSync(local, "utf8");
  const config = vm.runInNewContext(script + "\n;main(input)", {
    input: structuredClone(base),
  });
  assert.deepEqual([...config.rules].slice(-base.rules.length), base.rules);
  assert.deepEqual(JSON.parse(fs.readFileSync(opts.runtime)), base);
  assert.equal(call("init", process.execPath, group).status, 1);
  assert(!fs.existsSync(path.join(home, "running.lock")));
  fs.writeFileSync(path.join(home, "running.lock"), String(process.pid));
  assert.equal(call("check").status, 1);
  assert.equal(
    fs.readFileSync(path.join(home, "running.lock"), "utf8"),
    String(process.pid),
  );
  assert.equal(fs.readFileSync(local, "utf8"), script);
  console.log(
    "Native binding, generated override, original rules, live lock and duplicate init passed",
  );
} finally {
  fs.rmSync(root, { recursive: true, force: true });
}
