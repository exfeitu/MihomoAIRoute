# Clash AI Route 第三方软件和图标

本项目自有代码采用 MIT，见 [LICENSE](LICENSE)。第三方内容各自适用下列许可。源码使用 package-lock.json 固定依赖，发布时请保留原始声明、版权和免责条款。

## Windows x64 便携包

| 内容 | 来源和许可 | 分发位置 |
| --- | --- | --- |
| Node.js 24 x64 及其随附组件 | [Node.js 官方许可](https://github.com/nodejs/node/blob/v24.x/LICENSE)，含多种第三方许可 | node.exe 与对应版本的 node-LICENSE.txt |
| croner 9.1.0 | [MIT](https://github.com/Hexagon/croner/blob/9.1.0/LICENSE)，Hexagon | 编入 engine.cjs，全文见 LICENSE.txt |
| yaml 2.9.1 | [ISC](https://github.com/eemeli/yaml/blob/v2.9.1/LICENSE)，Eemeli Aro | 编入 engine.cjs，全文见 yaml-LICENSE.txt |
| flag-icons 7.9.0 | [MIT](https://github.com/lipis/flag-icons/blob/v7.9.0/LICENSE)，Panayiotis Lipiridis | SVG 在构建时转为 PNG，主程序含 flags.LICENSE，全文也在 LICENSE.txt |

双轨猫的项目图稿见 windows/tray.svg，配色见 windows/icon-colors.json。自有图稿随项目按 MIT 提供，不包含 Clash Party 的猫图标。公开项目名称、服务名或地区旗帜不表示相应权利人背书。软件许可不授予第三方商标权。系统字体和 .NET Framework 由 Windows 提供。

独立的 MihomoUpdate.exe 内嵌项目 MIT 全文，可用 --license 输出。程序通过本机 Clash Party 控制接口与 Mihomo 配合。未在便携包或更新器内分发 Clash Party、Mihomo 或任何订阅。

## 仅开发、测试和制作环节

- [resvg-js 2.6.2](https://github.com/thx/resvg-js/tree/v2.6.2) 采用 MPL-2.0，用于生成图标。[esbuild](https://github.com/evanw/esbuild) 和 [Prettier](https://github.com/prettier/prettier) 采用 MIT，用于打包及格式化。发行包不含这些工具的可执行文件。
- CI 在临时目录下载并校验 [Mihomo v1.19.35](https://github.com/MetaCubeX/mihomo/releases/tag/v1.19.35)，仅供回环测试，使用条件见上游 LICENSE。
- promo/ 是独立制作工程。其 package.json 引用 @napi-rs/canvas 和 Windows FFmpeg 工具，源码仓库和软件发行包不含对应二进制。重新分发工具、字体或媒体前应按实际来源和构建选项另行核查。
