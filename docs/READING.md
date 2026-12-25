# 从一次点击读懂 Clash AI Route

第一次读这个仓库，建议先做下面的两分钟实验，再沿着感兴趣的一条路线读。每个链接都指向源码，打开文件后用 Ctrl + F 搜索文中的函数名。

## 两分钟实验 · 哪些节点会被复测

在仓库根目录用 PowerShell 运行下面的例子。它只在内存里筛选虚构数据，不启动托盘，不连接代理，也不改配置。

```powershell
@'
const { jobs } = require("./src/plan");
const rows = [{ id: "A" }, { id: "B" }, { id: "C" }];
const state = { results: [{ id: "A", score: 1700 }, { id: "B" }] };

for (const task of ["check", "top", "full"]) {
  const job = jobs(rows, state, task);
  console.log(task, job?.rows.map(row => row.id) ?? []);
}
'@ | node
```

| 输入给 `jobs` 的任务 | 选中 | 原因 |
| --- | --- | --- |
| `check` | C | 只有 C 从未测过 |
| `top` | A、C | A 有历史评分，C 是新增节点 |
| `full` | A、B、C | 全部重新测 |

试着给 B 补上 `score: 2100`，先猜哪一行会变，再运行一次。对照 [plan.js](../src/plan.js) 里的 `needsTest` 和 `selected` 就能找到原因。真实记录还保存了节点配置摘要 `revision`。节点即使没有改名，配置变化也会触发复测。

**这里的任务名是函数参数。** 直接运行 `node src/engine.js top` 或 `full` 会发起真实网络请求，并可能改写覆写和运行配置。命令行的 `check` 只查看状态，界面主动检查订阅变化时发送的是 `delta`，后台再把它转成上表的 `check`。

## 先认清程序的几个入口

```mermaid
flowchart TD
    cli["airoute.exe 命令行"] -->|命名管道| tray["MihomoAIRoute.exe 托盘和窗口"]
    tray -->|标准输入发送命令| engine["node.exe 运行 engine.cjs"]
    engine -->|标准输出逐行返回 JSON| tray
    engine --> route["节点检测和分流"]
    engine --> meter["流量采集和查询"]
    route --> party["Clash Party 和 Mihomo"]
    meter --> db[("本机 SQLite 账本")]
    tray -->|用户打开更新窗口| updater["MihomoUpdate.exe"]
    updater -->|查询状态和启停| cli
```

- **窗口从哪里开始运行？** [Tray.cs](../windows/Tray.cs) 的 `Main` 创建托盘应用。C# 的 `partial` 让同一个类可以写在多个文件里。[Tray.Layout.cs](../windows/Tray.Layout.cs) 管布局，[Tray.Engine.cs](../windows/Tray.Engine.cs) 管后台通信，它们共用同一份窗口状态。
- **后台从哪里开始运行？** [engine.js](../src/engine.js) 底部的 `cli` 解析命令，`run` 管理监测和采集。安装包中的 `engine.cjs` 是 [构建脚本](../windows/build.ps1) 打包生成的，修改源码要从 `src/` 开始。
- **终端怎样控制托盘？** [Airoute.cs](../windows/cli/Airoute.cs) 查找同一会话、同一安装目录的程序，经 [ControlPipe.cs](../windows/ControlPipe.cs) 把命令送到 `RouteTray.HandleCommand`。

## 登录自启为什么只设置一次

在 [Tray.cs](../windows/Tray.cs) 里，`ApplyFirstRunDefault` 在 `StartEngine` 前运行，因为后台会创建本地数据。[LoginStartup.cs](../windows/LoginStartup.cs) 发现已有数据时保留旧版的启动设置。新用户首次运行时会注册带 `--tray` 的启动命令，并记录已经处理过默认值。[Sheets.cs](../windows/Sheets.cs) 里的开关直接读写当前用户的启动项。这个记录让用户关闭自启后，即使重建数据目录也不会重复开启。

## 路线一 · 点下「复测优先节点」之后

1. **接收命令。** 在 [Tray.cs](../windows/Tray.cs) 搜 `Send("top")`，再到 [engine.js](../src/engine.js) 看 `tick`。手动按钮和定时计划最终使用相同的检测流程。[schedule.js](../src/schedule.js) 的 `take` 负责合并同时到期的任务，避免全量检测后紧接着再测一次优先节点。
2. **确定范围。** [party.js](../src/party.js) 的 `snapshot` 读取当前绑定并记住文件内容的摘要。接下来就是刚才实验里的 `jobs`。
3. **得到评分。** [probe.js](../src/probe.js) 的 `scan` 安排多节点检测，`measure` 测一个节点。成功的一轮会把应用页、登录入口和资源请求耗时相加。假设三轮分别是 1000、1200、2000 毫秒，平均为 1400，最慢为 2000。两者再取平均，评分就是 **1700 毫秒**。所以偶尔很慢的节点会被排到后面。
4. **合并成绩。** [plan.js](../src/plan.js) 的 `merge` 按节点 ID 把新成绩放回订阅列表。`rankGemini` 只保留通过三轮检测的候选。默认按评分排序。若在 [GeminiSheet.cs](../windows/GeminiSheet.cs) 选择日本、新加坡，`state.json` 中的 `geminiRegions` 就是 `["JP","SG"]`。实测日本出口先排，新加坡其次，其他地区共用最后一档。每档内部按评分排序。保存时 `reorderGemini` 复用已有成绩，保留普通 AI 的候选顺序和检测历史。
5. **提交并刷新。** [party.js](../src/party.js) 的 `commit` 会检查检测期间文件有没有变化，校验配置并保留恢复信息。后台发出状态后，[Tray.Engine.cs](../windows/Tray.Engine.cs) 的 `HandleEngineLine` 通过 `BeginInvoke` 把刷新交回窗口线程。

改分流规则前，先看 [policy.js](../src/policy.js) 和 `plan.render`。后者会把整个 `main` 函数转成文本写进覆写。函数内部添加注释也会改变生成文件的摘要。只想解释实现时，写在函数外面即可。

## 路线二 · 为什么今天只增加了 300 字节

假设同一条连接的累计下载量从 1000 变为 1300 字节。假设这一轮只有这条连接可见，内核总下载量却增加了 360 字节。

| 在哪里看 | 这一步做什么 |
| --- | --- |
| [meter_source.js](../src/meter_source.js) | 从 `profile.yaml` 读取订阅信息，通过本机管道读取 `/connections` 快照 |
| [meter_labels.js](../src/meter_labels.js) | 识别应用、域名、分流路径和节点倍率 |
| [meter_counter.js](../src/meter_counter.js) | `sample` 用前一次快照作基线，给该连接记 1300 − 1000 = **300 字节**。在没有其他差额时，`settle` 将多出的 **60 字节**记为未归属 |
| [meter.js](../src/meter.js) | `loop` 串行采样，`flush` 取出累积的增量。报表查询前会先写库，避免重复加上内存中的数据 |
| [meter_db.js](../src/meter_db.js) | `flushPending` 写入 SQLite，`queryReport` 按时间、订阅和维度汇总 |
| [meter_alerts.js](../src/meter_alerts.js) | 根据用量、套餐和重置信息估算预算，处理提醒 |

**拖动图表时怎么保证数据显示在正确的位置？** [TrafficPanel.cs](../windows/TrafficPanel.cs) 的 `BuildQueryParams` 取当前可见的时间区间，包含起点、排除终点。时间戳以秒为单位。[Tray.Engine.cs](../windows/Tray.Engine.cs) 给每个查询分配 `reqId`。[meter_ipc.js](../src/meter_ipc.js) 收到 `meter_query`，在 `meter_report` 里原样带回编号。窗口只显示最新请求的结果，较早的回复即使晚到也不会覆盖当前图表。

改绘制和滚轮缩放看 [TrafficChart.cs](../windows/TrafficChart.cs)，改拖动看 [TrafficPan.cs](../windows/TrafficPan.cs)，改预算展示看 [TrafficPanel.Budgets.cs](../windows/TrafficPanel.Budgets.cs)，改页面布局看 [TrafficPanel.Layout.cs](../windows/TrafficPanel.Layout.cs)。报表字段在 [TrafficModels.cs](../windows/TrafficModels.cs) 里。

## 改猫咪配色，从哪里开始

[icon-colors.json](../windows/icon-colors.json) 的每一行定义一种配色。第一行对应 [原稿](../windows/tray.svg) 的五个色值，其余各行分别指定毛色、条纹、轮廓和两个圆点。[assets.cjs](../windows/assets.cjs) 构建时为每种配色生成 15 个尺寸，最小两档只画两条宽背纹。

[IconSheet.cs](../windows/IconSheet.cs) 处理选择与预览，[IconPalette.cs](../windows/IconPalette.cs) 把稳定的配色 ID 写入本机。保存成功后，`RouteTray.ApplyIcon` 按实际尺寸替换托盘、标题栏和侧栏图标，再释放旧图标。因为颜色独立于监测后台，换色时不用重启检测或重新加载订阅。

## 更新失败时，谁来恢复旧版

[UpdateLauncher.cs](../windows/UpdateLauncher.cs) 把内嵌更新器释放到独立目录，主程序退出后它仍能运行。[ReleaseUpdater.cs](../windows/update/ReleaseUpdater.cs) 查询正式版，核对压缩包校验和及文件清单。[Install.cs](../windows/update/Install.cs) 的 `Apply` 先检查是否正在检测或写配置，再保存运行状态、停止旧进程、逐个替换文件。每成功替换一个文件，就把文件名压入栈。失败时按相反顺序恢复，再尝试恢复先前的运行状态。

程序文件与个人数据分开放置。默认的 `data/` 下，`state.json` 保存绑定和检测历史，`schedule.json` 保存计划，`meter.sqlite` 和 `meter_settings.json` 保存账本与设置。`running.lock` 记录后台进程，`pending.json` 用于恢复中断的配置写入。不要把这些文件提交到仓库，也不要在程序运行时手动删除它们。

## 用测试验证自己的理解

按 [README 的开发步骤](../README.md#开发) 安装依赖后，可以单独运行这几个例子。它们使用模拟数据。

```powershell
node --test test/monitor.test.js test/schedule.test.js
node --test --test-name-pattern="counter delta" test/meter.test.js
node --test test/meter_ipc.test.js
```

想看完整结果就运行 `npm test`。在 Windows 上，`npm run test:ui` 用 [Preview.cs](../test/Preview.cs) 渲染界面到 `build/ui/`，`powershell.exe -NoProfile -File test/Update.ps1` 用 [Updater.cs](../test/Updater.cs) 在临时目录测试安装与回滚。
