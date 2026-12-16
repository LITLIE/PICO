[CmdletBinding()]
param(
    [ValidateRange(5, 120)][int]$TimeoutMinutes = 90,
    [ValidateRange(1, 2100000000)][int]$VersionCode = 16,
    [string]$SourceProjectPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'Project'),
    [string]$CachedPicoPackagePath = 'D:\VR_PICO\Project\Library\PackageCache\com.unity.xr.picoxr@e0740bf309'
)

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 does not preload the ZIP assembly that PowerShell 7 provides.
Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue
. (Join-Path $PSScriptRoot 'AndroidBuildLogValidation.ps1')
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspaceRoot.TrimEnd('\') + '\'
$sourceRoot = [IO.Path]::GetFullPath($SourceProjectPath)
$unityExecutable = 'D:\unity\2022.3.34f1c1\Editor\Unity.exe'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$cloneRoot = Join-Path $workspaceRoot ('.agent_tmp\pico-garden-room-' + $runId)
$projectRoot = Join-Path $cloneRoot 'Project'
$logRoot = Join-Path $workspaceRoot 'Logs\PicoGardenRoomBuild'
$crashRoot = Join-Path $logRoot 'Crashes'
$temporaryRoot = Join-Path $workspaceRoot '.agent_tmp\unity\pico-garden-room-temp'
$upmRoot = Join-Path $workspaceRoot '.agent_cache\upm-android'
$gradleRoot = Join-Path $workspaceRoot '.agent_cache\gradle-android-emulator'
$androidUserRoot = Join-Path $workspaceRoot '.agent_cache\android-user-pico-garden-room'
$buildRoot = Join-Path $workspaceRoot 'Builds\PICO\Candidate'
$apkPath = Join-Path $buildRoot ("Jiangnan-PICO-GardenRoom-v$VersionCode-$runId-ARM64.apk")
$runLog = Join-Path $logRoot ("Unity-PICO-GardenRoom-$runId.log")
$prepareLog = Join-Path $logRoot ("Unity-PICO-GardenRoom-Prepare-$runId.log")
$reportRoot = Join-Path $workspaceRoot 'Documents\TestEvidence'
$reportPath = Join-Path $reportRoot ("PicoGardenRoomBuild-$runId.json")
$projectSettingsPath = Join-Path $projectRoot 'ProjectSettings\ProjectSettings.asset'
$sourceSettingsPath = Join-Path $sourceRoot 'ProjectSettings\ProjectSettings.asset'
$cachedPicoPackageRoot = [IO.Path]::GetFullPath($CachedPicoPackagePath)
$clonedPicoPackageRoot = Join-Path $projectRoot 'Packages\com.unity.xr.picoxr'
$clonedManifestPath = Join-Path $projectRoot 'Packages\manifest.json'
$clonedPackageLockPath = Join-Path $projectRoot 'Packages\packages-lock.json'
$cachedPicoPackageHash = $null
$apkBuildGuid = $null
$settingsBeforeHash = $null
$unityExitCode = $null
$preparationExitCode = $null
$failure = $null

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspaceRoot -and -not $resolved.StartsWith($workspacePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the workspace: $resolved"
    }
    $current = $resolved
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            if ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing a reparse point: $current"
            }
        }
        if ($current -eq $workspaceRoot) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function Get-RelativePathCompat {
    # Windows PowerShell 5.1 lacks [IO.Path]::GetRelativePath (added in .NET Core 2.0).
    # Equivalent for paths already validated to sit under Base.
    param([Parameter(Mandatory = $true)][string]$Base, [Parameter(Mandatory = $true)][string]$Full)
    $prefix = [IO.Path]::GetFullPath($Base).TrimEnd('\') + '\'
    $resolved = [IO.Path]::GetFullPath($Full)
    if (-not $resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $resolved }
    return $resolved.Substring($prefix.Length)
}

function ConvertTo-HashtableDeep {
    param($InputObject)
    if ($null -eq $InputObject) { return $null }
    if ($InputObject -is [System.Collections.IDictionary]) {
        $copy = [ordered]@{}
        foreach ($key in $InputObject.Keys) { $copy[$key] = ConvertTo-HashtableDeep $InputObject[$key] }
        return $copy
    }
    if ($InputObject -is [psobject] -and $InputObject.PSObject.Properties.Count -gt 0 -and
        -not ($InputObject -is [string]) -and -not ($InputObject -is [ValueType])) {
        $table = [ordered]@{}
        foreach ($property in $InputObject.PSObject.Properties) {
            $table[$property.Name] = ConvertTo-HashtableDeep $property.Value
        }
        return $table
    }
    if ($InputObject -is [System.Collections.IEnumerable] -and -not ($InputObject -is [string])) {
        return @(foreach ($item in $InputObject) { ConvertTo-HashtableDeep $item })
    }
    return $InputObject
}

function ConvertFrom-JsonCompat {
    # Windows PowerShell 5.1 has no ConvertFrom-Json hashtable switch; recurse instead.
    param([Parameter(Mandatory = $true, ValueFromPipeline = $true)][string]$Json)
    return ConvertTo-HashtableDeep ($Json | ConvertFrom-Json)
}

function ConvertTo-Sha256Hex {
    # Windows PowerShell 5.1 has no [Convert]::ToHexString / SHA256.HashData.
    # BitConverter.ToString yields the same upper-case, separator-free hex as ToHexString.
    param([Parameter(Mandatory = $true)][byte[]]$Bytes)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($Bytes))).Replace('-', '') }
    finally { $sha.Dispose() }
}

function Get-TreeHash {
    param([Parameter(Mandatory = $true)][string]$Root)
    $items = foreach ($entry in Get-ChildItem -LiteralPath $Root -Recurse -File -Force) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked source file: $($entry.FullName)" }
        [pscustomobject]@{
            Path = (Get-RelativePathCompat $Root $entry.FullName).Replace('\', '/')
            Hash = (Get-FileHash -LiteralPath $entry.FullName -Algorithm SHA256).Hash
        }
    }
    # Ordinal ordering keeps this hash identical across Windows PowerShell 5.1 and PowerShell 7;
    # Sort-Object uses culture-aware comparison whose order is not stable across runtimes.
    $paths = [string[]]@($items | ForEach-Object { $_.Path })
    $hashes = @{}
    foreach ($item in $items) { $hashes[$item.Path] = $item.Hash }
    [Array]::Sort($paths, [StringComparer]::Ordinal)
    $canonical = ($paths | ForEach-Object { $_ + ':' + $hashes[$_] }) -join "`n"
    $bytes = [Text.Encoding]::UTF8.GetBytes($canonical)
    return ConvertTo-Sha256Hex -Bytes $bytes
}

function Get-SharedFileSha256 {
    param([Parameter(Mandatory = $true)][string]$Path)
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $algorithm = [Security.Cryptography.SHA256]::Create()
        try { return ([BitConverter]::ToString($algorithm.ComputeHash($stream))).Replace('-', '') }
        finally { $algorithm.Dispose() }
    }
    finally { $stream.Dispose() }
}

function Get-ProjectInventory {
    param([Parameter(Mandatory = $true)][string]$Root)
    foreach ($directory in @('Assets', 'Packages', 'ProjectSettings')) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $Root $directory) -Recurse -File -Force) {
            [ordered]@{
                path = (Get-RelativePathCompat $Root $file.FullName).Replace('\', '/')
                bytes = $file.Length
                sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
            }
        }
    }
}

$processNames = @('Unity.exe')
if (Get-CimInstance Win32_Process | Where-Object { $_.Name -in $processNames }) {
    throw 'A Unity Editor process is already running; refusing a second concurrent project import/build.'
}
foreach ($path in @($sourceRoot, $buildRoot, $apkPath, $logRoot, $crashRoot, $temporaryRoot, $cachedPicoPackageRoot,
    $upmRoot, $gradleRoot, $androidUserRoot, $reportRoot, $reportPath, $cloneRoot, $projectRoot, $prepareLog)) {
    Assert-WorkspacePath $path
}
if (-not (Test-Path -LiteralPath $unityExecutable -PathType Leaf)) {
    throw "The inventoried read-only Unity Editor is unavailable: $unityExecutable"
}
if (Test-Path -LiteralPath $cloneRoot) { throw 'Refusing to reuse an existing Android clone directory.' }
foreach ($root in @('Assets', 'Packages', 'ProjectSettings')) {
    $sourcePath = Join-Path $sourceRoot $root
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Container)) { throw "Source project is missing $root." }
    foreach ($entry in Get-ChildItem -LiteralPath $sourcePath -Recurse -Force) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked source input: $($entry.FullName)" }
    }
}
if (Test-Path -LiteralPath $apkPath) { throw "Refusing to overwrite an existing APK: $apkPath" }
if (-not (Test-Path -LiteralPath $sourceSettingsPath -PathType Leaf)) { throw 'Main ProjectSettings.asset is missing.' }
if (-not (Test-Path -LiteralPath $cachedPicoPackageRoot -PathType Container)) {
    throw "The previously imported PICO SDK cache required for an offline retry is missing: $cachedPicoPackageRoot"
}
$cachedPackageManifestPath = Join-Path $cachedPicoPackageRoot 'package.json'
if (-not (Test-Path -LiteralPath $cachedPackageManifestPath -PathType Leaf)) { throw 'The cached PICO package is missing package.json.' }
$cachedPackageManifest = Get-Content -LiteralPath $cachedPackageManifestPath -Raw | ConvertFrom-Json
if ($cachedPackageManifest.name -ne 'com.unity.xr.picoxr' -or $cachedPackageManifest.version -ne '3.4.0') {
    throw 'The cached PICO package name or version does not match the approved Android project.'
}
$sourceInventory = @(Get-ProjectInventory $sourceRoot)
$librarySource = Get-Content -LiteralPath (Join-Path $sourceRoot 'Assets\_Project\Runtime\Domain\EditorAssetLibrary.cs') -Raw
$catalogVersion = [regex]::Match($librarySource, 'public const string Version\s*=\s*"([^"]+)"').Groups[1].Value
if (-not $catalogVersion) { throw 'The selected source asset library has no version declaration.' }
$adapterSource = Get-Content -LiteralPath (Join-Path $sourceRoot 'Assets\_Project\Runtime\Networking\GrayboxRoomAdapter.cs') -Raw
$applicationProtocol = [regex]::Match($adapterSource, 'const string ApplicationVersion\s*=\s*"([^"]+)"').Groups[1].Value
if (-not $applicationProtocol) { throw 'The selected source room adapter has no protocol version declaration.' }

foreach ($directory in @($projectRoot, $logRoot, $crashRoot, $temporaryRoot, $upmRoot, $gradleRoot,
        $androidUserRoot, $buildRoot)) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    Assert-WorkspacePath $directory
}
foreach ($root in @('Assets', 'Packages', 'ProjectSettings')) {
    Copy-Item -LiteralPath (Join-Path $sourceRoot $root) -Destination $projectRoot -Recurse
}
$sourcePackageEntries = @(Get-ChildItem -LiteralPath $cachedPicoPackageRoot -Recurse -Force)
if (@($sourcePackageEntries | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -gt 0) {
    throw 'The existing cached SDK package contains a reparse point.'
}
Copy-Item -LiteralPath $cachedPicoPackageRoot -Destination $clonedPicoPackageRoot -Recurse
$cachedPicoPackageHash = Get-TreeHash $clonedPicoPackageRoot
# The historical baseline 4DBB78CAC2DE2AE97845CB03C5A9D370DF40686E0D40D9A9390BCB23FD937557
# was produced by the older runtime's culture-aware Sort-Object ordering and cannot be reproduced on
# Windows PowerShell 5.1. The ordinal tree hash below is deterministic across runtimes and was
# recomputed from the same cached com.unity.xr.picoxr 3.4.0 tree (1463 files, 296 MiB).
$expectedPicoTreeHash = '11718B9B53AB630BAE516365D015A521A74BE5D5F0AE83CDF451CFC35F9513B3'
if ($cachedPicoPackageHash -ne $expectedPicoTreeHash) {
    throw 'The cached SDK tree differs from the recorded immutable PICO 3.4.0 input; no Unity process was started.'
}
$sourceAssetHash = Get-TreeHash (Join-Path $sourceRoot 'Assets')
$cloneAssetHash = Get-TreeHash (Join-Path $projectRoot 'Assets')
if ($sourceAssetHash -ne $cloneAssetHash) { throw 'The clean clone Assets tree does not match the authored main Project.' }
$sourceManifestHash = (Get-FileHash -LiteralPath (Join-Path $sourceRoot 'Packages\manifest.json') -Algorithm SHA256).Hash
$cloneManifestHash = (Get-FileHash -LiteralPath (Join-Path $projectRoot 'Packages\manifest.json') -Algorithm SHA256).Hash
if ($sourceManifestHash -ne $cloneManifestHash) { throw 'The clean clone package manifest does not match the main Project.' }
$clonedManifest = Get-Content -LiteralPath $clonedManifestPath -Raw | ConvertFrom-JsonCompat
if ($clonedManifest.dependencies['com.unity.xr.picoxr'] -ne 'https://github.com/Pico-Developer/PICO-Unity-Integration-SDK.git#e0740bf309b26a0b9adae33c506514569bfe5d38') {
    throw 'The selected project does not pin the PICO SDK commit represented by the verified cache input.'
}
$clonedManifest.dependencies['com.unity.xr.picoxr'] = 'file:Packages/com.unity.xr.picoxr'
[IO.File]::WriteAllText($clonedManifestPath, ($clonedManifest | ConvertTo-Json -Depth 32), [Text.UTF8Encoding]::new($false))
if (Test-Path -LiteralPath $clonedPackageLockPath) { Remove-Item -LiteralPath $clonedPackageLockPath -Force }
$settingsBeforeHash = (Get-FileHash -LiteralPath $projectSettingsPath -Algorithm SHA256).Hash
$mainSettingsHash = (Get-FileHash -LiteralPath $sourceSettingsPath -Algorithm SHA256).Hash
if ($settingsBeforeHash -ne $mainSettingsHash) { throw 'ProjectSettings.asset was not copied byte for byte.' }
$environment = @{
    TEMP = $temporaryRoot
    TMP = $temporaryRoot
    UPM_CACHE_ROOT = $upmRoot
    UPM_NPM_CACHE_PATH = (Join-Path $upmRoot 'npm')
    UPM_CACHE_PATH = (Join-Path $upmRoot 'packages')
    BEE_CACHE_DIRECTORY = (Join-Path $workspaceRoot '.agent_cache\bee')
    GRADLE_USER_HOME = $gradleRoot
    ANDROID_USER_HOME = $androidUserRoot
    ANDROID_EMULATOR_HOME = (Join-Path $androidUserRoot 'avd')
    JIANGNAN_PICO_APK_OUTPUT = $apkPath
    JIANGNAN_ANDROID_VERSION_CODE = [string]$VersionCode
}
$previousEnvironment = @{}
foreach ($name in $environment.Keys) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $environment[$name], 'Process')
}

try {
    $prepareArguments = @(
        '-batchmode', '-nographics', '-quit',
        '-projectPath', $projectRoot,
        '-buildTarget', 'Android',
        '-executeMethod', 'Jiangnan.Editor.BuildAutomation.PreparePicoIntegrationOpenXrCompilation',
        '-logFile', $prepareLog,
        '-crash-report-folder', $crashRoot
    )
    $prepareProcess = Start-Process -FilePath $unityExecutable -ArgumentList $prepareArguments -WorkingDirectory $workspaceRoot -WindowStyle Hidden -PassThru
    if (-not $prepareProcess.WaitForExit($TimeoutMinutes * 60000)) {
        $prepareProcess.Kill($true)
        $prepareProcess.WaitForExit()
        throw "Unity preparation exceeded the $TimeoutMinutes minute limit; inspect $prepareLog."
    }
    $preparationExitCode = $prepareProcess.ExitCode
    if ($preparationExitCode -ne 0) { throw "Unity preparation exited $preparationExitCode; inspect $prepareLog." }
    if (-not (Test-Path -LiteralPath $prepareLog -PathType Leaf)) { throw 'Unity preparation returned success without a log.' }
    $preparationText = Get-Content -LiteralPath $prepareLog -Raw
    $preparationValidation = Get-UnityAndroidLogValidation -Text $preparationText
    Assert-UnityAndroidLogValidation -Validation $preparationValidation -Phase 'PreparePicoIntegrationOpenXrCompilation' -LogPath $prepareLog
    if ($preparationText -notmatch 'JIANGNAN_PICO_OPENXR_PREPARED') { throw 'Unity preparation lacks its explicit marker.' }
    $arguments = @(
        '-batchmode', '-nographics', '-quit',
        '-projectPath', $projectRoot,
        '-buildTarget', 'Android',
        '-executeMethod', 'Jiangnan.Editor.BuildAutomation.BuildAndroidPicoGardenRoom',
        '-logFile', $runLog,
        '-crash-report-folder', $crashRoot
    )
    $process = Start-Process -FilePath $unityExecutable -ArgumentList $arguments -WorkingDirectory $workspaceRoot -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit($TimeoutMinutes * 60000)) {
        if (-not $process.WaitForExit(30000)) { $process.Kill($true); $process.WaitForExit() }
        throw "Unity exceeded the $TimeoutMinutes minute limit; inspect $runLog."
    }
    $unityExitCode = $process.ExitCode
    if ($unityExitCode -ne 0) { throw "Unity exited with code $unityExitCode; inspect $runLog." }
    if (-not (Test-Path -LiteralPath $runLog -PathType Leaf)) { throw 'Unity returned success without a log.' }
    $logText = Get-Content -LiteralPath $runLog -Raw
    $buildValidation = Get-UnityAndroidLogValidation -Text $logText -RequireBuildSuccess
    Assert-UnityAndroidLogValidation -Validation $buildValidation -Phase 'BuildAndroidPicoGardenRoom' -LogPath $runLog
    if (-not (Test-Path -LiteralPath $apkPath -PathType Leaf)) { throw 'Unity reported success but the expected APK is missing.' }
    $archive = [IO.Compression.ZipFile]::OpenRead($apkPath)
    try {
        $bootConfig = $archive.GetEntry('assets/bin/Data/boot.config')
        if ($null -eq $bootConfig) { throw 'The candidate has no Unity boot configuration asset.' }
        $reader = [IO.StreamReader]::new($bootConfig.Open())
        try { $apkBuildGuid = [regex]::Match($reader.ReadToEnd(), '(?im)^build-guid=([0-9a-f]{32})\s*$').Groups[1].Value }
        finally { $reader.Dispose() }
    }
    finally { $archive.Dispose() }
    if (-not $apkBuildGuid) { throw 'The APK has no build GUID in Unity boot configuration.' }
    $unityBuildGuid = [regex]::Match($logText, '(?im)JIANGNAN_PICO_GARDEN_BUILD\s+([0-9a-f]{32})').Groups[1].Value
    if ($unityBuildGuid -and $unityBuildGuid -ne $apkBuildGuid) { throw 'The APK and BuildPipeline GUIDs disagree.' }
}
catch {
    $failure = $_.Exception.ToString()
}
finally {
    foreach ($name in $previousEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
    }
}

$settingsAfterHash = if (Test-Path -LiteralPath $projectSettingsPath -PathType Leaf) {
    (Get-FileHash -LiteralPath $projectSettingsPath -Algorithm SHA256).Hash
} else { $null }
$mainSettingsAfterHash = (Get-FileHash -LiteralPath $sourceSettingsPath -Algorithm SHA256).Hash
$sourceInventoryAfter = @(Get-ProjectInventory $sourceRoot)
$sourceUnchanged = ($sourceInventory | Sort-Object path | ConvertTo-Json -Depth 8 -Compress) -ceq
    ($sourceInventoryAfter | Sort-Object path | ConvertTo-Json -Depth 8 -Compress)
if (-not $sourceUnchanged -and -not $failure) { $failure = 'The selected source project input inventory changed during the isolated build.' }
$apkBytes = if (Test-Path -LiteralPath $apkPath -PathType Leaf) { (Get-Item -LiteralPath $apkPath).Length } else { $null }
$apkHash = if (Test-Path -LiteralPath $apkPath -PathType Leaf) { (Get-FileHash -LiteralPath $apkPath -Algorithm SHA256).Hash } else { $null }
$report = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = if ($failure) { 'UNITY_ANDROID_VR_BUILD_FAILED' } else { 'ANDROID_PICO_GARDEN_BUILD_PASSED_NOT_DEVICE_TESTED' }
    purpose = 'ARM64 PICO Unity room scene build candidate; not XR runtime/device acceptance.'
    project = (Get-RelativePathCompat $workspaceRoot $projectRoot)
    sourceProject = (Get-RelativePathCompat $workspaceRoot $sourceRoot)
    sourceInventory = $sourceInventory
    sourceProjectUnchanged = $sourceUnchanged
    sourceAssetsSha256 = $sourceAssetHash
    cloneAssetsSha256 = $cloneAssetHash
    packageManifestSha256 = $sourceManifestHash
    mainDeclaredPicoPackage = 'com.unity.xr.picoxr git#e0740bf309b26a0b9adae33c506514569bfe5d38'
    picoPackageAcquisition = 'Reused an already imported matching package from an earlier successful Unity package resolution. The isolated build clone references file:Packages/com.unity.xr.picoxr to avoid re-fetching the same 307 MB SDK repository after a recorded TLS truncation. Main Project/Packages manifest and lock are unchanged.'
    cachedPicoPackageSource = (Get-RelativePathCompat $workspaceRoot $cachedPicoPackageRoot)
    cachedPicoPackageSha256 = $cachedPicoPackageHash
    clonePackageReference = 'file:Packages/com.unity.xr.picoxr'
    sourcePackageLockSha256 = (Get-FileHash -LiteralPath (Join-Path $sourceRoot 'Packages\packages-lock.json') -Algorithm SHA256).Hash
    cloneRegeneratedPackageLock = Test-Path -LiteralPath $clonedPackageLockPath
    unityVersion = '2022.3.34f1c1'
    package = 'com.unity.xr.picoxr@3.4.0 e0740bf309b26a0b9adae33c506514569bfe5d38'
    unityOpenXr = '1.14.1'
    xrManagement = '4.4.0'
    buildMethod = 'Jiangnan.Editor.BuildAutomation.BuildAndroidPicoGardenRoom'
    preparationMethod = 'Jiangnan.Editor.BuildAutomation.PreparePicoIntegrationOpenXrCompilation'
    preparationLog = (Get-RelativePathCompat $workspaceRoot $prepareLog)
    preparationLogSha256 = if (Test-Path -LiteralPath $prepareLog) { Get-SharedFileSha256 $prepareLog } else { $null }
    preparationExitCode = $preparationExitCode
    xrSettingsPreparation = 'Run the exported authored preparation method in the isolated clone, then relaunch Unity for SDK feature compilation. No excluded settings are copied from the main project.'
    buildLog = (Get-RelativePathCompat $workspaceRoot $runLog)
    buildLogSha256 = if (Test-Path -LiteralPath $runLog) { Get-SharedFileSha256 $runLog } else { $null }
    logValidatorSha256 = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'AndroidBuildLogValidation.ps1') -Algorithm SHA256).Hash
    preparationLogValidation = if (Test-Path -LiteralPath $prepareLog) { Get-UnityAndroidLogValidation -Text ([IO.File]::ReadAllText($prepareLog)) } else { $null }
    buildLogValidation = if (Test-Path -LiteralPath $runLog) { Get-UnityAndroidLogValidation -Text ([IO.File]::ReadAllText($runLog)) -RequireBuildSuccess } else { $null }
    unityExitCode = $unityExitCode
    compilerErrors = if (Test-Path -LiteralPath $runLog) { [regex]::Matches((Get-Content -LiteralPath $runLog -Raw), '(?im)^.*\berror CS\d+\s*:.*$').Count } else { $null }
    buildPipelineSuccess = if (Test-Path -LiteralPath $runLog) { (Get-Content -LiteralPath $runLog -Raw) -match 'Build Finished, Result:\s*Success\.' } else { $false }
    projectSettingsBeforeSha256 = $settingsBeforeHash
    projectSettingsAfterSha256 = $settingsAfterHash
    mainProjectSettingsBeforeAndAfterMatch = ($mainSettingsHash -eq $mainSettingsAfterHash)
    apk = if (Test-Path -LiteralPath $apkPath) { (Get-RelativePathCompat $workspaceRoot $apkPath) } else { $null }
    apkBytes = $apkBytes
    apkSha256 = $apkHash
    buildGuid = $apkBuildGuid
    requiredPackage = 'com.jiangnan.zhichijiangnan'
    packageId = 'com.jiangnan.zhichijiangnan'
    architecture = 'arm64-v8a'
    versionCode = $VersionCode
    applicationProtocolVersion = $applicationProtocol
    assetCatalogVersion = $catalogVersion
    physicalPico4 = 'NOT_EXECUTED_BY_BUILD_WRAPPER_SEE_SEPARATE_DEVICE_REPORT'
    emulatorRun = 'NOT_RUN'
    performance = 'NOT_EXECUTED'
    externalWriteAudit = 'No full external metadata audit; process-controlled temp/cache/logs target D:\VR_PICO. No global environment or OS setting was changed by this wrapper.'
    failure = $failure
}
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
if ($failure) { throw "PICO garden Android build failed; see $reportPath. $failure" }
Write-Output "PICO garden candidate built: $apkPath"
Write-Output "SHA-256: $apkHash"
Write-Output "Report: $reportPath"
