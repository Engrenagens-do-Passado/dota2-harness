[CmdletBinding()]
param([Parameter(Mandatory)][string]$WorkDir,
      [string]$HelenUI='C:\dev\helenui',[string]$Heldota='C:\dev\heldota',
      [string]$Source="$PSScriptRoot\..\artifacts\bench",
      [string]$Profile="$PSScriptRoot\..\artifacts\bench\dota2-adjusted.json",
      [switch]$ExtractOnly)
$ErrorActionPreference='Stop'
$w=(Get-Item -LiteralPath $WorkDir).FullName
if($w -notlike 'C:\sweet-temp\?*'){throw 'Expected a Sweet Storage lease.'}
$env:TEMP=$env:TMP=$env:DOTNET_CLI_HOME=$w
$env:DOTNET_DISABLE_GUI_ERRORS=$env:DOTNET_NOLOGO=$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:NUGET_PACKAGES="$HOME\.nuget\packages"
$env:OMP_THREAD_LIMIT=$env:OPENCV_FOR_THREADS_NUM=$env:OMP_NUM_THREADS='1'
$env:OPENCV_OPENCL_RUNTIME='disabled'
$dir=[IO.Directory]::CreateDirectory("$w\clock-$([guid]::NewGuid().ToString('N'))").FullName
Write-Host $dir
$audit=Get-Content "$PSScriptRoot\..\artifacts\calibration.json" -Raw -Encoding UTF8|ConvertFrom-Json
$clips=Get-Content "$Source\report.json" -Raw -Encoding UTF8|ConvertFrom-Json
$config="$HelenUI\plugins\recognition-video\recognition-config.json"
$proof=[ordered]@{profile=(Get-FileHash $Profile).Hash;videos=$clips.videos.videoHash}
[IO.File]::WriteAllText("$dir\inputs.json",($proof|ConvertTo-Json))
$index=[Collections.Generic.List[object]]::new()
# Only the central clock strip is visible to this diagnostic path. Keep the
# source resolution so the graph's relative coordinates remain unchanged.
$filter='crop=192:90:864:0,pad=1920:1080:864:0:black'
& "$PSScriptRoot\..\..\Invoke-QuietTask.ps1" {
    $ErrorActionPreference='Continue'
    foreach($v in $clips.videos){
        $name=$v.view
        $clip="$Source\$name.mp4"
        if((Get-FileHash $clip).Hash -ne $v.videoHash){throw 'Clip hash mismatch'}
        ffmpeg -nostdin -v error -threads 2 -i $clip -vf "select='not(mod(n,60))+eq(n,1799)',$filter" -fps_mode passthrough -start_number 0 -threads 1 "$dir\$name-%02d.png" *> "$dir\$name.log"
        if($LASTEXITCODE){throw 'Clip clock extraction failed'}
        foreach($t in 0..30){
            $id='{0}-{1:d2}' -f $name,$t
            $index.Add([ordered]@{id=$id;source=$name;scope='clip';frame=[math]::Min($t*60,1799)})
        }
        $analysis=@($audit.analyses|Where-Object {$v.meta.video -in $_.verifiedVideos})
        if($analysis.Count -ne 1){throw "Expected one verified VOD for $name"}
        $vod=Join-Path "$Heldota\data\videos" $v.meta.video
        if(('sha256:'+(Get-FileHash -LiteralPath $vod).Hash) -ne $analysis[0].sourceId){throw 'VOD hash mismatch'}
        foreach($ref in $analysis[0].clockReadings){
            $t=[double]$ref.videoSeconds
            if($t -ge $v.meta.start-1 -and $t -lt $v.meta.start+31){continue}
            $frame=[int][math]::Round(60*$t)
            $id="archive-$name-$frame"
            $sec=($frame/60.0).ToString('F7',[Globalization.CultureInfo]::InvariantCulture)
            ffmpeg -nostdin -v error -ss $sec -threads 2 -i $vod -vf $filter -frames:v 1 -threads 1 "$dir\$id.png" *> "$dir\$id.log"
            if($LASTEXITCODE){throw "Archive frame $id"}
            $index.Add([ordered]@{id=$id;source=$name;scope='archive';frame=$frame;previous=$ref.clockSeconds})
        }
    }
    [IO.File]::WriteAllText("$dir\index.json",($index|ConvertTo-Json -Depth 4))
    if(!$ExtractOnly){
        dotnet build "$PSScriptRoot\Clock.csproj" -c Release --artifacts-path "$dir\build" --disable-build-servers -m:1 "-p:HelenBin=$HelenUI\artifacts\windows\recognition-video" -p:NuGetAudit=false *> "$dir\build.log"
        if($LASTEXITCODE){throw 'Clock build failed'}
        $images=@($index|ForEach-Object {"$dir\$($_.id).png"})
        dotnet "$dir\build\bin\Clock\release\Clock.dll" $Profile $config @images > "$dir\result.jsonl" 2> "$dir\clock.err"
        if($LASTEXITCODE){throw "Clock validation failed. See $dir\clock.err"}
        & "$PSScriptRoot\report.ps1" -Run $dir -Source $Source
    }
}
