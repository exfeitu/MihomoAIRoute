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
$bmp = New-Object Drawing.Bitmap 64,64
$canvas = [Drawing.Graphics]::FromImage($bmp)
$canvas.SmoothingMode = 'AntiAlias'
$canvas.FillEllipse([Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(11,55,78)),1,1,62,62)
$pen = [Drawing.Pen]::new([Drawing.Color]::Aquamarine,6)
$canvas.DrawLines($pen,[Drawing.Point[]]@([Drawing.Point]::new(13,41),[Drawing.Point]::new(28,23),[Drawing.Point]::new(39,36),[Drawing.Point]::new(51,21)))
$canvas.FillEllipse([Drawing.Brushes]::White,44,14,14,14)
$ico=[Drawing.Icon]::FromHandle($bmp.GetHicon())
$stream = [IO.File]::Create("$dist\app.ico")
$ico.Save($stream)
$stream.Dispose()
$canvas.Dispose()
$bmp.Dispose()
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $compiler /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ /nowarn:0649 /win32icon:dist\app.ico /out:dist\MihomoAIRoute.exe /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Web.Extensions.dll,Microsoft.VisualBasic.dll .\windows\Tray.cs
if($LASTEXITCODE) {throw 'C# compilation failed'}
Remove-Item -LiteralPath "$dist\app.ico"
