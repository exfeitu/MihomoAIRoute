$ErrorActionPreference = 'Stop'
$env:AIROUTE_APP_VERSION = $appVersion
& node.exe native/bundle.cjs
if ($LASTEXITCODE) { throw 'Native bundle failed' }
$target = if ($env:CARGO_TARGET_DIR) { $env:CARGO_TARGET_DIR } else { 'native\target' }
$toolchain = rustc -vV
if (-not ($toolchain -match '^host: x86_64-pc-windows-')) {throw 'Use Rust x64 on Windows'}
& node.exe native/licenses.cjs
if ($LASTEXITCODE) {throw 'Native license collection failed'}
foreach ($name in 'tray','route-host','airoute') {
    $options = @('rustc','--locked','--release','--manifest-path','native/Cargo.toml','--bin',$name)
    if ($name -ne 'route-host' -and $Sandbox) {$options += @('--features','sandbox')}
    if ($toolchain -match 'windows-gnu') {
        $options += @('--','-C','linker-flavor=ld.lld','-C','linker=rust-lld','-C','link-self-contained=yes')
    }
    & cargo @options
    if ($LASTEXITCODE) { throw "Failed to compile $name" }
}
Copy-Item native\engine.cjs "$dist\engine.cjs"
Copy-Item "$target\release\tray.exe" "$dist\MihomoAIRoute.exe"
Copy-Item "$target\release\route-host.exe" "$dist\node.exe"
if (-not ('RouteResources' -as [type])) {Add-Type -Path .\native\Resources.cs}
Copy-Item "$target\release\airoute.exe" "$dist\airoute.exe"
foreach ($exe in 'MihomoAIRoute.exe','node.exe','airoute.exe') {
    [RouteResources]::Copy((Resolve-Path "build\native\metadata.exe").Path,"$dist\$exe",(Resolve-Path .\LICENSE).Path)
    if ((Get-Item "$dist\$exe").VersionInfo.ProductVersion -ne $appVersion) { throw 'Resource version mismatch' }
}

# The standalone GUI updater uses the same code as the embedded helper.
$bytes = [IO.File]::ReadAllBytes("$dist\airoute.exe")
$pe = [BitConverter]::ToInt32($bytes,0x3c)
if ([BitConverter]::ToUInt16($bytes,$pe+92) -ne 3) {throw 'Expected PE console subsystem'}
$bytes[$pe+92] = 2
[IO.File]::WriteAllBytes("$dist\MihomoUpdate.exe",$bytes)
