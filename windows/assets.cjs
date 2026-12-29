const fs = require("node:fs");
const path = require("node:path");
const { Resvg } = require("@resvg/resvg-js");

const source = "node_modules/flag-icons/flags/4x3";
const out = "build/flags";
fs.mkdirSync(out, { recursive: true });
// 主程序和界面测试共用系统的通知 API 引用。更新器无需这些引用。
const metadata = path.join(process.env.SystemRoot || "C:\\Windows", "System32", "WinMetadata");
const resources = [
  "/resource:node_modules/flag-icons/LICENSE,flags.LICENSE",
  "/reference:System.Runtime.dll,System.Runtime.WindowsRuntime.dll",
  ...["UI", "Foundation", "Data"].map(
    (part) => '/reference:"' + path.join(metadata, "Windows." + part + ".winmd") + '"',
  ),
];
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
const { taskRegion } = require("../src/policy")({}, [], "catalog");
fs.writeFileSync("build/regions.json", JSON.stringify(taskRegion));
resources.push("/resource:build/regions.json,regions.json");

// 猫身和双轨共用毛色，两个分流圆点分别配色。
function recolor(color) {
  const slots = ["fur", "ink", "upper", "lower"];
  const palette = new Map(
    slots.map((key) => ["#" + colors[0][key], "#" + color[key]]),
  );
  return cat.replace(/#[0-9a-f]{6}/gi, (value) => palette.get(value) || value);
}

// 双轨猫的小尺寸稿加粗轨道和轮廓，放大眼睛与分流圆点。
function traySvg(cat, size) {
  if (size > 32) return cat;
  return cat
    .replace('stroke-width="15"', 'stroke-width="17"')
    .replace('stroke-width="6.5"', 'stroke-width="8"')
    .replaceAll('stroke-width="4.4"', 'stroke-width="5.5"')
    .replaceAll('r="3.65"', 'r="4.85"')
    .replaceAll('r="8.4"', 'r="9.5"');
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

// 用编译期资源绘制旗帜，运行时无需联网或依赖工作目录。
fs.writeFileSync("build/flags.rs", "match code {\n" +
  fs.readdirSync(source).filter(f => /^[a-z]{2}\.svg$/.test(f) && f !== "xx.svg").map(f => f.slice(0, 2).toUpperCase()).map(code =>
   JSON.stringify(code)+' => Some(&include_bytes!("flags/'+code+'.png")[..]),').join("\n")+
  "\n_ => None }\n");
