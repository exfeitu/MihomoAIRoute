# 仅供隔离测试使用。固定上游版本和哈希，禁止将内核复制进 dist 或 release。
param([Parameter(Mandatory=$true)][string]$Directory)
$ErrorActionPreference = 'Stop'
$archive = Join-Path $Directory 'core.zip'
$url = 'https://github.com/MetaCubeX/mihomo/releases/download/v1.19.35/mihomo-windows-amd64-compatible-v1.19.35.zip'
$expected = 'ef7dd4dfd66a3c0f89325b6a69a946ca0962f5419c2e35df70d64647cde5dc6a'
$null = New-Item -Path $Directory -ItemType Directory
Invoke-WebRequest -Uri $url -OutFile $archive -MaximumRetryCount 2 -TimeoutSec 120
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { throw 'Test core digest mismatch' }
Expand-Archive -LiteralPath $archive -DestinationPath $Directory
$exe = @(Get-ChildItem -LiteralPath $Directory -File -Filter 'mihomo*.exe')
if ($exe.Count -ne 1) { throw 'Missing test core' }
$exe[0].FullName
