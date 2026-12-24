const fs = require("node:fs");
const path = require("node:path");
const { Resvg } = require("@resvg/resvg-js");

const source = "node_modules/flag-icons/flags/4x3";
const out = "build/flags";
fs.mkdirSync(out, { recursive: true });
const resources = ["/resource:node_modules/flag-icons/LICENSE,flags.LICENSE"];
for (const file of fs.readdirSync(source).sort()) {
  if (!/^[a-z]{2}\.svg$/.test(file) || file === "xx.svg") continue;
  const code = file.slice(0, 2).toUpperCase();
  const flag = new Resvg(fs.readFileSync(path.join(source, file)), {
    fitTo: { mode: "width", value: 64 },
    font: { loadSystemFonts: false },
  });
  const target = `${out}/${code}.png`;
  fs.writeFileSync(target, flag.render().asPng());
  resources.push(`/resource:${target},flags.${code}.png`);
}
fs.writeFileSync(`${out}/assets.rsp`, resources.join("\n") + "\n");
