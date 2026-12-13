[CmdletBinding()]
param([ValidateRange(10, 120)][int]$TimeoutMinutes = 90)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'AndroidBuildLogValidation.ps1')
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspaceRoot.TrimEnd('\') + '\'
$unityExecutable = 'D:\unity\2022.3.34f1c1\Editor\Unity.exe'
$projectRoot = Join-Path $workspaceRoot '.agent_tmp\pico-clean-android\Project'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$runRoot = Join-Path $workspaceRoot ".agent_tmp\pico-clean-android\run-$runId"
$temporaryRoot = Join-Path $runRoot 'temp'
$logRoot = Join-Path $workspaceRoot 'Logs\PicoIntegrationClean'
$crashRoot = Join-Path $logRoot "Crashes-$runId"
$prepareLog = Join-Path $logRoot "Unity-Prepare-$runId.log"
$buildLog = Join-Path $logRoot "Unity-Android-Build-$runId.log"
$settingsPath = Join-Path $projectRoot 'ProjectSettings\ProjectSettings.asset'
$editorBuildSettingsPath = Join-Path $projectRoot 'ProjectSettings\EditorBuildSettings.asset'
$buildAutomationPath = Join-Path $projectRoot 'Assets\_Project\Editor\BuildAutomation.cs'
$sourceEditorBuildSettingsPath = Join-Path $workspaceRoot 'Project\ProjectSettings\EditorBuildSettings.asset'
$sourceBuildAutomationPath = Join-Path $workspaceRoot 'Project\Assets\_Project\Editor\BuildAutomation.cs'
$mainObserverSourcePath = Join-Path $workspaceRoot 'Project\Assets\_Project\Runtime\Networking\RoomGrayboxView.cs'
$cloneObserverSourcePath = Join-Path $projectRoot 'Assets\_Project\Runtime\Networking\RoomGrayboxView.cs'
$apkPath = Join-Path $workspaceRoot ("Builds\PICO\Emulator\Jiangnan-PICO-Integration-OpenXR-ARM64-CleanProbe-$runId.apk")
$reportPath = Join-Path $workspaceRoot "Documents\TestEvidence\PicoIntegrationOpenXrCleanBuild-$runId.json"
$upmRoot = Join-Path $workspaceRoot '.agent_cache\upm-android'
$gradleRoot = Join-Path $workspaceRoot '.agent_cache\gradle-android-emulator'
$androidUserRoot = Join-Path $workspaceRoot '.agent_cache\android-user'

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
        try { return [Convert]::ToHexString($algorithm.ComputeHash($stream)) }
        finally { $algorithm.Dispose() }
    }
    finally { $stream.Dispose() }
}

foreach ($path in @($projectRoot, $runRoot, $temporaryRoot, $logRoot, $crashRoot, $upmRoot, $gradleRoot,
        $androidUserRoot, $prepareLog, $buildLog, $settingsPath, $editorBuildSettingsPath, $buildAutomationPath,
        $sourceEditorBuildSettingsPath, $sourceBuildAutomationPath, $mainObserverSourcePath,
        $cloneObserverSourcePath, $apkPath, $reportPath)) {
    Assert-WorkspacePath $path
}
if (-not (Test-Path -LiteralPath $unityExecutable -PathType Leaf)) { throw 'The inventoried Unity Editor executable is missing.' }
foreach ($relative in @('Assets', 'Packages', 'ProjectSettings')) {
    if (-not (Test-Path -LiteralPath (Join-Path $projectRoot $relative) -PathType Container)) {
        throw "The clean project is missing $relative."
    }
}
if (-not (Test-Path -LiteralPath $settingsPath -PathType Leaf) -or -not (Test-Path -LiteralPath $editorBuildSettingsPath -PathType Leaf) -or -not (Test-Path -LiteralPath $buildAutomationPath -PathType Leaf)) {
    throw 'The clean project settings or build entry point is missing.'
}
if (-not (Test-Path -LiteralPath $sourceEditorBuildSettingsPath -PathType Leaf) -or -not (Test-Path -LiteralPath $sourceBuildAutomationPath -PathType Leaf)) {
    throw 'The main project BuildAutomation or EditorBuildSettings source is missing.'
}
if ((Get-FileHash -LiteralPath $mainObserverSourcePath -Algorithm SHA256).Hash -ne
    (Get-FileHash -LiteralPath $cloneObserverSourcePath -Algorithm SHA256).Hash) {
    throw 'The clean project no longer matches the main RoomGrayboxView source; refresh the clone before building.'
}
if (Test-Path -LiteralPath $apkPath -PathType Leaf) { throw "Refusing to overwrite an existing APK: $apkPath" }

$otherUnityProcesses = @(Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'Unity.exe' })
if ($otherUnityProcesses.Count -gt 0) {
    throw "Another Unity Editor is already running (PID $($otherUnityProcesses[0].ProcessId)); wait until it exits before the clean import/build."
}

Copy-Item -LiteralPath $sourceBuildAutomationPath -Destination $buildAutomationPath -Force
Copy-Item -LiteralPath $sourceEditorBuildSettingsPath -Destination $editorBuildSettingsPath -Force
if ((Get-FileHash -LiteralPath $sourceBuildAutomationPath -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $buildAutomationPath -Algorithm SHA256).Hash) {
    throw 'The clean Android clone BuildAutomation differs from the current source.'
}
if ((Get-FileHash -LiteralPath $sourceEditorBuildSettingsPath -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $editorBuildSettingsPath -Algorithm SHA256).Hash) {
    throw 'The clean Android clone EditorBuildSettings differs from the current source.'
}

foreach ($directory in @($runRoot, $temporaryRoot, $logRoot, $crashRoot, $upmRoot, $gradleRoot, $androidUserRoot,
        (Split-Path -Parent $apkPath), (Split-Path -Parent $reportPath))) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    Assert-WorkspacePath $directory
}

$previousSettingsHash = (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash
$previousEnvironment = @{}
$environment = @{
    TEMP = $temporaryRoot
    TMP = $temporaryRoot
    UPM_CACHE_ROOT = $upmRoot
    UPM_NPM_CACHE_PATH = Join-Path $upmRoot 'npm'
    UPM_CACHE_PATH = Join-Path $upmRoot 'packages'
    GRADLE_USER_HOME = $gradleRoot
    ANDROID_USER_HOME = $androidUserRoot
    JIANGNAN_PICO_APK_OUTPUT = $apkPath
    JAVA_TOOL_OPTIONS = (($env:JAVA_TOOL_OPTIONS + ' -Dfile.encoding=UTF-8 -Dorg.gradle.internal.http.connectionTimeout=30000 -Dorg.gradle.internal.http.socketTimeout=120000 -Dorg.gradle.logging.level=info').Trim())
}
foreach ($name in $environment.Keys) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $environment[$name], 'Process')
}

function Invoke-UnityPhase {
    param([Parameter(Mandatory = $true)][string]$Method, [Parameter(Mandatory = $true)][string]$LogPath)
    $arguments = @(
        '-batchmode', '-nographics', '-quit',
        '-projectPath', $projectRoot,
        '-buildTarget', 'Android',
        '-executeMethod', $Method,
        '-logFile', $LogPath,
        '-crash-report-folder', $crashRoot
    )
    $process = Start-Process -FilePath $unityExecutable -ArgumentList $arguments -WorkingDirectory $workspaceRoot -WindowStyle Hidden -PassThru
    Write-Verbose "Unity phase $Method started with PID $($process.Id)."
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

$failure = $null
$prepareText = $null
$buildText = $null
$settingsAfterPrepareHash = $null
try {
    $prepareText = Invoke-UnityPhase 'Jiangnan.Editor.BuildAutomation.PreparePicoIntegrationOpenXrCompilation' $prepareLog
    if ($prepareText -notmatch 'JIANGNAN_PICO_OPENXR_PREPARED') { throw 'The preparation log lacks its PICO OpenXR compile marker.' }
    $settingsAfterPrepareHash = (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash

    $buildText = Invoke-UnityPhase 'Jiangnan.Editor.BuildAutomation.BuildAndroidPicoIntegrationOpenXrProbe' $buildLog
    $validation = Get-UnityAndroidLogValidation -Text $buildText -RequireBuildSuccess
    Assert-UnityAndroidLogValidation -Validation $validation -Phase 'BuildAndroidPicoIntegrationOpenXrProbe' -LogPath $buildLog
    if (-not (Test-Path -LiteralPath $apkPath -PathType Leaf)) { throw 'Unity succeeded but did not create the clean candidate APK.' }
}
catch {
    $failure = $_.Exception.ToString()
}
finally {
    foreach ($name in $previousEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
    }
}

$settingsAfterBuildHash = if (Test-Path -LiteralPath $settingsPath -PathType Leaf) {
    (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash
} else { $null }
$packageManifestPath = Join-Path $projectRoot 'Packages\manifest.json'
$packageLockPath = Join-Path $projectRoot 'Packages\packages-lock.json'
$report = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = if ($failure) { 'CLEAN_BUILD_FAILED' } else { 'CLEAN_BUILD_PASSED_NOT_DEVICE_TESTED' }
    project = [IO.Path]::GetRelativePath($workspaceRoot, $projectRoot)
    copiedProject = 'Assets, Packages, ProjectSettings only; Unity Library/Bee was absent at launch'
    package = 'com.unity.xr.picoxr'
    packageVersion = '3.4.0'
    packageCommit = 'e0740bf309b26a0b9adae33c506514569bfe5d38'
    unityVersion = '2022.3.34f1c1'
    dependencies = [ordered]@{
        unityXrManagement = '4.4.0'
        unityXrOpenxr = '1.14.1'
        unityXrCoreUtils = '2.3.0'
        unityInputSystem = '1.7.0'
        unityXrInteractionToolkit = '2.6.5'
    }
    packageManifestSha256 = Get-FileHash -LiteralPath $packageManifestPath -Algorithm SHA256 | Select-Object -ExpandProperty Hash
    packageLockSha256 = Get-FileHash -LiteralPath $packageLockPath -Algorithm SHA256 | Select-Object -ExpandProperty Hash
    clonedBuildAutomationSha256 = Get-SharedFileSha256 $buildAutomationPath
    originalRoomGrayboxViewSha256 = Get-SharedFileSha256 (Join-Path $projectRoot 'Assets\_Project\Runtime\Networking\RoomGrayboxView.cs')
    preparationLog = [IO.Path]::GetRelativePath($workspaceRoot, $prepareLog)
    preparationLogSha256 = if (Test-Path -LiteralPath $prepareLog) { Get-SharedFileSha256 $prepareLog } else { $null }
    buildLog = [IO.Path]::GetRelativePath($workspaceRoot, $buildLog)
    buildLogSha256 = if (Test-Path -LiteralPath $buildLog) { Get-SharedFileSha256 $buildLog } else { $null }
    logValidatorSha256 = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'AndroidBuildLogValidation.ps1') -Algorithm SHA256).Hash
    preparationLogValidation = if (Test-Path -LiteralPath $prepareLog) { Get-UnityAndroidLogValidation -Text ([IO.File]::ReadAllText($prepareLog)) } else { $null }
    buildLogValidation = if (Test-Path -LiteralPath $buildLog) { Get-UnityAndroidLogValidation -Text ([IO.File]::ReadAllText($buildLog)) -RequireBuildSuccess } else { $null }
    settingsBeforeSha256 = $previousSettingsHash
    settingsAfterPrepareSha256 = $settingsAfterPrepareHash
    settingsAfterBuildSha256 = $settingsAfterBuildHash
    apkPath = [IO.Path]::GetRelativePath($workspaceRoot, $apkPath)
    apkBytes = if (Test-Path -LiteralPath $apkPath -PathType Leaf) { (Get-Item -LiteralPath $apkPath).Length } else { $null }
    apkSha256 = if (Test-Path -LiteralPath $apkPath -PathType Leaf) { (Get-FileHash -LiteralPath $apkPath -Algorithm SHA256).Hash } else { $null }
    emulatorRun = 'NOT_RUN'
    physicalPico4 = 'NOT_EXECUTED_NO_DEVICE'
    performance = 'NOT_EXECUTED'
    failure = $failure
}
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
if ($failure) { throw "Clean PICO Integration OpenXR build failed; see $reportPath. $failure" }
Write-Output "Clean PICO Integration OpenXR ARM64 candidate built: $apkPath"
Write-Output "SHA-256: $($report.apkSha256)"
Write-Output "Build report: $reportPath"
