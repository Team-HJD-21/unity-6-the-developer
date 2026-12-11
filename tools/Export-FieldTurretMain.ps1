param(
    [Parameter(Mandatory)]
    [string]$OutputPath,
    [string]$Repository = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$remote = git -C $Repository remote get-url origin
if ($LASTEXITCODE -ne 0 -or $remote -notmatch '(?:github\.com[:/])Team-HJD-21/unity-6-the-developer(?:\.git)?$') {
    throw 'Expected the TeamHJD game repository as origin.'
}

git -C $Repository fetch --no-tags origin 'refs/heads/main:refs/remotes/origin/main'
if ($LASTEXITCODE -ne 0) { throw 'Could not fetch GitHub main.' }

$commit = git -C $Repository rev-parse --verify refs/remotes/origin/main
if ($LASTEXITCODE -ne 0) { throw 'Could not resolve origin/main.' }

function Read-GitFile([string]$Path) {
    $lines = git -C $Repository show "${commit}:$Path"
    if ($LASTEXITCODE -ne 0) { throw "Could not read $Path at $commit." }
    $lines
}

$definitionMeta = 'Assets/Scripts/Features/FieldTurrets/Core/FieldTurretDefinition.cs.meta'
$meta = (Read-GitFile $definitionMeta) -join "`n"
$guid = [regex]::Match($meta, '(?m)^guid: ([0-9a-f]{32})\s*$').Groups[1].Value
if (-not $guid) { throw 'FieldTurretDefinition GUID is missing.' }

$paths = git -C $Repository ls-tree -r --name-only $commit -- Assets/Data/FieldTurrets
if ($LASTEXITCODE -ne 0) { throw 'Could not list the turret assets.' }

function Read-Number($Fields, [string]$Key, [double]$Default = [double]::NaN) {
    if (-not $Fields.ContainsKey($Key)) {
        if (-not [double]::IsNaN($Default)) { return $Default }
        throw "Missing $Key in $assetPath."
    }
    $number = 0.0
    $parsed = [double]::TryParse($Fields[$Key], [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$number)
    if (-not $parsed -or [double]::IsNaN($number) -or [double]::IsInfinity($number)) {
        throw "Invalid $Key in $assetPath."
    }
    $number
}

$ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$rows = @(foreach ($assetPath in ($paths | Where-Object { $_ -like '*.asset' })) {
    $lines = @(Read-GitFile $assetPath)
    if (-not ($lines -match ('^  m_Script: .*guid: ' + $guid + ','))) { continue }

    $fields = @{}
    foreach ($line in $lines) {
        if ($line -match '^  (_[A-Za-z][A-Za-z0-9]*):[ ]?(.*)$') {
            $fields[$Matches[1]] = $Matches[2].Trim()
        }
    }
    $id = $fields['_id']
    if ([string]::IsNullOrWhiteSpace($id) -or -not $ids.Add($id)) {
        throw "Missing or duplicate turret ID in $assetPath."
    }

    [pscustomobject][ordered]@{
        Id = $id
        DisplayName = $fields['_displayName']
        Role = if ((Read-Number $fields '_role' 0) -eq 1) { 'ControlUnit' } else { 'Weapon' }
        Level = Read-Number $fields '_level' 1
        Damage = Read-Number $fields '_damage'
        Range = Read-Number $fields '_range'
        RotationSpeed = Read-Number $fields '_rotationSpeed'
        TargetingAngle = Read-Number $fields '_targetingAngle' 10
        FireRate = Read-Number $fields '_fireRate' 1
        MaxHealth = Read-Number $fields '_maxHealth' 100
        Power = Read-Number $fields '_power'
        OverHeatTime = Read-Number $fields '_overHeatTime' 0
        OverHeatMissileCount = Read-Number $fields '_overHeatMissileCount' 0
        CoolTime = Read-Number $fields '_coolTime'
        MainCommit = $commit
        AssetPath = $assetPath
    }
})

if ($rows.Count -eq 0) { throw 'No FieldTurretDefinition assets found.' }

$destination = [IO.Path]::GetFullPath($OutputPath)
if (-not [IO.Directory]::Exists([IO.Path]::GetDirectoryName($destination))) {
    throw 'The CSV destination folder does not exist.'
}
$tempFile = Join-Path ([IO.Path]::GetDirectoryName($destination)) ('.turret-main-' + [Guid]::NewGuid().ToString('N') + '.tmp')
try {
    $csv = @($rows | Sort-Object Id | ConvertTo-Csv -NoTypeInformation)
    [IO.File]::WriteAllLines($tempFile, $csv, [Text.UTF8Encoding]::new($true))
    Move-Item -LiteralPath $tempFile -Destination $destination -Force
}
finally {
    if (Test-Path -LiteralPath $tempFile) { Remove-Item -LiteralPath $tempFile }
}
Write-Output ('Exported {0} definitions from {1} to {2}' -f $rows.Count, $commit, $destination)
