$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$preview = Join-Path (Get-Location) 'build\ui'
New-Item -ItemType Directory -Force -Path $preview | Out-Null
& node.exe windows/assets.cjs
if ($LASTEXITCODE) { throw 'Icon resource build failed' }
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$version = (Get-Content -Raw package.json | ConvertFrom-Json).version
if ($version -notmatch '^\d+\.\d+\.\d+$') {throw 'Invalid version'}
"[assembly: System.Reflection.AssemblyInformationalVersion(`"$version`")]" | Set-Content "$preview\Version.cs" -Encoding UTF8
& $compiler /nologo '@build/assets.rsp' /target:exe /platform:x64 /win32manifest:windows\app.manifest /codepage:65001 /optimize+ /nowarn:0649 /main:Preview "/out:$preview\Preview.exe" /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Web.Extensions.dll,System.IO.Compression.dll .\windows\*.cs .\windows\update\*.cs .\test\Preview.cs "$preview\Version.cs"
if ($LASTEXITCODE) { throw 'UI test compilation failed' }
& "$preview\Preview.exe" $preview
if ($LASTEXITCODE) { throw 'UI checks failed' }
Write-Output "Preview images saved in $preview"
