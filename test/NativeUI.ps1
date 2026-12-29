$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$env:AIROUTE_TEST_IMAGES = (New-Item build/ui/native -ItemType Directory -Force).FullName
if (!(Test-Path 'dist/airoute.exe')) { throw 'Run npm run build first' }
$options = @('rustc','--locked','--profile','test','--bin','airoute','--manifest-path','native/Cargo.toml','--message-format','json-render-diagnostics')
if ((rustc -vV) -match 'windows-gnu') {
    $options += @('--','-C','linker-flavor=ld.lld','-C','linker=rust-lld','-C','link-self-contained=yes')
}
$messages = & cargo @options
if ($LASTEXITCODE) {throw 'UI test compilation failed'}
$binary = $messages | ForEach-Object { $_ | ConvertFrom-Json } | Where-Object { $_.executable -and $_.target.name -eq 'airoute' } | Select-Object -Last 1
if (!$binary) {throw 'Missing UI test executable'}
& $binary.executable --test-threads=1
if ($LASTEXITCODE) {throw 'Native UI regression'}
