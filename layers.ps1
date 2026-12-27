[CmdletBinding()]
param([Parameter(Mandatory)][string]$WorkDir,
      [Parameter(Mandatory)][string]$Player,
      [Parameter(Mandatory)][string]$Spectator,
      [string]$HelenUI='C:\dev\helenui')
$ErrorActionPreference='Stop'
$w=(Get-Item -LiteralPath $WorkDir).FullName
if($w -notlike 'C:\sweet-temp\?*'){throw 'Expected a Sweet Storage lease.'}
$env:TEMP=$env:TMP=$env:DOTNET_CLI_HOME=$w
$env:DOTNET_DISABLE_GUI_ERRORS='1'
$env:HF_HUB_OFFLINE=$env:HF_HUB_DISABLE_PROGRESS_BARS='1'
$env:HF_HOME="$w\hf";$env:TORCH_HOME="$w\torch";$env:CUDA_CACHE_PATH="$w\cuda"
$env:TORCHINDUCTOR_CACHE_DIR="$w\torchcache";$env:TRITON_CACHE_DIR="$w\triton"
$env:OPENCV_FFMPEG_THREADS=$env:OMP_NUM_THREADS=$env:OPENBLAS_NUM_THREADS=$env:MKL_NUM_THREADS='2'
$env:TOKENIZERS_PARALLELISM='false'
$sam="$PSScriptRoot\..\doom3-harness\Vision\paired_sam3.py"
$encoder="$PSScriptRoot\..\doom3-harness\artifacts\MaskVideo\MaskVideo.exe"
$run=[IO.Directory]::CreateDirectory("$w\layers-$([Guid]::NewGuid().ToString('N'))").FullName
Write-Host $run
foreach($name in 'player','spectator'){
    $dir=if($name -eq 'player'){$Player}else{$Spectator}
    $info=Get-Content -Raw -Encoding UTF8 "$dir\source.json"|ConvertFrom-Json
    if($info.view -ne $name -or (Get-FileHash "$dir\clip.mp4").Hash -ne $info.clipHash){throw "Unexpected input for $name"}
}
& "$PSScriptRoot\..\Invoke-QuietTask.ps1" {
    python -B -u $sam "$Player\clip.mp4" "$Spectator\clip.mp4" "$run\sam3.json" "$run\pairs.jsonl" --helenui $HelenUI --concepts "$PSScriptRoot\concepts.json" --independent --step 20 --batch 3 *> "$run\sam.log"
    if($LASTEXITCODE){throw "SAM 3 failed. See $run\sam.log"}
    & $encoder "$run\sam3.json" $run 960 540 both *> "$run\video.log"
    if($LASTEXITCODE){throw "MaskVideo failed. See $run\video.log"}
    Get-Content "$run\video.log" -Tail 5
}
