[CmdletBinding()]
param(
    [string]$ApkPath = 'D:\VR_PICO\Builds\PICO\Emulator\Jiangnan-Emulator-X86_64.apk',
    [ValidateRange(5, 120)][int]$ObserveSeconds = 12,
    [switch]$OpenXrProbe,
    [switch]$PicoIntegrationProbe,
    [switch]$PicoGardenRoomCandidate,
    [Alias('BuildManifest')][string]$ExplicitBuildManifestPath,
    [switch]$PrelaunchControllerRight,
    [switch]$ControlledColdStart,
    [switch]$CaptureGardenGuestScreenshot,
    [switch]$ProbeGardenGuestTap,
    [switch]$GuestTapPreviewOnly,
    [string]$GuestTapPlanPath,
    [ValidateRange(0.0, 1.0)][double]$GuestTapX,
    [ValidateRange(0.0, 1.0)][double]$GuestTapY,
    [ValidateRange(1024, 65535)][int]$GardenRoomLoopbackPort,
    [ValidateRange(1, 2147483647)][int]$GardenRoomHostProcessId,
    [ValidateRange(1, 120)][int]$GardenRoomTapApprovalSeconds = 60,
    [ValidateRange(0, 120)][int]$GardenRoomObserveSeconds = 0
)

$ErrorActionPreference = 'Stop'
if ($PicoIntegrationProbe) { $OpenXrProbe = $true }
if ($PicoGardenRoomCandidate) { $OpenXrProbe = $true; $PrelaunchControllerRight = $true }
if ($ControlledColdStart -and (-not $OpenXrProbe -or -not $PrelaunchControllerRight -or $ObserveSeconds -lt 15 -or $ObserveSeconds -gt 45)) {
    throw 'Controlled cold start requires the OpenXR controller-right diagnostic and a launch observation budget of 15–45 seconds.'
}
$hasTapPlan = $PSBoundParameters.ContainsKey('GuestTapPlanPath') -and -not [string]::IsNullOrWhiteSpace($GuestTapPlanPath)
$hasTapX = $PSBoundParameters.ContainsKey('GuestTapX')
$hasTapY = $PSBoundParameters.ContainsKey('GuestTapY')
if ($ProbeGardenGuestTap) {
    $invalidTapInput = if ($GuestTapPreviewOnly) {
        $hasTapPlan -or $hasTapX -or $hasTapY
    } elseif ($hasTapPlan) {
        $hasTapX -or $hasTapY
    } else {
        -not $hasTapX -or -not $hasTapY
    }
    if (-not $PicoGardenRoomCandidate -or -not $ControlledColdStart -or $ObserveSeconds -lt 30 -or $invalidTapInput) {
        throw 'Garden Guest tap probing requires -PicoGardenRoomCandidate -ControlledColdStart -ObserveSeconds 30..45 and exactly one of a tap plan or explicit GuestTapX/GuestTapY coordinates. Preview-only takes no tap coordinates or plan.'
    }
}
elseif ($hasTapPlan -or $hasTapX -or $hasTapY) {
    throw 'GuestTapPlanPath/GuestTapX/GuestTapY are accepted only with -ProbeGardenGuestTap.'
}
if ($GuestTapPreviewOnly -and -not $ProbeGardenGuestTap) { throw 'GuestTapPreviewOnly requires -ProbeGardenGuestTap.' }
$useGardenRoomLoopback = $PSBoundParameters.ContainsKey('GardenRoomLoopbackPort')
$hasGardenRoomHostProcessId = $PSBoundParameters.ContainsKey('GardenRoomHostProcessId')
if (($useGardenRoomLoopback -or $hasGardenRoomHostProcessId) -and
    (-not $useGardenRoomLoopback -or -not $hasGardenRoomHostProcessId -or -not $ProbeGardenGuestTap -or -not $hasTapPlan -or $GuestTapPreviewOnly)) {
    throw 'Garden Room loopback requires both -GardenRoomLoopbackPort and -GardenRoomHostProcessId with a non-preview Garden Guest tap plan.'
}
if ($GardenRoomObserveSeconds -gt 0 -and -not $useGardenRoomLoopback) {
    throw 'GardenRoomObserveSeconds requires an explicit Garden Room loopback run.'
}
if ($PSBoundParameters.ContainsKey('GardenRoomTapApprovalSeconds') -and -not $useGardenRoomLoopback) {
    throw 'GardenRoomTapApprovalSeconds requires an explicit Garden Room loopback run.'
}
if ($CaptureGardenGuestScreenshot -and (-not $PicoGardenRoomCandidate -or -not $ControlledColdStart)) {
    throw 'Garden Guest screenshots require -PicoGardenRoomCandidate -ControlledColdStart.'
}
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$rootPrefix = $workspaceRoot.TrimEnd('\') + '\'
$resolvedGuestTapPlanPath = $null
$guestTapPlan = $null
if ($GuestTapPlanPath) {
    $resolvedGuestTapPlanPath = [IO.Path]::GetFullPath($GuestTapPlanPath)
    if (-not $resolvedGuestTapPlanPath.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Guest tap plan must be stored under D:\VR_PICO: $resolvedGuestTapPlanPath"
    }
    $currentPath = $resolvedGuestTapPlanPath
    while ($currentPath) {
        if (Test-Path -LiteralPath $currentPath) {
            if ((Get-Item -LiteralPath $currentPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked tap plan path: $currentPath" }
        }
        if ($currentPath -eq $workspaceRoot) { break }
        $currentPath = [IO.Path]::GetDirectoryName($currentPath)
    }
    if (-not (Test-Path -LiteralPath $resolvedGuestTapPlanPath -PathType Leaf)) { throw "Guest tap plan does not exist: $resolvedGuestTapPlanPath" }
    $guestTapPlan = Get-Content -LiteralPath $resolvedGuestTapPlanPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($guestTapPlan.schemaVersion -ne 1 -or [string]::IsNullOrWhiteSpace([string]$guestTapPlan.planId) -or
        $guestTapPlan.planId -notmatch '^[A-Za-z0-9_.-]{1,80}$' -or $guestTapPlan.evidenceScope -ne 'SOFTWARE_EMULATOR_ONLY' -or
        $null -eq $guestTapPlan.steps -or $guestTapPlan.steps.Count -lt 1 -or $guestTapPlan.steps.Count -gt 30) {
        throw 'Tap plan must declare schemaVersion 1, planId, SOFTWARE_EMULATOR_ONLY scope and 1..30 ordered steps.'
    }
    $stepIds = @{}
    foreach ($step in $guestTapPlan.steps) {
        $unexpected = @($step.PSObject.Properties.Name | Where-Object { $_ -notin @('stepId', 'x', 'y', 'holdMs', 'targetHint') })
        if ($unexpected.Count -gt 0) { throw "Tap plan step contains unsupported fields: $($unexpected -join ', ')" }
        if ([string]::IsNullOrWhiteSpace([string]$step.stepId) -or $step.stepId -notmatch '^[A-Za-z0-9_-]{1,48}$' -or $stepIds.ContainsKey($step.stepId)) {
            throw 'Every tap plan step requires a unique 1..48 character ASCII stepId.'
        }
        $stepIds[$step.stepId] = $true
        if ($null -eq $step.x -or $null -eq $step.y -or $null -eq $step.holdMs -or
            $step.x -is [bool] -or $step.x -is [string] -or $step.y -is [bool] -or $step.y -is [string] -or $step.holdMs -is [bool] -or $step.holdMs -is [string] -or
            [double]::IsNaN([double]$step.x) -or [double]::IsInfinity([double]$step.x) -or [double]::IsNaN([double]$step.y) -or [double]::IsInfinity([double]$step.y) -or
            [double]$step.x -lt 0 -or [double]$step.x -gt 1 -or [double]$step.y -lt 0 -or [double]$step.y -gt 1 -or
            [double]$step.holdMs -lt 60 -or [double]$step.holdMs -gt 2000 -or [Math]::Truncate([double]$step.holdMs) -ne [double]$step.holdMs) {
            throw "Tap plan step '$($step.stepId)' has invalid x/y or non-integer holdMs."
        }
    }
}
$emulatorRoot = Join-Path $workspaceRoot 'swan_rls_spaceos_K_pico_emulator_win64_20261130'
$packagePrefix = $emulatorRoot.TrimEnd('\') + '\'
$launcher = Join-Path $workspaceRoot 'Tools\Start-PicoEmulator.bat'
$launcherTempPath = Join-Path $workspaceRoot '.agent_tmp\pico-emulator\temp'
$emulatorExecutable = Join-Path $emulatorRoot 'emulator.exe'
$adbExecutable = Join-Path $emulatorRoot 'system-images\platform-tools\adb.exe'
$androidUserHome = Join-Path $emulatorRoot 'picoAvdConfig'
$avdHome = Join-Path $androidUserHome 'avd'
$packageId = if ($PicoGardenRoomCandidate) { 'com.jiangnan.zhichijiangnan' } elseif ($PicoIntegrationProbe) { 'com.jiangnan.picointegrationprobe' } elseif ($OpenXrProbe) { 'com.jiangnan.openxrprobe' } else { 'com.jiangnan.emulatorsmoke' }
$expectedComponent = $packageId + '/com.unity3d.player.UnityPlayerActivity'
$buildManifestPath = if ($ExplicitBuildManifestPath) {
    [IO.Path]::GetFullPath($ExplicitBuildManifestPath)
}
elseif ($PicoIntegrationProbe) {
    Join-Path $workspaceRoot 'Documents\TestEvidence\PicoIntegrationOpenXrBuild.json'
}
elseif ($OpenXrProbe) {
    Join-Path $workspaceRoot 'Documents\TestEvidence\PicoEmulatorOpenXrBuild.json'
}
else {
    Join-Path $workspaceRoot 'Documents\TestEvidence\PicoEmulatorAndroidBuild.json'
}
$sourcePaths = if ($PicoGardenRoomCandidate) {
    @(
        (Join-Path $workspaceRoot 'Project\Assets\_Project\Runtime\XR\PicoGardenRoomView.cs'),
        (Join-Path $workspaceRoot 'Project\Assets\_Project\Runtime\XR\XrHeadPoseDriver.cs'),
        (Join-Path $workspaceRoot 'Project\Assets\_Project\Runtime\Networking\GrayboxRoomAdapter.cs'),
        (Join-Path $workspaceRoot 'Project\Assets\_Project\Runtime\Networking\RegisteredAssetPresentation.cs'),
        (Join-Path $workspaceRoot 'Project\Assets\_Project\Runtime\Persistence\UnityWorkStore.cs')
    )
}
elseif ($OpenXrProbe) {
    @(
        (Join-Path $workspaceRoot 'Project\Assets\_Project\Runtime\XR\XrRuntimeProbe.cs'),
        (Join-Path $workspaceRoot 'Project\Assets\_Project\Runtime\XR\XrHeadPoseDriver.cs')
    )
}
else {
    @((Join-Path $workspaceRoot 'Project\Assets\_Project\Runtime\GrayboxBootstrap.cs'))
}
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$runTemporaryRoot = Join-Path $workspaceRoot ('.agent_tmp\pico-emulator-apk\' + $runId)
$temporaryDirectory = Join-Path $runTemporaryRoot 'temp'
$logRoot = Join-Path $workspaceRoot 'Logs\PicoEmulator'
$reportRoot = if ($PicoGardenRoomCandidate) {
    Join-Path $workspaceRoot 'Documents\TestEvidence\PicoGardenRoomEmulator'
}
elseif ($PicoIntegrationProbe) {
    Join-Path $workspaceRoot 'Documents\TestEvidence\PicoIntegrationOpenXr'
}
elseif ($OpenXrProbe) {
    Join-Path $workspaceRoot 'Documents\TestEvidence\PicoEmulatorOpenXr'
}
else {
    Join-Path $workspaceRoot 'Documents\TestEvidence\PicoEmulatorApk'
}
$reportPath = Join-Path $reportRoot ("Run-$runId.json")
$consoleLogPath = Join-Path $logRoot ("ApkEmulator-$runId.log")
$adbLogPath = Join-Path $logRoot ("ApkADB-$runId.log")
$logcatPath = Join-Path $logRoot ("ApkLogcat-$runId.log")
$systemLogcatPath = Join-Path $logRoot ("SystemLogcat-$runId.log")
$packageDumpPath = Join-Path $logRoot ("ApkPackage-$runId.txt")
$activityDumpPath = Join-Path $logRoot ("ApkActivity-$runId.txt")
$emulatorSerial = $null
$shellProcess = $null
$emulatorProcess = $null
$baselineProcessIds = @()
$adbCommands = [Collections.Generic.List[object]]::new()
$testServerRequests = [Collections.Generic.List[object]]::new()
$firstAppPid = $null
$pidLogCaptureAttempted = $false
$systemLogCaptureAttempted = $false
$ownedSerialVerified = $false
$launchDeadline = $null
$appStopAttempted = $false
$appLaunched = $false
$apkFullPath = [IO.Path]::GetFullPath($ApkPath)
$report = [ordered]@{
    runId = $runId
    kind = if ($PicoGardenRoomCandidate) {
        'PICO Garden Room ARM64 app install/activity/Guest process smoke on software emulator; no interaction acceptance or physical PICO 4 claim.'
    }
    elseif ($OpenXrProbe) {
        'PICO Emulator ARM64-translated Unity OpenXR guest smoke; not PICO 4 compatibility or physical tracking acceptance.'
    }
    else {
        'PICO Emulator x86_64 APK install and Android software startup smoke; non-XR, not physical PICO 4 validation.'
    }
    status = 'NOT_STARTED'
    packageId = $packageId
    expectedArchitecture = if ($OpenXrProbe) { 'arm64-v8a (Android native bridge over x86_64 emulator)' } else { 'x86_64' }
    expectedComponent = $expectedComponent
    apkPath = $null
    apkSha256 = $null
    apkBytes = $null
    buildManifest = [IO.Path]::GetRelativePath($workspaceRoot, $buildManifestPath)
    buildManifestSha256 = $null
    buildManifestMatchesApk = $false
    bootstrapSourceSha256 = $null
    bootstrapDataBoundary = if ($PicoGardenRoomCandidate) { 'UnityWorkStore is configured for Android Application.persistentDataPath/Works; no save action is invoked during startup smoke.' } else { 'GrayboxBootstrap has no file/prefs storage on normal startup; --graybox-smoke is not passed because its GrayboxSmokeTest output root is Windows-only.' }
    testBoundary = if ($useGardenRoomLoopback) {
        'Controlled software-emulator startup, opt-in ADB reverse to the supplied Windows room-host process and per-step screenshot approval before Host tap dispatch. Neither approval, a reverse mapping nor Host completed proves a Guest click, room traffic, LAN behavior, physical PICO 4 or performance.'
    }
    elseif ($ControlledColdStart) {
        'Request no snapshot load/save and qualify Guest boot independently. One Host controller_right change and one MAIN/LAUNCHER app launch after stable Host mode and primary Guest focus. PID/system logs are separate. No synthetic input, physical PICO 4, LAN or performance claim.'
    }
    elseif ($PicoGardenRoomCandidate) {
        'One documented Host controller_right mode change and one ARM64 garden-app launch. Collect native startup, exact-build scene callbacks and bounded XR samples if present. No synthetic input, physical PICO 4, LAN or performance claim.'
    }
    elseif ($PrelaunchControllerRight) {
        'One documented Host controller_right mode change, one Android activity launch, then Guest PID/activity/PID-only XR telemetry. No pointer/hand/gaze injection, no Monkey fallback, no physical PICO 4, LAN or performance claim.'
    }
    elseif ($OpenXrProbe) {
        'ARM64 APK translation/install and in-app XR subsystem/device telemetry only. No visible GUI, synthetic input injection, physical PICO 4, LAN or performance claim.'
    }
    else {
        'Installation, Android activity/process/Unity startup evidence only; no visible GUI, input, XR, stereoscopic display, tracking, PICO 4, LAN or performance claim.'
    }
    visibleGui = 'NOT_EXECUTED'
    actualInput = 'NOT_EXECUTED'
    performance = 'NOT_EXECUTED'
    physicalPico4 = 'NOT_EXECUTED_NO_DEVICE'
    emulatorSerial = $null
    systemProperties = [ordered]@{}
    packageAlreadyInstalled = $false
    appPid = $null
    activityComponent = $null
    observationSeconds = $ObserveSeconds
    controlledColdStart = [bool]$ControlledColdStart
    guestBootSamples = @()
    guestBootAssessment = $null
    hostExternalWriteBoundary = 'Controllable output paths are under D:\VR_PICO. Prior vendor QEMU startup advertised gRPC under C:\Users\<USER>\AppData\Local\Temp\avd\pico_running despite TEMP/TMP overrides. No documented PICO-specific redirect was established; no external cleanup is attempted.'
    launchAttempts = 0
    coldStartQualification = if ($ControlledColdStart) { 'NOT_EXECUTED' } else { 'NOT_REQUESTED' }
    installSucceeded = $false
    launchSucceeded = $false
    launchWarning = $null
    launcherFallback = $null
    prelaunchControllerRight = [bool]$PrelaunchControllerRight
    testServerRequests = @()
    prelaunchControllerDiagnostic = $null
    gardenRoomLoopback = if ($useGardenRoomLoopback) {
        [ordered]@{
            guestEndpoint = 'tcp:47777'
            hostEndpoint = 'tcp:' + $GardenRoomLoopbackPort
            hostProcessBeforeEmulator = $null
            hostProcessAtCreate = $null
            adbServerIdentity = $null
            createAttempted = $false
            createdByRun = $false
            mappingVerified = $false
            cleanup = 'NOT_NEEDED'
            tapApprovalSeconds = $GardenRoomTapApprovalSeconds
            manualObservation = $null
        }
    } else { $null }
    guestTapProbe = if ($ProbeGardenGuestTap) {
        [ordered]@{
            status = 'NOT_STARTED'
            source = 'controller'
            hand = 'right'
            previewOnly = [bool]$GuestTapPreviewOnly
            planId = if ($guestTapPlan) { $guestTapPlan.planId } else { 'single-explicit-tap' }
            planPath = if ($resolvedGuestTapPlanPath) { [IO.Path]::GetRelativePath($workspaceRoot, $resolvedGuestTapPlanPath).Replace('\', '/') } else { $null }
            planSha256 = if ($resolvedGuestTapPlanPath) { (Get-FileHash -LiteralPath $resolvedGuestTapPlanPath -Algorithm SHA256).Hash } else { $null }
            coordinatesNormalized = if ($guestTapPlan) { $null } else { [ordered]@{ x = $GuestTapX; y = $GuestTapY } }
            beforeScreenshot = $null
            tapAccepted = $false
            actionId = $null
            actionState = $null
            actionHistory = @()
            afterScreenshot = $null
            steps = @()
            guestAcknowledged = $false
            guestResultAvailable = $false
            guestOutcome = 'UNKNOWN_UNVERIFIED_BY_GUEST; input_result_v1 is unsupported.'
        }
    } else { $null }
    guestScreenshots = @()
    processRemainedAlive = $false
    resumedActivityObserved = $false
    unityStartupLogObserved = $false
    unityEngineLogObserved = $false
    appNativeStartupObserved = $false
    unityStartupEvidenceKind = 'NOT_OBSERVED'
    nativeMapStatus = 'NOT_REQUESTED_ANDROID_PROCFS_ACCESS_RESTRICTED'
    unityNativeLibrariesObserved = $false
    xrProbeMarkerCount = 0
    gardenSceneCallbacks = @()
    xrProbeParseErrors = @()
    xrRuntimeObservations = @()
    xrDisplayObservedRunning = $false
    xrInputObservedRunning = $false
    xrHeadTrackingObserved = $false
    xrControllerTrackingObserved = $false
    packageCrashLogObserved = $false
    forceStopSucceeded = $false
    packageRetainedInAvd = $true
    emulatorExited = $false
    launcherExited = $false
    cleanupVerified = $false
    cleanupComplete = $false
    registryModifiedByScript = $false
    globalEnvironmentModifiedByScript = $false
    externalKeyContentsReadByScript = $false
    adbCommands = @()
    consoleLog = [IO.Path]::GetRelativePath($workspaceRoot, $consoleLogPath)
    adbLog = [IO.Path]::GetRelativePath($workspaceRoot, $adbLogPath)
    logcat = $null
    logcatScope = 'Selected application PID only, including retained startup/teardown lines after force-stop on controlled runs. System diagnostics are separate and cannot prove application XR success.'
    systemLogcat = $null
    packageDump = [IO.Path]::GetRelativePath($workspaceRoot, $packageDumpPath)
    activityDump = [IO.Path]::GetRelativePath($workspaceRoot, $activityDumpPath)
    temporaryDirectoryRemoved = $false
    cleanupErrors = @()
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
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing a reparse point in a smoke input/output path: $current"
            }
        }
        if ($current -eq $workspaceRoot) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function Assert-ApkBuildManifest {
    param(
        [Parameter(Mandatory = $true)]$Manifest,
        [Parameter(Mandatory = $true)][string]$ExpectedPackageId,
        [Parameter(Mandatory = $true)][string]$ExpectedArchitecture,
        [Parameter(Mandatory = $true)][string]$ApkFullPath,
        [Parameter(Mandatory = $true)][string]$ApkHash,
        [ValidateSet('Software', 'OpenXr', 'Integration', 'Garden')][string]$Kind
    )
    $acceptedStatuses = switch ($Kind) {
        'Software' { @('BUILD_PASSED_NOT_DEVICE_TESTED') }
        'OpenXr' { @('OPENXR_ARM64_CANDIDATE_BUILT_NOT_DEVICE_TESTED') }
        'Integration' { @('CLEAN_BUILD_PASSED_NOT_DEVICE_TESTED', 'CANDIDATE_BUILD_PASSED_NOT_DEVICE_TESTED') }
        'Garden' { @('ANDROID_PICO_GARDEN_BUILD_PASSED_NOT_DEVICE_TESTED') }
    }
    if ([string]$Manifest.status -notin $acceptedStatuses -or $Manifest.failure) {
        throw 'The APK build manifest does not describe an accepted successful build.'
    }
    $manifestPackageId = if ($Manifest.packageId) { [string]$Manifest.packageId } else { [string]$Manifest.requiredPackage }
    $legacyIntegrationManifest = $Kind -eq 'Integration' -and
        $Manifest.status -eq 'CLEAN_BUILD_PASSED_NOT_DEVICE_TESTED' -and
        $Manifest.package -eq 'com.unity.xr.picoxr' -and
        [string]::IsNullOrWhiteSpace([string]$Manifest.architecture)
    if ([string]::IsNullOrWhiteSpace($manifestPackageId) -and $legacyIntegrationManifest) {
        $manifestPackageId = 'com.jiangnan.picointegrationprobe'
    }
    if ($manifestPackageId -ne $ExpectedPackageId -or
        (-not $legacyIntegrationManifest -and [string]$Manifest.architecture -ne $ExpectedArchitecture) -or
        [string]$Manifest.apkSha256 -notmatch '^[A-Fa-f0-9]{64}$' -or $Manifest.apkSha256 -ne $ApkHash) {
        throw 'The build manifest package, architecture or SHA-256 does not match the selected APK.'
    }
    if ($Kind -eq 'Garden') {
        $pair = [string]$Manifest.applicationProtocolVersion + '/' + [string]$Manifest.assetCatalogVersion
        if ($pair -notin @('m4-editor-2/asset-library-2', 'm5-editor-3/asset-library-3', 'm6-visit-1/asset-library-3', 'm6-visit-1/asset-library-4') -or [int]$Manifest.versionCode -lt 1) {
            throw 'The PICO garden manifest protocol, asset catalog or Android version metadata is inconsistent.'
        }
        if ($pair -ne 'm4-editor-2/asset-library-2' -and [string]$Manifest.buildGuid -notmatch '^[0-9a-fA-F]{32}$') {
            throw 'The current PICO garden manifest lacks the exact APK build GUID for Guest evidence.'
        }
    }
    $relativePath = if ($Manifest.apkPath) { [string]$Manifest.apkPath } else { [string]$Manifest.apk }
    if ([string]::IsNullOrWhiteSpace($relativePath)) { throw 'The build manifest has no APK path.' }
    $manifestApkPath = [IO.Path]::GetFullPath((Join-Path $workspaceRoot $relativePath))
    Assert-WorkspacePath $manifestApkPath
    if (-not $manifestApkPath.Equals($ApkFullPath, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The build manifest references a different APK path.'
    }
}

function Get-GardenStartupEvidence {
    param([Parameter(Mandatory = $true)][AllowEmptyString()][string]$LogText, [Parameter(Mandatory = $true)][bool]$ResumedActivity)
    $engineLines = @([regex]::Matches($LogText,
        '(?im)^.*(?:JIANGNAN_XR_CHUNK|(?:I|D|W|E)\s+Unity\s*:.*(?:Unity|Initialize|GfxDevice|graphics|Renderer|Vulkan|OpenGL|IL2CPP|Built from|Company Name|Product Name|Version)).*$') |
        ForEach-Object Value)
    $activityLines = @([regex]::Matches($LogText,
        '(?im)^.*(?:IL2CPP\s*:\s*JNI_OnLoad|on(?:Create|Resume)\s+com\.unity3d\.player\.UnityPlayerActivity).*$') |
        ForEach-Object Value)
    $il2cppLoaded = @($activityLines | Where-Object { $_ -match 'IL2CPP\s*:\s*JNI_OnLoad' }).Count -gt 0
    $activityAndIl2cppObserved = $ResumedActivity -and $il2cppLoaded
    return [ordered]@{
        unityEngineLogObserved = $engineLines.Count -gt 0
        appNativeStartupObserved = $activityAndIl2cppObserved
        unityStartupObserved = $engineLines.Count -gt 0 -or $activityAndIl2cppObserved
        unityEngineLogLines = $engineLines
        activityAndIl2cppLines = $activityLines
        evidenceKind = if ($engineLines.Count -gt 0) { 'UNITY_ENGINE_LOG_TAG' } elseif ($activityAndIl2cppObserved) {
            'RESUMED_UNITYPLAYER_ACTIVITY_AND_IL2CPP_JNI_ONLOAD'
        } else { 'NOT_OBSERVED' }
    }
}

function Get-GardenSceneCallbacks {
    param([AllowEmptyString()][string]$LogText, [AllowEmptyString()][string]$ExpectedBuildGuid)
    if ($ExpectedBuildGuid -notmatch '^[0-9a-fA-F]{32}$') { return }
    foreach ($match in [regex]::Matches($LogText, '(?m)JIANGNAN_GARDEN_CALLBACK\s+(?<stage>scene_awake|scene_start|(?:mono|stereo)_camera_render_callback)\s+build=(?<guid>[0-9a-fA-F]{32})\s+scene=M4-PicoGardenRoom\s+focused=(?<focused>True|False)\s*$')) {
        if ($match.Groups['guid'].Value -ieq $ExpectedBuildGuid) {
            [ordered]@{ stage = $match.Groups['stage'].Value; focused = $match.Groups['focused'].Value -eq 'True'; buildGuid = $match.Groups['guid'].Value }
        }
    }
}

function Get-PackageProcesses {
    return @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
        $_.ExecutablePath -and [IO.Path]::GetFullPath($_.ExecutablePath).StartsWith($packagePrefix, [StringComparison]::OrdinalIgnoreCase)
    } | ForEach-Object {
        [ordered]@{
            processId = [int]$_.ProcessId
            parentProcessId = [int]$_.ParentProcessId
            name = $_.Name
            executablePath = $_.ExecutablePath
            commandLine = $_.CommandLine
        }
    })
}

function Get-DefaultAdbKeyMetadata {
    $defaultAndroidDirectory = Join-Path $env:USERPROFILE '.android'
    $keyPaths = @((Join-Path $defaultAndroidDirectory 'adbkey'), (Join-Path $defaultAndroidDirectory 'adbkey.pub'))
    return @($keyPaths | ForEach-Object {
        if (Test-Path -LiteralPath $_ -PathType Leaf) {
            $entry = Get-Item -LiteralPath $_
            [ordered]@{ path = $_; exists = $true; bytes = $entry.Length; lastWriteUtc = $entry.LastWriteTimeUtc.ToString('o') }
        }
        else { [ordered]@{ path = $_; exists = $false; bytes = $null; lastWriteUtc = $null } }
    })
}

function Invoke-EmulatorAdb {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [ValidateRange(1, 180)][int]$TimeoutSeconds = 60
    )

    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $adbExecutable
    $startInfo.WorkingDirectory = $emulatorRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $startInfo.ArgumentList.Add($argument) }
    $startInfo.Environment['TEMP'] = $temporaryDirectory
    $startInfo.Environment['TMP'] = $temporaryDirectory
    $startInfo.Environment['USERPROFILE'] = $androidUserHome
    $startInfo.Environment['HOME'] = $androidUserHome
    $startInfo.Environment['ANDROID_HOME'] = $emulatorRoot
    $startInfo.Environment['ANDROID_SDK_ROOT'] = $emulatorRoot
    $startInfo.Environment['ANDROID_SDK_HOME'] = $androidUserHome
    $startInfo.Environment['ANDROID_USER_HOME'] = $androidUserHome
    $startInfo.Environment['ANDROID_AVD_HOME'] = $avdHome
    $startInfo.Environment['ANDROID_EMULATOR_HOME'] = $androidUserHome
    $startInfo.Environment['ANDROID_ADB_SERVER_PORT'] = '5038'
    $startInfo.Environment['ANDROID_ADB_LOG_PATH'] = $adbLogPath
    $startInfo.Environment.Remove('ADB_SERVER_SOCKET') | Out-Null

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $startedUtc = [DateTime]::UtcNow.ToString('o')
    try {
        [void]$process.Start()
        $outputTask = $process.StandardOutput.ReadToEndAsync()
        $errorTask = $process.StandardError.ReadToEndAsync()
        $timedOut = -not $process.WaitForExit($TimeoutSeconds * 1000)
        if ($timedOut) {
            $process.Kill($true)
            [void]$process.WaitForExit(5000)
        }
        if (-not $outputTask.Wait(5000) -or -not $errorTask.Wait(5000)) {
            throw 'An ADB output pipe remained open after its client process ended.'
        }

        $result = [ordered]@{
            startedUtc = $startedUtc
            endedUtc = [DateTime]::UtcNow.ToString('o')
            arguments = @($Arguments)
            exitCode = if ($process.HasExited) { $process.ExitCode } else { $null }
            timeoutSeconds = $TimeoutSeconds
            timedOut = $timedOut
            standardOutput = $outputTask.GetAwaiter().GetResult()
            standardError = $errorTask.GetAwaiter().GetResult()
        }
        $adbCommands.Add($result)
        if ($timedOut) { throw "An emulator ADB command exceeded $TimeoutSeconds seconds." }
        return $result
    }
    finally { $process.Dispose() }
}

function Require-AdbSuccess {
    param([Parameter(Mandatory = $true)]$Result, [Parameter(Mandatory = $true)][string]$Operation)
    if ($Result.exitCode -ne 0) {
        throw ($Operation + ' failed: ' + $Result.standardError.Trim() + ' ' + $Result.standardOutput.Trim())
    }
}

function Save-GardenGuestScreenshot {
    param([Parameter(Mandatory = $true)][ValidatePattern('^(before|after)(-[A-Za-z0-9_-]{1,48})?$')][string]$Stage)
    $screenshotPath = Join-Path $reportRoot ("GuestTap-$runId-$Stage.png")
    $null = Assert-WorkspacePath $screenshotPath
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $adbExecutable
    $startInfo.WorkingDirectory = $emulatorRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $arguments = @('-P', '5038', '-s', $emulatorSerial, 'exec-out', 'screencap', '-p')
    foreach ($argument in $arguments) { $startInfo.ArgumentList.Add($argument) }
    foreach ($name in @('TEMP', 'TMP')) { $startInfo.Environment[$name] = $temporaryDirectory }
    foreach ($name in @('USERPROFILE', 'HOME', 'ANDROID_SDK_HOME', 'ANDROID_USER_HOME', 'ANDROID_EMULATOR_HOME')) { $startInfo.Environment[$name] = $androidUserHome }
    $startInfo.Environment['ANDROID_HOME'] = $emulatorRoot
    $startInfo.Environment['ANDROID_SDK_ROOT'] = $emulatorRoot
    $startInfo.Environment['ANDROID_AVD_HOME'] = $avdHome
    $startInfo.Environment['ANDROID_ADB_SERVER_PORT'] = '5038'
    $startInfo.Environment['ANDROID_ADB_LOG_PATH'] = $adbLogPath
    $startInfo.Environment.Remove('ADB_SERVER_SOCKET') | Out-Null
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $file = [IO.FileStream]::new($screenshotPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    $record = [ordered]@{ startedUtc = [DateTime]::UtcNow.ToString('o'); arguments = $arguments; binaryOutputPath = [IO.Path]::GetRelativePath($workspaceRoot, $screenshotPath); exitCode = $null; standardError = $null }
    $adbCommands.Add($record)
    try {
        if (-not $process.Start()) { throw 'Could not start screenshot ADB client.' }
        $copyTask = $process.StandardOutput.BaseStream.CopyToAsync($file)
        $errorTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(10000)) {
            $process.Kill($true)
            $process.WaitForExit(5000) | Out-Null
            throw 'Guest screenshot exceeded ten seconds; no screenshot request was retried.'
        }
        if (-not $copyTask.Wait(5000) -or -not $errorTask.Wait(5000)) { throw 'Guest screenshot output did not close within its deadline.' }
        $null = $copyTask.GetAwaiter().GetResult()
        $record.exitCode = $process.ExitCode
        $record.standardError = $errorTask.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) { throw ('Guest screenshot failed: ' + $record.standardError) }
    }
    finally {
        $record.endedUtc = [DateTime]::UtcNow.ToString('o')
        $file.Dispose()
        $process.Dispose()
    }
    $bytes = (Get-Item -LiteralPath $screenshotPath).Length
    if ($bytes -lt 24) { throw 'Guest screenshot lacks a complete PNG header.' }
    $headerStream = [IO.File]::OpenRead($screenshotPath)
    try { $header = [byte[]]::new(24); if ($headerStream.Read($header, 0, 24) -ne 24) { throw 'Guest screenshot PNG header is incomplete.' } }
    finally { $headerStream.Dispose() }
    if ([BitConverter]::ToString($header[0..7]) -ne '89-50-4E-47-0D-0A-1A-0A') { throw 'Guest screenshot is not a PNG.' }
    $result = [ordered]@{ stage = $Stage; path = [IO.Path]::GetRelativePath($workspaceRoot, $screenshotPath); bytes = $bytes; sha256 = (Get-FileHash -LiteralPath $screenshotPath -Algorithm SHA256).Hash; boundary = 'Android Guest screenshot only; no automatic claim about XR optics, input consumption or menu hit.' }
    $report.guestScreenshots += $result
    return $result
}

function Get-PrimaryGuestFocus {
    param([AllowEmptyString()][string]$ActivityText)
    $primaryTasks = [regex]::Match($ActivityText, '(?ms)^Display #0 \(activities[^\r\n]*\r?\n(.*?)(?=^Display #\d+ |^ActivityTaskSupervisor state:|\z)')
    $primaryWindow = [regex]::Match($ActivityText, '(?ms)^  Display: mDisplayId=0\r?\n(.*?)(?=^  Display: mDisplayId=\d+|\z)')
    $componentPattern = '\{\S+\s+u\d+\s+([A-Za-z0-9_.$]+/[A-Za-z0-9_.$]+)(?=\s|\})'
    $resumed = [regex]::Match($primaryTasks.Groups[1].Value, '(?m)^[ ]+topResumedActivity=ActivityRecord' + $componentPattern).Groups[1].Value
    $focused = [regex]::Match($primaryWindow.Groups[1].Value, '(?m)^[ ]+mFocusedApp=ActivityRecord' + $componentPattern).Groups[1].Value
    $window = [regex]::Match($primaryWindow.Groups[1].Value, '(?m)^[ ]+mCurrentFocus=Window' + $componentPattern).Groups[1].Value
    if ($focused -and $focused -ceq $resumed -and $window -and ($window.Split('/')[0] -ceq $focused.Split('/')[0])) { return $focused }
    return ''
}

function Read-ControlledGuestBootSample {
    param([string]$Stage, [AllowEmptyString()][string]$BootCompleted, [DateTime]$QemuStartedUtc)
    $uptime = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'cat', '/proc/uptime') -TimeoutSeconds 4
    $qemuAgeSeconds = ([DateTimeOffset]::Parse($uptime.endedUtc).UtcDateTime - $QemuStartedUtc).TotalSeconds
    $uptimeMatch = [regex]::Match($uptime.standardOutput.Trim(), '^([0-9]+(?:\.[0-9]+)?)\s+[0-9]+(?:\.[0-9]+)?$')
    $uptimeSeconds = $null
    if ($uptime.exitCode -eq 0 -and $uptimeMatch.Success) {
        $parsedUptime = 0.0
        if ([double]::TryParse($uptimeMatch.Groups[1].Value, [Globalization.NumberStyles]::AllowDecimalPoint,
                [Globalization.CultureInfo]::InvariantCulture, [ref]$parsedUptime) -and [double]::IsFinite($parsedUptime)) {
            $uptimeSeconds = $parsedUptime
        }
    }
    $bootId = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'cat', '/proc/sys/kernel/random/boot_id') -TimeoutSeconds 4
    $identity = $bootId.standardOutput.Trim()
    return [ordered]@{
        stage = $Stage
        sampledUtc = $uptime.endedUtc
        bootCompleted = $BootCompleted
        qemuAgeSeconds = $qemuAgeSeconds
        guestUptimeSeconds = $uptimeSeconds
        bootId = if ($bootId.exitCode -eq 0 -and $identity -match '^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$') { $identity.ToLowerInvariant() } else { $null }
        bootIdReadExitCode = $bootId.exitCode
    }
}

function Get-ControlledGuestBootAssessment {
    param([object[]]$Samples)
    $observedTransition = $Samples.Count -ge 2 -and $Samples[0].stage -eq 'BEFORE_COMPLETED' -and
        $Samples[0].bootCompleted -in @('', '0') -and $Samples[1].stage -eq 'COMPLETED' -and $Samples[1].bootCompleted -eq '1'
    $uptimeConsistent = $Samples.Count -ge 2
    $previousUptime = $null
    foreach ($sample in $Samples) {
        $uptime = $sample.guestUptimeSeconds
        if ($null -eq $uptime -or $uptime -lt 0 -or $sample.qemuAgeSeconds -lt 0 -or
            $uptime -gt ($sample.qemuAgeSeconds + 3.0) -or ($null -ne $previousUptime -and $uptime -lt $previousUptime)) {
            $uptimeConsistent = $false
        }
        $previousUptime = $uptime
    }
    $identitySamples = @($Samples | Where-Object { $_.bootId })
    $distinctIdentities = @($identitySamples | ForEach-Object bootId | Sort-Object -Unique)
    $bootIdAssessment = if ($Samples.Count -lt 2) { 'INSUFFICIENT_SAMPLES' }
        elseif ($identitySamples.Count -eq $Samples.Count -and $distinctIdentities.Count -eq 1) { 'STABLE' }
        elseif ($identitySamples.Count -eq 0 -and @($Samples | Where-Object { $_.bootIdReadExitCode -eq 0 }).Count -eq 0) { 'UNREADABLE_IN_ALL_SAMPLES' }
        else { 'CONFLICT_OR_INCOMPLETE' }
    $stillCompleted = $Samples.Count -ge 2 -and @($Samples | Select-Object -Skip 1 | Where-Object { $_.bootCompleted -ne '1' }).Count -eq 0
    return [ordered]@{
        qualified = $observedTransition -and $stillCompleted -and $uptimeConsistent -and $bootIdAssessment -in @('STABLE', 'UNREADABLE_IN_ALL_SAMPLES')
        observedBootCompletedTransition = $observedTransition
        remainedBootCompleted = $stillCompleted
        uptimeConsistentWithNewQemu = $uptimeConsistent
        uptimeToleranceSeconds = 3.0
        bootIdAssessment = $bootIdAssessment
    }
}

function Save-EmulatorLogcat {
    param([string]$AppPid)
    $arguments = @('-P', '5038', '-s', $emulatorSerial, 'logcat', '-d', '-v', 'threadtime')
    if ($AppPid) {
        $arguments += @('-b', 'main', '-b', 'system', '-b', 'crash', ('--pid=' + $AppPid))
        $path = $logcatPath
    }
    else {
        $arguments += @('-b', 'main', '-b', 'system', '-b', 'crash', '-t', '18000')
        $path = $systemLogcatPath
    }
    $capture = Invoke-EmulatorAdb -Arguments $arguments -TimeoutSeconds 12
    Require-AdbSuccess $capture 'Emulator logcat capture'
    [IO.File]::WriteAllText($path, $capture.standardOutput, [Text.UTF8Encoding]::new($false))
    $relativePath = [IO.Path]::GetRelativePath($workspaceRoot, $path)
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    if ($AppPid) { $report.logcat = $relativePath; $report.logcatSha256 = $hash }
    else { $report.systemLogcat = $relativePath; $report.systemLogcatSha256 = $hash }
    return $capture
}

function Stop-EmulatorSmokeApp {
    param([int]$TimeoutSeconds)
    $stopApp = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'am', 'force-stop', $packageId) -TimeoutSeconds $TimeoutSeconds
    $report.forceStopSucceeded = $stopApp.exitCode -eq 0
    $report.appStopCommandEndedUtc = $stopApp.endedUtc
    $stoppedPid = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'pidof', $packageId) -TimeoutSeconds $TimeoutSeconds
    $report.appProcessAfterStop = $stoppedPid.standardOutput.Trim()
    if ($stoppedPid.exitCode -ne 1 -or $stoppedPid.standardError.Trim() -or $report.appProcessAfterStop) {
        $report.forceStopSucceeded = $false
        $report.cleanupErrors += 'Could not verify that the package process was absent after am force-stop.'
    }
}

function Read-TestServerBytes {
    param([Parameter(Mandatory = $true)][IO.Stream]$Stream, [int]$ByteCount, [DateTime]$Deadline)
    $buffer = [byte[]]::new($ByteCount)
    $offset = 0
    while ($offset -lt $ByteCount) {
        $remainingMilliseconds = [int][Math]::Ceiling(($Deadline - [DateTime]::UtcNow).TotalMilliseconds)
        if ($remainingMilliseconds -le 0) { throw 'The Test Server response exceeded its total deadline.' }
        $Stream.ReadTimeout = $remainingMilliseconds
        $read = $Stream.Read($buffer, $offset, $ByteCount - $offset)
        if ($read -eq 0) { throw 'The Test Server connection closed before the complete response.' }
        $offset += $read
    }
    return ,$buffer
}

function Invoke-TestServerRequest {
    param([Parameter(Mandatory = $true)][string]$Operation, [string]$Mode, [hashtable]$Extra = @{}, [ValidateRange(1, 5000)][int]$RequestTimeoutMilliseconds = 5000)
    $requestId = 'apk-diagnostic-' + [Guid]::NewGuid().ToString('N')
    $request = [ordered]@{ version = 1; requestId = $requestId; op = $Operation }
    if ($Mode) { $request.mode = $Mode }
    foreach ($key in $Extra.Keys) {
        if ($key -in @('version', 'requestId', 'op', 'mode')) { throw "Reserved Test Server request field: $key" }
        $request[$key] = $Extra[$key]
    }
    $record = [ordered]@{
        startedUtc = [DateTime]::UtcNow.ToString('o')
        request = $request
        response = $null
        outcomeUnknown = $false
        error = $null
    }
    $testServerRequests.Add($record)
    $client = [Net.Sockets.TcpClient]::new()
    $stream = $null
    $sent = $false
    try {
        $deadline = [DateTime]::UtcNow.AddMilliseconds($RequestTimeoutMilliseconds)
        if (-not $client.ConnectAsync('127.0.0.1', 20178).Wait([Math]::Min(3000, $RequestTimeoutMilliseconds))) { throw 'The Test Server connect deadline expired.' }
        $stream = $client.GetStream()
        $stream.WriteTimeout = [Math]::Max(1, [Math]::Min(2000, [int][Math]::Ceiling(($deadline - [DateTime]::UtcNow).TotalMilliseconds)))
        $payload = [Text.Encoding]::UTF8.GetBytes(($request | ConvertTo-Json -Compress))
        $header = [byte[]]::new(8)
        $command = [BitConverter]::GetBytes([uint32]2)
        $length = [BitConverter]::GetBytes([uint32]$payload.Length)
        if ([BitConverter]::IsLittleEndian) { [Array]::Reverse($command); [Array]::Reverse($length) }
        [Array]::Copy($command, 0, $header, 0, 4)
        [Array]::Copy($length, 0, $header, 4, 4)
        $sent = $true
        $stream.Write($header, 0, 8)
        $stream.Write($payload, 0, $payload.Length)
        $responseHeader = Read-TestServerBytes $stream 4 $deadline
        if ([BitConverter]::IsLittleEndian) { [Array]::Reverse($responseHeader) }
        $responseLength = [BitConverter]::ToUInt32($responseHeader, 0)
        if ($responseLength -lt 2 -or $responseLength -gt 4194304) { throw 'Invalid Test Server response length.' }
        $responseBody = Read-TestServerBytes $stream ([int]$responseLength) $deadline
        $envelope = [Text.Encoding]::UTF8.GetString($responseBody) | ConvertFrom-Json
        $record.response = $envelope
        if ($envelope.protocolVersion -ne 1 -or $envelope.requestId -ne $requestId) {
            throw 'Test Server protocol version or request identity mismatch.'
        }
        if ($envelope.ok -ne $true) { throw ('Test Server rejected request: ' + $envelope.error) }
        return $envelope
    }
    catch {
        $record.error = $_.Exception.Message
        $record.outcomeUnknown = $sent -and $Operation -notin @('get_state', 'get_input_action') -and $null -eq $record.response
        throw
    }
    finally {
        $record.endedUtc = [DateTime]::UtcNow.ToString('o')
        if ($null -ne $stream) { $stream.Dispose() }
        $client.Dispose()
    }
}

function Assert-NoActiveHostInput {
    param([Parameter(Mandatory = $true)]$State)
    if ($null -eq $State.inputAction -or $null -eq $State.handInput -or $null -eq $State.gazeInput) {
        throw 'Host state lacks pointer, hand or gaze activity information.'
    }
    if ($State.inputAction.active -eq $true -or $State.handInput.active -eq $true -or $State.gazeInput.active -eq $true) {
        throw 'Host pointer, hand or gaze input is active; the diagnostic will not change mode.'
    }
    if ($State.inputAction.state -notin @('idle', 'completed', 'failed')) {
        throw 'Host pointer state is not a known inactive terminal state.'
    }
}

function Get-GardenGuestProcessState {
    $pidResult = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'pidof', $packageId) -TimeoutSeconds 3
    $activityResult = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'dumpsys', 'activity', 'activities') -TimeoutSeconds 3
    Require-AdbSuccess $activityResult 'Garden Guest activity query'
    return [ordered]@{
        pid = $pidResult.standardOutput.Trim()
        pidExitCode = $pidResult.exitCode
        primaryFocus = Get-PrimaryGuestFocus $activityResult.standardOutput
        activityDumpSha256 = $null
    }
}

function Get-GardenRoomHostEndpoint {
    $process = Get-Process -Id $GardenRoomHostProcessId -ErrorAction Stop
    $path = $process.Path
    if (-not $path -or [IO.Path]::GetFileName($path) -ine 'Jiangnan.exe') {
        throw 'Garden Room loopback host must be a workspace Jiangnan.exe process.'
    }
    Assert-WorkspacePath $path
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $GardenRoomLoopbackPort -ErrorAction Stop)
    $addresses = @($listeners | Select-Object -ExpandProperty LocalAddress -Unique)
    if (@($listeners | Where-Object OwningProcess -ne $GardenRoomHostProcessId).Count -gt 0 -or
        ('127.0.0.1' -notin $addresses -and '0.0.0.0' -notin $addresses) -or $process.HasExited) {
        throw 'The supplied Jiangnan.exe PID must solely own the selected port, with a loopback-reachable IPv4 listener.'
    }
    $identity = [ordered]@{
        processId = [int]$process.Id
        executablePath = [IO.Path]::GetRelativePath($workspaceRoot, $path)
        startedUtc = $process.StartTime.ToUniversalTime().ToString('o')
        listenerAddresses = $addresses
    }
    $expected = $report.gardenRoomLoopback.hostProcessBeforeEmulator
    if ($expected -and ($identity.startedUtc -cne $expected.startedUtc -or $identity.executablePath -ine $expected.executablePath)) {
        throw 'The selected Windows room-host process changed during the run.'
    }
    return $identity
}

function Invoke-GardenRoomReverseAdb {
    param([Parameter(Mandatory = $true)][string[]]$ReverseArguments)
    if (-not $ownedSerialVerified -or $emulatorSerial -notmatch '^emulator-\d+$' -or -not $emulatorProcess -or $emulatorProcess.HasExited) {
        throw 'Garden Room reverse requires a running emulator verified by this smoke run.'
    }
    $serverOwners = @(Get-NetTCPConnection -State Listen -LocalPort 5038 -ErrorAction Stop | Select-Object -ExpandProperty OwningProcess -Unique)
    if ($serverOwners.Count -ne 1 -or $serverOwners[0] -in $baselineProcessIds) {
        throw 'Garden Room reverse requires the isolated ADB listener started by this run.'
    }
    $server = Get-Process -Id $serverOwners[0] -ErrorAction Stop
    if ($server.Path -ine $adbExecutable -or $server.HasExited) { throw 'The isolated ADB listener is not owned by the bundled ADB.' }
    $identity = [ordered]@{ processId = [int]$server.Id; startedUtc = $server.StartTime.ToUniversalTime().ToString('o') }
    $expected = $report.gardenRoomLoopback.adbServerIdentity
    if ($expected -and ($identity.processId -ne $expected.processId -or $identity.startedUtc -cne $expected.startedUtc)) {
        throw 'The isolated ADB server identity changed; no reverse command was sent.'
    }
    $report.gardenRoomLoopback.adbServerIdentity = $identity
    return (Invoke-EmulatorAdb -Arguments (@('-P', '5038', '-s', $emulatorSerial, 'reverse') + $ReverseArguments) -TimeoutSeconds 5)
}

function Get-GardenRoomReverseTargets {
    $listing = Invoke-GardenRoomReverseAdb -ReverseArguments @('--list')
    Require-AdbSuccess $listing 'Garden Room reverse listing'
    foreach ($line in ($listing.standardOutput -split '\r?\n')) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $endpoints = [regex]::Match($line.Trim(), '^(?:\S+\s+)?(?<guest>\w+:\S+)\s+(?<host>\w+:\S+)$')
        if (-not $endpoints.Success) { throw 'The ADB reverse listing has an unexpected format.' }
        if ($endpoints.Groups['guest'].Value -ceq $report.gardenRoomLoopback.guestEndpoint) { $endpoints.Groups['host'].Value }
    }
}

function Start-GardenRoomLoopback {
    $bridge = $report.gardenRoomLoopback
    if (@(Get-GardenRoomReverseTargets).Count -ne 0) { throw 'Guest TCP 47777 already has an ADB reverse mapping; it will not be reused or changed.' }
    $bridge.hostProcessAtCreate = Get-GardenRoomHostEndpoint
    $bridge.createAttempted = $true
    $bridge.cleanup = 'UNVERIFIED'
    $install = Invoke-GardenRoomReverseAdb -ReverseArguments @('--no-rebind', $bridge.guestEndpoint, $bridge.hostEndpoint)
    Require-AdbSuccess $install 'Garden Room reverse creation'
    $bridge.createdByRun = $true
    $targets = @(Get-GardenRoomReverseTargets)
    if ($targets.Count -ne 1 -or $targets[0] -cne $bridge.hostEndpoint) { throw 'The created Garden Room reverse mapping did not match the expected endpoints.' }
    $bridge.mappingVerified = $true
}

function Remove-GardenRoomLoopback {
    $bridge = $report.gardenRoomLoopback
    $targets = @(Get-GardenRoomReverseTargets)
    if ($targets.Count -eq 0) { $bridge.cleanup = 'ABSENT_VERIFIED'; return }
    if (-not $bridge.createdByRun -or $targets.Count -ne 1 -or $targets[0] -cne $bridge.hostEndpoint) {
        throw 'The current Garden Room reverse mapping cannot be attributed to this run; it was not removed.'
    }
    $remove = Invoke-GardenRoomReverseAdb -ReverseArguments @('--remove', $bridge.guestEndpoint)
    Require-AdbSuccess $remove 'Garden Room reverse removal'
    if (@(Get-GardenRoomReverseTargets).Count -ne 0) { throw 'Guest TCP 47777 reverse mapping remained after removal.' }
    $bridge.cleanup = 'REMOVED_VERIFIED'
}

function Assert-GardenRoomGuestFocus {
    param([Parameter(Mandatory = $true)]$GuestState)
    if ($GuestState.pidExitCode -ne 0 -or $GuestState.pid -cne $firstAppPid -or $GuestState.primaryFocus -cne $expectedComponent) {
        throw 'The original Garden app PID or primary Guest focus is no longer present; no tap was sent for this step.'
    }
}

function Get-GardenGuestTapPreflight {
    param([Parameter(Mandatory = $true)][string]$StepId)
    $state = (Invoke-TestServerRequest -Operation 'get_state').data
    $pointerCapability = $state.capabilities.PSObject.Properties['guest_pointer_tap_v1']
    if ($state.uiControlEnabled -ne $true -or $null -eq $pointerCapability -or
        $pointerCapability.Value.supported -ne $true -or $pointerCapability.Value.version -ne 1 -or
        $state.interaction.mode -ne 'controller' -or $state.interaction.onlineHand -ne 1) {
        throw "Tap step '$StepId' lost the required Host capability or controller_right mode."
    }
    Assert-NoActiveHostInput $state
    $window = $state.state.window
    if ($null -eq $window -or $window.width -lt 2 -or $window.height -lt 2) { throw "Tap step '$StepId' has invalid viewport dimensions." }
    return [ordered]@{ uiControlEnabled = [bool]$state.uiControlEnabled; capability = $pointerCapability.Value; interaction = $state.interaction; viewport = $window; inputAction = $state.inputAction; handInput = $state.handInput; gazeInput = $state.gazeInput }
}

function Wait-GardenRoomTapApproval {
    param([Parameter(Mandatory = $true)][System.Collections.IDictionary]$Step)
    $screenshotPath = Join-Path $workspaceRoot $Step.beforeScreenshot.path
    $approvalPath = Join-Path $runTemporaryRoot ('Approve-' + $Step.stepId + '-' + [Guid]::NewGuid().ToString('N') + '.sha256')
    Assert-WorkspacePath $screenshotPath
    Assert-WorkspacePath $approvalPath
    if (Test-Path -LiteralPath $approvalPath) { throw 'A tap approval path already exists before review; no tap was sent.' }
    $expectedSha256 = $Step.beforeScreenshot.sha256
    $approval = [ordered]@{
        status = 'WAITING'
        path = [IO.Path]::GetRelativePath($workspaceRoot, $approvalPath)
        screenshotSha256 = $expectedSha256
        startedUtc = [DateTime]::UtcNow.ToString('o')
        approvedUtc = $null
    }
    $Step.screenshotApproval = $approval
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Write-Output ("Garden loopback step '{0}': review x={1}, y={2} in PNG '{3}'." -f $Step.stepId, $Step.coordinatesNormalized.x, $Step.coordinatesNormalized.y, $screenshotPath)
    Write-Output ("If the intended target is visible, publish only SHA-256 {0} in '{1}' within {2} seconds. Otherwise do not approve." -f $expectedSha256, $approvalPath, $GardenRoomTapApprovalSeconds)
    while ($clock.Elapsed.TotalSeconds -lt $GardenRoomTapApprovalSeconds) {
        if (Test-Path -LiteralPath $approvalPath) {
            $approval.status = 'REJECTED'
            Assert-WorkspacePath $approvalPath
            $file = [IO.File]::Open($approvalPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
            try {
                if ($file.Length -lt 64 -or $file.Length -gt 66) { throw 'A tap approval file must contain only the announced SHA-256.' }
                $bytes = [byte[]]::new([int]$file.Length)
                if ($file.Read($bytes, 0, $bytes.Length) -ne $bytes.Length) { throw 'A tap approval file could not be read in full.' }
                $approvedSha256 = [Text.Encoding]::ASCII.GetString($bytes)
            }
            finally { $file.Dispose() }
            if ($expectedSha256 -cnotmatch '\A[0-9A-F]{64}\z' -or $approvedSha256 -cnotin @($expectedSha256, "$expectedSha256`n", "$expectedSha256`r`n")) {
                throw 'Tap approval SHA-256 did not match the announced before PNG; no tap was sent.'
            }
            Assert-WorkspacePath $screenshotPath
            if ((Get-FileHash -LiteralPath $screenshotPath -Algorithm SHA256).Hash -cne $expectedSha256) {
                throw 'The approved before PNG changed on disk; no tap was sent.'
            }
            if ($clock.Elapsed.TotalSeconds -ge $GardenRoomTapApprovalSeconds) { break }
            $approval.status = 'APPROVED'
            $approval.approvedUtc = [DateTime]::UtcNow.ToString('o')
            return
        }
        Start-Sleep -Milliseconds 200
    }
    $approval.status = 'TIMED_OUT'
    throw "Tap step '$($Step.stepId)' did not receive matching screenshot approval within $GardenRoomTapApprovalSeconds seconds; no tap was sent."
}

function Invoke-GardenGuestTapProbe {
    if (-not $ProbeGardenGuestTap -and -not $CaptureGardenGuestScreenshot) { return }
    if (-not $ProbeGardenGuestTap) {
        $null = Save-GardenGuestScreenshot -Stage 'before'
        $null = Save-GardenGuestScreenshot -Stage 'after'
        return
    }
    $stateEnvelope = Invoke-TestServerRequest -Operation 'get_state'
    $state = $stateEnvelope.data
    $pointerCapability = $state.capabilities.PSObject.Properties['guest_pointer_tap_v1']
    if ($state.uiControlEnabled -ne $true -or $null -eq $pointerCapability -or
        $pointerCapability.Value.supported -ne $true -or $pointerCapability.Value.version -ne 1) {
        throw 'Garden Guest tap preflight lacks enabled UI control or guest_pointer_tap_v1 version 1.'
    }
    Assert-NoActiveHostInput $state
    if ($state.interaction.mode -ne 'controller' -or $state.interaction.onlineHand -ne 1) {
        $modeEnvelope = Invoke-TestServerRequest -Operation 'set_interaction_mode' -Mode 'controller_right'
        $stateEnvelope = Invoke-TestServerRequest -Operation 'get_state'
        $state = $stateEnvelope.data
        $report.guestTapProbe.modeReassertion = [ordered]@{
            accepted = [bool]$modeEnvelope.data.accepted
            guestAcknowledged = $modeEnvelope.data.guestAcknowledged
            response = $modeEnvelope.data
            stateAfter = [ordered]@{ interaction = $state.interaction; inputAction = $state.inputAction; handInput = $state.handInput; gazeInput = $state.gazeInput }
        }
    }
    if ($state.interaction.mode -ne 'controller' -or $state.interaction.onlineHand -ne 1) {
        throw 'Garden Guest tap preflight is not in controller_right mode with an online right hand.'
    }
    Assert-NoActiveHostInput $state
    $window = $state.state.window
    if ($null -eq $window -or $window.width -lt 2 -or $window.height -lt 2) { throw 'Garden Guest viewport dimensions are invalid.' }
    $basePreflight = [ordered]@{
        uiControlEnabled = [bool]$state.uiControlEnabled
        capability = $pointerCapability.Value
        interaction = $state.interaction
        viewport = $window
        inputAction = $state.inputAction
        handInput = $state.handInput
        gazeInput = $state.gazeInput
    }
    $report.guestTapProbe.hostPreflight = $basePreflight
    $report.guestTapProbe.guestProcessBefore = Get-GardenGuestProcessState
    if ($useGardenRoomLoopback) {
        Assert-GardenRoomGuestFocus $report.guestTapProbe.guestProcessBefore
        Start-GardenRoomLoopback
    }
    if ($GuestTapPreviewOnly) {
        $report.guestTapProbe.status = 'PREVIEW_ONLY_NO_INPUT_SENT'
        $report.guestTapProbe.beforeScreenshot = Save-GardenGuestScreenshot -Stage 'before'
        $report.guestTapProbe.afterScreenshot = Save-GardenGuestScreenshot -Stage 'after'
        $report.guestTapProbe.guestProcessAfter = Get-GardenGuestProcessState
        return
    }
    $steps = if ($guestTapPlan) { @($guestTapPlan.steps) } else { @([pscustomobject]@{ stepId = 'single'; x = $GuestTapX; y = $GuestTapY; holdMs = 80 }) }
    foreach ($step in $steps) {
        $stepPreflight = Get-GardenGuestTapPreflight -StepId $step.stepId
        $beforeStage = if ($guestTapPlan) { 'before-' + [string]$step.stepId } else { 'before' }
        $afterStage = if ($guestTapPlan) { 'after-' + [string]$step.stepId } else { 'after' }
        $stepRecord = [ordered]@{
            stepId = [string]$step.stepId
            targetHint = if ($step.PSObject.Properties['targetHint']) { [string]$step.targetHint } else { $null }
            startedUtc = [DateTime]::UtcNow.ToString('o')
            status = 'NOT_STARTED'
            coordinatesNormalized = [ordered]@{ x = [double]$step.x; y = [double]$step.y }
            holdMs = [int]$step.holdMs
            preflight = $stepPreflight
            processBefore = Get-GardenGuestProcessState
            beforeScreenshot = if (-not $useGardenRoomLoopback) { Save-GardenGuestScreenshot -Stage $beforeStage } else { $null }
            tapAccepted = $false
            actionId = $null
            actionHistory = @()
            actionState = $null
            afterScreenshot = $null
            processAfter = $null
            error = $null
            endedUtc = $null
            guestOutcome = 'UNKNOWN_UNVERIFIED_BY_GUEST; input_result_v1 is unsupported.'
        }
        $report.guestTapProbe.steps += $stepRecord
        $tapDispatchStarted = $false
        try {
            if ($useGardenRoomLoopback) {
                Assert-GardenRoomGuestFocus $stepRecord.processBefore
                $stepRecord.beforeScreenshot = Save-GardenGuestScreenshot -Stage $beforeStage
                Wait-GardenRoomTapApproval -Step $stepRecord
                $stepRecord.roomHostBeforeTap = Get-GardenRoomHostEndpoint
                $stepRecord.guestFocusBeforeTap = Get-GardenGuestProcessState
                Assert-GardenRoomGuestFocus $stepRecord.guestFocusBeforeTap
                $afterApproval = Get-GardenGuestTapPreflight -StepId $step.stepId
                $stepRecord.preflightAfterApproval = $afterApproval
                if ($afterApproval.viewport.width -ne $stepPreflight.viewport.width -or
                    $afterApproval.viewport.height -ne $stepPreflight.viewport.height -or
                    $afterApproval.interaction.displayMode -ne $stepPreflight.interaction.displayMode -or
                    $afterApproval.inputAction.actionId -ne $stepPreflight.inputAction.actionId) {
                    throw 'The Host viewport or pointer action changed during screenshot review; no tap was sent.'
                }
            }
            $tapDispatchStarted = $true
            $tapEnvelope = Invoke-TestServerRequest -Operation 'inject_guest_tap' -Extra @{
                source = 'controller'; hand = 'right'; coordinateSpace = 'normalized'; x = [double]$step.x; y = [double]$step.y; holdMs = [int]$step.holdMs
            }
            $stepRecord.tapAccepted = [bool]$tapEnvelope.data.accepted
            $stepRecord.actionId = $tapEnvelope.data.actionId
            if (-not $stepRecord.tapAccepted -or $null -eq $stepRecord.actionId) { throw "Test Server did not accept tap actionId for step $($step.stepId)." }
            $deadline = [DateTime]::UtcNow.AddSeconds(20)
            while ([DateTime]::UtcNow -lt $deadline) {
                $remainingMilliseconds = [int][Math]::Floor(($deadline - [DateTime]::UtcNow).TotalMilliseconds)
                if ($remainingMilliseconds -lt 1) { break }
                $actionEnvelope = Invoke-TestServerRequest -Operation 'get_input_action' -Extra @{ actionId = [int64]$stepRecord.actionId } -RequestTimeoutMilliseconds ([Math]::Min(3000, $remainingMilliseconds))
                $actionData = $actionEnvelope.data
                if ([int64]$actionData.actionId -ne [int64]$stepRecord.actionId) { throw 'Test Server returned another input action identity.' }
                $stepRecord.actionHistory += [ordered]@{ utc = [DateTime]::UtcNow.ToString('o'); state = $actionData.state; active = $actionData.active; response = $actionData }
                if ($actionData.state -in @('completed', 'failed')) { $stepRecord.actionState = $actionData; break }
                $remainingMilliseconds = [int][Math]::Floor(($deadline - [DateTime]::UtcNow).TotalMilliseconds)
                if ($remainingMilliseconds -gt 0) { Start-Sleep -Milliseconds ([Math]::Min(250, $remainingMilliseconds)) }
            }
            if ($null -eq $stepRecord.actionState) { throw "Tap action for step $($step.stepId) did not reach completed/failed within 20 seconds." }
            $stepRecord.status = if ($stepRecord.actionState.state -eq 'completed') { 'HOST_TAP_COMPLETED_GUEST_RESULT_UNKNOWN' } else { 'HOST_TAP_FAILED_GUEST_RESULT_UNKNOWN' }
            if ($stepRecord.actionState.state -eq 'failed') { throw "Host tap action failed for step '$($step.stepId)'; no later plan steps were sent." }
            Start-Sleep -Milliseconds 100
        }
        catch {
            $stepRecord.error = $_.Exception.Message
            if ($stepRecord.status -eq 'NOT_STARTED') {
                $stepRecord.status = if ($tapDispatchStarted) { 'TAP_OUTCOME_UNKNOWN_OR_REQUEST_FAILED_NO_RETRY' }
                elseif ($stepRecord.screenshotApproval.status -eq 'TIMED_OUT') { 'NOT_SENT_APPROVAL_TIMED_OUT' }
                elseif ($stepRecord.screenshotApproval.status -eq 'REJECTED') { 'NOT_SENT_APPROVAL_REJECTED' }
                else { 'NOT_SENT_PREFLIGHT_FAILED' }
            }
            $report.guestTapProbe.status = 'PLAN_STOPPED_AT_UNCERTAIN_OR_FAILED_STEP'
            throw
        }
        finally {
            try { $stepRecord.afterScreenshot = Save-GardenGuestScreenshot -Stage $afterStage }
            catch { $stepRecord.screenshotError = $_.Exception.Message }
            try { $stepRecord.processAfter = Get-GardenGuestProcessState }
            catch { $stepRecord.processAfterError = $_.Exception.Message }
            $stepRecord.endedUtc = [DateTime]::UtcNow.ToString('o')
            if (-not $guestTapPlan) {
                foreach ($field in @('beforeScreenshot', 'tapAccepted', 'actionId', 'actionState', 'actionHistory', 'afterScreenshot')) { $report.guestTapProbe[$field] = $stepRecord[$field] }
            }
        }
    }
    $report.guestTapProbe.guestProcessAfter = Get-GardenGuestProcessState
    $report.guestTapProbe.status = if (@($report.guestTapProbe.steps | Where-Object { $_.actionState.state -eq 'failed' }).Count -eq 0) {
        if ($guestTapPlan) { 'HOST_TAP_PLAN_COMPLETED_GUEST_RESULT_UNKNOWN' } else { 'HOST_TAP_COMPLETED_GUEST_RESULT_UNKNOWN' }
    } else { 'ONE_OR_MORE_HOST_TAPS_FAILED_GUEST_RESULT_UNKNOWN' }
}

function Assert-OwnedEmulatorSerial {
    param([Parameter(Mandatory = $true)][string]$Serial)
    if ($Serial -notmatch '^emulator-\d+$') { throw 'The selected target is not an emulator serial.' }
    $model = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $Serial, 'shell', 'getprop', 'ro.product.model')
    $hardware = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $Serial, 'shell', 'getprop', 'ro.hardware')
    Require-AdbSuccess $model 'Emulator model query'
    Require-AdbSuccess $hardware 'Emulator hardware query'
    if ($model.standardOutput.Trim() -ne 'swan_x86_64' -or $hardware.standardOutput.Trim() -ne 'ranchu') {
        throw 'The isolated ADB target does not match the expected Swan software emulator; no APK was installed.'
    }
}

function Stop-TaskOwnedPackageProcesses {
    $stopped = @()
    foreach ($candidate in @(Get-PackageProcesses | Where-Object { $_.processId -notin $baselineProcessIds })) {
        $current = Get-CimInstance Win32_Process -Filter ("ProcessId=" + $candidate.processId) -ErrorAction SilentlyContinue
        if ($current -and $current.ExecutablePath -and
            [IO.Path]::GetFullPath($current.ExecutablePath).StartsWith($packagePrefix, [StringComparison]::OrdinalIgnoreCase)) {
            Stop-Process -Id $candidate.processId -Force -ErrorAction SilentlyContinue
            $stopped += $candidate
        }
    }
    return @($stopped)
}

foreach ($path in @($apkFullPath, $emulatorRoot, $launcher, $launcherTempPath, $emulatorExecutable, $adbExecutable, $androidUserHome, $avdHome,
    $buildManifestPath, $runTemporaryRoot, $temporaryDirectory, $logRoot, $reportRoot, $reportPath,
    $consoleLogPath, $adbLogPath, $logcatPath, $systemLogcatPath, $packageDumpPath, $activityDumpPath) + $sourcePaths) {
    Assert-WorkspacePath $path
}
foreach ($requiredFile in @($apkFullPath, $launcher, $emulatorExecutable, $adbExecutable, $buildManifestPath) + $sourcePaths) {
    if (-not (Test-Path -LiteralPath $requiredFile -PathType Leaf)) { throw "Required smoke input is missing: $requiredFile" }
}
if (@(Get-PackageProcesses).Count -gt 0) { throw 'An existing emulator-package process is running; the smoke will not reuse or stop it.' }
if (@(Get-NetTCPConnection -State Listen -LocalPort 5038 -ErrorAction SilentlyContinue).Count -gt 0) {
    throw 'TCP 5038 is occupied; the smoke will not contact or stop an existing ADB server.'
}
if ($PrelaunchControllerRight -and
    @(Get-NetTCPConnection -State Listen -LocalPort 20178 -ErrorAction SilentlyContinue).Count -gt 0) {
    throw 'TCP 20178 is occupied; the diagnostic will not contact an existing Test Server.'
}
if ($useGardenRoomLoopback) { $report.gardenRoomLoopback.hostProcessBeforeEmulator = Get-GardenRoomHostEndpoint }

$apkHash = (Get-FileHash -LiteralPath $apkFullPath -Algorithm SHA256).Hash
$buildManifest = Get-Content -LiteralPath $buildManifestPath -Raw | ConvertFrom-Json
$expectedArchitecture = if ($OpenXrProbe) { 'arm64-v8a' } else { 'x86_64' }
$manifestKind = if ($PicoGardenRoomCandidate) { 'Garden' } elseif ($PicoIntegrationProbe) { 'Integration' } elseif ($OpenXrProbe) { 'OpenXr' } else { 'Software' }
Assert-ApkBuildManifest -Manifest $buildManifest -ExpectedPackageId $packageId -ExpectedArchitecture $expectedArchitecture -ApkFullPath $apkFullPath -ApkHash $apkHash -Kind $manifestKind
$report.apkPath = [IO.Path]::GetRelativePath($workspaceRoot, $apkFullPath)
$report.apkSha256 = $apkHash
$report.apkBytes = (Get-Item -LiteralPath $apkFullPath).Length
$report.buildManifestSha256 = (Get-FileHash -LiteralPath $buildManifestPath -Algorithm SHA256).Hash
$report.buildManifestMatchesApk = $true
if ($ControlledColdStart -and $PicoGardenRoomCandidate -and $buildManifest.sourceProject) {
    $sourceProject = [IO.Path]::GetFullPath((Join-Path $workspaceRoot ([string]$buildManifest.sourceProject)))
    Assert-WorkspacePath $sourceProject
    $sourcePaths = @($sourcePaths | ForEach-Object {
        Join-Path $sourceProject ([IO.Path]::GetRelativePath((Join-Path $workspaceRoot 'Project'), $_))
    })
    foreach ($sourcePath in $sourcePaths) {
        Assert-WorkspacePath $sourcePath
        if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) { throw "Missing build input for the controlled run: $sourcePath" }
    }
}
if ($OpenXrProbe) {
    Add-Type -AssemblyName System.IO.Compression
    $apkStream = [IO.File]::OpenRead($apkFullPath)
    try {
        $archive = [IO.Compression.ZipArchive]::new($apkStream, [IO.Compression.ZipArchiveMode]::Read)
        try {
            $nativeAbis = @($archive.Entries | Where-Object FullName -match '^lib/[^/]+/[^/]+\.so$' |
                ForEach-Object { ($_.FullName -split '/')[1] } | Sort-Object -Unique)
            if ($nativeAbis.Count -ne 1 -or $nativeAbis[0] -ne 'arm64-v8a') {
                throw 'The diagnostic requires an APK containing only arm64-v8a native libraries.'
            }
            $report.apkNativeAbis = $nativeAbis
        }
        finally { $archive.Dispose() }
    }
    finally { $apkStream.Dispose() }
}
$report.sourceHashes = @($sourcePaths | ForEach-Object {
    [ordered]@{
        path = [IO.Path]::GetRelativePath($workspaceRoot, $_)
        sha256 = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash
    }
})
$report.defaultAdbKeyMetadataBefore = Get-DefaultAdbKeyMetadata
$report.packageProcessesBefore = @(Get-PackageProcesses)
$baselineProcessIds = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Select-Object -ExpandProperty ProcessId)
foreach ($directory in @($temporaryDirectory, $logRoot, $reportRoot)) { [void][IO.Directory]::CreateDirectory($directory) }
$report.startedUtc = [DateTime]::UtcNow.ToString('o')
$report.status = 'STARTING_EMULATOR'

try {
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $env:ComSpec
    $launcherArguments = if ($ControlledColdStart) { ' -gpu auto -no-snapshot-load' } else { '' }
    $startInfo.Arguments = '/d /c call "' + $launcher + '"' + $launcherArguments + ' > "' + $consoleLogPath + '" 2>&1'
    $startInfo.WorkingDirectory = $emulatorRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $startInfo.Environment['TEMP'] = $temporaryDirectory
    $startInfo.Environment['TMP'] = $temporaryDirectory
    if ($PrelaunchControllerRight) {
        $startInfo.Environment['AEMU_TEST_SERVER_PORT'] = '20178'
        $startInfo.Environment['AEMU_TEST_SERVER_UI_CONTROL'] = '1'
    }
    $shellProcess = [Diagnostics.Process]::new()
    $shellProcess.StartInfo = $startInfo
    [void]$shellProcess.Start()
    $report.launcherPid = $shellProcess.Id

    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    do {
        $owned = @(Get-PackageProcesses | Where-Object { $_.name -eq 'emulator.exe' -and $_.executablePath -eq $emulatorExecutable -and $_.processId -notin $baselineProcessIds })
        if ($owned.Count -gt 0) {
            $emulatorProcess = Get-Process -Id $owned[0].processId -ErrorAction Stop
            $report.emulatorPid = $emulatorProcess.Id
            $report.emulatorCommandLine = $owned[0].commandLine
            break
        }
        $shellProcess.Refresh()
        if ($shellProcess.HasExited) { throw 'The launcher exited before the emulator process appeared.' }
        Start-Sleep -Milliseconds 500
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($null -eq $emulatorProcess) { throw 'The emulator process did not appear within 60 seconds.' }

    $deadline = [DateTime]::UtcNow.AddMinutes(4)
    do {
        $listing = Invoke-EmulatorAdb -Arguments @('-P', '5038', 'devices', '-l')
        $serials = @([regex]::Matches($listing.standardOutput, '(?m)^(emulator-\d+)\s+device(?:\s|$)') | ForEach-Object { $_.Groups[1].Value })
        if ($serials.Count -gt 1) { throw 'Multiple emulator devices appeared; the smoke did not select a target.' }
        if ($serials.Count -eq 1) { $emulatorSerial = $serials[0]; break }
        $emulatorProcess.Refresh()
        if ($emulatorProcess.HasExited) { throw 'The emulator exited before an ADB device became available.' }
        Start-Sleep -Seconds 2
    } while ([DateTime]::UtcNow -lt $deadline)
    if (-not $emulatorSerial) { throw 'No isolated emulator target became available within four minutes.' }
    $report.emulatorSerial = $emulatorSerial
    Assert-OwnedEmulatorSerial $emulatorSerial
    $ownedSerialVerified = $true
    if ($ControlledColdStart) {
        $qemu = @(Get-PackageProcesses | Where-Object { $_.name -eq 'qemu-system-x86_64.exe' -and
                $_.parentProcessId -eq $emulatorProcess.Id -and $_.processId -notin $baselineProcessIds })
        if ($qemu.Count -ne 1) { throw 'Could not identify one newly owned QEMU child for the Guest uptime comparison.' }
        $qemuStartedUtc = (Get-Process -Id $qemu[0].processId -ErrorAction Stop).StartTime.ToUniversalTime()
        $report.qemuProcess = $qemu[0]
        $report.qemuStartedUtc = $qemuStartedUtc.ToString('o')
        $report.noSnapshotLoadFlagObserved = $report.emulatorCommandLine -match '(?:^|\s)-no-snapshot-load(?:\s|$)' -and
            $qemu[0].commandLine -match '(?:^|\s)-no-snapshot-load(?:\s|$)'
    }

    $deadline = [DateTime]::UtcNow.AddMinutes(4)
    $bootQueryTimeout = if ($ControlledColdStart) { 4 } else { 60 }
    do {
        $boot = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'getprop', 'sys.boot_completed') -TimeoutSeconds $bootQueryTimeout
        $bootValue = $boot.standardOutput.Trim()
        if ($boot.exitCode -eq 0 -and $bootValue -eq '1') { break }
        if ($ControlledColdStart -and $boot.exitCode -eq 0 -and $bootValue -in @('', '0') -and $report.guestBootSamples.Count -eq 0) {
            $report.guestBootSamples += Read-ControlledGuestBootSample -Stage 'BEFORE_COMPLETED' -BootCompleted $bootValue -QemuStartedUtc $qemuStartedUtc
        }
        $emulatorProcess.Refresh()
        if ($emulatorProcess.HasExited) { throw 'The emulator exited while Android was booting.' }
        Start-Sleep -Seconds 2
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($boot.exitCode -ne 0 -or $bootValue -ne '1') { throw 'Android did not report boot completed within four minutes.' }
    if ($ControlledColdStart) {
        $report.emulatorBootEvidenceLines = @(Get-Content -LiteralPath $consoleLogPath | Where-Object {
            $_ -match '(?i)-no-snapshot-load|phase=SNAPSHOT_LOAD_\w+|phase=COLD_BOOT_\w+|cold boot because|forceColdBoot'
        })
        $report.vendorSnapshotSuccessMarkerObserved = @($report.emulatorBootEvidenceLines | Where-Object { $_ -match 'phase=SNAPSHOT_LOAD_SUCCESS' }).Count -gt 0
        $report.guestBootSamples += Read-ControlledGuestBootSample -Stage 'COMPLETED' -BootCompleted $bootValue -QemuStartedUtc $qemuStartedUtc
        $report.guestBootAssessment = Get-ControlledGuestBootAssessment $report.guestBootSamples
        $report.vendorSnapshotMarkerConflictsWithGuestEvidence = $report.vendorSnapshotSuccessMarkerObserved -and $report.guestBootAssessment.qualified
        if (-not $report.noSnapshotLoadFlagObserved -or -not $report.guestBootAssessment.qualified) {
            throw 'Guest cold boot was not independently qualified by boot_completed transition, uptime versus new QEMU, and available boot identity; no APK was installed.'
        }
    }
    foreach ($property in @('ro.product.model', 'ro.product.manufacturer', 'ro.build.display.id', 'ro.build.version.release',
        'ro.build.version.sdk', 'ro.build.version.incremental', 'ro.product.cpu.abi', 'ro.product.cpu.abilist',
        'ro.dalvik.vm.native.bridge', 'ro.hardware')) {
        $value = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'getprop', $property)
        Require-AdbSuccess $value ('Emulator property ' + $property)
        $report.systemProperties[$property] = $value.standardOutput.Trim()
    }
    if ($OpenXrProbe) {
        $abiList = @($report.systemProperties['ro.product.cpu.abilist'] -split ',')
        if ($report.systemProperties['ro.product.cpu.abi'] -ne 'x86_64' -or
            $abiList -notcontains 'arm64-v8a' -or
            [string]::IsNullOrWhiteSpace($report.systemProperties['ro.dalvik.vm.native.bridge'])) {
            throw 'The emulator has not advertised arm64 ABI translation; no ARM64 APK was installed.'
        }
        $report.arm64TranslationAdvertised = $true
        $report.nativeBridge = $report.systemProperties['ro.dalvik.vm.native.bridge']
    }
    elseif ($report.systemProperties['ro.product.cpu.abi'] -ne 'x86_64') {
        throw 'Emulator primary ABI is not x86_64; no APK was installed.'
    }

    if ($PrelaunchControllerRight) {
        $beforeEnvelope = Invoke-TestServerRequest -Operation 'get_state'
        $beforeState = $beforeEnvelope.data
        $modeCapability = $beforeState.capabilities.PSObject.Properties['interaction_mode_control_v1']
        if ($beforeEnvelope.protocolVersion -ne 1 -or $beforeState.uiControlEnabled -ne $true -or
            $null -eq $modeCapability -or $modeCapability.Value.supported -ne $true -or $modeCapability.Value.version -ne 1) {
            throw 'Test Server protocol, UI control gate or interaction-mode capability did not meet the documented preflight.'
        }
        Assert-NoActiveHostInput $beforeState
        $report.prelaunchControllerDiagnostic = [ordered]@{
            status = 'PREFLIGHT_PASSED'
            hostStateBefore = [ordered]@{
                uiControlEnabled = [bool]$beforeState.uiControlEnabled
                interaction = $beforeState.interaction
                inputAction = $beforeState.inputAction
                handInput = $beforeState.handInput
                gazeInput = $beforeState.gazeInput
                capability = $modeCapability.Value
            }
            modeChangeAccepted = $false
            guestAcknowledged = $null
            hostStateAfter = $null
            launchGateObserved = $false
        }
        $modeEnvelope = Invoke-TestServerRequest -Operation 'set_interaction_mode' -Mode 'controller_right'
        $report.prelaunchControllerDiagnostic.modeChangeAccepted = [bool]$modeEnvelope.data.accepted
        $report.prelaunchControllerDiagnostic.guestAcknowledged = $modeEnvelope.data.guestAcknowledged
        $afterEnvelope = Invoke-TestServerRequest -Operation 'get_state'
        $afterState = $afterEnvelope.data
        Assert-NoActiveHostInput $afterState
        $report.prelaunchControllerDiagnostic.hostStateAfter = [ordered]@{
            uiControlEnabled = [bool]$afterState.uiControlEnabled
            interaction = $afterState.interaction
            inputAction = $afterState.inputAction
            handInput = $afterState.handInput
            gazeInput = $afterState.gazeInput
        }
        $immediateModeMatches = $afterState.interaction.mode -eq 'controller' -and $afterState.interaction.onlineHand -eq 1 -and
            $afterState.interaction.trackingMode -eq 0
        if ($modeEnvelope.data.accepted -ne $true -or $modeEnvelope.data.mode -ne 'controller_right' -or
            $modeEnvelope.data.onlineHand -ne 1 -or $modeEnvelope.data.trackingMode -ne 0 -or
            $afterEnvelope.protocolVersion -ne 1 -or $afterState.uiControlEnabled -ne $true -or
            (-not $ControlledColdStart -and -not $immediateModeMatches)) {
            throw 'Host did not accept and report controller_right mode before the single app launch.'
        }
        $report.prelaunchControllerDiagnostic.status = if ($modeEnvelope.data.guestAcknowledged -eq $true) {
            'HOST_MODE_CHANGED_GUEST_ACKNOWLEDGED'
        } else {
            'HOST_MODE_CHANGED_GUEST_ACKNOWLEDGMENT_UNAVAILABLE'
        }
    }

    $existing = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'pm', 'path', $packageId)
    $report.packageAlreadyInstalled = $existing.exitCode -eq 0 -and $existing.standardOutput.Contains('package:')
    $existingStop = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'am', 'force-stop', $packageId)
    Require-AdbSuccess $existingStop 'Pre-install package stop'
    $install = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'install', '-r', $apkFullPath) -TimeoutSeconds 180
    Require-AdbSuccess $install 'APK installation'
    if ($install.standardOutput -notmatch '(?m)^Success\s*$') { throw 'ADB install did not report Success.' }
    $report.installSucceeded = $true
    $report.installOutput = $install.standardOutput.Trim()

    $packagePath = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'pm', 'path', $packageId)
    Require-AdbSuccess $packagePath 'Installed package path query'
    if ($packagePath.standardOutput -notmatch '(?m)^package:.+\.apk\s*$') { throw 'Installed package path was not returned.' }
    $report.installedPackagePath = $packagePath.standardOutput.Trim()
    $packageDump = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'dumpsys', 'package', $packageId)
    Require-AdbSuccess $packageDump 'Installed package dump'
    [IO.File]::WriteAllText($packageDumpPath, $packageDump.standardOutput, [Text.UTF8Encoding]::new($false))
    $report.packageDumpSha256 = (Get-FileHash -LiteralPath $packageDumpPath -Algorithm SHA256).Hash
    $resolvedActivity = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'cmd', 'package', 'resolve-activity', '--brief',
        '-a', 'android.intent.action.MAIN', '-c', 'android.intent.category.LAUNCHER', $packageId)
    Require-AdbSuccess $resolvedActivity 'Launch activity resolution'
    $componentPattern = '(?m)^' + [regex]::Escape($packageId) + '/[A-Za-z0-9_.$]+\s*$'
    $componentMatches = @([regex]::Matches($resolvedActivity.standardOutput, $componentPattern) | ForEach-Object { $_.Value.Trim() })
    if ($componentMatches.Count -ne 1 -or $componentMatches[0] -ne $expectedComponent) {
        throw 'The installed package did not resolve to the expected UnityPlayerActivity.'
    }
    $report.activityComponent = $componentMatches[0]

    if ($ControlledColdStart) {
        $report.coldStartPreflight = @()
        $stableSamples = 0
        $previousFocus = ''
        for ($sampleIndex = 0; $sampleIndex -lt 6 -and $stableSamples -lt 3; $sampleIndex++) {
            if ($sampleIndex -gt 0) { Start-Sleep -Milliseconds 2500 }
            $settledState = (Invoke-TestServerRequest -Operation 'get_state').data
            Assert-NoActiveHostInput $settledState
            $modeSettled = $settledState.uiControlEnabled -eq $true -and
                $settledState.interaction.mode -eq 'controller' -and $settledState.interaction.onlineHand -eq 1 -and
                $settledState.interaction.trackingMode -eq 0
            $beforeLaunchActivity = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'dumpsys', 'activity', 'activities') -TimeoutSeconds 5
            Require-AdbSuccess $beforeLaunchActivity 'Prelaunch Guest activity state'
            $focus = Get-PrimaryGuestFocus $beforeLaunchActivity.standardOutput
            $stableSamples = if ($modeSettled -and $focus -and $focus -eq $previousFocus) { $stableSamples + 1 }
                elseif ($modeSettled -and $focus) { 1 } else { 0 }
            $report.coldStartPreflight += [ordered]@{
                utc = [DateTime]::UtcNow.ToString('o'); hostControllerRight = $modeSettled; primaryFocus = $focus; stableSamples = $stableSamples
            }
            $previousFocus = $focus
        }
        if ($stableSamples -lt 3) { throw 'The Host mode and Guest foreground activity did not settle; no app launch was sent.' }
        $prelaunchBoot = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'getprop', 'sys.boot_completed') -TimeoutSeconds 4
        Require-AdbSuccess $prelaunchBoot 'Prelaunch boot_completed query'
        $report.guestBootSamples += Read-ControlledGuestBootSample -Stage 'PRELAUNCH' -BootCompleted $prelaunchBoot.standardOutput.Trim() -QemuStartedUtc $qemuStartedUtc
        $report.guestBootAssessment = Get-ControlledGuestBootAssessment $report.guestBootSamples
        $report.vendorSnapshotMarkerConflictsWithGuestEvidence = $report.vendorSnapshotSuccessMarkerObserved -and $report.guestBootAssessment.qualified
        if (-not $report.guestBootAssessment.qualified) { throw 'Guest boot evidence changed before the launch; no app launch was sent.' }
        $prelaunchPid = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'pidof', $packageId) -TimeoutSeconds 5
        if ($prelaunchPid.exitCode -ne 1 -or $prelaunchPid.standardOutput.Trim() -or $prelaunchPid.standardError.Trim()) {
            throw 'The target package is already running or its prelaunch process state is unknown.'
        }
        $report.noTargetPidBeforeLaunch = $true
        $report.launchStartedUtc = [DateTime]::UtcNow.ToString('o')
        $launchDeadline = [DateTime]::UtcNow.AddSeconds($ObserveSeconds)
        $report.launchObservationDeadlineUtc = $launchDeadline.ToString('o')
        $report.launchAttempts++
        $launch = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'am', 'start', '-W',
            '-a', 'android.intent.action.MAIN', '-c', 'android.intent.category.LAUNCHER', '-n', $expectedComponent) -TimeoutSeconds ([Math]::Min(20, $ObserveSeconds - 7))
    }
    else {
        $report.launchAttempts++
        $launch = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'am', 'start', '-S', '-W', '-n', $expectedComponent) -TimeoutSeconds 60
    }
    Require-AdbSuccess $launch 'Unity activity launch'
    if ($launch.standardOutput -notmatch '(?m)^Status:\s*ok\s*$') { throw 'Android am start did not report Status: ok.' }
    $report.launchSucceeded = $true
    $appLaunched = $true
    $report.launchOutput = $launch.standardOutput.Trim()
    $report.launchState = [regex]::Match($report.launchOutput, '(?im)^LaunchState:\s*([^\r\n]+)').Groups[1].Value.Trim()
    if ($launch.standardOutput -match '(?im)^Warning: Activity not started because the\s+current activity is being kept for the user\.') {
        $report.launchWarning = if ($PrelaunchControllerRight) {
            'Android reported START_SWITCHES_CANCELED after the documented controller_right Host-mode change; this diagnostic will not retry through Launcher UI.'
        } else {
            'Android reported START_SWITCHES_CANCELED; a launcher-intent fallback will be tried and recorded.'
        }
        if ($PrelaunchControllerRight) { $report.prelaunchControllerDiagnostic.launchGateObserved = $true }
    }
    if ($ControlledColdStart) {
        $report.coldStartQualification = if ($report.launchWarning -or $report.launchState -ne 'COLD') {
            'INCONCLUSIVE_LAUNCH_GATED_OR_NOT_COLD'
        } else { 'COLD_LAUNCH_REPORTED' }
    }

    $pidTimeout = if ($ControlledColdStart) { 3 } else { 60 }
    $pidQuery = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'pidof', $packageId) -TimeoutSeconds $pidTimeout
    $processIds = @($pidQuery.standardOutput.Trim() -split '\s+' | Where-Object { $_ -match '^\d+$' })
    if ($processIds.Count -eq 0 -and $PrelaunchControllerRight) {
        $launchWaitDeadline = if ($ControlledColdStart) { $launchDeadline.AddSeconds(-10) } else { [DateTime]::UtcNow.AddSeconds(30) }
        while ($processIds.Count -eq 0 -and [DateTime]::UtcNow -lt $launchWaitDeadline) {
            Start-Sleep -Milliseconds 500
            $pidQuery = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'pidof', $packageId) -TimeoutSeconds $pidTimeout
            $processIds = @($pidQuery.standardOutput.Trim() -split '\s+' | Where-Object { $_ -match '^\d+$' })
        }
    }
    if ($processIds.Count -eq 0 -and -not $PrelaunchControllerRight) {
        $report.launchAttempts++
        $fallback = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'monkey', '-p', $packageId, '-c', 'android.intent.category.LAUNCHER', '1') -TimeoutSeconds 60
        $report.launcherFallback = [ordered]@{ exitCode = $fallback.exitCode; standardOutput = $fallback.standardOutput.Trim(); standardError = $fallback.standardError.Trim() }
        if ($fallback.exitCode -eq 0) {
            Start-Sleep -Seconds 2
            $pidQuery = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'pidof', $packageId)
            $processIds = @($pidQuery.standardOutput.Trim() -split '\s+' | Where-Object { $_ -match '^\d+$' })
        }
    }
    if ($processIds.Count -ne 1) {
        if ($PrelaunchControllerRight) {
            $report.launchSucceeded = $false
            $report.prelaunchControllerDiagnostic.status = 'HOST_MODE_CHANGED_GUEST_LAUNCH_NOT_OBSERVED'
        }
        throw 'Expected exactly one running package process after activity launch.'
    }
    $firstAppPid = $processIds[0]
    $report.appPid = $firstAppPid
    $deadline = if ($ControlledColdStart) { $launchDeadline.AddSeconds(-10) } else { [DateTime]::UtcNow.AddSeconds($ObserveSeconds) }
    while ([DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Seconds 1
        $alive = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'pidof', $packageId) -TimeoutSeconds $pidTimeout
        if ($alive.exitCode -ne 0 -or $alive.standardOutput.Trim() -ne $firstAppPid) { throw 'The Unity package process exited or restarted during the observation interval.' }
    }
    $report.processObservationEndedUtc = [DateTime]::UtcNow.ToString('o')
    $report.processRemainedAlive = $true

    $activityTimeout = if ($ControlledColdStart) { 3 } else { 60 }
    $activity = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'dumpsys', 'activity', 'activities') -TimeoutSeconds $activityTimeout
    Require-AdbSuccess $activity 'Running activity dump'
    [IO.File]::WriteAllText($activityDumpPath, $activity.standardOutput, [Text.UTF8Encoding]::new($false))
    $report.activityDumpSha256 = (Get-FileHash -LiteralPath $activityDumpPath -Algorithm SHA256).Hash
    $activityPattern = '(?im)^.*(?:topResumedActivity|mResumedActivity|ResumedActivity|mFocusedApp).*' + [regex]::Escape($packageId) + '/.*$'
    $report.resumedActivityLines = @([regex]::Matches($activity.standardOutput, $activityPattern) | ForEach-Object Value)
    $report.resumedActivityObserved = $report.resumedActivityLines.Count -gt 0
    $report.primaryFocusedComponentAfter = Get-PrimaryGuestFocus $activity.standardOutput
    Invoke-GardenGuestTapProbe
    if ($GardenRoomObserveSeconds -gt 0 -and $report.gardenRoomLoopback.mappingVerified -and
        @($report.guestTapProbe.steps).Count -eq @($guestTapPlan.steps).Count -and
        @($report.guestTapProbe.steps | Where-Object { $_.actionState.state -ne 'completed' }).Count -eq 0) {
        $observation = [ordered]@{
            startedUtc = [DateTime]::UtcNow.ToString('o')
            requestedSeconds = $GardenRoomObserveSeconds
            hostAtStart = Get-GardenRoomHostEndpoint
            guestAtStart = Get-GardenGuestProcessState
            guestAtEnd = $null
            finalScreenshot = $null
            endedUtc = $null
            boundary = 'Bounded period for visible Windows editor interaction; the runner does not assert any Guest menu hit or edit.'
        }
        $report.gardenRoomLoopback.manualObservation = $observation
        Assert-GardenRoomGuestFocus $observation.guestAtStart
        Write-Output ('Garden room tap plan dispatched; Windows editor observation window open for ' + $GardenRoomObserveSeconds + ' seconds.')
        Start-Sleep -Seconds $GardenRoomObserveSeconds
        $observation.guestAtEnd = Get-GardenGuestProcessState
        Assert-GardenRoomGuestFocus $observation.guestAtEnd
        $observation.finalScreenshot = Save-GardenGuestScreenshot -Stage 'after-room-observation'
        $observation.endedUtc = [DateTime]::UtcNow.ToString('o')
    }
    if ($ControlledColdStart) {
        $appStopAttempted = $true
        Stop-EmulatorSmokeApp -TimeoutSeconds 3
        $report.launchWithinObservationBudget = if ($ProbeGardenGuestTap -or $CaptureGardenGuestScreenshot) {
            $true
        } else {
            [DateTimeOffset]::Parse($report.appStopCommandEndedUtc).UtcDateTime -le $launchDeadline
        }
        if ($ProbeGardenGuestTap -or $CaptureGardenGuestScreenshot) {
            $report.launchWithinObservationBudgetBoundary = 'Guest tap/screenshot probe intentionally runs after the bounded cold-start observation; the probe timing is recorded separately.'
        }
    }

    $pidLogCaptureAttempted = $true
    $logcat = Save-EmulatorLogcat -AppPid $firstAppPid
    if ($ControlledColdStart) {
        $systemLogCaptureAttempted = $true
        $null = Save-EmulatorLogcat
    }
    if (-not $report.resumedActivityObserved -and -not $ControlledColdStart) { throw 'No resumed/focused Unity package activity was observed.' }
    if ($OpenXrProbe) {
        $report.openXrDiagnosticLines = @([regex]::Matches($logcat.standardOutput,
            '(?im)^.*(?:xrCreateInstance|XR_ERROR_|OpenXR Runtime Info|OpenXR Provider Info|Requested feature extensions|Available Runtime Extensions|Permission Denial.*openxr|\[FAILURE\]).*$') |
            Select-Object -First 120 | ForEach-Object Value)
    }
    $report.unityStartupLines = @([regex]::Matches($logcat.standardOutput,
        '(?im)^.*(?:JIANGNAN_XR_CHUNK|(?:I|D|W|E)\s+Unity\s*:.*(?:Unity|Initialize|GfxDevice|graphics|Renderer|Vulkan|OpenGL|IL2CPP|Built from|Company Name|Product Name|Version)).*$',
        [Text.RegularExpressions.RegexOptions]::None) | ForEach-Object Value)
    $report.unityEngineLogLines = @($report.unityStartupLines)
    $report.unityPlayerEvidenceLines = @()
    if ($PicoGardenRoomCandidate) {
        $report.unityPlayerEvidenceLines = @([regex]::Matches($logcat.standardOutput,
            '(?im)^.*(?:IL2CPP\s*:\s*JNI_OnLoad|on(?:Create|Resume)\s+com\.unity3d\.player\.UnityPlayerActivity).*$',
            [Text.RegularExpressions.RegexOptions]::None) | ForEach-Object Value)
        $report.unityStartupLines = @($report.unityEngineLogLines + $report.unityPlayerEvidenceLines)
    }
    $startupEvidence = Get-GardenStartupEvidence -LogText $logcat.standardOutput -ResumedActivity $report.resumedActivityObserved
    $report.il2cppJniLoaded = @($report.unityPlayerEvidenceLines | Where-Object { $_ -match 'IL2CPP\s*:\s*JNI_OnLoad' }).Count -gt 0
    $report.unityEngineLogObserved = $startupEvidence.unityEngineLogObserved
    $report.appNativeStartupObserved = $PicoGardenRoomCandidate -and $startupEvidence.appNativeStartupObserved
    $report.unityStartupLogObserved = if ($PicoGardenRoomCandidate) { $report.appNativeStartupObserved } else { $startupEvidence.unityStartupObserved }
    $report.unityStartupEvidenceKind = $startupEvidence.evidenceKind
    if ($PicoGardenRoomCandidate) {
        $report.unityStartupEvidenceBoundary = 'Activity resume plus IL2CPP JNI_OnLoad verifies native Unity app startup only. Without Unity engine log markers it does not prove scene initialization, rendered frames, XR, input or interaction.'
        $report.gardenSceneCallbacks = @(Get-GardenSceneCallbacks -LogText $logcat.standardOutput -ExpectedBuildGuid ([string]$buildManifest.buildGuid))
    }
    if ($OpenXrProbe -and (-not $PicoGardenRoomCandidate -or $report.gardenSceneCallbacks.Count -gt 0)) {
        $xrChunksBySample = @{}
        foreach ($match in [regex]::Matches($logcat.standardOutput,
                '(?m)JIANGNAN_XR_CHUNK (?<json>\{.*\})\s*$')) {
            try {
                $chunk = $match.Groups['json'].Value | ConvertFrom-Json
                if (-not $xrChunksBySample.ContainsKey([string]$chunk.sample)) {
                    $xrChunksBySample[[string]$chunk.sample] = [Collections.Generic.List[object]]::new()
                }
                $xrChunksBySample[[string]$chunk.sample].Add($chunk)
            }
            catch { $report.xrProbeParseErrors += ('Invalid XR probe chunk: ' + $_.Exception.Message) }
        }
        $xrObservations = [Collections.Generic.List[object]]::new()
        foreach ($sampleKey in $xrChunksBySample.Keys) {
            $sampleChunks = @($xrChunksBySample[$sampleKey] | Sort-Object part)
            if ($sampleChunks.Count -eq 0 -or $sampleChunks[0].count -lt 1 -or $sampleChunks[0].count -gt 32 -or
                $sampleChunks.Count -ne $sampleChunks[0].count) {
                $report.xrProbeParseErrors += ('Incomplete XR probe sample ' + $sampleKey + '.')
                continue
            }
            $validParts = $true
            for ($partIndex = 0; $partIndex -lt $sampleChunks.Count; $partIndex++) {
                if ($sampleChunks[$partIndex].part -ne $partIndex -or
                    $sampleChunks[$partIndex].count -ne $sampleChunks.Count -or
                    [string]$sampleChunks[$partIndex].sample -ne $sampleKey) {
                    $validParts = $false
                    break
                }
            }
            if (-not $validParts) {
                $report.xrProbeParseErrors += ('Invalid or duplicate XR probe part indices for sample ' + $sampleKey + '.')
                continue
            }
            $encoded = ($sampleChunks | ForEach-Object data) -join ''
            try {
                $jsonBytes = [Convert]::FromBase64String($encoded)
                $jsonText = [Text.Encoding]::UTF8.GetString($jsonBytes)
                $observation = $jsonText | ConvertFrom-Json
                if ([string]$observation.sampleCount -ne $sampleKey -or -not $observation.buildGuid) {
                    throw 'Decoded observation does not match its chunk sample identity.'
                }
                if ($PicoGardenRoomCandidate -and $observation.buildGuid -ine $buildManifest.buildGuid) {
                    throw 'Decoded Garden XR observation does not match the selected APK build GUID.'
                }
                $xrObservations.Add($observation)
            }
            catch { $report.xrProbeParseErrors += ('Invalid encoded XR probe sample ' + $sampleKey + ': ' + $_.Exception.Message) }
        }
        $report.xrProbeMarkerCount = $xrObservations.Count
        $report.xrRuntimeObservations = @($xrObservations | ForEach-Object {
            [ordered]@{
                buildGuid = $_.buildGuid
                elapsedSeconds = $_.elapsedSeconds
                sampleCount = $_.sampleCount
                displaySubsystemCount = $_.displaySubsystemCount
                runningDisplaySubsystemCount = $_.runningDisplaySubsystemCount
                inputSubsystemCount = $_.inputSubsystemCount
                runningInputSubsystemCount = $_.runningInputSubsystemCount
                cameraStereoEnabled = $_.cameraStereoEnabled
                headTracked = $_.headTracked
                headPositionAvailable = $_.headPositionAvailable
                headPositionMeters = $_.headPositionMeters
                headRotationAvailable = $_.headRotationAvailable
                headRotation = $_.headRotation
                leftHandTracked = $_.leftHandTracked
                leftHandPositionAvailable = $_.leftHandPositionAvailable
                leftHandPositionMeters = $_.leftHandPositionMeters
                leftTriggerAvailable = $_.leftTriggerAvailable
                leftTrigger = $_.leftTrigger
                leftThumbstickAvailable = $_.leftThumbstickAvailable
                leftThumbstick = $_.leftThumbstick
                rightHandTracked = $_.rightHandTracked
                rightHandPositionAvailable = $_.rightHandPositionAvailable
                rightHandPositionMeters = $_.rightHandPositionMeters
                rightTriggerAvailable = $_.rightTriggerAvailable
                rightTrigger = $_.rightTrigger
                rightThumbstickAvailable = $_.rightThumbstickAvailable
                rightThumbstick = $_.rightThumbstick
            }
        })
        $report.xrDisplayObservedRunning = @($xrObservations | Where-Object { $_.runningDisplaySubsystemCount -gt 0 }).Count -gt 0
        $report.xrInputObservedRunning = @($xrObservations | Where-Object { $_.runningInputSubsystemCount -gt 0 }).Count -gt 0
        $report.xrHeadTrackingObserved = @($xrObservations | Where-Object { $_.headTracked }).Count -gt 0
        $report.xrControllerTrackingObserved = @($xrObservations | Where-Object {
            $_.leftHandTracked -or $_.rightHandTracked
        }).Count -gt 0
        if ($xrObservations.Count -eq 0 -and -not $PicoGardenRoomCandidate) { throw 'The Unity process remained active but emitted no XR probe marker records.' }
        $report.xrGuestRuntimeClassification = if ($report.xrDisplayObservedRunning -and $report.xrInputObservedRunning -and $report.xrHeadTrackingObserved) {
            'XR_DISPLAY_INPUT_AND_HEAD_TRACKING_OBSERVED_IN_EMULATOR_GUEST'
        }
        elseif ($report.xrDisplayObservedRunning -and $report.xrInputObservedRunning) {
            'XR_DISPLAY_AND_INPUT_SUBSYSTEM_RUNNING_BUT_HEAD_TRACKING_NOT_OBSERVED'
        }
        elseif ($report.xrDisplayObservedRunning) {
            'XR_DISPLAY_SUBSYSTEM_RUNNING_INPUT_NOT_OBSERVED'
        }
        else {
            'UNITY_GUEST_RUNNING_BUT_OPENXR_DISPLAY_NOT_OBSERVED'
        }
    }
    elseif ($PicoGardenRoomCandidate) {
        $report.xrGuestRuntimeClassification = if ($buildManifest.buildGuid -and [int]$buildManifest.versionCode -ge 6) {
            'NO_MATCHING_GARDEN_SCENE_CALLBACK_OR_GUEST_XR_SAMPLES_OBSERVED'
        } else { 'NOT_INSTRUMENTED_IN_GARDEN_APP; app startup smoke only' }
    }
    $report.packageCrashLines = @([regex]::Matches($logcat.standardOutput,
        '(?im)^.*(?:FATAL EXCEPTION|Fatal signal|SIGSEGV|SIGABRT|ANR in ' + [regex]::Escape($packageId) + '|Unable to start activity|Unable to instantiate activity|UnsatisfiedLinkError|DllNotFoundException).*$',
        [Text.RegularExpressions.RegexOptions]::None) | ForEach-Object Value)
    $report.packageCrashLogObserved = $report.packageCrashLines.Count -gt 0
    if ($report.packageCrashLogObserved) { throw 'Package logcat contains a crash/linker/startup failure signature.' }
    if ($PicoGardenRoomCandidate) {
        if (-not $report.appNativeStartupObserved -and (-not $ControlledColdStart -or $report.primaryFocusedComponentAfter -eq $expectedComponent)) {
            throw 'The app activity remained active, but IL2CPP native startup was not observed.'
        }
    }
    elseif (-not $report.unityStartupLogObserved) { throw 'The app activity remained active, but Unity engine startup logs were not observed.' }
    if ((Get-FileHash -LiteralPath $apkFullPath -Algorithm SHA256).Hash -ne $report.apkSha256) { throw 'The input APK changed during emulator testing.' }

    $report.status = if ($ControlledColdStart -and ($report.coldStartQualification -ne 'COLD_LAUNCH_REPORTED' -or
        $report.primaryFocusedComponentAfter -ne $expectedComponent -or -not $report.launchWithinObservationBudget)) {
        'ANDROID_XR_COLD_START_INCONCLUSIVE_LAUNCH_OR_FOREGROUND'
    }
    elseif ($PicoGardenRoomCandidate) {
        if (@($report.gardenSceneCallbacks | Where-Object stage -eq 'scene_start').Count -gt 0) { 'ANDROID_GARDEN_SCENE_START_CALLBACK_OBSERVED_XR_INTERACTION_UNVERIFIED' }
        elseif ($report.unityEngineLogObserved) { 'ANDROID_GARDEN_ENGINE_LOG_STARTUP_PASSED_XR_INTERACTION_UNVERIFIED' }
        else { 'ANDROID_GARDEN_ACTIVITY_IL2CPP_STARTUP_OBSERVED_ENGINE_LOG_UNAVAILABLE_XR_INTERACTION_UNVERIFIED' }
    }
    elseif ($OpenXrProbe) {
        if ($report.xrDisplayObservedRunning -and $report.xrInputObservedRunning -and $report.xrHeadTrackingObserved) {
            'ANDROID_STARTUP_PASSED_XR_GUEST_TRACKING_OBSERVED_NOT_DEVICE_ACCEPTANCE'
        }
        else { 'ANDROID_STARTUP_PASSED_XR_ACCEPTANCE_NOT_PASSED' }
    }
    else { 'SOFTWARE_SMOKE_PASSED' }
    Write-Output ('Emulator APK install and Unity activity/process checks passed: ' + $packageId)
}
catch {
    $report.status = 'FAILED'
    $report.error = $_.Exception.ToString()
    if ($ownedSerialVerified -and -not $ControlledColdStart) {
        try {
            if ($OpenXrProbe) {
                $failureLogcat = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'logcat', '-b', 'all', '-d', '-v', 'threadtime')
            }
            else {
                $failureLogcat = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'logcat', '-d', '-v', 'threadtime', '-s', 'Unity:*', 'AndroidRuntime:*', 'ActivityTaskManager:*', 'ActivityManager:*', 'linker:*')
            }
            [IO.File]::WriteAllText($systemLogcatPath, $failureLogcat.standardOutput, [Text.UTF8Encoding]::new($false))
            $report.systemLogcat = [IO.Path]::GetRelativePath($workspaceRoot, $systemLogcatPath)
            $report.systemLogcatSha256 = (Get-FileHash -LiteralPath $systemLogcatPath -Algorithm SHA256).Hash
            $report.failureLogcatCommandExitCode = $failureLogcat.exitCode
            if ($OpenXrProbe) {
                $report.systemOpenXrDiagnosticLines = @([regex]::Matches($failureLogcat.standardOutput,
                    '(?im)^.*(?:xrCreateInstance|OpenXR Runtime Info|OpenXR Provider Info|Requested feature extensions|Available Runtime Extensions|\[FAILURE\]).*$') |
                    Select-Object -First 120 | ForEach-Object Value)
                $report.systemOpenXrDiagnosticScope = 'All Android processes. Diagnostic context only; never used to pass guest XR checks.'
            }
        }
        catch { $report.cleanupErrors += ('Failure logcat capture: ' + $_.Exception.Message) }
        try {
            $failureActivity = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'dumpsys', 'activity', 'activities')
            [IO.File]::WriteAllText($activityDumpPath, $failureActivity.standardOutput, [Text.UTF8Encoding]::new($false))
            $report.activityDumpSha256 = (Get-FileHash -LiteralPath $activityDumpPath -Algorithm SHA256).Hash
            $report.failureActivityLines = @([regex]::Matches($failureActivity.standardOutput, '(?im)^.*(?:topResumedActivity|mResumedActivity|ResumedActivity|mFocusedApp|com\.jiangnan\.emulatorsmoke).*$', [Text.RegularExpressions.RegexOptions]::None) | ForEach-Object Value)
        }
        catch { $report.cleanupErrors += ('Failure activity capture: ' + $_.Exception.Message) }
    }
}
finally {
    if ($useGardenRoomLoopback -and $report.gardenRoomLoopback.createAttempted) {
        try { Remove-GardenRoomLoopback }
        catch { $report.cleanupErrors += ('Garden Room reverse cleanup: ' + $_.Exception.Message) }
    }
    if ($ownedSerialVerified -and $ControlledColdStart -and $report.launchAttempts -eq 1 -and -not $firstAppPid) {
        try {
            $failedLaunchPid = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'pidof', $packageId) -TimeoutSeconds 2
            if ($failedLaunchPid.exitCode -eq 0 -and $failedLaunchPid.standardOutput.Trim() -match '^\d+$') {
                $firstAppPid = $failedLaunchPid.standardOutput.Trim()
                $report.appPid = $firstAppPid
                $report.appPidCapturedForFailureDiagnostics = $true
            }
        }
        catch { $report.failurePidQueryError = $_.Exception.Message }
    }
    if ($ownedSerialVerified -and -not $appStopAttempted) {
        try { Stop-EmulatorSmokeApp -TimeoutSeconds $(if ($ControlledColdStart) { 3 } else { 60 }) }
        catch { $report.cleanupErrors += ('Package stop: ' + $_.Exception.Message) }
    }
    if ($ownedSerialVerified -and $ControlledColdStart) {
        if ($launchDeadline -and $report.appStopCommandEndedUtc) {
            $report.launchWithinObservationBudget = [DateTimeOffset]::Parse($report.appStopCommandEndedUtc).UtcDateTime -le $launchDeadline
        }
        if ($firstAppPid -and -not $pidLogCaptureAttempted) {
            try { $null = Save-EmulatorLogcat -AppPid $firstAppPid }
            catch { $report.pidLogCaptureError = $_.Exception.Message }
        }
        if (-not $systemLogCaptureAttempted) {
            try { $null = Save-EmulatorLogcat }
            catch { $report.systemLogCaptureError = $_.Exception.Message }
        }
        if ($report.coldStartQualification -eq 'INCONCLUSIVE_LAUNCH_GATED_OR_NOT_COLD' -and $report.status -eq 'FAILED') {
            $report.status = 'ANDROID_XR_COLD_START_INCONCLUSIVE_LAUNCH_OR_FOREGROUND'
        }
    }
    if ($ownedSerialVerified) {
        try {
            $killEmulator = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'emu', 'kill')
            $report.emulatorStopExitCode = $killEmulator.exitCode
        }
        catch { $report.cleanupErrors += ('Emulator stop request: ' + $_.Exception.Message) }
    }

    if ($null -ne $emulatorProcess) {
        $deadline = [DateTime]::UtcNow.AddSeconds(30)
        do {
            $emulatorProcess.Refresh()
            if ($emulatorProcess.HasExited) { break }
            Start-Sleep -Milliseconds 500
        } while ([DateTime]::UtcNow -lt $deadline)
    }
    try {
        $stoppedRecords = @(Stop-TaskOwnedPackageProcesses)
        $cleanupDeadline = [DateTime]::UtcNow.AddSeconds(10)
        do {
            $remaining = @(Get-PackageProcesses | Where-Object { $_.processId -notin $baselineProcessIds })
            $cleanupPorts = if ($PrelaunchControllerRight) { @(5038, 20178) } else { @(5038) }
            $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $cleanupPorts -ErrorAction SilentlyContinue)
            if ($remaining.Count -eq 0 -and $listeners.Count -eq 0) { break }
            $stoppedRecords += @(Stop-TaskOwnedPackageProcesses)
            Start-Sleep -Milliseconds 500
        } while ([DateTime]::UtcNow -lt $cleanupDeadline)
        $report.packageProcessesStoppedAfterRun = $stoppedRecords
        $report.remainingPackageProcesses = @(Get-PackageProcesses | Where-Object { $_.processId -notin $baselineProcessIds })
        $report.port5038ListenersAfterShutdown = @(Get-NetTCPConnection -State Listen -LocalPort 5038 -ErrorAction SilentlyContinue |
            Select-Object LocalAddress, LocalPort, OwningProcess)
        $report.port20178ListenersAfterShutdown = if ($PrelaunchControllerRight) {
            @(Get-NetTCPConnection -State Listen -LocalPort 20178 -ErrorAction SilentlyContinue | Select-Object LocalAddress, LocalPort, OwningProcess)
        } else { @() }
        $report.emulatorExited = @($report.remainingPackageProcesses | Where-Object name -in @('emulator.exe', 'qemu-system-x86_64.exe')).Count -eq 0
        $report.cleanupVerified = $report.remainingPackageProcesses.Count -eq 0 -and $report.port5038ListenersAfterShutdown.Count -eq 0 -and
            @($report.port20178ListenersAfterShutdown | Where-Object { $_ }).Count -eq 0
        if (-not $report.cleanupVerified) { $report.cleanupErrors += 'Task-owned emulator/ADB process or an owned listener remained after bounded cleanup.' }
    }
    catch { $report.cleanupErrors += ('Process cleanup: ' + $_.Exception.Message) }

    if ($null -ne $shellProcess) {
        try {
            $shellProcess.Refresh()
            if (-not $shellProcess.HasExited -and -not $shellProcess.WaitForExit(5000)) {
                $shellProcess.Kill()
                [void]$shellProcess.WaitForExit(5000)
            }
            $report.launcherExited = $shellProcess.HasExited
        }
        catch { $report.cleanupErrors += ('Launcher stop: ' + $_.Exception.Message) }
        finally { $shellProcess.Dispose() }
    }

    try {
        $report.defaultAdbKeyMetadataAfter = Get-DefaultAdbKeyMetadata
        if ($report.cleanupVerified -and (Test-Path -LiteralPath $runTemporaryRoot -PathType Container)) {
            Assert-WorkspacePath $runTemporaryRoot
            foreach ($entry in Get-ChildItem -LiteralPath $runTemporaryRoot -Recurse -Force) {
                if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing temporary cleanup across a reparse point.' }
            }
            Remove-Item -LiteralPath $runTemporaryRoot -Recurse -Force
            $report.temporaryDirectoryRemoved = $true
        }
    }
    catch { $report.cleanupErrors += ('Temporary cleanup: ' + $_.Exception.Message) }

    $report.cleanupComplete = $report.cleanupVerified -and $report.forceStopSucceeded -and
        $report.launcherExited -and $report.temporaryDirectoryRemoved -and
        (-not $useGardenRoomLoopback -or $report.gardenRoomLoopback.cleanup -in @('NOT_NEEDED', 'ABSENT_VERIFIED', 'REMOVED_VERIFIED'))
    if ($report.status -in @('SOFTWARE_SMOKE_PASSED','ANDROID_GARDEN_APP_STARTUP_PASSED_XR_INTERACTION_UNVERIFIED',
            'ANDROID_GARDEN_ENGINE_LOG_STARTUP_PASSED_XR_INTERACTION_UNVERIFIED',
            'ANDROID_GARDEN_SCENE_START_CALLBACK_OBSERVED_XR_INTERACTION_UNVERIFIED',
            'ANDROID_GARDEN_ACTIVITY_IL2CPP_STARTUP_OBSERVED_ENGINE_LOG_UNAVAILABLE_XR_INTERACTION_UNVERIFIED',
            'ANDROID_STARTUP_PASSED_XR_GUEST_TRACKING_OBSERVED_NOT_DEVICE_ACCEPTANCE',
            'ANDROID_STARTUP_PASSED_XR_ACCEPTANCE_NOT_PASSED') -and
        ($report.cleanupErrors.Count -gt 0 -or -not $report.cleanupComplete)) {
        $report.statusBeforeCleanupFailure = $report.status
        $report.status = 'SOFTWARE_CHECKS_PASSED_CLEANUP_FAILED'
    }
    if ($ControlledColdStart) {
        foreach ($command in $adbCommands) {
            if ($command.arguments -contains 'logcat' -and $command.exitCode -eq 0) {
                $command.outputLog = if (@($command.arguments | Where-Object { $_ -like '--pid=*' }).Count -gt 0) { $report.logcat } else { $report.systemLogcat }
                if ($command.outputLog) { $command.standardOutput = '' }
            }
        }
    }
    $report.adbCommands = @($adbCommands)
    $report.testServerRequests = @($testServerRequests)
    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
    Write-Output ('Emulator APK smoke report: ' + $reportPath)
}

if (($ControlledColdStart -and -not $report.unityEngineLogObserved -and -not @($report.gardenSceneCallbacks | Where-Object stage -eq 'scene_start').Count) -or
    $report.status -notin @('SOFTWARE_SMOKE_PASSED','ANDROID_STARTUP_PASSED_XR_GUEST_TRACKING_OBSERVED_NOT_DEVICE_ACCEPTANCE',
        'ANDROID_GARDEN_APP_STARTUP_PASSED_XR_INTERACTION_UNVERIFIED','ANDROID_GARDEN_ENGINE_LOG_STARTUP_PASSED_XR_INTERACTION_UNVERIFIED',
        'ANDROID_GARDEN_SCENE_START_CALLBACK_OBSERVED_XR_INTERACTION_UNVERIFIED',
        'ANDROID_GARDEN_ACTIVITY_IL2CPP_STARTUP_OBSERVED_ENGINE_LOG_UNAVAILABLE_XR_INTERACTION_UNVERIFIED')) {
    throw ('Emulator APK smoke did not pass completely: ' + $report.status + '. Review ' + $reportPath)
}
