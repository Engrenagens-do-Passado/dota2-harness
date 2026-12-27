param([Parameter(Mandatory)][string]$Run,
      [string]$Readings='result.jsonl',
      [string]$Source="$PSScriptRoot\..\artifacts\bench")
$ErrorActionPreference='Stop'
$manifest=Get-Content "$Source\report.json" -Raw -Encoding UTF8|ConvertFrom-Json
$candidate=(Get-FileHash "$Source\dota2-adjusted.json").Hash.ToLowerInvariant()
$index=Get-Content "$Run\index.json" -Raw -Encoding UTF8|ConvertFrom-Json
$results=@([IO.File]::ReadLines((Join-Path $Run $Readings))|ForEach-Object {$_|ConvertFrom-Json})
if($index.Count -ne $results.Count -or $results.Count -eq 0){throw 'Incomplete clock run'}
$proof=Get-Content "$Run\inputs.json" -Raw -Encoding UTF8|ConvertFrom-Json
if($proof.profile -ne $candidate -or ($proof.videos -join ',') -ne ($manifest.videos.videoHash -join ',')){throw 'Input mismatch'}
$rows=foreach($i in 0..($index.Count-1)){
    $expected=$index[$i];$actual=$results[$i]
    if($expected.id -ne $actual.name){throw 'Samples reordered'}
    $seconds=if($actual.Status -eq 'observed'){$actual.Value}else{$null}
    $methods=@($actual.trace|Where-Object {$_.Id -in 'icon_clock','glyph_clock','text_clock','dial_clock' -and $_.Status -eq 'observed'}|ForEach-Object {$_.Id})
    [ordered]@{view=$expected.source;scope=$expected.scope;frame=$expected.frame;
        status=$actual.Status;seconds=$seconds;previous=$expected.previous;methods=$methods}
}
$views=foreach($v in $manifest.videos){
    if($v.candidateHash -ne $candidate){throw "HUD uses a different candidate for $($v.view)"}
    $sample=@($rows|Where-Object {$_.view -eq $v.view -and $_.scope -eq 'clip'})
    if($sample.Count -ne 31 -or $sample[0].frame -ne 0 -or $sample[-1].frame -ne 1799){throw 'Clock coverage'}
    $archive=@($rows|Where-Object {$_.view -eq $v.view -and $_.scope -eq 'archive'})
    $same=@($archive|Where-Object {$null -ne $_.seconds -and $_.seconds -eq $_.previous}).Count
    [ordered]@{view=$v.view;clipHash=$v.videoHash;clip=$sample;archive=$archive;
        observed=@($sample|Where-Object status -eq 'observed').Count;agree=$same;tested=$archive.Count}
}
$output=[ordered]@{schema=1;profileHash=$candidate;videos=$views}
[IO.File]::WriteAllText("$Source\clock.json",($output|ConvertTo-Json -Depth 10 -Compress))
foreach($v in $views){Write-Host "$($v.view) samples $($v.observed)/31 archive $($v.agree)/$($v.tested)"}
