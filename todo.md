# 待办｜Clash AI Route 无法接管已有的 AI 分流覆写

**状态**　v0.8.1 已完成代码和隔离测试，原问题电脑仍需按 [迁移说明](README.md#从旧版迁移到-v081) 确认并导入。以下是原始诊断记录。2026-12-25 在 Windows 上复核，版本 v0.8.0（`cae5652`）。v0.7.0 已出现同一现象。升级前后 `state.json` 和本地生成的脚本内容均未变化。

**目标**　让用户能看出为什么自动监测一直等待，并能在保留现有分流规则的前提下完成绑定或选择继续使用原覆写。当前只做了只读诊断，未重新绑定、导入脚本或修改 Clash Party。

## 现场证据

在安装目录运行 `.\airoute.exe status --json`，得到以下关键字段（省略进程号）。

```json
{"version":"0.8.0","state":"waiting","meter":"running","error":null,"paused":false,"busy":false,"visible":false}
```

| 检查项 | 现场结果 |
| --- | --- |
| 主程序、监测后台、流量账本 | 进程均在运行，账本有新记录。CLI 的 `error: null` 不能说明覆写绑定成功。 |
| Clash Party 运行内核 | 本地控制接口返回 `rule` 模式。两个策略组都已选中组内节点，均未选中 DIRECT 或 REJECT。未实测外部服务连通性。 |
| `AI·避开港澳台` | URLTest，47 个候选节点，66 条规则指向该组。 |
| `Gemini·自动切换` | Fallback，10 个候选节点，67 条规则指向该组。 |
| 订阅与本地状态 | 当前订阅 ID 与 `data/state.json` 的 `id` 一致。按程序规则计算的 `data/MihomoAIRoute.js` 摘要与 `state.scriptHash` 一致，`history` 为空。 |
| Clash Party 覆写 | 共 2 个 JS 覆写，只有 1 个启用全局。全局脚本包含上述两个组名，但与记录的摘要不符，即使忽略全部空白也与本地脚本不同。另一个未全局启用的脚本也不匹配。 |
| 直接调用 `snapshot(opts, state)` | 抛出 `unbound`。当前全局脚本中符合绑定条件的数量为 **0**。 |

**影响范围**　Clash Party 仍按已加载的规则分流，流量统计继续工作。AI Route 在检测前就被绑定校验拦下，无法自动检测节点、更新排序，v0.8.0 的 Gemini 地区偏好保存也经过同一校验。尚不能确定全局脚本来自旧版、手工修改还是其他来源。组名相同不足以证明脚本可安全替换。

## 定位与复现

1. `src/party.js:57–103` 的 `init()` 生成初始脚本并记录摘要。`snapshot()` 先检查当前订阅，再从 `%APPDATA%\mihomo-party\override.yaml` 中筛选全局 JS，读取 `override/<id>.js`，去掉开头 BOM、统一 CRLF 为 LF、去除首尾空白后对比摘要。恰好一个匹配才继续，零个或多个都报 `unbound`。后续运行配置校验尚未执行。
2. `src/engine.js` 的 `tick()` 在检测和地区排序前调用 `snapshot()`。遇到 `unbound` 会清空展示数据并发出说明。查看 `windows/Tray.cs` 返回 `RouteStatus` 的逻辑，`current.rows == null` 映射为 `waiting`，CLI 未携带具体绑定原因。
3. 用 `test/monitor.test.js` 中的 `setup(t)` 构造临时订阅。先确认正常绑定，再只给临时目录的 `override/sample.js` 追加一行注释，保留组名、订阅和全局开关，保持 `state.json` 不变。再次调用 `snapshot(opts, json(opts.db))` 应报 `unbound`。已有测试覆盖扫描期间被手动修改的情形，可补充启动前已不匹配的用例。

**另查重新绑定入口（静态代码线索，未在真实配置上执行）**　`windows/Tray.cs` 的 `Rebind()` 打开 `BindSheet`，`windows/Sheets.cs` 启动 `reinit` 子进程。`src/engine.js` 的 `cli()` 在处理 `reinit` 前检查 `running.lock`，常驻 `watch` 仍在时可能报 `exists`。请在隔离环境验证。另检查 `windows/Tray.Engine.cs` 的 `TryAutoBind()` 成功生成本地文件后是否缺少导入指引，以及重新生成后界面是否过早提示“已更新绑定”。

## 建议修复与验收

- [x] 界面和 CLI 能区分未导入、未启用全局、脚本内容不匹配、多个匹配项和订阅不一致。保留现有 CLI 状态字段，补充可读原因与下一步，不输出订阅地址、节点名或脚本正文。
- [x] 发现已有同名策略组时，提示用户检查现有覆写，提供保留现状或明确确认后迁移的路径。取消时原配置不变。不要仅凭组名接管、手改 `scriptHash` 或直接覆盖全局脚本。`src/party.js` 的 `commit()` 会写回脚本、运行配置和状态文件。
- [x] 在测试环境验证后台运行时可以完成重新绑定。区分“已生成脚本”和“已验证绑定”。导入正确脚本、启用全局并重新应用后，满足其余条件时应能从 `waiting` 进入 `scanning` 或 `monitoring`，并能保存 Gemini 地区顺序。重启后复核。
- [x] 覆盖零匹配、多匹配、仅 BOM/换行差异、真实内容变更、扫描中修改和重载失败回滚。验证未授权时不写覆写，流量历史、监测计划和个人设置保留。运行 `npm test`，并在隔离环境核对托盘与 CLI 状态。
