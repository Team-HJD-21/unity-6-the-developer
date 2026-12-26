# Compare one local pair. Requested and performed counts can differ when gameplay rejects input.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Run,
    [switch]$ExpectSingleShot
)
$ErrorActionPreference = 'Stop'
function Read-FieldCombatTrace([string]$Role) {
    $path = Join-Path $Run ($Role + '.log')
    foreach ($line in Get-Content -LiteralPath $path -Encoding UTF8) {
        if ($line -match '^CORE_COMBAT match=(\S+) actor=(\S+) step=(\S+)(?: (kind=\S+ slot=\d+ x=\S+ y=\S+))?\s*$') {
            [pscustomobject]@{ Match=$Matches[1]; Actor=$Matches[2]; Step=$Matches[3]; Payload=$Matches[4] }
        }
    }
}
$server = @(Read-FieldCombatTrace host)
$client = @(Read-FieldCombatTrace client)
$all = $server + $client
if (!$server.Count -or !$client.Count) { throw 'Run both players with -TraceCombat first.' }
if ($all.Step -like '*-missing') { throw "Missing IFieldCombatBinding on: $(($all.Step -like '*-missing') -join ', ')" }
foreach ($id in @($all.Match | Select-Object -Unique)) {
    $h = @($server | Where-Object Match -eq $id)
    $c = @($client | Where-Object Match -eq $id)
    $guest = @($c | Where-Object Step -eq 'guest-bound')
    $remote = @($h | Where-Object Step -eq 'remote-bound')
    $owner = @($h | Where-Object Step -eq 'host-bound')
    if ($guest.Count -ne 1 -or $remote.Count -ne 1 -or $owner.Count -ne 1 -or
        $guest[0].Actor -cne $remote[0].Actor -or $guest[0].Actor -ceq $owner[0].Actor) {
        throw "Invalid player bindings for $id"
    }
    if (($h + $c).Step -like '*-rejected') { throw "Transport rejected an action for $id" }
    $requests = @($c | Where-Object Step -eq 'request')
    $inputs = @($h | Where-Object Step -in @('queue','input-blocked'))
    # 입력 요청은 Guest만 보낸다. 양쪽에 똑같이 잘못된 ID가 기록돼도 실제 참가자와 대조한다.
    $guestId = $guest[0].Actor
    foreach ($inputEvent in ($requests + $inputs)) {
        if ($inputEvent.Actor -cne $guestId) { throw "Unexpected actor for Guest input in $id" }
    }
    $performed = @($h | Where-Object Step -eq 'performed')
    $presented = @($c | Where-Object Step -eq 'present')
    foreach ($pair in @(@{A=$requests; B=$inputs}, @{A=$performed; B=$presented})) {
        if ($pair.A.Count -ne $pair.B.Count) { throw "Incomplete or duplicated delivery for $id" }
        for ($i=0; $i -lt $pair.A.Count; $i++) {
            if ($pair.A[$i].Actor -cne $pair.B[$i].Actor -or $pair.A[$i].Payload -cne $pair.B[$i].Payload) {
                throw "Different actor, action or order at event $i for $id"
            }
        }
    }
    $shots = @($performed | Where-Object { $_.Actor -ceq $guestId -and $_.Payload -like 'kind=Fire *' })
    if ($ExpectSingleShot -and ($shots.Count -ne 1 -or @($requests | Where-Object Payload -like 'kind=Fire *').Count -ne 1 -or
        @($inputs | Where-Object { $_.Step -eq 'queue' -and $_.Payload -like 'kind=Fire *' }).Count -ne 1)) {
        throw "Expected a single Guest shot in $id"
    }
    [pscustomobject]@{Match=$id; Requests=$requests.Count; Blocked=@($inputs.Step -eq 'input-blocked').Count
        Performed=$performed.Count; Presented=$presented.Count; GuestShots=$shots.Count}
}
