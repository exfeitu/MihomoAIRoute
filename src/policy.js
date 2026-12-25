// 这个函数有两种用途。inspect 为 true 时只收集节点信息，否则返回分流配置。
// plan.render 会把整个函数序列化给 Clash Party，保持函数自包含。修改函数体后要验证生成的覆写。
function main(config, tested = [], inspect = false, scoped = true) {
  const group = "AI·避开港澳台",
    googleGroup = "Gemini·自动切换";
  const legacy = ["AI·非港自动", "AI·自动优选", "OpenAI 排除香港"];
  const managed = [group, googleGroup, ...legacy];
  const groups = (config["proxy-groups"] || []).filter(
    (g) => g && !managed.includes(g.name),
  );
  if (
    !inspect &&
    scoped &&
    !tested.some((t) => t.groups.every((k) => groups.some((g) => g.name === k)))
  )
    return config;
  for (const g of groups) {
    if (Array.isArray(g.proxies))
      g.proxies = g.proxies.map((n) => (legacy.includes(n) ? group : n));
  }
  const groupNames = new Set(groups.map((g) => g.name));
  // 客户端只传入 config。用原始组名和本订阅的节点指纹交叉识别，避免同名串用。
  function fingerprint(p) {
    let h = 2166136261,
      j = 5381;
    const s = JSON.stringify([p.name, p.type, p.server, String(p.port)]);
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
  const identities = all.map(fingerprint);
  const matches = tested.filter((t) =>
    t.groups.every((g) => groupNames.has(g)),
  );
  const t = matches.length === 1 ? matches[0] : null;
  const matchSet = new Set(t ? t.known : []);
  const priority = t ? t.priority : [],
    pageOK = t ? t.pageOK : [],
    noGemini = t ? t.noGemini : [];
  const taskRegion = ["JP", "SG", "US", "KR", "CA", "AU", "NZ", "IN"];
  if (inspect)
    return all.map((p, i) => ({
      p,
      id: identities[i],
      cc: country(p.name),
      task: taskRegion.includes(country(p.name)),
    }));
  const members = [],
    eligible = [],
    unseen = [];
  let added = 0;
  all.forEach((p, i) => {
    const cc = country(p.name),
      id = identities[i];
    if (!cc || !/^[A-Z]{2}$/.test(cc)) return;
    if (t && !matchSet.has(id)) {
      added++;
      return;
    }
    if (matches.length > 1 || (t && !t.ai.includes(id))) return;
    if (!members.includes(p.name)) members.push(p.name);
    if (!taskRegion.includes(cc) || noGemini.includes(id)) return;
    if (t) eligible.push({ id, name: p.name });
    else unseen.push(p.name);
  });
  const ordered = [
    ...new Set(
      t
        ? priority
            .concat(pageOK)
            .map((id) => eligible.find((p) => p.id === id)?.name)
            .filter(Boolean)
        : unseen,
    ),
  ];
  const url = "https://www.gstatic.com/generate_204";
  groups.push(
    ordered.length
      ? {
          name: googleGroup,
          type: "fallback",
          proxies: ordered,
          url,
          interval: 120,
          lazy: false,
          "expected-status": "204",
        }
      : { name: googleGroup, type: "select", proxies: ["REJECT"] },
  );
  groups.push(
    members.length
      ? {
          name: group,
          type: "url-test",
          proxies: members,
          url,
          interval: 300,
          tolerance: 50,
          lazy: true,
        }
      : { name: group, type: "select", proxies: ["REJECT"] },
  );
  config["proxy-groups"] = groups;
  const domains = [
    // ChatGPT、Codex、Sora
    "openai.com",
    "openai.org",
    "chatgpt.com",
    "chat.com",
    "oaistatic.com",
    "oaiusercontent.com",
    "sora.com",
    "chatgpt.livekit.cloud",
    "openai.com.cdn.cloudflare.net",
    "openaiapi-site.azureedge.net",
    "openaicom.imgix.net",
    "openai-api.arkoselabs.com",
    "openaicomproductionae4b.blob.core.windows.net",
    "production-openaicom-storage.azureedge.net",
    // Claude、Claude Code
    "anthropic.com",
    "claude.ai",
    "claude.com",
    "claudeusercontent.com",
    "claude.site",
    "claudeassets.com",
    // 其他常用 AI 助手、编辑器与模型 API
    "copilot.microsoft.com",
    "copilot.com",
    "copilot.cloud.microsoft",
    "githubcopilot.com",
    "githubcopilotusercontent.com",
    "copilot-proxy.githubusercontent.com",
    "sydney.bing.com",
    "edgeservices.bing.com",
    "perplexity.ai",
    "pplx.ai",
    "grok.com",
    "x.ai",
    "poe.com",
    "mistral.ai",
    "meta.ai",
    "cohere.com",
    "cursor.com",
    "cursor.sh",
    "cursorapi.com",
    "cursor-cdn.com",
    "windsurf.com",
    "codeium.com",
    "codeiumdata.com",
    "openrouter.ai",
    "huggingface.co",
    "hf.co",
    "groq.com",
    "replicate.com",
    "fal.ai",
    "midjourney.com",
    "elevenlabs.io",
    "runwayml.com",
    "suno.com",
    "suno.ai",
    "character.ai",
    "coze.com",
    "qwen.ai",
    "deepseek.com",
    "kimi.com",
    "kimi.ai",
    "moonshot.ai",
    "z.ai",
    "minimax.io",
    "minimax.ai",
  ];
  // 保留原有 Google 共用域名分流规则。登录态 Gemini 还会请求 www.google.com / clients6.google.com /
  // play.google.com / 更多 *.googleapis.com 等未列入白名单的 Google 子域，它们原本落到
  // 订阅的默认分组，可能导致主页面和登录使用不同出口。
  const googleBroad = [
    "google.com",
    "google.com.hk",
    "googleapis.com",
    "googleusercontent.com",
    "gstatic.com",
    "google",
    "goog",
    "ggpht.com",
    "gvt1.com",
    "gvt2.com",
    "gvt3.com",
    "withgoogle.com",
    "google.dev",
  ];
  const googleDomains = [
    // Gemini、AI Studio、NotebookLM、Google AI 开发工具。Google 共用登录也走该组。
    "accounts.google.com",
    "gemini.google.com",
    "gemini.google",
    "bard.google.com",
    "bard.google",
    "aistudio.google.com",
    "makersuite.google.com",
    "ai.google.dev",
    "ai.studio",
    "aistudiocdn.com",
    "ai.google",
    "labs.google",
    "generativelanguage.googleapis.com",
    "generativeai.google",
    "aiplatform.googleapis.com",
    "notebooklm.google.com",
    "notebooklm.google",
    "notebook.google",
    "jules.google.com",
    "jules.google",
    "deepmind.com",
    "deepmind.google",
    "antigravity.google",
    "antigravity.googleapis.com",
    "alkalimakersuite-pa.clients6.google.com",
    "alkalimakersuiteapplets.pa.clients6.google.com",
    "alkalicore-pa.clients6.google.com",
    "webchannel-alkalimakersuite-pa.clients6.google.com",
    "proactivebackend-pa.googleapis.com",
    "robinfrontend-pa.googleapis.com",
    "geller-pa.googleapis.com",
    "aisandbox-pa.googleapis.com",
    "aida.googleapis.com",
    "cloudcode-pa.googleapis.com",
    "cloudaicompanion.googleapis.com",
    "daily-cloudcode-pa.googleapis.com",
    "notebooklm-pa.googleapis.com",
    "gemini.gstatic.com",
    "geminiweb-pa.clients6.google.com",
    "geminiweb-pa.googleapis.com",
    "signaler-pa.clients6.google.com",
    "waa-pa.clients6.google.com",
    "ogads-pa.clients6.google.com",
    "ogs.google.com",
    "ssl.gstatic.com",
    "www.gstatic.com",
    "lh3.googleusercontent.com",
    "aicode.googleapis.com",
    "jetski-webchannel.googleapis.com",
  ];
  const first = (ordered.length ? googleBroad : [])
    .map((d) => "DOMAIN-SUFFIX," + d + "," + googleGroup)
    .concat(googleDomains.map((d) => "DOMAIN-SUFFIX," + d + "," + googleGroup))
    .concat(domains.map((d) => "DOMAIN-SUFFIX," + d + "," + group));
  for (const k of [
    "aistudio",
    "makersuite",
    "generativelanguage",
    "-aiplatform.googleapis.com",
  ]) {
    first.push("DOMAIN-KEYWORD," + k + "," + googleGroup);
  }
  for (const k of ["openai", "chatgpt"]) {
    first.push("DOMAIN-KEYWORD," + k + "," + group);
  }
  // Antigravity 与自带语言服务访问 Google 共用接口时也使用 Gemini 出口。
  // 先按域名缩小范围，避免匹配本地端口、开发服务器和其他应用的 Google 请求。
  const googleHosts = [
    "googleapis.com",
    "google.com",
    "googleusercontent.com",
    "gstatic.com",
    "antigravity.google",
    "firebaseio.com",
  ];
  const hostMatch = googleHosts
    .map((d) => "(DOMAIN-SUFFIX," + d + ")")
    .join(",");
  const appMatch =
    "(PROCESS-NAME,Antigravity.exe),(PROCESS-PATH-REGEX,(?i).*antigravity.*language_server[.]exe$)";
  first.push(
    "AND,((OR,(" + hostMatch + ")),(OR,(" + appMatch + ")))," + googleGroup,
  );
  // 精确匹配生成过的规则，保留其他自定义规则，旧组引用迁移到可用组。
  const owned = new Set(
    first.concat(
      googleBroad.map((d) => "DOMAIN-SUFFIX," + d + "," + googleGroup),
    ),
  );
  const rest = (config.rules || [])
    .map((r) => {
      if (typeof r !== "string") return r;
      const fields = r.split(","),
        i = fields.length - (fields.at(-1) === "no-resolve" ? 2 : 1);
      if (legacy.includes(fields[i])) fields[i] = group;
      return fields.join(",");
    })
    .filter((r) => !owned.has(r));
  config.rules = first.concat(rest);
  return config;
}

module.exports = main;
