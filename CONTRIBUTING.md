# 参与开发

使用 Windows x64、Rust stable、C/C++ 编译器、Node.js 24 x64 和 .NET Framework。先运行 `npm ci --ignore-scripts`，再执行 `npm test`、`npm run build` 和 `npm run test:ui`。先构建图标和内嵌策略，之后按 README 运行原生测试。在独立测试环境执行 `powershell.exe -NoProfile -File test/CLI.ps1` 和 `powershell.exe -NoProfile -File test/Update.ps1`。CLI 测试要求没有正在运行的托盘实例。

本地复现内核测试时，在 PowerShell 7 中将 `$env:ROUTE_TEST_CORE` 设为 `& ./test/FetchCore.ps1 -Directory (Join-Path $env:TEMP ([guid]::NewGuid().ToString()))` 的返回路径，然后运行测试。内核只用于隔离验证，不进入安装包。

请用虚构名称和本地回环服务补充回归用例。提交前核对差异和分发清单，禁止提交真实订阅、日志、流量数据、密钥和私人文件。引入依赖请更新锁文件、第三方说明及分发许可测试。安全问题按 [安全反馈](SECURITY.md) 处理。
