param([switch]$Sandbox)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$dist = Join-Path (Get-Location) 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$node = (Get-Command node.exe).Source
$version = & $node --version
if ($version -notmatch '^v24\.\d+\.\d+$' -or (& $node -p process.arch) -ne 'x64') { throw 'Use Node.js 24 x64' }
Copy-Item -LiteralPath .\node_modules\yaml\LICENSE -Destination "$dist\yaml-LICENSE.txt"
Copy-Item -LiteralPath .\LICENSE -Destination "$dist\LICENSE.txt"
[IO.File]::AppendAllText("$dist\LICENSE.txt", "`r`n`r`nflag-icons`r`n" + [IO.File]::ReadAllText((Resolve-Path 'node_modules/flag-icons/LICENSE')))
[IO.File]::AppendAllText("$dist\LICENSE.txt", "`r`n`r`ncroner`r`n" + [IO.File]::ReadAllText((Resolve-Path 'node_modules/croner/LICENSE')))
[IO.File]::AppendAllText("$dist\LICENSE.txt", [Environment]::NewLine + [Environment]::NewLine + [IO.File]::ReadAllText((Resolve-Path 'THIRD_PARTY_NOTICES.md')))
if (Test-Path README.md) {Copy-Item -LiteralPath README.md -Destination $dist}
& node.exe windows/assets.cjs
if ($LASTEXITCODE) { throw 'Icon resource build failed' }
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$appVersion = (Get-Content -Raw -LiteralPath package.json | ConvertFrom-Json).version
if ($appVersion -notmatch '^\d+\.\d+\.\d+$') {throw 'Expected major.minor.patch'}
# Only use the build host's compiler to generate the version, manifest and icon template.
# No managed IL or CLR header is copied into the shipped Rust binaries.
New-Item -ItemType Directory -Force -Path build\native | Out-Null
$metadata = 'build\native\Version.cs'
@"
[assembly: System.Reflection.AssemblyTitle(ProductInfo.DisplayName)]
[assembly: System.Reflection.AssemblyProduct(ProductInfo.LegacyName)]
[assembly: System.Reflection.AssemblyVersion("$appVersion.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("$appVersion")]
static class Template { static void Main() {} }
"@ | Set-Content -LiteralPath $metadata -Encoding UTF8
& $compiler /nologo /target:winexe /platform:x64 /win32manifest:windows\app.manifest /codepage:65001 /win32icon:build\tray.ico /out:build\native\metadata.exe .\windows\ProductInfo.cs $metadata
if ($LASTEXITCODE) {throw 'Version resource build failed'}
. .\native\build.ps1
