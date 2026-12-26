param([Parameter(Mandatory)][string]$Results)
$ErrorActionPreference='Stop'
$tests=$Results
$view=Join-Path $tests 'view';$lines=Get-Content -Encoding utf8 "$view\restart-island.log"
$events=foreach($line in $lines){
if($line -match '\#(\d+) (before|ready|during|after) ms=(\d+) frame=(\d+) rect=([^ ]+) ex=([^ ]+).*self=(\w+) .*transparency=(\w+).*native=(\d+) sx=([0-9.]+) sy=([0-9.]+)'){
 [pscustomobject]@{number=[int]$Matches[1];phase=$Matches[2];ms=[int]$Matches[3];frame=[int]$Matches[4];rect=$Matches[5];ex=$Matches[6];self=$Matches[7];glass=$Matches[8];native=$Matches[9];sx=[double]$Matches[10];sy=[double]$Matches[11]}
}}
$events|Export-Csv "$view\measurements.csv" -NoTypeInformation
$ends=@($events|Where-Object phase -eq 'after');$during=@($events|Where-Object phase -eq 'during')
if($ends.Count -ne 20 -or @($events|Where-Object {$_.self -ne 'False' -or ([Convert]::ToInt64($_.ex,16) -band 0x8000088) -ne 0x8000088}).Count -gt 0){throw "style or count issue $($ends.Count)"}
if(@($during.rect|Sort-Object -Unique).Count -ne 1 -or @($ends|Where-Object native -ne '1').Count){throw "unstable"}
$deltas=@(foreach($group in ($during|Group-Object number)){
 $a=$group.Group
 for($i=1;$i -lt $a.Count;$i++){
 if(($a[$i].sx-$a[$i-1].sx)*[Math]::Pow(-1,$a[$i].number) -gt 0 -or ($a[$i].sy-$a[$i-1].sy)*[Math]::Pow(-1,$a[$i].number) -gt 0){throw 'motion reversed'}
 $a[$i].ms-$a[$i-1].ms
 }
})|Sort-Object
$sizes=$ends|Where-Object {$_.number%2 -eq 1}|Measure-Object ms -Minimum -Maximum
@("PASS 20 transitions samples=$($events.Count), during=$($during.Count)","PASS stable style, single native resize, monotone scale, rect=$($during[0].rect)","Open ms min=$($sizes.Minimum) max=$($sizes.Maximum), intersample median=$($deltas[[int]($deltas.Count*.5)]) p95=$($deltas[[int]($deltas.Count*.95)]) max=$($deltas[-1])","Stand-alone Avalonia window with simulated strip. Real presentation focus not tested.")|Tee-Object "$view\geometry.txt"
Get-Content "$view\initial-island.log" -Encoding utf8|Select-String 'reveal complete'
