# Two independent 30-second HUD benchmarks. These sources are different matches.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$WorkDir,
      [Parameter(Mandatory)][ValidateSet('player','spectator')][string]$View,
      [string]$Heldota='C:\dev\heldota',[string]$HelenUI='C:\dev\helenui',
      [ValidateRange(1,30)][int]$StepSeconds=5)
$ErrorActionPreference='Stop'
$w=(Get-Item -LiteralPath $WorkDir).FullName
if($w -notlike 'C:\sweet-temp\?*'){throw 'Expected a Sweet Storage lease.'}
$env:TEMP=$env:TMP=$env:DOTNET_CLI_HOME=$w
$env:DOTNET_DISABLE_GUI_ERRORS='1'
$env:OMP_THREAD_LIMIT=$env:OPENCV_FOR_THREADS_NUM=$env:OMP_NUM_THREADS='1'
$env:OPENCV_OPENCL_RUNTIME='disabled'
$work=[IO.Directory]::CreateDirectory("$w\$View-$([Guid]::NewGuid().ToString('N'))").FullName
Write-Host $work
$profilePath="$HelenUI\dota2.json"
$config="$HelenUI\plugins\recognition-video\recognition-config.json"
$cli="$HelenUI\artifacts\windows\recognition-video\RecognitionCli.exe"
$catalog="$HelenUI\artifacts\windows\recognition-video\catalogs\dota.visual-catalog.json"
$spec=Get-Content -LiteralPath $profilePath -Raw -Encoding UTF8|ConvertFrom-Json
if($spec.project.id -ne 'dota2' -or $spec.project.schemaVersion -ne 7 -or $View -notin $spec.dense_recognition.layouts.id){throw 'Unexpected HelenUI profile'}
if($View -eq 'player'){
    $video=Get-Item -LiteralPath "$Heldota\data\videos\VIyX4bA70jQ.mp4"
    $start=6900
    $redact='drawbox=x=168:y=890:w=344:h=190:color=black:t=fill'
}else{
    $files=@(Get-ChildItem -LiteralPath "$Heldota\data\videos" -Filter '*h9lxNsP56Gc*.mp4' -File)
    if($files.Count -ne 1){throw 'Expected one spectator VOD'}
    $video=$files[0]
    $start=900
    $redact='drawbox=x=1580:y=284:w=340:h=220:color=black:t=fill,drawbox=x=396:y=904:w=166:h=176:color=black:t=fill'
}
$frames=@(for($i=0;$i -lt 1800;$i+=60*$StepSeconds){$i}) + @(1799)
$source=[ordered]@{view=$View;start=$start;fps=60;frames=1800;samples=$frames;video=$video.Name;
    profileHash=(Get-FileHash $profilePath).Hash;catalogHash=(Get-FileHash $catalog).Hash;
    cliHash=(Get-FileHash $cli).Hash;configHash=(Get-FileHash $config).Hash}
& "$PSScriptRoot\..\Invoke-QuietTask.ps1" {
    $probe=ffprobe -v error -select_streams v:0 -show_entries stream=avg_frame_rate,r_frame_rate,width,height,nb_frames -of json $video.FullName
    if($LASTEXITCODE){throw 'Probe failed'}
    $s=($probe -join ' '|ConvertFrom-Json).streams[0]
    if($s.width -ne 1920 -or $s.height -ne 1080 -or $s.avg_frame_rate -ne '60/1' -or $s.r_frame_rate -ne '60/1' -or [int]$s.nb_frames -lt ($start+30)*60){throw 'Unexpected VOD format'}
    ffmpeg -nostdin -v error -ss $start -threads 3 -i $video.FullName -map 0:v:0 -map_metadata -1 -frames:v 1800 -vf $redact -an -sn -c:v libx264 -threads 4 -preset veryfast -crf 15 -pix_fmt yuv420p -g 60 -movflags +faststart "$work\clip.mp4" *> "$work\clip.log"
    if($LASTEXITCODE){throw 'Clip failed'}
    $source.clipHash=(Get-FileHash "$work\clip.mp4").Hash
    [IO.File]::WriteAllText("$work\source.json",($source|ConvertTo-Json -Depth 4))
    foreach($n in $frames){
        $sec=($n/60.0).ToString('F7',[Globalization.CultureInfo]::InvariantCulture)
        ffmpeg -nostdin -v error -ss $sec -threads 2 -i "$work\clip.mp4" -frames:v 1 -threads 1 "$work\$n.png" *> "$work\$n.log"
        if($LASTEXITCODE -or !(Test-Path "$work\$n.png")){throw "Decode failed at $n"}
        & $cli analyze --project $profilePath --image "$work\$n.png" --config $config > "$work\$n.json" 2> "$work\$n.err"
        if($LASTEXITCODE){throw "Recognition failed at $n"}
        Write-Host "$View $n"
    }
}
