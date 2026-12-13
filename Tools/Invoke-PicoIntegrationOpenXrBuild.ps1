[CmdletBinding()]
param([ValidateRange(5, 120)][int]$TimeoutMinutes = 90)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'AndroidBuildLogValidation.ps1')
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspaceRoot.TrimEnd('\') + '\'
$unityExecutable = 'D:\unity\2022.3.34f1c1\Editor\Unity.exe'
$projectRoot = Join-Path $workspaceRoot 'Project'
$logRoot = Join-Path $workspaceRoot 'Logs'
$crashRoot = Join-Path $logRoot 'Crashes'
$temporaryRoot = Join-Path $workspaceRoot '.agent_tmp\unity\android-temp'
$upmRoot = Join-Path $workspaceRoot '.agent_cache\upm-android'
$gradleRoot = Join-Path $workspaceRoot '.agent_cache\gradle-android-emulator'
$androidUserRoot = Join-Path $workspaceRoot '.agent_cache\android-user'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$prepareLog = Join-Path $logRoot ("Unity-PICO-OpenXR-Prepare-$runId.log")
$buildLog = Join-Path $logRoot ("Unity-Android-PICO-Integration-OpenXR-$runId.log")
$settingsPath = Join-Path $projectRoot 'ProjectSettings\ProjectSettings.asset'
$settingsSnapshot = Join-Path $logRoot ("PICO-OpenXR-ProjectSettings-Before-$runId.asset")
$apkPath = Join-Path $workspaceRoot 'Builds\PICO\Emulator\Jiangnan-PICO-Integration-OpenXR-ARM64-Probe2.apk'
$reportPath = Join-Path $workspaceRoot 'Documents\TestEvidence\PicoIntegrationOpenXrBuild.json'

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspaceRoot -and -not $resolved.StartsWith($workspacePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the workspace: $resolved"
    }
    $current = $resolved
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            $entry = Get-Item -LiteralPath $current -Force
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a reparse point: $current" }
        }
        if ($current -eq $workspaceRoot) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function Get-SharedFileSha256 {
    param([Parameter(Mandatory = $true)][string]$Path)
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $algorithm = [Security.Cryptography.SHA256]::Create()
        try { return ([Convert]::ToHexString($algorithm.ComputeHash($stream))) }
        finally { $algorithm.Dispose() }
    }
    finally { $stream.Dispose() }
}

foreach ($path in @($projectRoot, $logRoot, $crashRoot, $temporaryRoot, $upmRoot, $gradleRoot, $androidUserRoot,
        $prepareLog, $buildLog, $settingsPath, $settingsSnapshot, $apkPath, $reportPath)) {
    Assert-WorkspacePath $path
}
if (-not (Test-Path -LiteralPath $unityExecutable -PathType Leaf) -or -not (Test-Path -LiteralPath $projectRoot -PathType Container)) {
    throw 'The inventoried Unity Editor or project directory is missing.'
}
if (-not (Test-Path -LiteralPath $settingsPath -PathType Leaf)) { throw 'ProjectSettings.asset is missing.' }
if (Test-Path -LiteralPath $apkPath -PathType Leaf) { throw "Refusing to overwrite an existing candidate APK: $apkPath" }
foreach ($directory in @($logRoot, $crashRoot, $temporaryRoot, $upmRoot, $gradleRoot, $androidUserRoot, (Split-Path -Parent $apkPath))) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    Assert-WorkspacePath $directory
}

$previousSettingsBytes = [IO.File]::ReadAllBytes($settingsPath)
[IO.File]::WriteAllBytes($settingsSnapshot, $previousSettingsBytes)
$previousSettingsHash = (Get-FileHash -LiteralPath $settingsSnapshot -Algorithm SHA256).Hash
$environment = @{
    TEMP = $temporaryRoot
    TMP = $temporaryRoot
    UPM_CACHE_ROOT = $upmRoot
    UPM_NPM_CACHE_PATH = (Join-Path $upmRoot 'npm')
    UPM_CACHE_PATH = (Join-Path $upmRoot 'packages')
    GRADLE_USER_HOME = $gradleRoot
    ANDROID_USER_HOME = $androidUserRoot
    JAVA_TOOL_OPTIONS = (($env:JAVA_TOOL_OPTIONS + ' -Dfile.encoding=UTF-8 -Dorg.gradle.internal.http.connectionTimeout=30000 -Dorg.gradle.internal.http.socketTimeout=120000 -Dorg.gradle.logging.level=info').Trim())
}
$previousEnvironment = @{}
foreach ($name in $environment.Keys) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $environment[$name], 'Process')
}

function Invoke-UnityPhase {
    param([string]$Method, [string]$LogPath)
    $arguments = @(
        '-batchmode', '-nographics', '-quit',
        '-projectPath', $projectRoot,
        '-buildTarget', 'Android',
        '-executeMethod', $Method,
        '-logFile', $LogPath,
        '-crash-report-folder', $crashRoot
    )
    $process = Start-Process -FilePath $unityExecutable -ArgumentList $arguments -WorkingDirectory $workspaceRoot -WindowStyle Hidden -PassThru
    Write-Output ("Unity phase $Method started with PID " + $process.Id)
    if (-not $process.WaitForExit($TimeoutMinutes * 60000)) {
        if (-not $process.WaitForExit(30000)) { $process.Kill($true); $process.WaitForExit() }
        throw "Unity phase $Method exceeded $TimeoutMinutes minutes; see $LogPath"
    }
    if ($process.ExitCode -ne 0) { throw "Unity phase $Method exited $($process.ExitCode); see $LogPath" }
    if (-not (Test-Path -LiteralPath $LogPath -PathType Leaf)) { throw "Unity phase $Method did not create its log." }
    $text = Get-Content -LiteralPath $LogPath -Raw
    $validation = Get-UnityAndroidLogValidation -Text $text
    Assert-UnityAndroidLogValidation -Validation $validation -Phase $Method -LogPath $LogPath
    return $text
}

$prepareText = $null
$buildText = $null
$failure = $null
$settingsAfterPreparationHash = $null
try {
    Invoke-UnityPhase 'Jiangnan.Editor.BuildAutomation.PreparePicoIntegrationOpenXrCompilation' $prepareLog | Out-Null
    $prepareText = Get-Content -LiteralPath $prepareLog -Raw
    if ($prepareText -notmatch 'JIANGNAN_PICO_OPENXR_PREPARED') { throw 'The preparation log lacks its explicit PICO OpenXR symbol marker.' }
    $settingsAfterPreparationHash = (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash
    Invoke-UnityPhase 'Jiangnan.Editor.BuildAutomation.BuildAndroidPicoIntegrationOpenXrProbe' $buildLog | Out-Null
    $buildText = Get-Content -LiteralPath $buildLog -Raw
    $validation = Get-UnityAndroidLogValidation -Text $buildText -RequireBuildSuccess
    Assert-UnityAndroidLogValidation -Validation $validation -Phase 'BuildAndroidPicoIntegrationOpenXrProbe' -LogPath $buildLog
    if (-not (Test-Path -LiteralPath $apkPath -PathType Leaf)) { throw 'Unity succeeded but did not create the expected PICO Integration OpenXR probe APK.' }
}
catch {
    $failure = $_.Exception.ToString()
}
finally {
    foreach ($name in $previousEnvironment.Keys) { [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process') }
}

$currentSettingsHash = if (Test-Path -LiteralPath $settingsPath -PathType Leaf) { (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash } else { $null }
$report = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = if ($failure) { 'FAILED' } else { 'CANDIDATE_BUILD_PASSED_NOT_DEVICE_TESTED' }
    package = 'com.unity.xr.picoxr'
    packageVersion = '3.4.0'
    packageId = 'com.jiangnan.picointegrationprobe'
    architecture = 'arm64-v8a'
    source = 'https://github.com/Pico-Developer/PICO-Unity-Integration-SDK.git#e0740bf309b26a0b9adae33c506514569bfe5d38'
    dependencies = [ordered]@{
        unityXrManagement = '4.4.0'
        unityXrOpenxr = '1.14.1'
        unityXrCoreUtils = '2.3.0'
        unityInputSystem = '1.7.0'
        unityXrInteractionToolkit = '2.6.5'
    }
    preparationLog = [IO.Path]::GetRelativePath($workspaceRoot, $prepareLog)
    preparationLogSha256 = if (Test-Path -LiteralPath $prepareLog) { Get-SharedFileSha256 $prepareLog } else { $null }
    buildLog = [IO.Path]::GetRelativePath($workspaceRoot, $buildLog)
    buildLogSha256 = if (Test-Path -LiteralPath $buildLog) { Get-SharedFileSha256 $buildLog } else { $null }
    logValidatorSha256 = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'AndroidBuildLogValidation.ps1') -Algorithm SHA256).Hash
    preparationLogValidation = if (Test-Path -LiteralPath $prepareLog) { Get-UnityAndroidLogValidation -Text ([IO.File]::ReadAllText($prepareLog)) } else { $null }
    buildLogValidation = if (Test-Path -LiteralPath $buildLog) { Get-UnityAndroidLogValidation -Text ([IO.File]::ReadAllText($buildLog)) -RequireBuildSuccess } else { $null }
    settingsBeforePreparationSha256 = $previousSettingsHash
    settingsAfterPreparationSha256 = $settingsAfterPreparationHash
    settingsAfterBuildSha256 = $currentSettingsHash
    projectConfigurationRetained = $null -ne $currentSettingsHash -and $currentSettingsHash -ne $previousSettingsHash
    apkPath = [IO.Path]::GetRelativePath($workspaceRoot, $apkPath)
    apkBytes = if (Test-Path -LiteralPath $apkPath -PathType Leaf) { (Get-Item -LiteralPath $apkPath).Length } else { $null }
    apkSha256 = if (Test-Path -LiteralPath $apkPath -PathType Leaf) { (Get-FileHash -LiteralPath $apkPath -Algorithm SHA256).Hash } else { $null }
    emulatorProbe = 'NOT_RUN_YET'
    physicalPico4 = 'NOT_EXECUTED_NO_DEVICE'
    performance = 'NOT_EXECUTED'
    failure = $failure
}
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 7), [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $workspaceRoot "Documents\TestEvidence\PicoIntegrationOpenXrBuild-$runId.json"), ($report | ConvertTo-Json -Depth 7), [Text.UTF8Encoding]::new($false))
if ($failure) { throw "PICO Integration OpenXR build failed; see $reportPath. $failure" }
Write-Output ("PICO Integration OpenXR ARM64 candidate built: $apkPath")
Write-Output ("SHA-256: $($report.apkSha256)")
