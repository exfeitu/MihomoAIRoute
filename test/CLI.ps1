$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$folder = Join-Path (Resolve-Path 'build/ui') ('cli-' + [Guid]::NewGuid().ToString('N'))
$cli = Join-Path $folder 'airoute.exe'
if (Get-Process -Name MihomoAIRoute -ErrorAction SilentlyContinue) {throw 'Close the live instance before running the CLI lifecycle test.'}
[void](New-Item -Path "$folder\data" -ItemType Directory -Force)
Copy-Item -LiteralPath 'dist\MihomoAIRoute.exe','dist\airoute.exe','dist\node.exe' -Destination $folder
'{}' | Set-Content "$folder\data\state.json" -Encoding ascii
@'
const fs = require('fs');
const lock = 'data/running.lock';
fs.writeFileSync(lock, String(process.pid));
let paused = false, meter = 'running', waiting = true;
function emit() {
  console.log(JSON.stringify(waiting ? {paused,busy:false,bindingCode:"script_mismatch",reason:"Mismatch",nextStep:"Review override"} :
    { paused, rows: [], busy: false, message: "ready", bindingCode:"verified" }));
  console.log(JSON.stringify({ type: "meter_status", status: meter, paused: meter === "paused" }));
}
emit();
require("readline").createInterface({ input: process.stdin }).on("line", cmd => {
  if (cmd === 'quit') {
    setTimeout(() => {
      fs.unlinkSync(lock);
      fs.appendFileSync('clean-exits.txt', process.pid + '\n');
      process.exit(0);
    }, 200);
    return;
  }
  if (cmd === 'pause' || cmd === 'resume') { paused = cmd === 'pause'; waiting=false; }
  if (cmd === 'meter_pause' || cmd === 'meter_resume') meter = cmd === 'meter_pause' ? 'paused' : 'running';
  emit();
});
'@ | Set-Content "$folder\engine.cjs" -Encoding ascii

function Invoke-RouteCommand([string]$verb) {
    $reply = & $cli $verb --json
    if ($LASTEXITCODE -ne 0) {throw "$verb failed $reply"}
    $reply | ConvertFrom-Json
}

try {
    if ((Invoke-RouteCommand status).state -ne 'stopped') {throw 'status launched the application'}
    $null = & $cli invalid --json
    if ($LASTEXITCODE -ne 2) {throw 'Invalid command accepted'}
    $first = Invoke-RouteCommand start
    if (!$first.workerPid -or $first.visible -or $first.meter -ne 'running') {throw 'Expected a hidden tray and running worker'}
    if ($first.state -ne 'waiting' -or $first.bindingCode -ne 'script_mismatch' -or $first.reason -ne 'Mismatch' -or $first.nextStep -ne 'Review override' -or $first.error) {throw 'Waiting diagnostic lost'}
    if ((& $cli status | Out-String) -notmatch 'Review override') {throw 'Missing text diagnostic'}
    if ((Invoke-RouteCommand start).pid -ne $first.pid) {throw 'Duplicate startup'}
    foreach ($cmd in 'pause','meter-pause','resume','meter-resume') {
        $null = Invoke-RouteCommand $cmd
        Start-Sleep -Milliseconds 250
        $state = Invoke-RouteCommand status
        if ($cmd -like 'meter-*') {
            if (($state.meter -eq 'paused') -ne ($cmd -eq 'meter-pause')) {throw "Wrong meter state after $cmd"}
        } elseif ($state.paused -ne ($cmd -eq 'pause')) {throw "Wrong monitor state after $cmd"}
    }
    if ((Invoke-RouteCommand status).bindingCode -ne 'verified') {throw 'Verified status lost'}
    $next = Invoke-RouteCommand restart
    if (!$next.workerPid -or $next.pid -eq $first.pid -or $next.visible) {throw 'Restart failed'}
    if ((Invoke-RouteCommand stop).state -ne 'stopped' -or (Test-Path "$folder\data\running.lock")) {throw 'Incomplete shutdown'}
    $exits = @(Get-Content "$folder\clean-exits.txt")
    if ($exits.Count -ne 2 -or $exits[0] -ne $first.workerPid -or $exits[1] -ne $next.workerPid) {throw 'Worker was not shut down gracefully'}
    if ((Invoke-RouteCommand quit).state -ne 'stopped') {throw 'Repeated stop failed'}
    Write-Output 'CLI status, hidden start, pause/resume, restart and graceful shutdown passed'
} finally {
    if (Get-Process -Name MihomoAIRoute -ErrorAction SilentlyContinue | Where-Object Path -eq "$folder\MihomoAIRoute.exe") {
        $null = & $cli stop
    }
    if (!(Test-Path "$folder\data\running.lock")) {
        foreach ($name in 'MihomoAIRoute.exe','airoute.exe','node.exe','engine.cjs','clean-exits.txt','data\state.json') {
            Remove-Item -LiteralPath (Join-Path $folder $name) -ErrorAction SilentlyContinue
        }
        Remove-Item -LiteralPath "$folder\data" -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $folder -ErrorAction SilentlyContinue
    }
}
