[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$WorkDir,
    [string]$HeldotaRoot = 'C:\dev\heldota',
    [ValidatePattern('^[1-9][0-9]{0,19}$')][string]$MatchId = '9059855376',
    [string]$Output,
    [switch]$Hud,
    [string]$Timeline = "$PSScriptRoot\..\artifacts\replay.json",
    [switch]$Probe,
    [switch]$VerifyOnly
)
$ErrorActionPreference = 'Stop'
$lease = (Get-Item -LiteralPath $WorkDir).FullName
if ($lease -notlike 'C:\sweet-temp\?*') { throw 'Expected a Sweet Storage lease' }
if ($Probe -and (!$Hud -or $MatchId -ne '9059855376')) {
    throw 'The live HUD probe requires -Hud and the reference replay 9059855376.'
}
$run = [IO.Directory]::CreateDirectory("$lease\replay-$([Guid]::NewGuid().ToString('N'))").FullName
Write-Host "Logs $run"
$demo = (Get-Item -LiteralPath "$HeldotaRoot\fixtures\$MatchId.dem").FullName
if (!$Output) {
    $Output = if ($Hud) { "$PSScriptRoot\..\artifacts\replay-hud.json" } else { "$PSScriptRoot\..\artifacts\replay.json" }
}
$report = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ([IO.Path]::GetExtension($report) -ne '.json') { throw 'Expected a JSON destination' }
if ($Hud) {
    $Timeline = (Get-Item -LiteralPath $Timeline).FullName
    if ($report -eq $Timeline -or [IO.Path]::GetFileName($report) -eq 'replay.json') {
        throw 'The HUD report requires a separate output path.'
    }
}
$log = "$run\$MatchId.hlog"
$bin = "$run\build\bin\ReplayExport\release\ReplayExport.dll"
$env:TEMP = $env:TMP = $env:DOTNET_CLI_HOME = $run
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_NOLOGO = $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:NUGET_PACKAGES = "$HOME\.nuget\packages"
$env:GOMAXPROCS = '4'
& "$PSScriptRoot\..\..\Invoke-QuietTask.ps1" {
    dotnet build "$PSScriptRoot\ReplayExport.csproj" "-p:HeldotaRoot=$HeldotaRoot" -c Release -m:1 --disable-build-servers --artifacts-path "$run\build" -p:NuGetAudit=false *> "$run\build.log"
    if ($LASTEXITCODE) { Get-Content "$run\build.log" -Tail 12; throw 'ReplayExport build failed' }
    if (!$VerifyOnly) {
        $policy = "$HeldotaRoot\policy\default.json"
        if ($Hud) {
            # Events can fall between the normal five-Hz mana samples. Record every
            # mana change for HUD readings, leaving the original policy untouched.
            $settings = Get-Content -LiteralPath $policy -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($settings.default.mode -ne 'exact') { throw 'Review changed Heldota policy before extracting HUD' }
            $settings.rules = @($settings.rules | Where-Object { $_.prop -ne 'm_flMana' })
            $policy = "$run\hud-policy.json"
            [IO.File]::WriteAllText($policy, ($settings | ConvertTo-Json -Depth 12))
        }
        & "$HeldotaRoot\artifacts\windows\heldota-replay.exe" extract --replay $demo --policy $policy --out $log *> "$run\extract.log"
        if ($LASTEXITCODE) { throw "Extraction failed. See $run\extract.log" }
        if ($Hud) {
            dotnet $bin --hud $demo $log $Timeline "$run\report.json" *> "$run\export.log"
        } else {
            dotnet $bin $demo $log "$HeldotaRoot\assets\dota" "$run\report.json" *> "$run\export.log"
        }
        if ($LASTEXITCODE) { Get-Content "$run\export.log" -Tail 12; throw 'Export failed' }
        Get-Content "$run\export.log"
    }
    if ($Probe) {
        # Explicit list only. Never request names, account IDs or chat fields.
        $properties = @('m_flMana','m_flMaxMana','m_iTeamNum','m_iCurrentCharges','m_iAbilityIndex',
            'm_pGameRules.m_nGameState','m_pGameRules.m_nGameWinner','m_pGameRules.m_flGameStartTime',
            'm_pGameRules.m_flGameEndTime','m_pGameRules.m_nGGTeam','m_pGameRules.m_bGGCalled')
        foreach ($n in 0..9) {
            $p = 'm_vecPlayerTeamData.{0:D4}.' -f $n
            foreach ($key in 'm_hSelectedHero','m_nSelectedHeroID','m_iTeamSlot','m_iKills','m_iDeaths','m_iAssists') {
                $properties += $p+$key
            }
            if ($n -lt 9) { $properties += 'm_hItems.{0:D4}' -f $n }
            if ($n -lt 5) {
                $p = 'm_vecDataTeam.{0:D4}.' -f $n
                foreach ($key in 'm_iLastHitCount','m_iDenyCount','m_iReliableGold','m_iUnreliableGold','m_iNetWorth') {
                    $properties += $p+$key
                }
            }
        }
        $ticks = '1,2,20037,20038,21839,21840,22319,22320,22324,22326,22350,24932,25021,25022,43488,65986,68220,74230,84676,85029,85030,85329,85330,85331,85332,96131,96132,113080'
        & "$HeldotaRoot\artifacts\windows\heldota-replay.exe" probe --replay $demo --policy "$HeldotaRoot\policy\default.json" --ticks $ticks --props ($properties -join ',') > "$run\probe.jsonl" 2> "$run\probe.log"
        if ($LASTEXITCODE) { throw "Probe failed. See $run\probe.log" }
        $candidate = if ($VerifyOnly) { $report } else { "$run\report.json" }
        dotnet $bin --probe-hud $candidate "$run\probe.jsonl" *> "$run\comparison.log"
        Get-Content "$run\comparison.log" -Tail 10
        if ($LASTEXITCODE) { throw 'HUD differs from probe' }
    }
    if (!$VerifyOnly) {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($report))
        Copy-Item -LiteralPath "$run\report.json" -Destination $report -Force
    }
    if ($Hud) {
        dotnet $bin --verify-hud $demo $Timeline $report *> "$run\check.log"
    } else {
        dotnet $bin --verify $demo $report *> "$run\check.log"
    }
    Get-Content "$run\check.log" -Tail 10
    if ($LASTEXITCODE) { throw 'Published replay validation failed' }
}
