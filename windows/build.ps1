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

    $pad = [Math]::Max(1.0, $sz * 0.04)
    $w = $sz - $pad * 2
    $r = $sz * 0.28
    $d = $r * 2
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $rect = New-Object Drawing.RectangleF $pad, $pad, $w, $w
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, ([Drawing.Color]::FromArgb(255, 217, 108, 72)), ([Drawing.Color]::FromArgb(255, 181, 74, 42)), 90
    $g.FillPath($bg, $path)
    $bg.Dispose()
    $path.Dispose()

    $stroke = [Math]::Max(1.5, $sz * 0.095)
    $pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(255, 250, 249, 245)), $stroke
    $pen.StartCap = [Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [Drawing.Drawing2D.LineJoin]::Round

    $s = { param([float]$v) [float]($v * $sz) }
    $p0 = New-Object Drawing.PointF (& $s 0.25), (& $s 0.50)
    $p1 = New-Object Drawing.PointF (& $s 0.44), (& $s 0.50)
    $p2 = New-Object Drawing.PointF (& $s 0.62), (& $s 0.30)
    $p3 = New-Object Drawing.PointF (& $s 0.74), (& $s 0.30)
    $p4 = New-Object Drawing.PointF (& $s 0.62), (& $s 0.70)
    $p5 = New-Object Drawing.PointF (& $s 0.74), (& $s 0.70)
    $g.DrawLines($pen, [Drawing.PointF[]]@($p0, $p1, $p2, $p3))
    $g.DrawLines($pen, [Drawing.PointF[]]@($p1, $p4, $p5))

    $dotR = [Math]::Max(1.3, $sz * 0.085)
    $dotBrush = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 250, 249, 245))
    foreach ($pt in @($p0, $p3, $p5)) {
        $g.FillEllipse($dotBrush, $pt.X - $dotR, $pt.Y - $dotR, $dotR * 2, $dotR * 2)
    }
    $dotBrush.Dispose()
    $pen.Dispose()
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
    & $compiler /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ /nowarn:0649 /win32icon:dist\app.ico /out:dist\MihomoAIRoute.exe /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Web.Extensions.dll .\windows\*.cs $metadata
} finally {
    Remove-Item -LiteralPath $metadata
}
if($LASTEXITCODE) {throw 'C# compilation failed'}
Remove-Item -LiteralPath "$dist\app.ico"
