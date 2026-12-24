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

const cat = fs.readFileSync("windows/tray.svg");
const sizes = [16, 20, 24, 26, 28, 32, 39, 40, 48, 52, 64, 78, 96, 128, 256];
const header = Buffer.alloc(6 + 16 * sizes.length);
header.writeUInt16LE(1, 2);
header.writeUInt16LE(sizes.length, 4);
let offset = header.length;
const frames = sizes.map((size, index) => {
  const png = new Resvg(cat, {
    fitTo: { mode: "width", value: size },
    font: { loadSystemFonts: false },
  }).render().asPng();
  const entry = 6 + 16 * index;
  header[entry] = header[entry + 1] = size === 256 ? 0 : size;
  header.writeUInt16LE(1, entry + 4);
  header.writeUInt16LE(32, entry + 6);
  header.writeUInt32LE(png.length, entry + 8);
  header.writeUInt32LE(offset, entry + 12);
  offset += png.length;
  return png;
});
fs.writeFileSync("build/tray.ico", Buffer.concat([header, ...frames]));
resources.push("/resource:build/tray.ico,tray.ico");
fs.writeFileSync("build/assets.rsp", resources.join("\n") + "\n");
