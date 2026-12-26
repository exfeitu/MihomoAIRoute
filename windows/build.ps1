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
[IO.File]::AppendAllText("$dist\LICENSE.txt", "`r`n`r`nflag-icons`r`n" + [IO.File]::ReadAllText((Resolve-Path 'node_modules/flag-icons/LICENSE')))
[IO.File]::AppendAllText("$dist\LICENSE.txt", "`r`n`r`ncroner`r`n" + [IO.File]::ReadAllText((Resolve-Path 'node_modules/croner/LICENSE')))
[IO.File]::AppendAllText("$dist\LICENSE.txt", [Environment]::NewLine + [Environment]::NewLine + [IO.File]::ReadAllText((Resolve-Path 'THIRD_PARTY_NOTICES.md')))
if (Test-Path README.md) {Copy-Item -LiteralPath README.md -Destination $dist}
$license = Join-Path (Split-Path $node -Parent) LICENSE
if (Test-Path -LiteralPath $license) {
    Copy-Item -LiteralPath $license -Destination "$dist\node-LICENSE.txt"
} else {
    & curl.exe -q --fail --silent --show-error -L --max-time 45 "https://raw.githubusercontent.com/nodejs/node/$version/LICENSE" -o "$dist\node-LICENSE.txt"
    if ($LASTEXITCODE) {throw 'Missing Node.js license'}
}
& node.exe windows/assets.cjs
if ($LASTEXITCODE) { throw 'Icon resource build failed' }
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$appVersion = (Get-Content -Raw -LiteralPath package.json | ConvertFrom-Json).version
if ($appVersion -notmatch '^\d+\.\d+\.\d+$') {throw 'Expected major.minor.patch'}
$metadata = Join-Path $dist 'Version.cs'
@"
[assembly: System.Reflection.AssemblyTitle(ProductInfo.DisplayName)]
#if UPDATER
[assembly: System.Reflection.AssemblyProduct(ProductInfo.DisplayName)]
#else
[assembly: System.Reflection.AssemblyProduct(ProductInfo.LegacyName)]
#endif
[assembly: System.Reflection.AssemblyVersion("$appVersion.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("$appVersion")]
"@ | Set-Content -LiteralPath $metadata -Encoding UTF8
try {
    & $compiler /nologo /target:winexe /platform:x64 /win32manifest:windows\app.manifest /codepage:65001 /optimize+ /nowarn:0649 /resource:LICENSE,LICENSE.txt /win32icon:build\tray.ico '@build/icons/icons.rsp' /define:UPDATER /out:dist\MihomoUpdate.exe /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Web.Extensions.dll,System.IO.Compression.dll .\windows\IconPalette.cs .\windows\Theme.cs .\windows\Ui.cs .\windows\FlagIcon.cs .\windows\ProductInfo.cs .\windows\ControlPipe.cs .\windows\update\*.cs $metadata
    if ($LASTEXITCODE) {throw 'Updater compilation failed'}
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 /optimize+ /nowarn:0649 /resource:LICENSE,LICENSE.txt /out:dist\airoute.exe /reference:System.Web.Extensions.dll .\windows\ProductInfo.cs .\windows\ControlPipe.cs .\windows\cli\Airoute.cs $metadata
    if ($LASTEXITCODE) {throw 'CLI compilation failed'}
    & $compiler /nologo '@build/assets.rsp' /resource:dist\MihomoUpdate.exe,MihomoUpdate.exe /target:winexe /platform:x64 /win32manifest:windows\app.manifest /codepage:65001 /optimize+ /nowarn:0649 /resource:LICENSE,LICENSE.txt /win32icon:build\tray.ico /out:dist\MihomoAIRoute.exe /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Web.Extensions.dll .\windows\*.cs $metadata
} finally {
    Remove-Item -LiteralPath $metadata
}
if($LASTEXITCODE) {throw 'C# compilation failed'}
