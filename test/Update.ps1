$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$base = (New-Item -ItemType Directory -Force -Path 'build\ui').FullName
$testDir = Join-Path $base ('update-' + [Guid]::NewGuid().ToString('N'))
& $compiler /nologo /platform:x64 /codepage:65001 /nowarn:0649 /main:UpdaterTest "/out:$base\UpdaterTest.exe" /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Web.Extensions.dll,System.IO.Compression.dll .\windows\IconPalette.cs .\windows\Theme.cs .\windows\Ui.cs .\windows\FlagIcon.cs .\windows\ProductInfo.cs .\windows\ControlPipe.cs .\windows\update\*.cs .\test\Updater.cs
if ($LASTEXITCODE) { throw 'Update test compilation failed' }
& "$base\UpdaterTest.exe" $testDir
if ($LASTEXITCODE) { throw 'Update test failed' }
$folder = Get-Item -LiteralPath $testDir
if ($folder.Parent.FullName -eq $base -and $folder.Name -match '^update-[0-9a-f]{32}$') {
    Remove-Item -LiteralPath $folder.FullName -Recurse -Force
}
