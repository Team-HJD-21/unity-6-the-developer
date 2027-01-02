[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SteamCmd,
    [Parameter(Mandatory)][string]$Content,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Commit,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{32}$')][string]$UnityGuid
)

$ErrorActionPreference = 'Stop'
$cmd = Get-Item -LiteralPath $SteamCmd
$contentDirectory = Get-Item -LiteralPath $Content
if (!$contentDirectory.PSIsContainer -or $contentDirectory.Name -cne "Candidate-$UnityGuid" -or
    !(Test-Path -LiteralPath (Join-Path $contentDirectory.FullName 'TheDeveloper.exe') -PathType Leaf) -or
    !(Test-Path -LiteralPath ($contentDirectory.FullName + '.sha256') -PathType Leaf)) {
    throw 'Expected the staged Windows candidate and its file manifest.'
}
if ($env:STEAM_USERNAME -notmatch '^[a-z0-9_]{3,64}$' -or !$env:STEAM_CONFIG_VDF) {
    throw 'Set STEAM_USERNAME and STEAM_CONFIG_VDF in the steam-qa environment.'
}

$buildDirectory = Join-Path $cmd.Directory.FullName 'teamhjd-build'
New-Item -Path $buildDirectory -ItemType Directory | Out-Null
$configDirectory = Join-Path $cmd.Directory.FullName 'config'
$configFile = Join-Path $configDirectory 'config.vdf'
$appScript = Join-Path $buildDirectory 'app_build_4336820.vdf'
$depotScript = Join-Path $buildDirectory 'depot_build_4336821.vdf'
$contentRoot = $contentDirectory.FullName.Replace('\', '/')
if ($contentRoot -match '["\r\n]') { throw 'Invalid SteamPipe content path.' }

@"
"AppBuild"
{
    "AppID" "4336820"
    "Desc" "Stage 1 QA $Commit / $UnityGuid"
    "SetLive" "qa-coop"
    "ContentRoot" "$contentRoot/"
    "BuildOutput" "output"
    "Depots"
    {
        "4336821" "depot_build_4336821.vdf"
    }
}
"@ | Set-Content -LiteralPath $appScript -Encoding utf8NoBOM

@'
"DepotBuild"
{
    "DepotID" "4336821"
    "FileMapping"
    {
        "LocalPath" "*"
        "DepotPath" "."
        "Recursive" "1"
    }
}
'@ | Set-Content -LiteralPath $depotScript -Encoding utf8NoBOM

New-Item -Path $configDirectory -ItemType Directory -Force | Out-Null
try {
    try {
        [IO.File]::WriteAllBytes($configFile, [Convert]::FromBase64String($env:STEAM_CONFIG_VDF))
    } catch {
        throw 'STEAM_CONFIG_VDF must contain the base64-encoded SteamCMD config.vdf.'
    }
    Remove-Item Env:STEAM_CONFIG_VDF
    Push-Location -LiteralPath $cmd.Directory.FullName
    try {
        # SteamCMD output stays local. Report only a build ID or a safe failure summary.
        $PSNativeCommandUseErrorActionPreference = $false
        $steamArguments = @('+@ShutdownOnFailedCommand', '1', '+@NoPromptForPassword', '1',
            '+login', $env:STEAM_USERNAME, '+run_app_build', $appScript, '+quit')
        $steamOutput = & $cmd.FullName @steamArguments 2>&1 | Out-String
        $steamExitCode = $LASTEXITCODE
    } finally {
        Pop-Location
    }

    if ($steamOutput -match '(?i)Invalid Password|Logon Denied|No cached credentials|Not Logged On|enter (the )?(Steam Guard|2FA) code') {
        throw 'SteamCMD authentication failed. Refresh the build account SteamCMD session and its config secret.'
    }
    if ($steamExitCode -ne 0 -or $steamOutput -match '(?im)^\s*ERROR!') {
        throw "SteamPipe failed (SteamCMD exit $steamExitCode). Check the build account and Steamworks app, depot and qa-coop settings."
    }
    $success = [regex]::Match($steamOutput, '(?i)Successfully finished AppID 4336820 build \(BuildID (\d+)\)')
    if (!$success.Success) {
        throw 'SteamCMD did not report a successful BuildID. Inspect Steamworks before retrying.'
    }
    $success.Groups[1].Value
} finally {
    if (Test-Path -LiteralPath $configFile) {
        Remove-Item -LiteralPath $configFile -Force
    }
}
