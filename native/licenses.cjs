// 按当前 Windows 目标实际依赖收集许可。保留旧更新器要求的文件名。
const fs = require("node:fs"),
  path = require("node:path"),
  cp = require("node:child_process");
const cargo = (...args) =>
  cp.execFileSync(
    "cargo",
    [...args, "--locked", "--manifest-path", "native/Cargo.toml"],
    { encoding: "utf8" },
  );
const target = cp
  .execFileSync("rustc", ["-vV"], { encoding: "utf8" })
  .match(/^host: (.+)$/m)[1]
  .trim();
const { packages } = JSON.parse(
  cargo("metadata", "--format-version", "1", "--filter-platform", target),
);
const names = packages
  .filter((p) => p.source)
  .sort((a, b) => a.name.localeCompare(b.name));
const base = (p) => path.dirname(p.manifest_path);
const text = [
  "Clash AI Route | Rust components (node.exe is a compatibility filename, no Node.js binary is included).",
  "SQLite (bundled by libsqlite3-sys) is in the public domain. https://sqlite.org/copyright.html",
];
for (const p of names) {
  const dir = base(
    p.name.startsWith("rquickjs-")
      ? names.find((q) => q.name === "rquickjs")
      : p,
  );
  const files = fs
    .readdirSync(dir)
    .filter(
      (f) =>
        /^(licen[cs]e|copying|notice)/i.test(f) &&
        fs.statSync(path.join(dir, f)).isFile(),
    );
  if (!files.length) throw Error("Missing license " + p.name);
  text.push(
    p.name + " " + p.version + " " + p.license + " " + (p.repository || ""),
    ...files.map((f) => fs.readFileSync(path.join(dir, f), "utf8")),
  );
  if (p.name === "rquickjs-sys") {
    const q = path.join(base(p), "quickjs");
    const notices = new Set();
    for (const f of fs.readdirSync(q).filter((x) => /\.[ch]$/.test(x))) {
      const header = fs.readFileSync(path.join(q, f), "utf8").split("*/")[0];
      if (header.length < 8000 && /copyright/i.test(header))
        notices.add(header + "*/");
    }
    if (!notices.size) throw Error("QuickJS license missing");
    text.push("QuickJS", ...notices);
  }
}
fs.writeFileSync("dist/node-LICENSE.txt", text.join("\r\n\r\n"));
