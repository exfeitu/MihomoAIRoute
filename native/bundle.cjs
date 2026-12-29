// 仅在构建时运行。发布包内的规则和报表代码由 Rust 内嵌的 QuickJS 解释，
// 不从订阅或外部脚本加载代码，也不需要在用户电脑安装 Node。
const fs = require("node:fs");
const path = require("node:path");
const esbuild = require("esbuild");
const out = path.resolve("build/native");
fs.mkdirSync(out, { recursive: true });
esbuild
  .build({
    entryPoints: ["native/bridge.js"],
    platform: "browser",
    format: "iife",
    bundle: true,
    target: "es2022",
    charset: "utf8",
    outfile: path.join(out, "rules.js"),
    plugins: [
      {
        name: "host",
        setup(build) {
          build.onResolve({ filter: /^node:/ }, ({ path }) => ({
            path,
            namespace: "win",
          }));
          build.onLoad({ filter: /.*/, namespace: "win" }, ({ path }) => ({
            contents:
              "module.exports=globalThis.coreModules[" +
              JSON.stringify(path.slice(5)) +
              "]",
          }));
        },
      },
    ],
  })
  .catch(() => (process.exitCode = 1));
