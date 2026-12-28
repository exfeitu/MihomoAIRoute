// 为隔离内核构造最小 GeoSiteList。只含测试域名，无需下载或提交真实分类库。
const fs = require("node:fs");
const path = require("node:path");
function field(id, data) {
  const bytes = Buffer.from(data);
  const n = bytes.length;
  const length = n < 128 ? [n] : [(n & 127) | 128, n >> 7];
  return Buffer.concat([Buffer.from([id * 8 + 2, ...length]), bytes]);
}
function site(name, domains, cn = false) {
  return field(
    1,
    Buffer.concat([
      field(1, name),
      ...domains.map((domain) =>
        field(
          2,
          Buffer.concat([
            Buffer.from([8, 2]),
            field(2, domain),
            ...(cn ? [field(3, field(1, "cn"))] : []),
          ]),
        ),
      ),
    ]),
  );
}
module.exports = function writeSites(
  directory,
  domestic = true,
  tagged = true,
) {
  fs.writeFileSync(
    path.join(directory, "geosite.dat"),
    Buffer.concat([
      site("CN", ["test.invalid"]),
      ...(domestic
        ? [
            site("CATEGORY-GAMES-CN", [
              "game.invalid",
              "steampowered.com",
              "steamcommunity.com",
            ]),
          ]
        : []),
      site(
        "CATEGORY-GAMES",
        [
          "cdn-game.invalid",
          "steamserver.net",
          "steamcontent.com",
          "steampipe.akamaized.net",
        ],
        tagged,
      ),
    ]),
  );
};
