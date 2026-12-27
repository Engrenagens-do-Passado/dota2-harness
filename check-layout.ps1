[CmdletBinding()]
param([Parameter(Mandatory)][string]$WorkDir,
      [Parameter(Mandatory)][string[]]$Runs,
      [string]$HelenUI='C:\dev\helenui')
$ErrorActionPreference='Stop'
$w=(Get-Item -LiteralPath $WorkDir).FullName
if($w -notlike 'C:\sweet-temp\?*'){throw 'Expected a Sweet Storage lease.'}
$env:TEMP=$env:TMP=$env:DOTNET_CLI_HOME=$w
$env:DOTNET_DISABLE_GUI_ERRORS='1'
$env:OMP_THREAD_LIMIT=$env:OPENCV_FOR_THREADS_NUM=$env:OMP_NUM_THREADS='1'
$env:OPENCV_OPENCL_RUNTIME='disabled'
$original="$HelenUI\dota2.json"
$config="$HelenUI\plugins\recognition-video\recognition-config.json"
$cli="$HelenUI\artifacts\windows\recognition-video\RecognitionCli.exe"
$profileHash=(Get-FileHash $original).Hash
$raw=[IO.File]::ReadAllText($original)
# Both labels are also visible in the player's stats overlay. Only prefixed
# LH/DN is specific to the spectator's leaderboard in these captures.
$old='^(?:SHOW FIGHT RECAP|(?:LVL )?NET ?WORTH|(?:LVL )?LH/DN|(?:LVL )?(?:NO )?BUYBACK|K/D/A)$'
$new='^(?:SHOW FIGHT RECAP|(?:LVL )?NET ?WORTH|LVL LH/DN|(?:LVL )?(?:NO )?BUYBACK)$'
if(!$raw.Contains($old)){throw 'The upstream layout anchors changed. Review the overlay.'}
$derived=$raw.Replace($old,$new).Replace('assets/dota2/',($HelenUI.Replace('\','/')+'/assets/dota2/'))
$derived=& "$PSScriptRoot\Clock\add-reader.ps1" -BaseJson $derived
foreach($path in $Runs){
    $dir=(Get-Item -LiteralPath $path).FullName
    if(!($dir.StartsWith($w+'\',[StringComparison]::OrdinalIgnoreCase))){throw 'Input must be in this lease'}
    $info=Get-Content "$dir\source.json" -Raw -Encoding UTF8|ConvertFrom-Json
    if($info.profileHash -ne $profileHash -or $info.cliHash -ne (Get-FileHash $cli).Hash){throw 'Baseline changed'}
    $candidate="$dir\candidate.json"
    [IO.File]::WriteAllText($candidate,$derived)
    & "$PSScriptRoot\..\Invoke-QuietTask.ps1" {
        foreach($n in $info.samples){
            $limit=(Get-Date).AddMinutes(5)
            while(!(Test-Path "$dir\$n.json") -and (Get-Date) -lt $limit){Start-Sleep -Seconds 2}
            if(!(Test-Path "$dir\$n.png")){throw "No frame $n"}
            & $cli analyze --project $candidate --image "$dir\$n.png" --config $config > "$dir\$n.alt.json" 2> "$dir\$n.alt.err"
            if($LASTEXITCODE){throw "Recognition failed at $n"}
            Write-Host "$($info.view) $n"
        }
    }
}
