[CmdletBinding()]
param(
    [ValidateRange(3, 30)]
    [int]$ObserveSamples = 10,
    [string]$ExpectedSerial = 'PICO_DEVICE_SERIAL',
    [int]$ServerPort = 5037,
    [int]$ExpectedServerPid = 32880
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$adbPath = 'D:\AndroidSdk\Sdk\platform-tools\adb.exe'
$expectedAdbSha256 = '957E46B8615F7AF5B7292A2DDABE98D2E61940C3FB2B0545756507F080613E71'
$serverAddress = '127.0.0.1'
$packageId = 'com.jiangnan.zhichijiangnan'
$activityName = 'com.unity3d.player.UnityPlayerActivity'
$activityComponent = "$packageId/$activityName"
$apkPath = Join-Path $workspaceRoot 'Releases\Checkpoints\Garden-NONFINAL-20261210T062804009Z\Artifacts\Jiangnan-PICO-NONFINAL-v6-ARM64.apk'
$expectedApkSha256 = 'E3FB3FD51CF873516C40E398ACDAD4925E2F9899BF15D7E067124377E2411AD6'
$expectedApkBytes = 51214896
$integrityPath = Join-Path $workspaceRoot 'Releases\Checkpoints\Garden-NONFINAL-20261210T062804009Z\Evidence\Supplement\AndroidPackageIntegrity.json'
$integritySha256 = '61DD35C6B811A8604073CE0B7907D38766716EFF038661E99629E243FFBE9E23'
$deviceInventoryPath = Join-Path $workspaceRoot 'Documents\TestEvidence\ExistingPicoAdb-20261211T100836235Z.json'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$logDirectory = Join-Path $workspaceRoot ('Logs\PhysicalPicoGardenCandidate\' + $runId)
$temporaryDirectory = Join-Path $workspaceRoot ('.agent_tmp\physical-pico-garden-candidate\' + $runId)
$privateProfile = Join-Path $workspaceRoot '.private\physical-pico-user'
$reportDirectory = Join-Path $workspaceRoot 'Documents\TestEvidence'
$reportPath = Join-Path $reportDirectory ('PhysicalPicoGardenCandidate-' + $runId + '.json')
$commandResults = [Collections.Generic.List[object]]::new()
$serverHash = $null
$launchAttempted = $false
$report = [ordered]@{
    kind = 'Physical PICO Garden v6 nonfinal candidate install and bounded startup observation'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    serial = $ExpectedSerial
    serverEndpoint = "$serverAddress`:$ServerPort"
    expectedServerPid = $ExpectedServerPid
    serverPid = $null
    adbPath = $adbPath
    adbSha256 = $expectedAdbSha256
    apkPath = [IO.Path]::GetRelativePath($workspaceRoot, $apkPath)
    expectedApkBytes = $expectedApkBytes
    expectedApkSha256 = $expectedApkSha256
    apkIntegrityEvidence = [IO.Path]::GetRelativePath($workspaceRoot, $integrityPath)
    apkIntegrityEvidenceSha256 = $integritySha256
    manifestPackage = $null
    manifestVersionCode = $null
    manifestMinSdk = $null
    manifestTargetSdk = $null
    deviceManufacturer = $null
    deviceModel = $null
    deviceDisplayBuild = $null
    deviceApiLevel = $null
    priorDeviceInventory = [IO.Path]::GetRelativePath($workspaceRoot, $deviceInventoryPath)
    appWasAbsentBeforeInstall = $false
    install = $null
    installedPackagePath = $null
    installedPackageDetails = $null
    installedVersionVerified = $false
    launch = $null
    applicationPid = $null
    pidSamples = @()
    activityState = $null
    appLogcat = $null
    xrMarkers = [ordered]@{ telemetryChunks = 0; displaySubsystemMarkers = 0; inputSubsystemMarkers = 0 }
    observationBoundary = 'Process survival and PID-bound log are startup evidence only; no human stereo, head/hand tracking, controller, comfort, LAN, or performance pass is claimed.'
    cleanup = $null
    commands = @()
    serverStartedOrStoppedByScript = $false
    packageUninstallPerformed = $false
    appDataCleared = $false
    deviceSettingsChanged = $false
    deviceOsChanged = $false
    humanVisualConfirmation = $false
    status = 'STARTING'
    errors = @()
    endedUtc = $null
    serverStillSame = $null
}

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $fullPath = [IO.Path]::GetFullPath($Path)
    if ($fullPath -ne $workspaceRoot -and -not $fullPath.StartsWith($workspaceRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside D:\VR_PICO: $fullPath"
    }
    $currentPath = $fullPath
    while ($currentPath) {
        if (Test-Path -LiteralPath $currentPath) {
            $entry = Get-Item -LiteralPath $currentPath -Force
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing a reparse point: $currentPath"
            }
        }
        if ($currentPath -eq $workspaceRoot) { break }
        $currentPath = [IO.Path]::GetDirectoryName($currentPath)
    }
}

function Assert-ServerIdentity {
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $ServerPort -ErrorAction SilentlyContinue | Where-Object LocalAddress -eq $serverAddress)
    if ($listeners.Count -ne 1) { throw "Expected one existing ADB listener at $serverAddress`:$ServerPort; found $($listeners.Count)." }
    if ([int]$listeners[0].OwningProcess -ne $ExpectedServerPid) { throw "ADB listener PID changed: $($listeners[0].OwningProcess); expected $ExpectedServerPid." }
    $processInfo = Get-CimInstance Win32_Process -Filter "ProcessId = $ExpectedServerPid"
    if ($null -eq $processInfo -or $processInfo.Name -ne 'adb.exe') { throw 'Expected ADB listener owner is not adb.exe.' }
    if ([IO.Path]::GetFullPath($processInfo.ExecutablePath) -ine [IO.Path]::GetFullPath($adbPath)) { throw "ADB listener executable mismatch: $($processInfo.ExecutablePath)" }
    if (-not (Test-Path -LiteralPath $adbPath -PathType Leaf)) { throw "ADB executable is missing: $adbPath" }
    $actualHash = (Get-FileHash -LiteralPath $adbPath -Algorithm SHA256).Hash
    if ($actualHash -cne $expectedAdbSha256) { throw "ADB executable SHA-256 mismatch: $actualHash" }
    if ($null -ne $script:serverHash -and $script:serverHash -cne $actualHash) { throw 'ADB executable hash changed during the run.' }
    $script:serverHash = $actualHash
    $script:report.serverPid = [int]$processInfo.ProcessId
}

function New-AdbStartInfo {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $adbPath
    $startInfo.WorkingDirectory = $workspaceRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $startInfo.ArgumentList.Add($argument) }
    $startInfo.Environment['TEMP'] = $temporaryDirectory
    $startInfo.Environment['TMP'] = $temporaryDirectory
    $startInfo.Environment['USERPROFILE'] = $privateProfile
    $startInfo.Environment['HOME'] = $privateProfile
    $startInfo.Environment['ANDROID_USER_HOME'] = Join-Path $privateProfile '.android'
    $startInfo.Environment['ANDROID_ADB_SERVER_PORT'] = [string]$ServerPort
    $startInfo.Environment.Remove('ADB_SERVER_SOCKET') | Out-Null
    return $startInfo
}

function Invoke-AdbProcess {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$Label,
        [int]$TimeoutSeconds = 30,
        [bool]$ReadOnly = $true,
        [switch]$AllowNonZero
    )
    Assert-WorkspacePath $logDirectory
    $startedUtc = [DateTime]::UtcNow.ToString('o')
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = New-AdbStartInfo -Arguments $Arguments
    try {
        [void]$process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            [void]$process.WaitForExit(5000)
            throw "ADB command timed out after ${TimeoutSeconds}s: $($Arguments -join ' ')"
        }
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        $safeLabel = $Label -replace '[^A-Za-z0-9_.-]', '_'
        $stdoutPath = Join-Path $logDirectory ($safeLabel + '.stdout.txt')
        $stderrPath = Join-Path $logDirectory ($safeLabel + '.stderr.txt')
        [IO.File]::WriteAllText($stdoutPath, $stdout, [Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText($stderrPath, $stderr, [Text.UTF8Encoding]::new($false))
        $result = [ordered]@{
            label = $Label
            arguments = @($Arguments)
            startedUtc = $startedUtc
            endedUtc = [DateTime]::UtcNow.ToString('o')
            exitCode = $process.ExitCode
            readOnly = $ReadOnly
            stdoutPath = [IO.Path]::GetRelativePath($workspaceRoot, $stdoutPath)
            stdoutBytes = ([Text.Encoding]::UTF8.GetByteCount($stdout))
            stdoutSha256 = (Get-FileHash -LiteralPath $stdoutPath -Algorithm SHA256).Hash
            stderrPath = [IO.Path]::GetRelativePath($workspaceRoot, $stderrPath)
            stderrBytes = ([Text.Encoding]::UTF8.GetByteCount($stderr))
            stderrSha256 = (Get-FileHash -LiteralPath $stderrPath -Algorithm SHA256).Hash
            stdout = $stdout
            stderr = $stderr
        }
        $script:commandResults.Add([pscustomobject]$result)
        if (-not $AllowNonZero -and $process.ExitCode -ne 0) {
            throw "ADB command failed with exit code $($process.ExitCode): $Label`n$stderr"
        }
        return [pscustomobject]$result
    }
    finally { $process.Dispose() }
}

function Invoke-GuardedAdb {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$Label,
        [int]$TimeoutSeconds = 30,
        [bool]$ReadOnly = $true,
        [switch]$AllowNonZero
    )
    Assert-ServerIdentity
    $serialCheck = Invoke-AdbProcess -Arguments @('-H', $serverAddress, '-P', [string]$ServerPort, '-s', $ExpectedSerial, 'get-serialno') -Label ($Label + '-serial-guard') -TimeoutSeconds 15
    if ($serialCheck.stdout.Trim() -cne $ExpectedSerial) { throw "Pinned serial check failed before ${Label}: $($serialCheck.stdout.Trim())" }
    Assert-ServerIdentity
    $result = Invoke-AdbProcess -Arguments (@('-H', $serverAddress, '-P', [string]$ServerPort, '-s', $ExpectedSerial) + $Arguments) -Label $Label -TimeoutSeconds $TimeoutSeconds -ReadOnly $ReadOnly -AllowNonZero:$AllowNonZero
    Assert-ServerIdentity
    return $result
}

function Save-Report {
    $script:report.commands = @($script:commandResults)
    $script:report.endedUtc = [DateTime]::UtcNow.ToString('o')
    try {
        Assert-ServerIdentity
        $script:report.serverStillSame = $true
    }
    catch {
        $script:report.serverStillSame = $false
        $script:report.errors += ('Final ADB server guard: ' + $_.Exception.Message)
    }
    Assert-WorkspacePath $reportPath
    [IO.File]::WriteAllText($reportPath, ($script:report | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
}

foreach ($path in @($logDirectory, $temporaryDirectory, $privateProfile, (Join-Path $privateProfile '.android'), $reportDirectory)) {
    Assert-WorkspacePath $path
    [IO.Directory]::CreateDirectory($path) | Out-Null
    Assert-WorkspacePath $path
}

try {
    foreach ($path in @($apkPath, $integrityPath, $deviceInventoryPath)) { Assert-WorkspacePath $path }
    if (-not (Test-Path -LiteralPath $apkPath -PathType Leaf)) { throw "Candidate APK is missing: $apkPath" }
    if (-not (Test-Path -LiteralPath $integrityPath -PathType Leaf)) { throw "APK integrity evidence is missing: $integrityPath" }
    if (-not (Test-Path -LiteralPath $deviceInventoryPath -PathType Leaf)) { throw "Pinned-device inventory is missing: $deviceInventoryPath" }
    $apkItem = Get-Item -LiteralPath $apkPath
    if ($apkItem.Length -ne $expectedApkBytes) { throw "Candidate APK size mismatch: $($apkItem.Length)" }
    $actualApkHash = (Get-FileHash -LiteralPath $apkPath -Algorithm SHA256).Hash
    if ($actualApkHash -cne $expectedApkSha256) { throw "Candidate APK SHA-256 mismatch: $actualApkHash" }
    if ((Get-FileHash -LiteralPath $integrityPath -Algorithm SHA256).Hash -cne $integritySha256) { throw 'APK integrity evidence hash mismatch.' }
    if ((Get-FileHash -LiteralPath $deviceInventoryPath -Algorithm SHA256).Hash -cne 'F1C465E085F50F3A7FEFA82C2A864D4EF6F0EA3C2712D62542D35BC9EE8B8541') { throw 'Pinned-device inventory hash mismatch.' }

    $integrity = Get-Content -LiteralPath $integrityPath -Raw | ConvertFrom-Json
    if ($integrity.status -ne 'APK_SIGNATURE_AND_MANIFEST_VERIFIED_NOT_INSTALLED' -or $integrity.apkSha256 -cne $expectedApkSha256 -or [int64]$integrity.apkBytes -ne $expectedApkBytes) {
        throw 'APK integrity record does not bind the selected artifact.'
    }
    if (-not (@($integrity.signatureOutput) -contains 'Verifies') -or -not (@($integrity.signatureOutput) -contains 'Verified using v2 scheme (APK Signature Scheme v2): true')) {
        throw 'APK v2 signature verification evidence is incomplete.'
    }
    $packageManifest = @($integrity.manifestBadging | Where-Object { $_ -match "^package: name='$([regex]::Escape($packageId))' versionCode='6'" })
    if ($packageManifest.Count -ne 1) { throw 'APK manifest package/version does not match the pinned Garden candidate.' }
    $minSdkLine = @($integrity.manifestBadging | Where-Object { $_ -match "^sdkVersion:'\d+'$" })
    $targetSdkLine = @($integrity.manifestBadging | Where-Object { $_ -match "^targetSdkVersion:'\d+'$" })
    if ($minSdkLine.Count -ne 1 -or $targetSdkLine.Count -ne 1) { throw 'APK manifest SDK metadata is missing or ambiguous.' }
    $manifestMinSdk = [int]([regex]::Match($minSdkLine[0], "\d+").Value)
    $manifestTargetSdk = [int]([regex]::Match($targetSdkLine[0], "\d+").Value)
    $script:report.manifestPackage = $packageId
    $script:report.manifestVersionCode = 6
    $script:report.manifestMinSdk = $manifestMinSdk
    $script:report.manifestTargetSdk = $manifestTargetSdk

    $priorDevice = Get-Content -LiteralPath $deviceInventoryPath -Raw | ConvertFrom-Json
    if ($priorDevice.selectedUsbSerial -cne $ExpectedSerial -or $priorDevice.deviceProperties.'ro.product.model' -cne 'A8110') { throw 'Prior device inventory does not match the pinned PICO 4 Enterprise.' }

    Assert-ServerIdentity
    $serial = Invoke-AdbProcess -Arguments @('-H', $serverAddress, '-P', [string]$ServerPort, '-s', $ExpectedSerial, 'get-serialno') -Label 'initial-serial' -TimeoutSeconds 15
    if ($serial.stdout.Trim() -cne $ExpectedSerial) { throw "Connected device serial mismatch: $($serial.stdout.Trim())" }
    Assert-ServerIdentity

    $state = Invoke-GuardedAdb -Arguments @('get-state') -Label 'device-state' -TimeoutSeconds 15
    if ($state.stdout.Trim() -cne 'device') { throw "Pinned device is not ready: $($state.stdout.Trim())" }
    $manufacturer = Invoke-GuardedAdb -Arguments @('shell', 'getprop', 'ro.product.manufacturer') -Label 'device-manufacturer' -TimeoutSeconds 15
    $model = Invoke-GuardedAdb -Arguments @('shell', 'getprop', 'ro.product.model') -Label 'device-model' -TimeoutSeconds 15
    $displayBuild = Invoke-GuardedAdb -Arguments @('shell', 'getprop', 'ro.build.display.id') -Label 'device-display-build' -TimeoutSeconds 15
    $apiLevel = Invoke-GuardedAdb -Arguments @('shell', 'getprop', 'ro.build.version.sdk') -Label 'device-api-level' -TimeoutSeconds 15
    $script:report.deviceManufacturer = $manufacturer.stdout.Trim()
    $script:report.deviceModel = $model.stdout.Trim()
    $script:report.deviceDisplayBuild = $displayBuild.stdout.Trim()
    $script:report.deviceApiLevel = $apiLevel.stdout.Trim()
    if ($script:report.deviceManufacturer -ne 'Pico' -or $script:report.deviceModel -ne 'A8110' -or $script:report.deviceDisplayBuild -ne '5.2.8') { throw 'Live physical-device manufacturer/model/display-build guard failed.' }
    $apiInteger = 0
    if (-not [int]::TryParse($script:report.deviceApiLevel, [ref]$apiInteger)) { throw 'Live Android API level is not an integer.' }
    if ($manifestMinSdk -gt $apiInteger) { throw "APK minSdk $manifestMinSdk exceeds device API $apiInteger." }

    $existingPackage = Invoke-GuardedAdb -Arguments @('shell', 'pm', 'path', $packageId) -Label 'package-path-before-install' -TimeoutSeconds 20 -AllowNonZero
    if (-not [string]::IsNullOrWhiteSpace($existingPackage.stdout) -or $existingPackage.exitCode -notin @(0, 1)) {
        throw 'Refusing installation because the package is already present or package absence could not be verified.'
    }
    $script:report.appWasAbsentBeforeInstall = $true

    $install = Invoke-GuardedAdb -Arguments @('install', $apkPath) -Label 'install-candidate' -TimeoutSeconds 180 -ReadOnly $false
    $script:report.install = [ordered]@{ exitCode = $install.exitCode; successMarker = ($install.stdout -match '(?m)^Success\s*$'); stdoutPath = $install.stdoutPath; stdoutSha256 = $install.stdoutSha256; stderrPath = $install.stderrPath; stderrSha256 = $install.stderrSha256 }
    if ($install.stdout -notmatch '(?m)^Success\s*$') { throw 'ADB install did not return its exact Success marker.' }

    $packagePath = Invoke-GuardedAdb -Arguments @('shell', 'pm', 'path', $packageId) -Label 'installed-package-path' -TimeoutSeconds 20
    $script:report.installedPackagePath = $packagePath.stdout.Trim()
    if ($script:report.installedPackagePath -notmatch "(?m)^package:/data/app/.+/base\.apk$") { throw 'Installed APK path did not match the expected application package path.' }
    $packageDetails = Invoke-GuardedAdb -Arguments @('shell', 'dumpsys', 'package', $packageId) -Label 'installed-package-details' -TimeoutSeconds 30
    $script:report.installedPackageDetails = [ordered]@{ path = $packageDetails.stdoutPath; sha256 = $packageDetails.stdoutSha256; bytes = $packageDetails.stdoutBytes }
    if ($packageDetails.stdout -notmatch '(?m)versionCode=6\b' -or $packageDetails.stdout -notmatch '(?m)targetSdk=32\b') { throw 'Installed package version/targetSdk did not match the selected APK manifest.' }
    $script:report.installedVersionVerified = $true

    $script:launchAttempted = $true
    $launch = Invoke-GuardedAdb -Arguments @('shell', 'am', 'start', '-W', '-n', $activityComponent) -Label 'launch-garden' -TimeoutSeconds 45 -ReadOnly $false
    $script:report.launch = [ordered]@{ exitCode = $launch.exitCode; success = ($launch.exitCode -eq 0 -and $launch.stdout -match '(?im)Status:\s+ok|Complete'); stdoutPath = $launch.stdoutPath; stdoutSha256 = $launch.stdoutSha256; stderrPath = $launch.stderrPath; stderrSha256 = $launch.stderrSha256 }
    if (-not $script:report.launch.success) { throw 'UnityPlayerActivity launch did not return a successful ActivityManager status.' }

    $pidResult = Invoke-GuardedAdb -Arguments @('shell', 'pidof', $packageId) -Label 'pid-after-launch' -TimeoutSeconds 15 -AllowNonZero
    $processIds = @($pidResult.stdout -split '\s+' | Where-Object { $_ -match '^\d+$' } | Select-Object -First 1)
    if ($processIds.Count -eq 0) { throw 'No Garden process PID appeared after launch.' }
    $script:report.applicationPid = [int]$processIds[0]
    $runStarted = [DateTimeOffset]::UtcNow
    for ($sampleIndex = 0; $sampleIndex -lt $ObserveSamples; $sampleIndex++) {
        Start-Sleep -Seconds 1
        $sample = Invoke-GuardedAdb -Arguments @('shell', 'pidof', $packageId) -Label ('pid-sample-' + $sampleIndex) -TimeoutSeconds 15 -AllowNonZero
        $samplePids = @($sample.stdout -split '\s+' | Where-Object { $_ -match '^\d+$' } | Select-Object -First 1)
        $script:report.pidSamples += [ordered]@{
            sampleIndex = $sampleIndex
            hostElapsedSeconds = [math]::Round(([DateTimeOffset]::UtcNow - $runStarted).TotalSeconds, 3)
            observedPid = if ($samplePids.Count -gt 0) { [int]$samplePids[0] } else { $null }
            pidPresent = ($samplePids.Count -gt 0 -and [int]$samplePids[0] -eq [int]$script:report.applicationPid)
            commandStartedUtc = $sample.startedUtc
            commandEndedUtc = $sample.endedUtc
            exitCode = $sample.exitCode
        }
    }

    $activity = Invoke-GuardedAdb -Arguments @('shell', 'dumpsys', 'activity', 'activities') -Label 'activity-after-observation' -TimeoutSeconds 30
    $activityLines = @($activity.stdout -split "`r?`n")
    $targetActivityIndex = -1
    for ($lineIndex = 0; $lineIndex -lt $activityLines.Count; $lineIndex++) {
        if ($activityLines[$lineIndex] -match '^\s*\*\s*Hist #\d+: ActivityRecord\{' -and
            $activityLines[$lineIndex].Contains($activityComponent)) {
            $targetActivityIndex = $lineIndex
            break
        }
    }
    $targetActivityState = $null
    $targetActivityStopped = $null
    $targetActivitySleeping = $null
    $targetActivityVisible = $null
    $targetActivityResumed = $false
    if ($targetActivityIndex -ge 0) {
        $targetActivityBlock = [Collections.Generic.List[string]]::new()
        for ($lineIndex = $targetActivityIndex; $lineIndex -lt $activityLines.Count; $lineIndex++) {
            if ($lineIndex -gt $targetActivityIndex -and
                ($activityLines[$lineIndex] -match '^\s*\*\s*Hist #\d+:' -or $activityLines[$lineIndex] -match '^\s*Running activities')) { break }
            $targetActivityBlock.Add($activityLines[$lineIndex])
        }
        $targetActivityText = $targetActivityBlock -join "`n"
        $stateMatch = [regex]::Match($targetActivityText, '(?m)^\s*state=(?<state>[^\s]+)(?:\s+stopped=(?<stopped>true|false))?')
        if ($stateMatch.Success) {
            $targetActivityState = $stateMatch.Groups['state'].Value
            if ($stateMatch.Groups['stopped'].Success) { $targetActivityStopped = [bool]::Parse($stateMatch.Groups['stopped'].Value) }
        }
        $statusMatch = [regex]::Match($targetActivityText, '(?m)^\s*keysPaused=.*?\bvisible=(?<visible>true|false)\s+sleeping=(?<sleeping>true|false)')
        if ($statusMatch.Success) {
            $targetActivitySleeping = [bool]::Parse($statusMatch.Groups['sleeping'].Value)
            $targetActivityVisible = [bool]::Parse($statusMatch.Groups['visible'].Value)
        }
        $targetActivityResumed = $targetActivityState -eq 'RESUMED'
    }
    $script:report.activityState = [ordered]@{
        path = $activity.stdoutPath
        sha256 = $activity.stdoutSha256
        bytes = $activity.stdoutBytes
        targetActivityFound = ($targetActivityIndex -ge 0)
        targetActivityState = $targetActivityState
        targetActivityStopped = $targetActivityStopped
        targetActivitySleeping = $targetActivitySleeping
        targetActivityVisible = $targetActivityVisible
        resumedExpectedActivity = $targetActivityResumed
    }
    $appLog = Invoke-GuardedAdb -Arguments @('shell', 'logcat', '-d', '-v', 'threadtime', ('--pid=' + [string]$script:report.applicationPid)) -Label 'pid-bound-garden-logcat' -TimeoutSeconds 45
    $script:report.appLogcat = [ordered]@{ path = $appLog.stdoutPath; sha256 = $appLog.stdoutSha256; bytes = $appLog.stdoutBytes; capturedWithoutClearing = $true; pid = $script:report.applicationPid }
    $script:report.xrMarkers.telemetryChunks = @([regex]::Matches($appLog.stdout, 'JIANGNAN_XR_CHUNK')).Count
    $script:report.xrMarkers.displaySubsystemMarkers = @([regex]::Matches($appLog.stdout, 'XRDisplaySubsystem')).Count
    $script:report.xrMarkers.inputSubsystemMarkers = @([regex]::Matches($appLog.stdout, 'XRInputSubsystem')).Count
    $survivingSamples = @($script:report.pidSamples | Where-Object pidPresent).Count
    if ($survivingSamples -eq $script:report.pidSamples.Count -and $script:report.pidSamples.Count -gt 0) {
        $script:report.status = 'INSTALLED_AND_STARTUP_PROCESS_REMAINED_ALIVE_XR_UNVERIFIED'
    }
    else {
        $script:report.status = 'INSTALLED_BUT_PROCESS_DID_NOT_REMAIN_STABLE_XR_UNVERIFIED'
    }
}
catch {
    $script:report.errors += $_.Exception.ToString()
    if ($script:report.status -eq 'STARTING') { $script:report.status = 'PHYSICAL_CANDIDATE_RUN_FAILED' }
}
finally {
    if ($launchAttempted) {
        try {
            $stop = Invoke-GuardedAdb -Arguments @('shell', 'am', 'force-stop', $packageId) -Label 'cleanup-force-stop-garden' -TimeoutSeconds 20 -ReadOnly $false
            $postStopPid = Invoke-GuardedAdb -Arguments @('shell', 'pidof', $packageId) -Label 'cleanup-garden-pid' -TimeoutSeconds 15 -AllowNonZero
            if ($postStopPid.exitCode -notin @(0, 1) -or -not [string]::IsNullOrWhiteSpace($postStopPid.stdout)) { throw 'Garden process remained or PID absence could not be confirmed after force-stop.' }
            $script:report.cleanup = [ordered]@{ forceStopExitCode = $stop.exitCode; pidAfterForceStop = $postStopPid.stdout.Trim(); packageRetained = $true; uninstallPerformed = $false; dataCleared = $false }
        }
        catch {
            $script:report.errors += ('App force-stop cleanup: ' + $_.Exception.Message)
            $script:report.cleanup = [ordered]@{ cleanupAttempted = $true; packageRetained = $true; uninstallPerformed = $false; dataCleared = $false; error = $_.Exception.Message }
        }
    }
    Save-Report
}

Write-Output ('Physical Garden candidate status: ' + $report.status)
Write-Output ('Evidence: ' + $reportPath)
Write-Output ('APK installed and retained: ' + [bool]$report.installedPackagePath)
Write-Output ('ADB server left running: ' + [bool]$report.serverStillSame)
