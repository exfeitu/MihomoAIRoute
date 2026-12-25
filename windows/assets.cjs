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

const cat = fs.readFileSync("windows/tray.svg", "utf8");
const colors = require("./icon-colors.json");

// 原稿中的五个颜色分别对应毛色、虎斑、描边和两个分流圆点。只替换色值，所有尺寸共用同一套轮廓。
function recolor(color) {
  const slots = ["fur", "stripe", "ink", "left", "right"];
  const palette = new Map(
    slots.map((key) => ["#" + colors[0][key], "#" + color[key]]),
  );
  return cat.replace(/#[0-9a-f]{6}/gi, (value) => palette.get(value) || value);
}

// 虎斑金在小尺寸下加粗轮廓，同时扩大画布，给耳朵和分流圆点留出边距。
function traySvg(cat, size) {
  if (size > 32) return cat;
  const stroke = size <= 20 ? 24 : size <= 26 ? 19 : 16;
  const small = cat
    .replace('stroke-width="14"', `stroke-width="${stroke}"`)
    .replace('viewBox="566 24 424 424"', 'viewBox="557 15 442 442"');
  if (size > 20) return small;

  // 16 和 20 像素只保留两条宽背纹，避免尾巴上的细纹与描边混在一起。
  return small.replace(
    /(<path id="stripes"[^>]* d=")[^"]+/,
    "$1M637 248Q643 302 715 329Q686 270 689 221ZM709 224Q719 281 781 302Q756 248 767 212Z",
  );
}

const sizes = [16, 20, 24, 26, 28, 32, 39, 40, 48, 52, 64, 78, 96, 128, 256];
function buildIcon(cat) {
  const header = Buffer.alloc(6 + 16 * sizes.length);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(sizes.length, 4);
  let offset = header.length;
  const frames = sizes.map((size, index) => {
    const png = new Resvg(traySvg(cat, size), {
      fitTo: { mode: "width", value: size },
      font: { loadSystemFonts: false },
    })
      .render()
      .asPng();
    const entry = 6 + 16 * index;
    header[entry] = header[entry + 1] = size === 256 ? 0 : size;
    header.writeUInt16LE(1, entry + 4);
    header.writeUInt16LE(32, entry + 6);
    header.writeUInt32LE(png.length, entry + 8);
    header.writeUInt32LE(offset, entry + 12);
    offset += png.length;
    return png;
  });
  return Buffer.concat([header, ...frames]);
}

// 默认图标也用作 Windows 文件图标。其余配色跟随程序一起打包，运行时不需要 SVG 渲染器。
fs.mkdirSync("build/icons", { recursive: true });
const icons = ["/resource:windows/icon-colors.json,icon-colors.json"];
for (const color of colors) {
  const name = color === colors[0] ? "tray.ico" : "icons/" + color.id + ".ico";
  fs.writeFileSync("build/" + name, buildIcon(recolor(color)));
  icons.push("/resource:build/" + name + "," + name);
}
fs.writeFileSync("build/icons/icons.rsp", icons.join("\n") + "\n");
fs.writeFileSync(
  "build/assets.rsp",
  [...resources, ...icons].join("\n") + "\n",
);
