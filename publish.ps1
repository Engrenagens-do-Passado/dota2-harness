param([Parameter(Mandatory)][string]$WorkDir,
      [Parameter(Mandatory)][string]$Player,
      [Parameter(Mandatory)][string]$Spectator,
      [Parameter(Mandatory)][string]$Layers,
      [string]$OutputDir="$PSScriptRoot\artifacts\bench")
$ErrorActionPreference='Stop'
$w=(Get-Item -LiteralPath $WorkDir).FullName
if($w -notlike 'C:\sweet-temp\?*'){throw 'Expected a Sweet Storage lease.'}
$env:TEMP=$env:TMP=$env:DOTNET_CLI_HOME=$w
$env:DOTNET_DISABLE_GUI_ERRORS=$env:DOTNET_NOLOGO=$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:NUGET_PACKAGES="$HOME\.nuget\packages"
$build=[IO.Directory]::CreateDirectory("$w\publish-$([Guid]::NewGuid().ToString('N'))").FullName
if((Get-FileHash "$Player\candidate.json").Hash -ne (Get-FileHash "$Spectator\candidate.json").Hash){throw 'Expected the same adjusted profile on both sides'}
& "$PSScriptRoot\..\Invoke-QuietTask.ps1" {
    dotnet build "$PSScriptRoot\Review\Review.csproj" -c Release --artifacts-path $build --disable-build-servers -m:1 -p:NuGetAudit=false *> "$build\build.log"
    if($LASTEXITCODE){throw "Build failed. See $build\build.log"}
    & "$PSScriptRoot\..\doom3-harness\artifacts\MaskVideo\MaskVideo.exe" "$Layers\sam3.json" $Layers 960 540 verify *> "$build\check.log"
    if($LASTEXITCODE){throw "Invalid masks. See $build\check.log"}
    dotnet "$build\bin\Review\release\Review.dll" $Player $Spectator $Layers $OutputDir *> "$build\publish.log"
    if($LASTEXITCODE){throw "Report failed. See $build\publish.log"}
    Get-Content "$build\check.log","$build\publish.log"
}
Copy-Item -LiteralPath "$Player\candidate.json" -Destination "$OutputDir\dota2-adjusted.json" -Force
