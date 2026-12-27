[CmdletBinding()]
param([switch]$Replay3D)
$ErrorActionPreference='Stop'
$url='http://127.0.0.1:8797/'
if(!(Test-Path -LiteralPath "$PSScriptRoot\artifacts\bench\report.json")){throw 'Run publish.ps1 before opening the review.'}
if(!([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()|Where-Object Port -eq 8797)){
    Start-Process -FilePath (Get-Command node.exe).Source -WorkingDirectory "$PSScriptRoot\Compare" -ArgumentList 'server.cjs' -WindowStyle Hidden
    Start-Sleep -Milliseconds 900
}
$data=Invoke-RestMethod -Uri ($url+'report.json') -TimeoutSec 5
if($data.count -ne 1800 -or $data.videos[0].view -ne 'player'){throw 'Unexpected service on port 8797'}
$view='#player'
if ($Replay3D) {
    $matchId=$env:HELDOTA_REPLAY_ID
    $selection=Join-Path $PSScriptRoot 'private\replay-id.txt'
    if (!$matchId -and (Test-Path -LiteralPath $selection)) {
        $matchId=(Get-Content -LiteralPath $selection -Raw).Trim()
    }
    if (!$matchId) { $view='#replay' }
    elseif ($matchId -cmatch '^[0-9]{10}$') { $view="#replay/$matchId@6024~90!3d" }
    else { throw 'Expected a ten-digit replay ID' }
}
Start-Process -FilePath ($url+$view)
