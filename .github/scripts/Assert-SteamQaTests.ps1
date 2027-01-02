[CmdletBinding()]
param([Parameter(Mandatory)][string]$Results)

$ErrorActionPreference = 'Stop'

# The first manually verified candidate ran 16 EditMode and 5 PlayMode cases.
# Require each fixture so a typo in a filter or a missing assembly cannot pass silently.
$required = @{
    editmode = @{
        'TeamHJD.Game.Tests.EditMode.DemoSessionLogTests' = 8
        'TeamHJD.Game.Tests.EditMode.SteamDemoLaunchTests' = 3
        'TeamHJD.Game.Tests.EditMode.PlatformEntryTests' = 5
    }
    playmode = @{
        'TeamHJD.Game.Infrastructure.Tests.NgoNetworkSessionTests' = 5
    }
}

foreach ($mode in 'editmode','playmode') {
    $path = Join-Path $Results "$mode-results.xml"
    [xml]$report = Get-Content -LiteralPath $path -Raw
    $root = $report.'test-run'
    $cases = @($report.SelectNodes('/test-run//test-case'))
    if (!$root -or $root.result -cne 'Passed' -or [int]$root.passed -ne $cases.Count -or
        [int]$root.total -ne $cases.Count -or @($cases | Where-Object { $_.result -cne 'Passed' }).Count) {
        throw "Expected only passing test cases in $path."
    }
    foreach ($fixture in $required[$mode].Keys) {
        $minimum = $required[$mode][$fixture]
        $names = @($cases | Where-Object { $_.classname -ceq $fixture -and $_.fullname } |
            Select-Object -ExpandProperty fullname -Unique)
        if ($names.Count -lt $minimum) {
            throw "$mode requires at least $minimum distinct passing tests in $fixture, found $($names.Count)."
        }
    }
    "- Steam QA $mode passed $($cases.Count) tests"
}
