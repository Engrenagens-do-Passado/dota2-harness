param([Parameter(Mandatory)][string]$BaseJson)
$ErrorActionPreference='Stop'
$profileData=ConvertFrom-Json -InputObject $BaseJson
$graph=$profileData.dense_recognition.graphs|Where-Object id -eq 'game.clock.visual'
$output=$graph.nodes|Where-Object id -eq 'clock'
if($output.operation -ne 'any' -or $output.inputs.texto -ne 'text_clock' -or 'dial_text' -in $graph.nodes.id){
    throw 'Unexpected HelenUI clock graph'
}
# Tight center strip excludes the team scores on the smaller player HUD.
# The existing OCR, icon and glyph paths still participate in the consensus.
$graph.nodes+=@(
    [ordered]@{id='dial_text';operation='text_search';inputs=@{image='frame'}
        search_region=[ordered]@{x=0.477;y=0.0225;width=0.046;height=0.019}
        pattern='-?\d{1,3}:[0-5]\d';ocr_scale=3},
    [ordered]@{id='dial_clock';operation='clock';inputs=@{text='dial_text'};min=-600;max=36000}
)
Add-Member -InputObject $output.inputs -MemberType NoteProperty -Name faixa -Value 'dial_clock'
$profileData|ConvertTo-Json -Depth 50
