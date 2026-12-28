// 这个函数有两种用途。inspect 为 true 时只收集节点信息，否则返回分流配置。
// plan.render 会把整个函数序列化给 Clash Party，保持函数自包含。修改函数体后要验证生成的覆写。
function main(config, tested = [], inspect = false, scoped = true, local = []) {
  // 独立命名空间。遇到已有同名组时停止，不能根据名称推断脚本所有权。
  const group = "AI Route·统一出口";
  const taskRegion = ["JP", "SG", "US", "KR", "CA", "AU", "NZ", "IN"];
  // 该函数会原样输出到客户端，同时供构建脚本和后台读取同一份地区定义。
  if (inspect === "catalog") return { group, taskRegion };
  const managed = [group];
  const groups = config["proxy-groups"] || [];
  if (!inspect && groups.some((g) => managed.includes(g.name))) return config;
  const groupNames = new Set(groups.map((g) => g.name));
  // 客户端只传入 config。用原始组名和本订阅的节点指纹交叉识别，避免同名串用。
  function fingerprint(p, revision = false) {
    let h = 2166136261,
      j = 5381;
    const s = JSON.stringify(
      revision ? p : [p.name, p.type, p.server, String(p.port)],
    );
    for (let k = 0; k < s.length; k++) {
      h = Math.imul(h ^ s.charCodeAt(k), 16777619);
      j = Math.imul(j, 33) ^ s.charCodeAt(k);
    }
    return (h >>> 0).toString(36) + "-" + (j >>> 0).toString(36);
  }
  const info =
    /流量|到期|重置|剩余|剩餘|网址|地址|订阅|訂閱|套餐|公告|客服|官网|升级客户端|电报群|防失联|重启网络|过滤掉|https?:|@|expire|traffic|quota|reset|remaining/i;
  const unsafe =
    /临时|臨時|应急|直连|未知|随机|中转至|回国|temporary|emergency|unknown|random|港|澳[門门]|台|臺|新北|高雄|桃[園园]|新竹|彰化|中[國国]|大[陸陆]|北京|上海|广东|广州|深圳|杭州|福建|厦门|重庆|成都|南京|江苏|香港|九龙|九龍|新界|hong[\W_]*kong|maca[ou]|taiwan|taipei|kaohsiung|formosa|shanghai|beijing|guangzhou|shenzhen|hongkong|(?:^|[^a-z])(?:hk[gpt]?|tw[n]?|mfm|tpe|mo|mac|khh|cn|chn|prc|china|pek|pvg|szx|can|hkg|twn|hksar|chs|chn)(?:[^a-z]|$)/i;
  const regions = {
    JP: /日本|东京|東京|大阪|京都|横滨|福冈|名古屋|\b(?:jpn?|japan|tokyo|osaka|kyoto|nrt|hnd|kix|fukuoka|nagoya)\b/i,
    SG: /新加坡|狮城|獅城|\b(?:sgp?|singapore|sin)\b/i,
    US: /美[国國]|洛杉[矶磯]|西雅[图圖]|硅谷|纽约|紐約|旧金山|圣何塞|凤凰城|盐湖城|芝加哥|\b(?:usa?|united states|america|los angeles|san francisco|seattle|chicago|new york|dallas|lax|sfo|sjc|nyc)\b/i,
    KR: /[韩韓][国國]|首[尔爾]|釜山|\b(?:kor|kr|korea|seoul|busan|icn)\b/i,
    GB: /英[国國]|[伦倫]敦|曼彻斯特|\b(?:uk|gb|gbr|britain|england|united kingdom|london|lhr)\b/i,
    CA: /加拿大|多伦多|温哥华|\b(?:ca|canada|toronto|vancouver|yvr|yyz)\b/i,
    AU: /澳大利[亚亞]|澳洲|悉尼|墨尔本|\b(?:au|aus|australia|sydney|melbourne|syd)\b/i,
    NZ: /新西[兰蘭]|紐西蘭|奥克兰|\b(?:nz|nzl|new zealand|auckland)\b/i,
    DE: /德[国國]|法[兰蘭]克福|柏林|\b(?:de|deu|germany|frankfurt|berlin)\b/i,
    FR: /法[国國]|巴黎|\b(?:fr|france|paris)\b/i,
    NL: /荷[兰蘭]|阿姆斯特丹|\b(?:nl|netherlands|amsterdam|ams)\b/i,
    CH: /瑞士|苏黎世|\b(?:ch|switzerland|zurich)\b/i,
    SE: /瑞典|斯德哥尔摩|\b(?:se|sweden|stockholm)\b/i,
    FI: /芬[兰蘭]|赫尔辛基|\b(?:fi|finland|helsinki)\b/i,
    IT: /意大利|義大利|米兰|罗马(?!尼亚)|\b(?:it|italy|milan|rome)\b/i,
    ES: /西班牙|马德里|\b(?:es|spain|madrid)\b/i,
    IE: /[爱愛][尔爾][兰蘭]|都柏林|\b(?:ie|ireland|dublin)\b/i,
    AT: /奥地利|奧地利|维也纳|\b(?:at|austria|vienna)\b/i,
    NO: /挪威|奥斯陆|\b(?:no|norway|oslo)\b/i,
    DK: /丹麦|丹麥|哥本哈根|\b(?:dk|denmark|copenhagen)\b/i,
    IN: /印度(?!尼西亚|尼西亞)|孟买|新德里|\b(?:in|india|mumbai|delhi)\b/i,
  };
  const other =
    /尼日利亚|欧洲|歐洲|俄罗斯|泰国|越南|菲律宾|马来西亚|印尼|印度尼西|巴西|土耳其|比利时|波兰|葡萄牙|捷克|匈牙利|希腊|罗马尼亚|保加利亚|克罗地亚|斯洛伐克|斯洛文尼亚|卢森堡|爱沙尼亚|拉脱维亚|立陶宛|马耳他|塞浦路斯|冰岛|列支敦士登|\b(?:ng|nigeria|eu|europe|ru|russia|th|thailand|vn|vietnam|ph|philippines|my|malaysia|id|indonesia|br|brazil|tr|turkey|be|belgium|pl|poland|pt|portugal|cz|czech|hu|hungary|gr|greece|ro|romania|bg|bulgaria|hr|croatia|sk|slovakia|si|slovenia|lu|luxembourg|ee|estonia|lv|latvia|lt|lithuania|mt|malta|cy|cyprus|is|iceland|li|liechtenstein)\b/i;
  function country(name) {
    const s = name
      .normalize("NFKC")
      .replace(/[\u200b-\u200f\ufeff]/g, "")
      .replace(/韩SK/gi, "韩国")
      .replace(/[_\d]+/g, " ");
    if (
      unsafe.test(s) ||
      other.test(s) ||
      /(?:^|[^a-z])(?:hk|tw|cn|mo)(?:jp|sg|us|kr)|(?:jp|sg|us|kr)(?:hk|tw|cn|mo)(?:$|[^a-z])/i.test(
        s,
      )
    )
      return "";
    const found = new Set(
      Object.keys(regions).filter((cc) => regions[cc].test(s)),
    );
    for (const flag of s.match(/[\u{1F1E6}-\u{1F1FF}]{2}/gu) || []) {
      found.add(
        Array.from(flag, (x) =>
          String.fromCharCode(x.codePointAt(0) - 127397),
        ).join(""),
      );
    }
    const cc = [...found][0];
    return found.size === 1 && regions[cc] ? cc : "";
  }
  const all = (config.proxies || []).filter(
    (p) =>
      p &&
      p.name &&
      p.server &&
      p.port &&
      p.type &&
      !p["dialer-proxy"] &&
      !/^(direct|reject|reject-drop|dns|pass|compatible|select|fallback|url-test|load-balance|relay)$/i.test(
        p.type,
      ) &&
      !/^(?:DIRECT|REJECT|GLOBAL|PASS|COMPATIBLE|REJECT-DROP)$/i.test(p.name) &&
      !groupNames.has(p.name) &&
      !managed.includes(p.name) &&
      !info.test(p.name.normalize("NFKC")),
  );
  // map 的第二个参数是索引，不能让它误作 revision 标志而改变旧版本节点 ID。
  const identities = all.map((p) => fingerprint(p));
  const matches = tested.filter((t) =>
    t.groups.every((g) => groupNames.has(g)),
  );
  const t = matches.length === 1 ? matches[0] : null;
  const matchSet = new Set(t ? t.known : []);
  const priority = t ? t.priority : [],
    pageOK = t ? t.pageOK : [],
    noGemini = t ? t.noGemini : [];
  if (inspect)
    return all.map((p, i) => ({
      p,
      id: identities[i],
      stamp: fingerprint(p, true),
      cc: country(p.name),
      task: taskRegion.includes(country(p.name)),
    }));
  // Clash Party 只传 config，没有订阅 ID。当前订阅规则还必须匹配原组和已检测端点。
  // 未绑定订阅只接收全局规则；同名但端点完全不同的订阅不能认领个人规则。
  const scopedMatch = !!t && identities.some((id) => matchSet.has(id));
  const rules = config.rules || [];
  const injected = [];
  if (local.length) {
    const normalize = (line) =>
      String(line)
        .split(",")
        .map((x, i) => (i === 2 ? x.trim() : x.trim().toLowerCase()))
        .join(",");
    const existing = new Set(rules.map(normalize));

    // 只判断能静态证明的交集。保留已有直连和拒绝边界，不能靠前插改写它们。
    const boundaries = Array.from(existing, (s) => s.split(",")).filter(
      ([, , a]) => ["DIRECT", "REJECT", "REJECT-DROP"].includes(a),
    );
    const within = (v, suffix) => v === suffix || v.endsWith("." + suffix);
    const network = (v) => {
      const [ip, bits] = v.split("/");
      return [
        ip.split(".").reduce((n, x) => 256 * n + Number(x), 0),
        Number(bits),
      ];
    };
    function overlaps([a, x], [b, y]) {
      if (a === b && x === y) return true;
      if (a === "ip-cidr" && b === a) {
        const [u, m] = network(x),
          [v, n] = network(y);
        const size = 2 ** (32 - Math.min(m, n));
        return Math.floor(u / size) === Math.floor(v / size);
      }
      if (!a.startsWith("domain") || !b.startsWith("domain")) return false;
      return (
        (a === "domain-suffix" && within(y, x)) ||
        (b === "domain-suffix" && within(x, y)) ||
        (a === "domain-keyword" && y.includes(x)) ||
        (b === "domain-keyword" && x.includes(y))
      );
    }
    for (const item of local) {
      if (!item.global && !scopedMatch) continue;
      const target = item.line.split(",")[2];
      if (target !== "DIRECT" && !groupNames.has(target)) continue;
      const key = normalize(item.line);
      if (
        existing.has(key) ||
        (item.compiled && existing.has(normalize(item.compiled)))
      )
        continue;
      const parts = key.split(",");
      if (
        boundaries.some((rule) => rule[2] !== target && overlaps(parts, rule))
      )
        continue;
      existing.add(key);
      injected.push(item.compiled || item.line);
    }
  }
  if (!matches.length) {
    if (injected.length) config.rules = injected.concat(rules);
    return config;
  }
  // 只允许同一次检测的端点与配置。无结果、组名歧义和新增节点均不能猜测可用性。
  const eligible = new Map();
  const useGPT = matches.some((record) => record.gpt !== false);
  all.forEach((p, i) => {
    const id = identities[i],
      cc = country(p.name);
    if (
      !t ||
      !cc ||
      !matchSet.has(id) ||
      !t.ai.includes(id) ||
      !t.stamps ||
      t.stamps[id] !== fingerprint(p, true)
    )
      return;
    if (
      taskRegion.includes(cc) &&
      pageOK.includes(id) &&
      !noGemini.includes(id)
    )
      eligible.set(id, p.name);
  });
  const ordered = [
    ...new Set(priority.map((id) => eligible.get(id)).filter(Boolean)),
  ];
  const url = "https://www.gstatic.com/generate_204";
  groups.push(
    ordered.length
      ? {
          name: group,
          type: "fallback",
          proxies: ordered,
          url,
          interval: 120,
          lazy: false,
          "expected-status": "204",
        }
      : { name: group, type: "select", proxies: ["REJECT"] },
  );
  config["proxy-groups"] = groups;
  // 只匹配专用主机。共享 Google 登录、静态资源和开发接口必须同时匹配应用。
  // 不用 google.com / googleapis.com 后缀，也不使用关键词兜底。
  const first = [];
  const exact = (host, dest) => first.push("DOMAIN," + host + "," + dest);
  for (const host of [
    "gemini.google.com",
    "gemini.google",
    "gemini.gstatic.com",
    "geminiweb-pa.clients6.google.com",
    "geminiweb-pa.googleapis.com",
    "generativelanguage.googleapis.com",
    "antigravity.google",
    "antigravity.google.com",
    "antigravity.googleapis.com",
  ])
    exact(host, group);
  const apps = [
    "(PROCESS-NAME,Antigravity.exe)",
    "(PROCESS-PATH-REGEX,(?i)^.*[\\\\/]antigravity[\\\\/].*[\\\\/]language_server(?:_windows_(?:x64|arm64))?[.]exe$)",
    "(PROCESS-NAME,Gemini.exe)",
  ];
  for (const host of [
    "accounts.google.com",
    "oauth2.googleapis.com",
    "www.googleapis.com",
    "cloudcode-pa.googleapis.com",
    "daily-cloudcode-pa.googleapis.com",
    "cloudaicompanion.googleapis.com",
    "aicode.googleapis.com",
    "www.gstatic.com",
    "aisandbox-pa.googleapis.com",
    "jetski-webchannel.googleapis.com",
  ]) {
    // 显式直连和拒绝是共享服务的边界，保留订阅设置。
    if (
      rules.some((rule) => {
        const [kind, value, target] = String(rule).split(",");
        return (
          (target === "DIRECT" || target === "REJECT") &&
          ((kind === "DOMAIN" && value === host) ||
            (kind === "DOMAIN-SUFFIX" &&
              (value === host || host.endsWith("." + value))))
        );
      })
    )
      continue;
    first.push(
      "AND,((DOMAIN," + host + "),(OR,(" + apps.join(",") + ")))," + group,
    );
  }
  if (useGPT) {
    // 与 Gemini、Antigravity 引用同一实例，避免两个健康检查各自选择不同出口。
    for (const host of ["chatgpt.com", "oaistatic.com", "oaiusercontent.com"])
      first.push("DOMAIN-SUFFIX," + host + "," + group);
    for (const host of [
      "openai.com",
      "www.openai.com",
      "chatgpt.livekit.cloud",
      "chat.openai.com",
      "api.openai.com",
      "auth.openai.com",
      "auth0.openai.com",
      "platform.openai.com",
    ])
      exact(host, group);
  }
  config.rules = first.concat(injected, rules);
  return config;
}

module.exports = main;
