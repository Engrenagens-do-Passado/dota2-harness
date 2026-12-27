[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$WorkDir,
    [string]$HeldotaRoot = 'C:\dev\heldota',
    [string]$ReplayDir = 'F:\steam\steamapps\common\dota 2 beta\game\dota\replays',
    [string]$OutputDir = "$PSScriptRoot\..\artifacts\matches",
    [ValidateRange(1,4)][int]$Workers = 4,
    [switch]$CommonHeroes,
    [switch]$VerifyOnly
)
$ErrorActionPreference = 'Stop'
if ($VerifyOnly -and $CommonHeroes) { throw 'Common heroes requires a full batch with temporary event logs' }
$lease = (Get-Item -LiteralPath $WorkDir).FullName
if ($lease -notlike 'C:\sweet-temp\?*') { throw 'Expected a Sweet Storage lease' }
$replays = (Get-Item -LiteralPath $ReplayDir).FullName
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
if ($output -eq $replays -or $output.StartsWith($replays + '\',[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Results must be kept outside the replay directory.'
}
$run = [IO.Directory]::CreateDirectory("$lease\batch-$([Guid]::NewGuid().ToString('N'))").FullName
Write-Host "Logs $run"
$bin = "$run\build\bin\ReplayExport\release\ReplayExport.dll"
$env:TEMP = $env:TMP = $env:DOTNET_CLI_HOME = $run
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_NOLOGO = $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:NUGET_PACKAGES = "$HOME\.nuget\packages"
& "$PSScriptRoot\..\..\Invoke-QuietTask.ps1" {
    dotnet build "$PSScriptRoot\ReplayExport.csproj" "-p:HeldotaRoot=$HeldotaRoot" -c Release -m:1 --disable-build-servers --artifacts-path "$run\build" -p:NuGetAudit=false *> "$run\build.log"
    if ($LASTEXITCODE) { Get-Content "$run\build.log" -Tail 12; throw 'ReplayExport build failed' }
    if ($VerifyOnly) {
        $demos = Get-ChildItem -LiteralPath $replays -Filter '915*.dem' -File | Where-Object { $_.Name -cmatch '^915[0-9]{7}\.dem$' }
        if (!$demos) { throw 'No matching demos' }
        foreach ($demo in $demos) {
            $id = $demo.BaseName
            dotnet $bin --verify-hud $demo.FullName "$output\$id\replay.json" "$output\$id\replay-hud.json" *> "$run\$id.verify.log"
            if ($LASTEXITCODE) { throw "Reports failed validation. See $run\$id.verify.log" }
            Get-Content "$run\$id.verify.log"
        }
    } else {
        $previousId = $env:HELDOTA_REPLAY_ID
        try {
            $selection = Join-Path $PSScriptRoot '..\private\replay-id.txt'
            if (!$previousId -and (Test-Path -LiteralPath $selection)) {
                $env:HELDOTA_REPLAY_ID = (Get-Content -LiteralPath $selection -Raw).Trim()
            }
            dotnet $bin --batch $HeldotaRoot $replays $run $output $Workers *> "$run\batch.log"
        } finally {
            $env:HELDOTA_REPLAY_ID = $previousId
        }
        Get-Content "$run\batch.log" -Tail 14
        if ($LASTEXITCODE) { throw "Batch failed. See *.progress and *.error in $run" }
        if ($CommonHeroes) {
            dotnet $bin --common $run $output *> "$run\common.log"
            Get-Content "$run\common.log" -Tail 3
            if ($LASTEXITCODE) { throw "No confirmed unique association. See $run\common.log" }
        }
    }
}
