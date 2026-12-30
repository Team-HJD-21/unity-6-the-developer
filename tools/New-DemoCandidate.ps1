# DemoCandidateBuild.BuildWindows가 만든 결과만 사용한다. 배포나 기존 산출물 교체는 수행하지 않는다.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Build)
$ErrorActionPreference = 'Stop'
$source = Get-Item -LiteralPath $Build -Force
if (!$source.PSIsContainer -or $source.Name -notmatch '^Demo-\d{8}-\d{6}$' -or
    ($source.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid demo directory.' }
$report = @(Get-Content -LiteralPath ($source.FullName + '.txt'))
$guid = [Guid]::ParseExact($report[0], 'N')
$sceneNames = @('Bootstrap/Startup','Gameplay/Stage_1','Spaceship/Spaceship','Spaceship/LeftRoom',
    'Spaceship/RightRoom','Presentation/Credits','Gameplay/BossRoom/Stage_1_BossRoom')
$expected = @($sceneNames | ForEach-Object { "Assets/Scenes/$_.unity" })
if ($guid -eq [Guid]::Empty -or $report.Count -ne 9 -or $report[2] -cne $expected[0] -or
    (Compare-Object -CaseSensitive $expected $report[2..8])) { throw 'Unexpected scene list or build identity.' }
$startup = Get-Content -LiteralPath (Join-Path $source.FullName 'TheDeveloper_Data/boot.config')
if ($startup -cnotcontains "build-guid=$($report[0])" -or
    $startup -match '^(player-connection-debug|wait-for-native-debugger|profiler-enable)=1$') {
    throw 'Boot identity mismatch or development configuration.'
}

# 원본은 보존하고 새 폴더에만 복사한다. 알 수 없는 최상위 런타임 파일은 조용히 버리지 않는다.
$allowed = @('TheDeveloper.exe','TheDeveloper_Data','UnityPlayer.dll','UnityCrashHandler64.exe',
    'MonoBleedingEdge','D3D12','GameAssembly.dll')
$entries = @(Get-ChildItem -LiteralPath $source.FullName -Force | Where-Object {
    !($_.PSIsContainer -and $_.Name -like '*_DoNotShip')
})
foreach ($entry in $entries) {
    if ($allowed -notcontains $entry.Name) { throw "Unexpected build item $($entry.Name)" }
}
# 현재 StandaloneWindows64 후보는 Mono 백엔드다. 관리 어셈블리만으로는 실행할 수 없다.
$runtime = @('TheDeveloper.exe','UnityPlayer.dll',
    'MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll','MonoBleedingEdge/EmbedRuntime/MonoPosixHelper.dll',
    'MonoBleedingEdge/etc/mono/config','TheDeveloper_Data/Managed/mscorlib.dll',
    'TheDeveloper_Data/globalgamemanagers','TheDeveloper_Data/globalgamemanagers.assets',
    'TheDeveloper_Data/resources.assets','TheDeveloper_Data/Managed/com.rlabrecque.steamworks.net.dll',
    'TheDeveloper_Data/Plugins/x86_64/steam_api64.dll','TheDeveloper_Data/Managed/TeamHJD.Game.Bootstrap.dll')
for ($i = 0; $i -lt $expected.Count; $i++) {
    $runtime += "TheDeveloper_Data/level$i", "TheDeveloper_Data/sharedassets$i.assets"
}
foreach ($required in $runtime) {
    $file = Get-Item -LiteralPath (Join-Path $source.FullName $required)
    if ($file.PSIsContainer -or $file.Length -eq 0) { throw "Invalid runtime file $required" }
}
foreach ($entry in $entries) {
    $items = @($entry)
    if ($entry.PSIsContainer) { $items += Get-ChildItem -LiteralPath $entry.FullName -Recurse -Force }
    foreach ($item in $items) {
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            $item.Name -match '(^steam_appid\.txt$|^\.env($|\.)|^\.git$|_DoNotShip$|\.(pfx|key|pem|pdb|log|dmp)$)') {
            throw "Excluded item $($item.Name)"
        }
    }
}
$dest = Join-Path $source.Parent.FullName ('Candidate-' + $report[0])
if ((Test-Path -LiteralPath $dest) -or (Test-Path -LiteralPath ($dest + '.sha256'))) {
    throw 'Candidate already exists. Preserve it and use a fresh build.'
}
New-Item -ItemType Directory -Path $dest | Out-Null
foreach ($entry in $entries) {
    Copy-Item -LiteralPath $entry.FullName -Destination $dest -Recurse -Force
}
$files = @(Get-ChildItem -LiteralPath $dest -File -Recurse -Force | Sort-Object FullName)
$manifest = foreach ($file in $files) {
    $relative = $file.FullName.Substring($dest.Length + 1).Replace('\','/')
    $digest = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    if ($digest -ne (Get-FileHash -LiteralPath (Join-Path $source.FullName $relative) -Algorithm SHA256).Hash) {
        throw "Copy mismatch $relative"
    }
    "$digest  $relative"
}
$manifest | Set-Content -LiteralPath ($dest + '.sha256') -Encoding utf8
[pscustomobject]@{ Folder=$dest; Build=$report[0]; Unity=$report[1]; Files=$files.Count
    Bytes=($files | Measure-Object Length -Sum).Sum; SteamNative=$true; SteamSignInTested=$false }
