// 兼容旧版的 node engine.cjs 命令。运行时策略已静态嵌入 Rust 后台。
const path = require("node:path");
const child = require("node:child_process").spawnSync(
  path.join(__dirname, "node.exe"),
  ["--engine", ...process.argv.slice(2)],
  { stdio: "inherit", windowsHide: true },
);
process.exitCode = child.status ?? 1;
