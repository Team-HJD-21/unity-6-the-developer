# Stage_1 개발 빌드에서 두 플레이어를 시작한다. 검증 옵션이 지정된 경우에만 무인 실행 후 종료한다.
[CmdletBinding()]
param(
    [string]$Executable,
    [switch]$CheckGuestShot,
    [switch]$Build,
    [string]$UnityEditor,
    [switch]$Verify,
    [switch]$Capture,
    [switch]$CheckMovement,
    [switch]$RoundTrip,
    [switch]$Together,
    [switch]$TraceCombat,
    [switch]$CheckRescue,
    [ValidateRange(0, 65535)][int]$Port = 0
)
$ErrorActionPreference = 'Stop'
if ($CheckRescue) {
    if ($RoundTrip -or $CheckMovement -or $Capture) { throw 'Run the rescue check separately.' }
    $Verify = $true
    $Together = $true
}
if ($RoundTrip -and ($CheckMovement -or $Capture)) { throw 'Run round trip and field captures separately.' }
if ($RoundTrip) { $Verify = $true }
if ($CheckGuestShot) {
    if ($CheckMovement -or $RoundTrip -or $PSBoundParameters['CheckRescue']) { throw 'Check a single Guest shot separately.' }
    $Capture = $true
    $TraceCombat = $true
}
if ($CheckMovement) { $Capture = $true }
if ($Capture) { $Verify = $true }
$root = Split-Path -Parent $PSScriptRoot
if ($Build -and $Executable) { throw 'Use -Build or -Executable, not both.' }
if ($UnityEditor -and !$Build) { throw '-UnityEditor requires -Build.' }
if (!$Executable) { $Executable = Join-Path $root 'Builds/LocalFieldPair/TheDeveloper.exe' }
if ($Build) {
    if (!$UnityEditor) {
        $version = (Get-Content -LiteralPath (Join-Path $root 'ProjectSettings/ProjectVersion.txt') -First 1) -replace '^m_EditorVersion:\s*', ''
        $UnityEditor = Join-Path $env:ProgramFiles "Unity/Hub/Editor/$version/Editor/Unity.exe"
    }
    if (!(Test-Path -LiteralPath $UnityEditor -PathType Leaf)) { throw 'Specify the project editor with -Build -UnityEditor <path to Unity.exe>.' }
    $logs = Join-Path $root 'Logs'
    New-Item -ItemType Directory -Path $logs -Force | Out-Null
    $buildLog = Join-Path $logs ('LocalPairBuild-' + [Guid]::NewGuid().ToString('N') + '.log')
    $buildArgs = @('-batchmode', '-nographics', '-quit', '-projectPath', ('"' + $root + '"'),
        '-buildTarget', 'StandaloneWindows64', '-executeMethod', 'TeamHJD.Game.Editor.CoreNetworkBuildPipeline.BuildWindowsLocalPair',
        '-logFile', ('"' + $buildLog + '"'))
    Write-Output "Building Stage_1. Log: $buildLog"
    $editor = Start-Process -FilePath $UnityEditor -ArgumentList $buildArgs -WindowStyle Hidden -PassThru
    $editor.WaitForExit()
    if ($editor.ExitCode -ne 0 -or !(Select-String -LiteralPath $buildLog -SimpleMatch 'CORE_NETWORK_BUILD_SUCCEEDED' -Quiet)) {
        throw "Build failed. Close the project in Unity before building. See $buildLog"
    }
}
if (!(Test-Path -LiteralPath $Executable -PathType Leaf)) { throw "Build missing. Close the project in Unity and run this script with -Build. Expected $Executable" }
$exe = (Resolve-Path -LiteralPath $Executable).Path
$run = Join-Path $root ('Docs/Local/Validation/LocalFieldPair/' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
if (!$Port) {
    $socket = [System.Net.Sockets.UdpClient]::new([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Loopback, 0))
    try { $Port = $socket.Client.LocalEndPoint.Port } finally { $socket.Dispose() }
}

function Start-FieldPlayer([string]$Role, [int]$Left) {
    $log = Join-Path $run ($Role + '.log')
    $options = @('--core-play-pair', $Role, $Port, '-logFile', ('"' + $log + '"'))
    if ($Together) { $options += '--core-play-together' }
    if ($TraceCombat) { $options += '--core-combat-trace' }
    if ($Verify) {
        if ($CheckRescue) { $options += '--core-play-rescue' }
        if ($CheckMovement) { $options += '--core-play-movement' }
        if ($RoundTrip) { $options += '--core-play-roundtrip' }
        if ($Capture) {
            if ($CheckGuestShot) { $options += '--core-guest-shot' }
            $options += @('-batchmode', '--core-play-capture', '-force-d3d11', '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '720', '-mute-audio')
        } else { $options += @('-batchmode', '-nographics') }
        return Start-Process -FilePath $exe -ArgumentList $options -WorkingDirectory (Split-Path $exe) -WindowStyle Hidden -PassThru
    }
    $options += @('-screen-fullscreen', '0', '-screen-width', '900', '-screen-height', '540',
        '-screen-position', $Left, '50')
    return Start-Process -FilePath $exe -ArgumentList $options -WorkingDirectory (Split-Path $exe) -PassThru
}

function Wait-FieldSignal($Process, [string]$Role, [string]$Pattern) {
    $log = Join-Path $run ($Role + '.log')
    $timeout = [DateTime]::UtcNow.AddSeconds(100)
    do {
        if (Test-Path -LiteralPath $log) {
            $signal = Select-String -LiteralPath $log -Pattern $Pattern -List
            if ($signal) { return $signal.Matches[0] }
        }
        if ($Process.HasExited) { throw "$Role exited early. See $log" }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $timeout)
    throw "$Role did not reach $Pattern. See $log"
}

Write-Output "Stage_1 / 127.0.0.1:$Port / $run"
$players = @{}
$readyForInput = $false
try {
    $players.host = Start-FieldPlayer 'host' 10
    $null = Wait-FieldSignal $players.host 'host' 'CORE_PAIR_LISTENING'
    $players.client = Start-FieldPlayer 'client' 920
    $ready = 'CORE_PAIR_READY match=(\S+) participants=2 partner=(\S+) build=(\S+)'
    $a = Wait-FieldSignal $players.host 'host' $ready
    $b = Wait-FieldSignal $players.client 'client' $ready
    if ($Together) {
        $one = Wait-FieldSignal $players.host 'host' 'CORE_PAIR_START .+'
        $two = Wait-FieldSignal $players.client 'client' 'CORE_PAIR_START .+'
        if ($one.Value -ne $two.Value) { throw "Different player starts. See $run" }
        Write-Output $one.Value
    }
    if ($a.Groups[1].Value -ne $b.Groups[1].Value -or $a.Groups[2].Value -eq $b.Groups[2].Value -or
        $a.Groups[3].Value -ne $b.Groups[3].Value) { throw "Match, participants or build mismatch. See $run" }
    if ($Verify) {
        if ($CheckRescue) {
            $observed = $null
            foreach ($role in 'host','client') {
                $proof = Wait-FieldSignal $players[$role] $role 'CORE_PAIR_RESCUED host=([1-9]\d*) guest=([1-9]\d*)'
                if ($observed -and $observed -cne $proof.Value) { throw "Inconsistent rescue HP. See $run" }
                $observed = $proof.Value
                Write-Output "$role $($proof.Value)"
            }
        }
        if ($RoundTrip) {
            $relaunch = (Wait-FieldSignal $players.host 'host' 'CORE_PAIR_RELAUNCH (\S+)').Groups[1].Value
            if ($relaunch -eq $a.Groups[1].Value) { throw "Relaunch reused the first match. See $run" }
            foreach ($matchId in @($a.Groups[1].Value, $relaunch)) {
                $key = [regex]::Escape($matchId)
                foreach ($role in 'host','client') {
                    $shared = ($role -eq 'host').ToString()
                    $record = Wait-FieldSignal $players[$role] $role "CORE_PAIR_STORAGE match=$key shared=$shared recovery=$shared transient=False"
                    Write-Output "$role $($record.Value)"
                }
            }
            foreach ($pattern in 'CORE_PAIR_VISIT host', 'CORE_PAIR_VISIT guest',
                'CORE_PAIR_RESULT (\S+) Defeat rewards=\d+', 'CORE_PAIR_HUB Defeat', 'CORE_PAIR_RELAUNCH (\S+)',
                'CORE_PAIR_RESULT (\S+) Victory rewards=\d+', 'CORE_PAIR_HUB Victory') {
                $ha = Wait-FieldSignal $players.host 'host' $pattern
                $cb = Wait-FieldSignal $players.client 'client' $pattern
                if ($ha.Value -ne $cb.Value) { throw "Different round trip results. See $run" }
                Write-Output $ha.Value
            }
        }
        foreach ($p in $players.Values) {
            if (!$p.WaitForExit(30000) -or $p.ExitCode -ne 0) { throw "Failed shutdown. See $run" }
        }
        if (Get-ChildItem -LiteralPath $run -Filter '*.log' | Select-String -Pattern 'Exception:|Error:|CORE_PAIR_FAILED|Assertion failed|LogError|LogException') {
            throw "Runtime errors. See $run"
        }
        if ($Capture -and @(Get-ChildItem -LiteralPath $run -Filter '*.png').Count -ne 2) {
            throw "Missing captures. See $run"
        }
        if ($Capture) {
            # cmd에서 Windows PowerShell을 호출해도 별도 모듈 검색 없이 원본 PNG를 비교한다.
            $hostFrame = [IO.File]::ReadAllBytes((Join-Path $run 'host.png'))
            $clientFrame = [IO.File]::ReadAllBytes((Join-Path $run 'client.png'))
            if ([Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($hostFrame, $clientFrame)) {
                throw "Identical frames. Inspect both captures in $run"
            }
        }
        if ($CheckMovement) {
            $pattern = 'CORE_PAIR_MOVED start=(-?[\d.]+) end=(-?[\d.]+)'
            $hostMove = Wait-FieldSignal $players.host 'host' $pattern
            $clientMove = Wait-FieldSignal $players.client 'client' $pattern
            foreach ($index in 1,2) {
                $x = [double]$hostMove.Groups[$index].Value
                $y = [double]$clientMove.Groups[$index].Value
                if ([Math]::Abs($x - $y) -gt 0.1) { throw "Guest position mismatch. See $run" }
            }
            Write-Output $hostMove.Value
        }
        if ($CheckGuestShot) {
            & (Join-Path $PSScriptRoot 'Test-FieldCombatTrace.ps1') -Run $run -ExpectSingleShot
        }
    }
    Write-Output "READY match=$($a.Groups[1].Value) host=$($players.host.Id) client=$($players.client.Id)"
    $readyForInput = $true
}
finally {
    # 수동 실행도 연결 전에 실패했다면 이번에 시작한 두 프로세스만 정리한다.
    if ($Verify -or !$readyForInput) {
        foreach ($p in $players.Values) {
            if (!$p.HasExited) { $p.Kill() }
        }
    }
}
