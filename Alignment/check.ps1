[CmdletBinding()]
param([Parameter(Mandatory)][string]$WorkDir,
      [string]$Artifacts="$PSScriptRoot\..\artifacts")
$ErrorActionPreference='Stop'
$work=(Get-Item -LiteralPath $WorkDir).FullName
if($work -notlike 'C:\sweet-temp\?*'){throw 'Use an active Sweet Storage lease.'}
$env:TEMP=$env:TMP=$env:DOTNET_CLI_HOME=$work
$env:DOTNET_NOLOGO=$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:NUGET_PACKAGES="$HOME\.nuget\packages"
$run=[IO.Directory]::CreateDirectory("$work\alignment-$([guid]::NewGuid().ToString('N'))").FullName
& "$PSScriptRoot\..\..\Invoke-QuietTask.ps1" {
    dotnet build "$PSScriptRoot\Alignment.csproj" -c Release --artifacts-path "$run\build" --disable-build-servers -m:1 -p:NuGetAudit=false
    if($LASTEXITCODE){throw 'Alignment build failed'}
    $dll="$run\build\bin\Alignment\release\Alignment.dll"
    dotnet $dll --test
    if($LASTEXITCODE){throw 'Alignment tests failed'}
    dotnet $dll $Artifacts "$run\alignment.json"
    if($LASTEXITCODE){throw 'Alignment failed'}
    Copy-Item -LiteralPath "$run\alignment.json" -Destination "$Artifacts\bench\alignment.json" -Force
}
