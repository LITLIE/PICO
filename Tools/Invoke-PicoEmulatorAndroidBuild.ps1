[CmdletBinding()]
param(
    [ValidateRange(5, 120)][int]$TimeoutMinutes = 90,
    [switch]$OpenXrProbe
)

$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$rootPrefix = $workspaceRoot.TrimEnd('\') + '\'
$unityExecutable = 'D:\unity\2022.3.34f1c1\Editor\Unity.exe'
$projectRoot = Join-Path $workspaceRoot 'Project'
$logRoot = Join-Path $workspaceRoot 'Logs'
$crashRoot = Join-Path $logRoot 'Crashes'
$temporaryRoot = Join-Path $workspaceRoot '.agent_tmp\unity\android-temp'
$upmRoot = Join-Path $workspaceRoot '.agent_cache\upm-android'
$gradleRoot = Join-Path $workspaceRoot '.agent_cache\gradle-android-emulator'
$androidUserRoot = Join-Path $workspaceRoot '.agent_cache\android-user'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$buildKind = if ($OpenXrProbe) { 'OpenXR-ARM64-Probe' } else { 'Emulator-X86_64' }
$unityLog = Join-Path $logRoot ("Unity-Android-$buildKind-$runId.log")
$apkPath = if ($OpenXrProbe) {
    Join-Path $workspaceRoot 'Builds\PICO\Emulator\Jiangnan-OpenXR-ARM64-Probe3.apk'
}
else {
    Join-Path $workspaceRoot 'Builds\PICO\Emulator\Jiangnan-Emulator-X86_64.apk'
}
$reportPath = if ($OpenXrProbe) {
    Join-Path $workspaceRoot 'Documents\TestEvidence\PicoEmulatorOpenXrBuild.json'
}
else {
    Join-Path $workspaceRoot 'Documents\TestEvidence\PicoEmulatorAndroidBuild.json'
}

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)

    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspaceRoot -and -not $resolved.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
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

foreach ($path in @($projectRoot, $logRoot, $crashRoot, $temporaryRoot, $upmRoot, $gradleRoot, $androidUserRoot, $unityLog, $apkPath)) {
    Assert-WorkspacePath $path
}
if (-not (Test-Path -LiteralPath $unityExecutable -PathType Leaf) -or -not (Test-Path -LiteralPath $projectRoot -PathType Container)) {
    throw 'The inventoried Unity Editor or project directory is missing.'
}
foreach ($directory in @($logRoot, $crashRoot, $temporaryRoot, $upmRoot, $gradleRoot, $androidUserRoot, (Split-Path -Parent $apkPath))) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    Assert-WorkspacePath $directory
}

$playerSettings = Get-Content -LiteralPath (Join-Path $projectRoot 'ProjectSettings\ProjectSettings.asset') -Raw
$settingsPath = Join-Path $projectRoot 'ProjectSettings\ProjectSettings.asset'
$settingsBackup = Join-Path $logRoot ("Android-ProjectSettings-$runId.asset")
Assert-WorkspacePath $settingsBackup
$settingsBytes = [IO.File]::ReadAllBytes($settingsPath)
[IO.File]::WriteAllBytes($settingsBackup, $settingsBytes)
$androidSupport = Join-Path (Split-Path -Parent $unityExecutable) 'Data\PlaybackEngines\AndroidPlayer'
$requiredArchitecture = if ($OpenXrProbe) { 'arm64-v8a' } else { 'x86_64' }
$requiredNdkLibraryDirectory = if ($OpenXrProbe) {
    Join-Path $androidSupport 'NDK\toolchains\llvm\prebuilt\windows-x86_64\sysroot\usr\lib\aarch64-linux-android'
}
else {
    Join-Path $androidSupport 'NDK\toolchains\llvm\prebuilt\windows-x86_64\sysroot\usr\lib\x86_64-linux-android'
}
$requiredIl2CppDirectory = Join-Path $androidSupport ("Variations\il2cpp\Release\Libs\$requiredArchitecture")
if (-not (Test-Path -LiteralPath (Join-Path $androidSupport 'SDK\platform-tools\adb.exe') -PathType Leaf) -or
    -not (Test-Path -LiteralPath $requiredNdkLibraryDirectory -PathType Container) -or
    -not (Test-Path -LiteralPath $requiredIl2CppDirectory -PathType Container)) {
    throw "Unity bundled Android $requiredArchitecture IL2CPP support is not present."
}
if ($playerSettings -notmatch 'AndroidTargetArchitectures:\s*1') {
    throw 'Project Android architecture baseline changed; do not overwrite it without reviewing the new setting.'
}
if (Test-Path -LiteralPath $apkPath -PathType Leaf) {
    throw "Refusing to overwrite an existing Android candidate APK: $apkPath"
}

$processEnvironment = @{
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
foreach ($name in $processEnvironment.Keys) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $processEnvironment[$name], 'Process')
}

try {
    $buildMethod = if ($OpenXrProbe) {
        'Jiangnan.Editor.BuildAutomation.BuildAndroidOpenXrEmulatorProbe'
    }
    else {
        'Jiangnan.Editor.BuildAutomation.BuildAndroidEmulatorGraybox'
    }
    $arguments = @(
        '-batchmode',
        '-nographics',
        '-quit',
        '-projectPath', $projectRoot,
        '-buildTarget', 'Android',
        '-executeMethod', $buildMethod,
        '-logFile', $unityLog,
        '-crash-report-folder', $crashRoot
    )
    $unity = Start-Process -FilePath $unityExecutable -ArgumentList $arguments -WorkingDirectory $workspaceRoot -WindowStyle Hidden -PassThru
    Write-Output ('Unity Android emulator smoke build started with PID ' + $unity.Id)
    if (-not $unity.WaitForExit($TimeoutMinutes * 60000)) {
        $children = @(Get-CimInstance Win32_Process | Where-Object { $_.ParentProcessId -eq $unity.Id -and $_.Name -eq 'java.exe' -and $_.CommandLine -like '*org.gradle.launcher.GradleMain*' })
        foreach ($child in $children) {
            $daemons = @(Get-CimInstance Win32_Process | Where-Object { $_.ParentProcessId -eq $child.ProcessId -and $_.Name -eq 'java.exe' -and $_.CommandLine -like '*GradleDaemon*' })
            foreach ($daemon in $daemons) { Stop-Process -Id $daemon.ProcessId -ErrorAction SilentlyContinue }
        }
        if (-not $unity.WaitForExit(30000)) { $unity.Kill($true); $unity.WaitForExit() }
        throw "Android build exceeded the $TimeoutMinutes minute total limit; see $unityLog"
    }
    if ($unity.ExitCode -ne 0) { throw "Unity Android $buildKind build exited $($unity.ExitCode); see $unityLog" }
}
finally {
    if ($unity -and -not $unity.HasExited) { throw 'Unity is still running; settings restoration is deferred to avoid changing a live project.' }
    [IO.File]::WriteAllBytes($settingsPath, $settingsBytes)
    if ((Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $settingsBackup -Algorithm SHA256).Hash) { throw 'Android build settings did not restore exactly.' }
    foreach ($name in $previousEnvironment.Keys) { [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process') }
}

if (-not (Test-Path -LiteralPath $unityLog -PathType Leaf)) { throw "Unity did not write the requested log: $unityLog" }
$logText = Get-Content -LiteralPath $unityLog -Raw
$compilerErrors = @([regex]::Matches($logText, '(?im)^.*\berror CS\d+\s*:.*$') | ForEach-Object Value)
if ($compilerErrors.Count -gt 0) { throw "Unity log contains C# compile errors:`n$($compilerErrors -join "`n")" }
if ($logText -notmatch 'Build Finished, Result:\s*Success\.') { throw "Unity did not record a successful Android BuildPipeline result: $unityLog" }
if (-not (Test-Path -LiteralPath $apkPath -PathType Leaf)) { throw "Unity succeeded but did not create the expected Android APK: $apkPath" }

$report = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    kind = if ($OpenXrProbe) {
        'Unity OpenXR 1.8.2 ARM64 IL2CPP emulator candidate with project-authored Khronos XR_BD_controller_interaction profile; not a PICO 4 XR combination lock or device acceptance.'
    }
    else {
        'Unity Android x86_64 IL2CPP PICO Emulator software smoke APK; non-XR and not PICO 4 release.'
    }
    status = if ($OpenXrProbe) { 'OPENXR_ARM64_CANDIDATE_BUILT_NOT_DEVICE_TESTED' } else { 'BUILD_PASSED_NOT_DEVICE_TESTED' }
    unity = '2022.3.34f1c1'
    architecture = if ($OpenXrProbe) { 'arm64-v8a' } else { 'x86_64' }
    backend = 'IL2CPP'
    packageId = if ($OpenXrProbe) { 'com.jiangnan.openxrprobe' } else { 'com.jiangnan.emulatorsmoke' }
    xrLoader = if ($OpenXrProbe) { 'Unity OpenXR 1.8.2' } else { 'NONE' }
    projectPackages = if ($OpenXrProbe) {
        [ordered]@{
            comUnityXrManagement = '4.3.3'
            comUnityXrOpenxr = '1.8.2'
            comUnityXrCoreUtils = '2.2.3'
            comUnityInputSystem = '1.7.0'
            comUnityXrInteractionToolkit = '2.6.5'
        }
    }
    else { $null }
    apkPath = [IO.Path]::GetRelativePath($workspaceRoot, $apkPath)
    apkBytes = (Get-Item -LiteralPath $apkPath).Length
    apkSha256 = (Get-FileHash -LiteralPath $apkPath -Algorithm SHA256).Hash
    projectSettingsRestoredSha256 = (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash
    projectSettingsBeforeBuildSha256 = (Get-FileHash -LiteralPath $settingsBackup -Algorithm SHA256).Hash
    settingsRestorationScope = 'ProjectSettings/ProjectSettings.asset only. Generated XR loader/profile settings and probe scene assets are intentionally retained in the project; not a whole-project rollback.'
    unityBuildLog = [IO.Path]::GetRelativePath($workspaceRoot, $unityLog)
    unityBuildLogSha256 = (Get-FileHash -LiteralPath $unityLog -Algorithm SHA256).Hash
    editorCompilerErrors = @()
    emulatorProbe = 'NOT_RUN_YET'
    physicalPico4 = 'NOT_EXECUTED_NO_DEVICE'
}
Assert-WorkspacePath $reportPath
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
Write-Output ("Android $buildKind build passed: $apkPath")
Write-Output ("SHA-256: $($report.apkSha256)")
