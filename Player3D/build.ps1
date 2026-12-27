[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$WorkDir,
    [string]$Heldota='C:\dev\heldota'
)
$ErrorActionPreference='Stop'
$lease=(Get-Item -LiteralPath $WorkDir).FullName
if ($lease -notlike 'C:\sweet-temp\?*') { throw 'Expected a Sweet Storage lease' }
$work=[IO.Directory]::CreateDirectory("$lease\dx9-$([Guid]::NewGuid().ToString('N'))").FullName
$env:TEMP=$env:TMP=$env:DOTNET_CLI_HOME=$work
$env:NUGET_PACKAGES="$HOME\.nuget\packages"
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_NOLOGO=$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$output="$PSScriptRoot\..\artifacts\player3d"
if(Get-Process -Name 'Heldota.Replay3D' -ErrorAction SilentlyContinue){
    throw 'Switch to 2D and let the idle renderer exit before rebuilding (120 seconds).'
}
& "$PSScriptRoot\..\..\Invoke-QuietTask.ps1" {
    dotnet build "$PSScriptRoot\Heldota.Replay3D.csproj" -c Release -o $output "-p:Heldota=$Heldota" "-p:BaseIntermediateOutputPath=$work\obj/" --disable-build-servers -p:NuGetAudit=false *> "$work\build.log"
    Get-Content "$work\build.log" -Tail 12
    if ($LASTEXITCODE) { throw "Build failed. See $work\build.log" }
}
