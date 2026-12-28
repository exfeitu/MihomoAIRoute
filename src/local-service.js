// 常驻进程负责调度和互斥。本模块只处理一次读取、预览或带版本检查的保存。
const { isDeepStrictEqual: eq } = require("node:util");
const {
  atomic,
  json,
  snapshot,
  controller,
  verify,
  commit,
} = require("./party");
const reason = {
  localRestored: "已恢复旧配置，但网络仍未通过校验，请检查代理连接。",
  localHold: "不能证明全部订阅等价，保留旧来源。请关闭迁移选项后预览。",
  localRecheck: "请先在 Clash Party 重新应用并重启，再检查旧来源和新规则。",
  localScope: "订阅无法区分或读取不完整，不能安全应用当前订阅专属规则。",
  localGroup: "策略组不存在或不能跨订阅使用，请改选当前订阅。",
  localGeo:
    "本机游戏分类不可用，请更新 geosite.dat 后恢复默认或关闭缺失的分类。",
  localFormat: "规则格式、ID 或配置版本无效。",
  localConflict: "相同条件有不同目标或参数，请逐条关闭冲突项。",
  localExit: "无法验证合格的 AI 出口与 TLS 连接，已取消应用。",
  localWatch: "看护进程未就绪。",
  sync: "配置与当前订阅不同步，请先在 Clash Party 重新应用。",
};

async function localSettings(opts, msg, emit) {
  const state = json(opts.db),
    snap = snapshot(opts, state),
    api = controller();
  await verify(snap.runtime, api, state.localOwned);
  const result = require("./local-preview").preview(
    opts,
    snap,
    state,
    (await api("/rules")).rules,
    { ...msg, kernel: api.kernel },
  );
  if (msg.action === "save") {
    if (result.reply.revision !== msg.revision) throw Error("changed");
    emit("正在校验本地分流规则");
    const local = require("./local-rules");
    if (
      !result.transition &&
      eq(
        local.active(state.localRules, state.id),
        local.active(result.next.localRules, state.id),
      )
    ) {
      result.guard();
      atomic(
        opts.db,
        JSON.stringify({ ...state, localRules: result.next.localRules }),
      );
    } else {
      await commit(
        opts,
        {
          ...snap,
          base: result.base,
          transition: result.transition,
          checkSources: result.checkSources,
          guard: result.guard,
        },
        result.next,
        api,
        undefined,
        require("./local-guard"),
      );
    }
  }
  return result.reply;
}
module.exports = { localSettings, reason };
