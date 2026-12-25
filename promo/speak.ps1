$ErrorActionPreference = 'Stop'
$items = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $PSScriptRoot 'script.json') | ConvertFrom-Json
$speaker = New-Object -ComObject SAPI.SpVoice
$voice = $speaker.GetVoices() | Where-Object { $_.GetDescription() -match 'Huihui' } | Select-Object -First 1
if (-not $voice) { throw '请先安装 Windows 中文语音 Microsoft Huihui（SAPI）。' }
$speaker.Voice = $voice
$speaker.Rate = 2
$speaker.Volume = 100
$dir = Join-Path $PSScriptRoot 'out\voice'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
for ($i = 0; $i -lt $items.Count; $i++) {
    $stream = New-Object -ComObject SAPI.SpFileStream
    $stream.Format.Type = 22  # 22050 Hz, 16-bit, mono
    $stream.Open((Join-Path $dir "$i.wav"), 3, $false)
    try {
        $speaker.AudioOutputStream = $stream
        $null = $speaker.Speak($items[$i][1])
    } finally {
        $stream.Close()
    }
}
