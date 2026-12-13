[CmdletBinding()]
param(
    [ValidateRange(10, 120)][int]$TimeoutMinutes = 75,
    [ValidateRange(1, 2100000000)][int]$VersionCode = 1,
    [string]$SourceProjectPath = 'D:\VR_PICO\.agent_tmp\source-export\20261210T032258568Z\Extracted\Project',
    [Parameter(Mandatory = $true)][string]$WindowsSourceReportPath,
    [Parameter(Mandatory = $true)][string]$AndroidSourceReportPath,
    [string]$DiagnosticComponentSourcePath = 'D:\VR_PICO\Validation\PicoRoomPeerDiagnostic.cs',
    [string]$BuildMethodSourcePath = 'D:\VR_PICO\Validation\PicoRoomPeerDiagnosticBuild.cs'
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspace.TrimEnd('\') + '\'
$unity = 'D:\unity\2022.3.34f1c1\Editor\Unity.exe'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$sourceRoot = [IO.Path]::GetFullPath($SourceProjectPath)
$componentSource = [IO.Path]::GetFullPath($DiagnosticComponentSourcePath)
$builderSource = [IO.Path]::GetFullPath($BuildMethodSourcePath)
$windowsReportPath = [IO.Path]::GetFullPath($WindowsSourceReportPath)
$androidReportPath = [IO.Path]::GetFullPath($AndroidSourceReportPath)
$runRoot = Join-Path $workspace ('.agent_tmp\pico-room-peer-diagnostic\' + $runId)
$cloneProject = Join-Path $runRoot 'Project'
$processTemp = Join-Path $runRoot 'temp'
$logRoot = Join-Path $workspace 'Logs\PicoRoomPeerDiagnostic'
$crashRoot = Join-Path $logRoot 'Crashes'
$buildLog = Join-Path $logRoot ('Unity-Build-' + $runId + '.log')
$cacheRoot = Join-Path $workspace '.agent_cache\pico-room-peer-diagnostic'
$upmRoot = Join-Path $cacheRoot 'upm'
$gradleRoot = Join-Path $workspace '.agent_cache\gradle-android-emulator'
$androidUserRoot = Join-Path $workspace '.agent_cache\android-user-pico-garden-room'
$apkRoot = Join-Path $workspace 'Builds\PICO\Diagnostics'
$apkPath = Join-Path $apkRoot ('Jiangnan-Room-Peer-Diagnostic-X86_64-' + $runId + '.apk')
$reportRoot = Join-Path $workspace 'Documents\TestEvidence\PicoRoomPeerDiagnosticBuild'
$reportPath = Join-Path $reportRoot ('Run-' + $runId + '.json')
$unityProcess = $null
$exitCode = $null
$failure = $null
$processEnvironment = @{
    TEMP = $processTemp
    TMP = $processTemp
    UPM_CACHE_ROOT = $upmRoot
    UPM_CACHE_PATH = (Join-Path $upmRoot 'packages')
    UPM_NPM_CACHE_PATH = (Join-Path $upmRoot 'npm')
    GRADLE_USER_HOME = $gradleRoot
    ANDROID_USER_HOME = $androidUserRoot
    ANDROID_EMULATOR_HOME = (Join-Path $androidUserRoot 'avd')
    JIANGNAN_ROOM_DIAG_APK_OUTPUT = $apkPath
    JIANGNAN_ROOM_DIAG_VERSION_CODE = [string]$VersionCode
}

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($workspacePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside D:\VR_PICO: $resolved"
    }
    $current = $resolved
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            $item = Get-Item -LiteralPath $current -Force
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a reparse point: $current" }
        }
        if ($current -eq $workspace) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function Get-FileSha256 {
    param([string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

function Get-ProjectInventory {
    param([string]$ProjectPath)
    $entries = [Collections.Generic.List[object]]::new()
    foreach ($folder in @('Assets', 'Packages', 'ProjectSettings')) {
        $folderPath = Join-Path $ProjectPath $folder
        if (-not (Test-Path -LiteralPath $folderPath -PathType Container)) { throw "Selected source project is missing $folder." }
        foreach ($file in Get-ChildItem -LiteralPath $folderPath -File -Recurse -Force) {
            if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked source input: $($file.FullName)" }
            $entries.Add([ordered]@{
                path = [IO.Path]::GetRelativePath($ProjectPath, $file.FullName).Replace('\', '/')
                bytes = $file.Length
                sha256 = Get-FileSha256 $file.FullName
            })
        }
    }
    return @($entries.ToArray() | Sort-Object path)
}

function Resolve-ReportedProjectPath {
    param([string]$Path)
    if ([IO.Path]::IsPathRooted($Path)) { return [IO.Path]::GetFullPath($Path) }
    return [IO.Path]::GetFullPath((Join-Path $workspace $Path))
}

function Assert-InventoryMatch {
    param([object[]]$Actual, [object[]]$Expected, [string]$SourceLabel)
    if ($Actual.Count -ne $Expected.Count) { throw "$SourceLabel source input inventory file count changed: expected $($Expected.Count), found $($Actual.Count)." }
    $expectedMap = @{}
    foreach ($entry in $Expected) {
        $path = $entry.path.Replace('\', '/')
        if ($expectedMap.ContainsKey($path)) { throw "$SourceLabel source report contains duplicate input $path." }
        $expectedMap[$path] = $entry
    }
    foreach ($entry in $Actual) {
        $path = $entry.path.Replace('\', '/')
        if (-not $expectedMap.ContainsKey($path)) { throw "$SourceLabel selected project contains unrecorded source input $path." }
        if ($entry.bytes -ne $expectedMap[$path].bytes -or $entry.sha256 -ne $expectedMap[$path].sha256) {
            throw "$SourceLabel source hash or byte length differs from the corresponding v6 report: $path"
        }
    }
}

function Add-GeneratedMeta {
    param([string]$Path)
    $meta = $Path + '.meta'
    Assert-WorkspacePath $meta
    if (Test-Path -LiteralPath $meta) { throw "Refusing to overwrite metadata in the isolated clone: $meta" }
    [IO.File]::WriteAllText($meta, ("fileFormatVersion: 2`nguid: " + [Guid]::NewGuid().ToString('N') + "`nMonoImporter:`n  externalObjects: {}`n  serializedVersion: 2`n  defaultReferences: []`n  executionOrder: 0`n  icon: {instanceID: 0}`n  userData: `n  assetBundleName: `n  assetBundleVariant: `n"), [Text.UTF8Encoding]::new($false))
}

foreach ($path in @($workspace, $sourceRoot, $componentSource, $builderSource, $windowsReportPath, $androidReportPath,
        $runRoot, $cloneProject, $processTemp, $logRoot, $crashRoot, $buildLog, $cacheRoot, $upmRoot, $gradleRoot,
        $androidUserRoot, $apkRoot, $apkPath, $reportRoot, $reportPath)) {
    Assert-WorkspacePath $path
}
if (-not (Test-Path -LiteralPath $unity -PathType Leaf)) { throw "Unity Editor is missing: $unity" }
if (-not (Test-Path -LiteralPath $sourceRoot -PathType Container)) { throw "Selected extracted source project is missing: $sourceRoot" }
foreach ($path in @($componentSource, $builderSource, $windowsReportPath, $androidReportPath)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Required diagnostic source/build input is missing: $path" }
}
if (Test-Path -LiteralPath $runRoot) { throw "Refusing to reuse diagnostic build clone: $runRoot" }
if (Test-Path -LiteralPath $apkPath) { throw "Refusing to overwrite diagnostic APK: $apkPath" }
if (Get-CimInstance Win32_Process | Where-Object Name -eq 'Unity.exe') {
    throw 'A Unity Editor process is already running; the isolated diagnostic build will wait instead of starting a second Editor.'
}

$sourceInventory = @(Get-ProjectInventory $sourceRoot)
$windowsBuildReport = Get-Content -LiteralPath $windowsReportPath -Raw | ConvertFrom-Json
$androidBuildReport = Get-Content -LiteralPath $androidReportPath -Raw | ConvertFrom-Json
if (-not $windowsBuildReport.sourceInventory -or -not $androidBuildReport.sourceInventory) {
    throw 'Both selected v6 build reports must contain sourceInventory entries.'
}
$expectedSourceRoot = [IO.Path]::GetFullPath('D:\VR_PICO\.agent_tmp\source-export\20261210T032258568Z\Extracted\Project')
if (-not $sourceRoot.Equals($expectedSourceRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'This diagnostic run must use the exact v6 extracted Project directory selected by the Windows and Android build reports.'
}
foreach ($report in @($windowsBuildReport, $androidBuildReport)) {
    $reportedRoot = Resolve-ReportedProjectPath $report.sourceProject
    if (-not $reportedRoot.Equals($sourceRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw "A selected v6 build report refers to a different source project: $($report.sourceProject)"
    }
}
Assert-InventoryMatch $sourceInventory @($windowsBuildReport.sourceInventory) 'Windows v6'
Assert-InventoryMatch $sourceInventory @($androidBuildReport.sourceInventory) 'Android v6'

$componentHash = Get-FileSha256 $componentSource
$builderHash = Get-FileSha256 $builderSource
$sourceSettingsHash = Get-FileSha256 (Join-Path $sourceRoot 'ProjectSettings\ProjectSettings.asset')
[IO.Directory]::CreateDirectory($runRoot) | Out-Null
[IO.Directory]::CreateDirectory($cloneProject) | Out-Null
foreach ($directory in @($processTemp, $logRoot, $crashRoot, $upmRoot, $gradleRoot, $androidUserRoot, $apkRoot, $reportRoot)) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    Assert-WorkspacePath $directory
}
foreach ($folder in @('Assets', 'Packages', 'ProjectSettings')) {
    Copy-Item -LiteralPath (Join-Path $sourceRoot $folder) -Destination $cloneProject -Recurse
}
foreach ($requiredSource in @(
    'Assets\_Project\Runtime\Domain\SpaceDocument.cs',
    'Assets\_Project\Runtime\Networking\GrayboxRoomAdapter.cs',
    'Assets\_Project\Runtime\Networking\RoomWireMessage.cs'
)) {
    if (-not (Test-Path -LiteralPath (Join-Path $cloneProject $requiredSource) -PathType Leaf)) {
        throw "Isolated build clone is missing a production room source file: $requiredSource"
    }
}
$cloneManifestPath = Join-Path $cloneProject 'Packages\manifest.json'
$cloneManifest = Get-Content -LiteralPath $cloneManifestPath -Raw | ConvertFrom-Json -AsHashtable
if (-not $cloneManifest.dependencies.Contains('com.unity.xr.picoxr')) { throw 'Selected v6 project did not contain the expected PICO Integration package coordinate.' }
$removedPicoCoordinate = $cloneManifest.dependencies['com.unity.xr.picoxr']
$cloneManifest.dependencies.Remove('com.unity.xr.picoxr')
[IO.File]::WriteAllText($cloneManifestPath, ($cloneManifest | ConvertTo-Json -Depth 24), [Text.UTF8Encoding]::new($false))
$cloneLockPath = Join-Path $cloneProject 'Packages\packages-lock.json'
$cloneLock = Get-Content -LiteralPath $cloneLockPath -Raw | ConvertFrom-Json -AsHashtable
if (-not $cloneLock.dependencies.Contains('com.unity.xr.picoxr')) { throw 'Selected v6 package lock did not contain the expected PICO package lock entry.' }
$cloneLock.dependencies.Remove('com.unity.xr.picoxr')
[IO.File]::WriteAllText($cloneLockPath, ($cloneLock | ConvertTo-Json -Depth 24), [Text.UTF8Encoding]::new($false))

$runtimeDiagnosticPath = Join-Path $cloneProject 'Assets\_Project\Runtime\Validation\PicoRoomPeerDiagnostic.cs'
$editorBuildPath = Join-Path $cloneProject 'Assets\_Project\Editor\PicoRoomPeerDiagnosticBuild.cs'
$cloneProjectSettingsBeforeBuildHash = Get-FileSha256 (Join-Path $cloneProject 'ProjectSettings\ProjectSettings.asset')
foreach ($directory in @((Split-Path -Parent $runtimeDiagnosticPath), (Split-Path -Parent $editorBuildPath))) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    Assert-WorkspacePath $directory
}
Copy-Item -LiteralPath $componentSource -Destination $runtimeDiagnosticPath
Copy-Item -LiteralPath $builderSource -Destination $editorBuildPath
Add-GeneratedMeta $runtimeDiagnosticPath
Add-GeneratedMeta $editorBuildPath
if ((Get-FileSha256 $runtimeDiagnosticPath) -ne $componentHash -or (Get-FileSha256 $editorBuildPath) -ne $builderHash) {
    throw 'A staged diagnostic source does not match its separately recorded source hash.'
}

$environmentValues = @{}
$previousEnvironment = @{}
foreach ($name in $processEnvironment.Keys) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $processEnvironment[$name], 'Process')
}

try {
    $arguments = @(
        '-batchmode', '-nographics', '-quit',
        '-projectPath', $cloneProject,
        '-buildTarget', 'Android',
        '-executeMethod', 'Jiangnan.Validation.PicoRoomPeerDiagnosticBuild.Build',
        '-logFile', $buildLog,
        '-crash-report-folder', $crashRoot
    )
    $unityProcess = Start-Process -FilePath $unity -ArgumentList $arguments -WorkingDirectory $workspace -WindowStyle Hidden -PassThru
    if (-not $unityProcess.WaitForExit($TimeoutMinutes * 60000)) {
        if (-not $unityProcess.WaitForExit(20000)) { $unityProcess.Kill($true); $unityProcess.WaitForExit() }
        throw "Isolated diagnostic Unity build exceeded $TimeoutMinutes minutes: $buildLog"
    }
    $exitCode = $unityProcess.ExitCode
    if ($exitCode -ne 0) { throw "Isolated diagnostic Unity build exited ${exitCode}: $buildLog" }
    if (-not (Test-Path -LiteralPath $buildLog -PathType Leaf)) { throw 'Unity returned success without its selected diagnostic build log.' }
    $logText = Get-Content -LiteralPath $buildLog -Raw
    if ([regex]::Matches($logText, 'JIANGNAN_PEER_DIAG_BUILD BEGIN').Count -ne 1) { throw 'Diagnostic Unity log lacks exactly one BEGIN marker.' }
    if ([regex]::Matches($logText, 'JIANGNAN_PEER_DIAG_BUILD PROGRESS ').Count -lt 3) { throw 'Diagnostic Unity log lacks expected progress markers.' }
    if ($logText -match '(?im)^.*\berror CS\d+\s*:.*$') { throw 'Diagnostic Unity build log contains C# compiler errors.' }
    if ($logText -notmatch 'Build Finished, Result:\s*Success\.') { throw 'Unity log lacks successful BuildPipeline evidence.' }
    $resultMatches = [regex]::Matches($logText, 'JIANGNAN_PEER_DIAG_BUILD RESULT status=PASSED buildGuid=([0-9a-f]{32}) apk=([^\s]+) package=([^\s]+) architecture=x86_64 backend=IL2CPP')
    if ($resultMatches.Count -ne 1) { throw 'Unity log lacks exactly one PASSED result with a build GUID and diagnostic identity.' }
    $buildGuid = $resultMatches[0].Groups[1].Value
    if (-not $buildGuid) { throw 'Unity diagnostic result did not include an exact 32-digit build GUID.' }
    if (-not (Test-Path -LiteralPath $apkPath -PathType Leaf)) { throw 'Unity reported diagnostic build success but the APK does not exist.' }
    if ([IO.Path]::GetFullPath($resultMatches[0].Groups[2].Value) -ne $apkPath) { throw 'Unity result marker points to an APK other than the runner-owned path.' }
    if ($resultMatches[0].Groups[3].Value -ne 'com.jiangnan.zhichijiangnan.roomdiag') { throw 'Unity diagnostic package identifier differs from the declared package.' }
    $archive = [IO.Compression.ZipFile]::OpenRead($apkPath)
    try {
        $bootEntry = $archive.GetEntry('assets/bin/Data/boot.config')
        if ($null -eq $bootEntry) { throw 'Diagnostic APK is missing Unity boot.config.' }
        $reader = [IO.StreamReader]::new($bootEntry.Open())
        try { $embeddedGuid = [regex]::Match($reader.ReadToEnd(), '(?im)^build-guid=([0-9a-f]{32})\s*$').Groups[1].Value }
        finally { $reader.Dispose() }
    }
    finally { $archive.Dispose() }
    if ($embeddedGuid -ne $buildGuid) { throw 'Unity APK boot.config GUID does not match the exact PASSED build GUID marker.' }
}
catch {
    $failure = $_.Exception.ToString()
}
finally {
    if ($null -ne $unityProcess) {
        $unityProcess.Refresh()
        if (-not $unityProcess.HasExited) {
            $owned = Get-CimInstance Win32_Process -Filter "ProcessId = $($unityProcess.Id)"
            if ($owned.ExecutablePath -eq $unity) { Stop-Process -Id $unityProcess.Id -Force -ErrorAction Continue }
        }
    }
    foreach ($name in $previousEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
    }
}

$sourceInventoryAfter = @(Get-ProjectInventory $sourceRoot)
$sourceUnchanged = ($sourceInventory | Sort-Object path | ConvertTo-Json -Depth 6 -Compress) -ceq
    ($sourceInventoryAfter | Sort-Object path | ConvertTo-Json -Depth 6 -Compress)
if (-not $sourceUnchanged -and -not $failure) { $failure = 'Selected v6 source project inputs changed while the isolated Unity clone was building.' }
$buildResult = if (Test-Path -LiteralPath $buildLog -PathType Leaf) { Get-Content -LiteralPath $buildLog -Raw } else { '' }
$unityBuildGuid = [regex]::Match($buildResult, 'JIANGNAN_PEER_DIAG_BUILD RESULT status=PASSED buildGuid=([0-9a-f]{32})').Groups[1].Value
$apkBytes = if (Test-Path -LiteralPath $apkPath -PathType Leaf) { (Get-Item -LiteralPath $apkPath).Length } else { $null }
$apkHash = if (Test-Path -LiteralPath $apkPath -PathType Leaf) { Get-FileSha256 $apkPath } else { $null }
$report = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = if ($failure) { 'DIAGNOSTIC_BUILD_FAILED' } else { 'PICO_ROOM_PEER_DIAGNOSTIC_BUILD_PASSED_NOT_INSTALLED' }
    purpose = 'Separate Development IL2CPP x86_64 non-XR TCP room diagnostic client. Not the PICO ARM64 release APK and not a garden product build.'
    sourceProject = [IO.Path]::GetRelativePath($workspace, $sourceRoot)
    sourceProjectUnchanged = $sourceUnchanged
    sourceProjectSettingsSha256 = $sourceSettingsHash
    cloneProjectSettingsBeforeBuildSha256 = $cloneProjectSettingsBeforeBuildHash
    cloneProjectSettingsAfterBuildSha256 = if (Test-Path -LiteralPath (Join-Path $cloneProject 'ProjectSettings\ProjectSettings.asset')) { Get-FileSha256 (Join-Path $cloneProject 'ProjectSettings\ProjectSettings.asset') } else { $null }
    sourceInventoryCount = $sourceInventory.Count
    sourceInventory = $sourceInventory
    sourceReports = @(
        [ordered]@{platform='Windows v6';path=[IO.Path]::GetRelativePath($workspace, $windowsReportPath);sha256=Get-FileSha256 $windowsReportPath;sourceInputCount=@($windowsBuildReport.sourceInventory).Count}
        [ordered]@{platform='Android v6';path=[IO.Path]::GetRelativePath($workspace, $androidReportPath);sha256=Get-FileSha256 $androidReportPath;sourceInputCount=@($androidBuildReport.sourceInventory).Count}
    )
    buildClone = [IO.Path]::GetRelativePath($workspace, $cloneProject)
    projectSanitization = [ordered]@{removedPicoPackageCoordinate=$removedPicoCoordinate;picoIntegrationSourceCopied=$false;picoIntegrationLockCopied=$false;xrLoader='Disabled by isolated clone Editor build method';architecture='x86_64';backend='IL2CPP';internetPermission='Required';signing='Unity diagnostic/debug signing; no custom keystore';developmentBuild=$true;roomHostDefault='127.0.0.1:47886'}
    diagnosticSources = @(
        [ordered]@{path=[IO.Path]::GetRelativePath($workspace, $componentSource);sha256=$componentHash;clonePath=[IO.Path]::GetRelativePath($workspace, $runtimeDiagnosticPath)}
        [ordered]@{path=[IO.Path]::GetRelativePath($workspace, $builderSource);sha256=$builderHash;clonePath=[IO.Path]::GetRelativePath($workspace, $editorBuildPath)}
    )
    unity = '2022.3.34f1c1'
    unityLog = [IO.Path]::GetRelativePath($workspace, $buildLog)
    unityLogSha256 = if (Test-Path -LiteralPath $buildLog -PathType Leaf) { Get-FileSha256 $buildLog } else { $null }
    unityExitCode = $exitCode
    buildPipelineSuccess = $buildResult -match 'Build Finished, Result:\s*Success\.'
    resultMarkerCount = [regex]::Matches($buildResult, 'JIANGNAN_PEER_DIAG_BUILD RESULT').Count
    buildGuid = $unityBuildGuid
    packageId = 'com.jiangnan.zhichijiangnan.roomdiag'
    versionCode = $VersionCode
    architecture = 'x86_64'
    backend = 'IL2CPP'
    internetPermissionRequired = $true
    apk = if ($apkHash) { [IO.Path]::GetRelativePath($workspace, $apkPath) } else { $null }
    apkBytes = $apkBytes
    apkSha256 = $apkHash
    emulator = 'NOT_STARTED_BY_BUILDER'
    adb = 'NOT_USED_BY_BUILDER'
    physicalPico4 = 'NOT_EXECUTED_NO_DEVICE'
    externalWriteAudit = 'No full external metadata audit in this helper. Unity TEMP/TMP, UPM, Gradle, Android user data, logs and APK output are directed to D:\VR_PICO; no global environment, registry or OS configuration is changed.'
    failure = $failure
}
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
Write-Output "Diagnostic build report: $reportPath"
if ($failure) { throw "Isolated diagnostic APK build failed. See $reportPath. $failure" }
Write-Output "Diagnostic APK SHA-256: $apkHash"
Write-Output "Diagnostic APK: $apkPath"
Write-Output "Exact Unity build GUID: $unityBuildGuid"
