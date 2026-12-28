// 两个名称含义不同。前者是国内游戏站点，后者是游戏分类中带 cn 属性的条目。
const fs = require("node:fs");
const path = require("node:path");
const { spawnSync } = require("node:child_process");
const categories = ["category-games-cn", "category-games@cn"];

// 用所选内核在单独的目录校验本机数据库，不启动代理，也不下载缺失的数据。
// 有些库可以解析 @cn 却没有任何匹配项，不能只看进程退出码。
function available(opts, core) {
  const source = path.join(opts.party, "work", "geosite.dat");
  if (!core || !fs.existsSync(source)) return [];
  const dir = fs.mkdtempSync(path.join(opts.home, "games-"));
  try {
    fs.copyFileSync(source, path.join(dir, "geosite.dat"));
    const file = path.join(dir, "config.yaml");
    return categories.filter((category) => {
      fs.writeFileSync(
        file,
        JSON.stringify({
          "geox-url": { geosite: "http://127.0.0.1:1/disabled" },
          rules: [directRule(category), "MATCH,REJECT"],
        }),
      );
      const result = spawnSync(core, ["-t", "-d", dir, "-f", file], {
        windowsHide: true,
        timeout: 5000,
        encoding: "utf8",
      });
      return (
        result.status === 0 &&
        !/attribute match no rule|records:\s*0\b/i.test(
          result.stdout + result.stderr,
        )
      );
    });
  } catch {
    return [];
  } finally {
    fs.rmSync(dir, { force: true, recursive: true, maxRetries: 3 });
  }
}

// 即使分类库把 Steam 也收录进来，下载开关、社区和商店仍各自按原规则处理。
const exclusions = [
  "DOMAIN-SUFFIX,steamcommunity.com",
  "DOMAIN-SUFFIX,steampowered.com",
  "DOMAIN-SUFFIX,steamserver.net",
  "DOMAIN-SUFFIX,steamusercontent.com",
  "DOMAIN-SUFFIX,steamcontent.com",
  "DOMAIN-SUFFIX,steampipe.akamaized.net",
];
function directRule(category) {
  const except = exclusions.map((s) => "(NOT,((" + s + ")))");
  return "AND,((GEOSITE," + category + ")," + except.join(",") + "),DIRECT";
}
function kernelMatch(rule, line) {
  const category = categories.find((name) => directRule(name) === line);
  if (!category || rule?.type !== "AND" || rule.proxy !== "DIRECT")
    return false;
  const parts = [
    "(GeoSite," + category + ")",
    ...exclusions.map(
      (s) => "(NOT,(!(" + s.replace("DOMAIN-SUFFIX", "DomainSuffix") + ")))",
    ),
  ];
  return rule.payload === "(" + parts.join(" && ") + ")";
}
module.exports = { categories, available, directRule, kernelMatch };
