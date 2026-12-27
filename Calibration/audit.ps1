[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$WorkDir,
    [string]$HeldotaRoot = 'C:\dev\heldota',
    [string]$Output = "$PSScriptRoot\..\artifacts\calibration.json",
    [switch]$TestOnly
)
$ErrorActionPreference = 'Stop'
$lease = (Get-Item -LiteralPath $WorkDir).FullName
if ($lease -notlike 'C:\sweet-temp\?*') { throw 'Expected a Sweet Storage lease' }
$run = [IO.Directory]::CreateDirectory("$lease\calibration-$([Guid]::NewGuid().ToString('N'))").FullName
Write-Host "Logs $run"
$env:TEMP = $env:TMP = $env:DOTNET_CLI_HOME = $run
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_NOLOGO = $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:NUGET_PACKAGES = "$HOME\.nuget\packages"
& "$PSScriptRoot\..\..\Invoke-QuietTask.ps1" {
    dotnet build "$PSScriptRoot\CalibrationAudit.csproj" "-p:HeldotaRoot=$HeldotaRoot" -c Release -m:1 --disable-build-servers --artifacts-path "$run\build" -p:NuGetAudit=false *> "$run\build.log"
    if ($LASTEXITCODE) { Get-Content "$run\build.log" -Tail 12; throw 'CalibrationAudit build failed' }
    $dll = "$run\build\bin\CalibrationAudit\release\CalibrationAudit.dll"
    dotnet $dll --test $run *> "$run\test.log"
    if ($LASTEXITCODE) { Get-Content "$run\test.log" -Tail 12; throw 'Checks failed' }
    Get-Content "$run\test.log"
    if (!$TestOnly) {
        dotnet $dll $HeldotaRoot "$run\calibration.json" *> "$run\read.log"
        if ($LASTEXITCODE) { Get-Content "$run\read.log" -Tail 12; throw 'Calibration read failed' }
        Get-Content "$run\read.log"
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $Output))
        Copy-Item -LiteralPath "$run\calibration.json" -Destination $Output -Force
    }
}
