# Clash AI Route 宣传片

纯代码动画，使用模拟数据和本机合成旁白，无音乐。参考成片为 1920×1080、30 帧/秒，约 56 秒。

在 Windows x64 上使用 Node.js 24、PowerShell、Microsoft Huihui 中文语音（SAPI）和 Noto Sans SC 或微软雅黑。进入本目录后依次运行以下命令。npm 会按本目录的 `package.json` 安装 Canvas 和 Windows 版 FFmpeg。

```powershell
npm install --ignore-scripts --no-package-lock --no-audit --no-fund
.\speak.ps1
node sound.cjs
node movie.cjs go
```

成片为 `out/Clash-AI-Route.mp4`。只看分镜可在安装依赖后运行 `node movie.cjs`，生成 `out/story.jpg`。运行 `node movie.cjs cover` 可生成封面。

`script.json` 每行依次是画面字幕和朗读文本。目录中的 `timing.json` 和 `字幕.srt` 是原版参考，分镜预览使用原版时间轴。完整渲染会按实际语音重建 `out/` 下的时间轴和字幕，语音版本与字体可能影响时长和画面。
