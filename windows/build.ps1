$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$dist = Join-Path (Get-Location) 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$node = (Get-Command node.exe).Source
$version = & $node --version
if ($version -notmatch '^v24\.\d+\.\d+$' -or (& $node -p process.arch) -ne 'x64') { throw 'Use Node.js 24 x64' }
& .\node_modules\.bin\esbuild.cmd src/engine.js --platform=node --bundle --target=node24 --outfile=dist/engine.cjs
if ($LASTEXITCODE) {throw 'Bundle failed'}
Copy-Item -LiteralPath $node -Destination "$dist\node.exe"
Copy-Item -LiteralPath .\node_modules\yaml\LICENSE -Destination "$dist\yaml-LICENSE.txt"
Copy-Item -LiteralPath .\LICENSE -Destination "$dist\LICENSE.txt"
[IO.File]::AppendAllText("$dist\LICENSE.txt", "`r`n`r`nflag-icons`r`n" + (Get-Content -Raw -LiteralPath .\node_modules\flag-icons\LICENSE))
if (Test-Path README.md) {Copy-Item -LiteralPath README.md -Destination $dist}
$license = Join-Path (Split-Path $node -Parent) LICENSE
if (Test-Path -LiteralPath $license) {
    Copy-Item -LiteralPath $license -Destination "$dist\node-LICENSE.txt"
} else {
    & curl.exe -q --fail --silent --show-error -L --max-time 45 "https://raw.githubusercontent.com/nodejs/node/$version/LICENSE" -o "$dist\node-LICENSE.txt"
    if ($LASTEXITCODE) {throw 'Missing Node.js license'}
}
Add-Type -AssemblyName System.Drawing
function New-IconPng([int]$sz) {
    $bmp = New-Object Drawing.Bitmap $sz, $sz, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([Drawing.Color]::Transparent)

    $s = { param([float]$v) [float]($v * $sz) }

    # Modern dark obsidian squircle badge (high contrast on both light & dark Win11 taskbars)
    $pad = [Math]::Max(0.5, $sz * 0.03)
    $w = $sz - $pad * 2
    $r = $sz * 0.27
    $d = $r * 2
    $bgPath = New-Object Drawing.Drawing2D.GraphicsPath
    $bgPath.AddArc($pad, $pad, $d, $d, 180, 90)
    $bgPath.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
    $bgPath.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90)
    $bgPath.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90)
    $bgPath.CloseFigure()

    $rect = New-Object Drawing.RectangleF $pad, $pad, $w, $w
    $bgBrush = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, ([Drawing.Color]::FromArgb(255, 38, 35, 31)), ([Drawing.Color]::FromArgb(255, 20, 19, 17)), 135
    $g.FillPath($bgBrush, $bgPath)
    $bgBrush.Dispose()

    if ($sz -ge 24) {
        $rimPen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(75, 255, 248, 238)), ([Math]::Max(1.0, $sz * 0.025))
        $g.DrawPath($rimPen, $bgPath)
        $rimPen.Dispose()
    }
    $bgPath.Dispose()

    # Bold kinetic dual-stream geometric mark:
    # Lower-left warm cream flow bar + upper-right vibrant Claude terracotta AI accent chevron
    $stroke = [Math]::Max(2.2, $sz * 0.135)

    # Secondary flow chevron (warm ivory)
    $pWhite = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(255, 247, 244, 238)), $stroke
    $pWhite.StartCap = [Drawing.Drawing2D.LineCap]::Round
    $pWhite.EndCap = [Drawing.Drawing2D.LineCap]::Round
    $pWhite.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
    $g.DrawLines($pWhite, [Drawing.PointF[]]@(
        (New-Object Drawing.PointF (& $s 0.24), (& $s 0.66)),
        (New-Object Drawing.PointF (& $s 0.48), (& $s 0.42)),
        (New-Object Drawing.PointF (& $s 0.48), (& $s 0.72))
    ))
    $pWhite.Dispose()

    # Primary AI route chevron (vibrant Claude terracotta gradient)
    $accentBrush = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, ([Drawing.Color]::FromArgb(255, 240, 134, 96)), ([Drawing.Color]::FromArgb(255, 212, 88, 52)), 45
    $pAccent = New-Object Drawing.Pen $accentBrush, $stroke
    $pAccent.StartCap = [Drawing.Drawing2D.LineCap]::Round
    $pAccent.EndCap = [Drawing.Drawing2D.LineCap]::Round
    $pAccent.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
    $g.DrawLines($pAccent, [Drawing.PointF[]]@(
        (New-Object Drawing.PointF (& $s 0.48), (& $s 0.28)),
        (New-Object Drawing.PointF (& $s 0.76), (& $s 0.28)),
        (New-Object Drawing.PointF (& $s 0.76), (& $s 0.56))
    ))
    $g.DrawLine($pAccent, (New-Object Drawing.PointF (& $s 0.50), (& $s 0.54)), (New-Object Drawing.PointF (& $s 0.74), (& $s 0.30)))
    $pAccent.Dispose()
    $accentBrush.Dispose()

    $g.Dispose()

    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $bytes = $ms.ToArray()
    $ms.Dispose()
    return ,$bytes
}

$sizes = @(16, 24, 32, 48, 64, 256)
$frames = @()
foreach ($sz in $sizes) { $frames += ,(New-IconPng $sz) }
$icoStream = [IO.File]::Create("$dist\app.ico")
$bw = New-Object IO.BinaryWriter $icoStream
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $data = $frames[$i]
    $dim = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$dim)
    $bw.Write([byte]$dim)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length)
    $bw.Write([uint32]$offset)
    $offset += $data.Length
}
for ($i = 0; $i -lt $sizes.Count; $i++) { $bw.Write($frames[$i]) }
$bw.Flush()
$bw.Dispose()
$icoStream.Dispose()
& node.exe windows/flags.cjs
if ($LASTEXITCODE) { throw 'Flag resource build failed' }
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$appVersion = (Get-Content -Raw -LiteralPath package.json | ConvertFrom-Json).version
if ($appVersion -notmatch '^\d+\.\d+\.\d+$') {throw 'Expected major.minor.patch'}
$metadata = Join-Path $dist 'Version.cs'
@"
[assembly: System.Reflection.AssemblyProduct("Mihomo AI Route")]
[assembly: System.Reflection.AssemblyVersion("$appVersion.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("$appVersion")]
"@ | Set-Content -LiteralPath $metadata -Encoding UTF8
try {
    & $compiler /nologo '@build/flags/assets.rsp' /target:winexe /platform:x64 /win32manifest:windows\app.manifest /codepage:65001 /optimize+ /nowarn:0649 /win32icon:dist\app.ico /out:dist\MihomoAIRoute.exe /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Web.Extensions.dll .\windows\*.cs $metadata
} finally {
    Remove-Item -LiteralPath $metadata
}
if($LASTEXITCODE) {throw 'C# compilation failed'}
Remove-Item -LiteralPath "$dist\app.ico"
