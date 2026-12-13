[CmdletBinding()]
param(
    [switch]$RunCompatibilityExperiment,
    [ValidateRange(10, 60)]
    [int]$ObserveSeconds = 30,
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
$packageId = 'com.jiangnan.picointegrationprobe'
$activityName = 'com.unity3d.player.UnityPlayerActivity'
$activityComponent = "$packageId/$activityName"
$apkPath = Join-Path $workspaceRoot 'Builds\PICO\Emulator\Jiangnan-PICO-Integration-OpenXR-ARM64-CleanProbe.apk'
$expectedApkSha256 = 'B8582D0399C26DCFF8A49F2A004663B1FDAE30F57213A9499DAC6ADC0B958872'
$expectedApkBytes = 37137530
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$reportDirectory = Join-Path $workspaceRoot 'Documents\TestEvidence'
$logDirectory = Join-Path $workspaceRoot ('Logs\PhysicalPicoCleanProbe\' + $runId)
$temporaryDirectory = Join-Path $workspaceRoot ('.agent_tmp\physical-pico-cleanprobe\' + $runId)
$reportPath = Join-Path $reportDirectory ('PhysicalPicoCleanProbe-' + $runId + '.json')
$commandResults = [Collections.Generic.List[object]]::new()
$startedApplication = $false
$launchAttempted = $false
$installedByRun = $false
$applicationPid = $null
$serverHash = $null
$cleanupErrors = [Collections.Generic.List[string]]::new()

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $fullPath = [IO.Path]::GetFullPath($Path)
    if ($fullPath -ne $workspaceRoot -and -not $fullPath.StartsWith($workspaceRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside D:\VR_PICO: $fullPath"
    }
    $current = $fullPath
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            $entry = Get-Item -LiteralPath $current -Force
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing a reparse point: $current"
            }
        }
        if ($current -eq $workspaceRoot) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function Get-HostKeyMetadata {
    $metadata = [ordered]@{}
    foreach ($path in @((Join-Path $env:USERPROFILE '.android\adbkey'), (Join-Path $env:USERPROFILE '.android\adbkey.pub'))) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            $item = Get-Item -LiteralPath $path -Force
            $metadata[$path] = [ordered]@{ exists = $true; length = $item.Length; lastWriteUtc = $item.LastWriteTimeUtc.ToString('o') }
        }
        else {
            $metadata[$path] = [ordered]@{ exists = $false; length = $null; lastWriteUtc = $null }
        }
    }
    return $metadata
}

function Assert-ServerIdentity {
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $ServerPort -ErrorAction SilentlyContinue | Where-Object LocalAddress -eq $serverAddress)
    if ($listeners.Count -ne 1) { throw "Expected exactly one existing ADB listener on $serverAddress`:$ServerPort; found $($listeners.Count)." }
    if ([int]$listeners[0].OwningProcess -ne $ExpectedServerPid) { throw "ADB listener PID changed: $($listeners[0].OwningProcess); expected $ExpectedServerPid." }
    $process = Get-CimInstance Win32_Process -Filter "ProcessId = $ExpectedServerPid"
    if ($null -eq $process -or $process.Name -ne 'adb.exe') { throw 'Expected ADB listener owner is not adb.exe.' }
    if ([IO.Path]::GetFullPath($process.ExecutablePath) -ine [IO.Path]::GetFullPath($adbPath)) { throw "ADB listener executable mismatch: $($process.ExecutablePath)" }
    if (-not (Test-Path -LiteralPath $adbPath -PathType Leaf)) { throw "ADB executable does not exist: $adbPath" }
    $hash = (Get-FileHash -LiteralPath $adbPath -Algorithm SHA256).Hash
    if ($hash -cne $expectedAdbSha256) { throw "ADB executable SHA-256 mismatch: $hash" }
    if ($null -ne $script:serverHash -and $script:serverHash -cne $hash) { throw 'ADB executable hash changed during the run.' }
    $script:serverHash = $hash
}

function New-ProcessStartInfo {
    param([string[]]$Arguments)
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
    $startInfo.Environment['USERPROFILE'] = Join-Path $workspaceRoot '.private\physical-pico-user'
    $startInfo.Environment['HOME'] = Join-Path $workspaceRoot '.private\physical-pico-user'
    $startInfo.Environment['ANDROID_SDK_HOME'] = Join-Path $workspaceRoot '.private\physical-pico-user'
    $startInfo.Environment['ANDROID_USER_HOME'] = Join-Path $workspaceRoot '.private\physical-pico-user\.android'
    $startInfo.Environment['ANDROID_ADB_SERVER_PORT'] = [string]$ServerPort
    $startInfo.Environment.Remove('ADB_SERVER_SOCKET') | Out-Null
    return $startInfo
}

function Invoke-AdbRaw {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [int]$TimeoutSeconds = 30,
        [switch]$AllowNonZero,
        [bool]$ReadOnly = $true
    )
    $startedUtc = [DateTime]::UtcNow.ToString('o')
    $startInfo = New-ProcessStartInfo -Arguments $Arguments
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        [void]$process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            [void]$process.WaitForExit(5000)
            throw "ADB command exceeded ${TimeoutSeconds}s: $($Arguments -join ' ')"
        }
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        $result = [ordered]@{
            startedUtc = $startedUtc
            endedUtc = [DateTime]::UtcNow.ToString('o')
            arguments = @($Arguments)
            exitCode = $process.ExitCode
            standardOutput = $stdout
            standardError = $stderr
            readOnly = $ReadOnly
        }
        if (-not $AllowNonZero -and $process.ExitCode -ne 0) {
            throw "ADB command failed ($($process.ExitCode)): $($Arguments -join ' ')`n$stderr"
        }
        return [pscustomobject]$result
    }
    finally { $process.Dispose() }
}

function Invoke-GuardedAdb {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [int]$TimeoutSeconds = 30,
        [switch]$AllowNonZero,
        [switch]$SkipUsbGuard,
        [bool]$ReadOnly = $true
    )
    Assert-ServerIdentity
    if (-not $SkipUsbGuard) {
        $usb = Invoke-AdbRaw -Arguments @('-H', $serverAddress, '-P', [string]$ServerPort, '-d', 'get-serialno') -TimeoutSeconds 10 -AllowNonZero
        if ($usb.exitCode -ne 0 -or $usb.standardOutput.Trim() -cne $ExpectedSerial) {
            throw "USB guard failed; expected $ExpectedSerial, observed '$($usb.standardOutput.Trim())'."
        }
    }
    $actualArguments = @('-H', $serverAddress, '-P', [string]$ServerPort) + @($Arguments)
    $result = Invoke-AdbRaw -Arguments $actualArguments -TimeoutSeconds $TimeoutSeconds -AllowNonZero:$AllowNonZero -ReadOnly:$ReadOnly
    Assert-ServerIdentity
    return $result
}

function Add-CommandEvidence {
    param([Parameter(Mandatory = $true)]$Result, [string]$Label)
    $stdoutBytes = [Text.Encoding]::UTF8.GetBytes([string]$Result.standardOutput)
    $stderrBytes = [Text.Encoding]::UTF8.GetBytes([string]$Result.standardError)
    $outputBase = Join-Path $logDirectory ((Get-Date).ToUniversalTime().ToString('HHmmssfff') + '-' + ($Label -replace '[^A-Za-z0-9_.-]', '_'))
    $stdoutPath = $outputBase + '.stdout.txt'
    $stderrPath = $outputBase + '.stderr.txt'
    [IO.File]::WriteAllText($stdoutPath, [string]$Result.standardOutput, [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText($stderrPath, [string]$Result.standardError, [Text.UTF8Encoding]::new($false))
    $Result | Add-Member -NotePropertyName label -NotePropertyValue $Label
    $Result | Add-Member -NotePropertyName stdoutPath -NotePropertyValue ([IO.Path]::GetRelativePath($workspaceRoot, $stdoutPath))
    $Result | Add-Member -NotePropertyName stderrPath -NotePropertyValue ([IO.Path]::GetRelativePath($workspaceRoot, $stderrPath))
    $Result | Add-Member -NotePropertyName stdoutSha256 -NotePropertyValue (Get-FileHash -LiteralPath $stdoutPath -Algorithm SHA256).Hash
    $Result | Add-Member -NotePropertyName stderrSha256 -NotePropertyValue (Get-FileHash -LiteralPath $stderrPath -Algorithm SHA256).Hash
    $Result | Add-Member -NotePropertyName stdoutBytes -NotePropertyValue $stdoutBytes.Length
    $Result | Add-Member -NotePropertyName stderrBytes -NotePropertyValue $stderrBytes.Length
    $Result | Add-Member -NotePropertyName standardOutputPreview -NotePropertyValue (([string]$Result.standardOutput).Substring(0, [Math]::Min(4096, ([string]$Result.standardOutput).Length)))
    $Result | Add-Member -NotePropertyName standardErrorPreview -NotePropertyValue (([string]$Result.standardError).Substring(0, [Math]::Min(4096, ([string]$Result.standardError).Length)))
    $Result.PSObject.Properties.Remove('standardOutput')
    $Result.PSObject.Properties.Remove('standardError')
    $commandResults.Add($Result)
    return $Result
}

function Get-PidFromOutput {
    param([string]$Output)
    $ids = @($Output -split '\s+' | Where-Object { $_ -match '^\d+$' } | ForEach-Object { [int]$_ } | Sort-Object -Unique)
    if ($ids.Count -eq 0) { return $null }
    return $ids[0]
}

foreach ($path in @($reportDirectory, $logDirectory, $temporaryDirectory, (Join-Path $workspaceRoot '.private\physical-pico-user'), (Join-Path $workspaceRoot '.private\physical-pico-user\.android'), $reportPath)) { Assert-WorkspacePath $path }
foreach ($directory in @($reportDirectory, $logDirectory, $temporaryDirectory, (Join-Path $workspaceRoot '.private\physical-pico-user'), (Join-Path $workspaceRoot '.private\physical-pico-user\.android'))) { [void][IO.Directory]::CreateDirectory($directory) }

$report = [ordered]@{
    kind = 'Physical PICO 4 Enterprise ARM64 CleanProbe compatibility experiment; not supported-stack lock or V1 acceptance'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    mode = if ($RunCompatibilityExperiment) { 'RUN_COMPATIBILITY_EXPERIMENT' } else { 'PREFLIGHT_ONLY' }
    adbPath = $adbPath
    adbSha256Expected = $expectedAdbSha256
    adbSha256Observed = $null
    serverEndpoint = "$serverAddress`:$ServerPort"
    expectedServerPid = $ExpectedServerPid
    expectedSerial = $ExpectedSerial
    packageId = $packageId
    activityComponent = $activityComponent
    apkPath = [IO.Path]::GetRelativePath($workspaceRoot, $apkPath)
    apkBytes = $null
    apkSha256 = $null
    device = $null
    hostKeyMetadataBefore = Get-HostKeyMetadata
    hostKeyMetadataAfter = $null
    preinstalledPackage = $null
    packageInstalledByRunner = $false
    install = $null
    launch = $null
    applicationPid = $null
    observationSeconds = $ObserveSeconds
    pidSamples = @()
    appLog = $null
    xrMarkerCount = $null
    gardenCallbackCount = $null
    fatalSignatureObserved = $false
    humanVisualAndInputCheck = 'REQUIRED_OUTSIDE_AUTOMATION'
    cleanup = $null
    commandResults = @()
    serverStartedOrStoppedByRunner = $false
    deviceSettingsChanged = $false
    osUpgradePerformed = $false
    status = 'STARTING'
    errors = @()
}

try {
    if (-not (Test-Path -LiteralPath $apkPath -PathType Leaf)) { throw "CleanProbe APK not found: $apkPath" }
    $apkItem = Get-Item -LiteralPath $apkPath -Force
    $report.apkBytes = $apkItem.Length
    $report.apkSha256 = (Get-FileHash -LiteralPath $apkPath -Algorithm SHA256).Hash
    if ($report.apkBytes -ne $expectedApkBytes -or $report.apkSha256 -cne $expectedApkSha256) { throw "CleanProbe APK hash/size mismatch: $($report.apkBytes) bytes / $($report.apkSha256)" }
    Assert-ServerIdentity
    $report.adbSha256Observed = $serverHash
    $model = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'getprop', 'ro.product.model')) 'device-model'
    $manufacturer = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'getprop', 'ro.product.manufacturer')) 'device-manufacturer'
    $display = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'getprop', 'ro.build.display.id')) 'device-display'
    $release = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'getprop', 'ro.build.version.release')) 'device-release'
    $sdk = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'getprop', 'ro.build.version.sdk')) 'device-sdk'
    $report.device = [ordered]@{ serial = $ExpectedSerial; model = $model.standardOutputPreview.Trim(); manufacturer = $manufacturer.standardOutputPreview.Trim(); displayBuild = $display.standardOutputPreview.Trim(); androidRelease = $release.standardOutputPreview.Trim(); androidApi = $sdk.standardOutputPreview.Trim() }
    if ($report.device.model -cne 'A8110' -or $report.device.manufacturer -notmatch '(?i)^pico$') { throw 'Expected PICO 4 Enterprise A8110 identity did not match.' }
    $dataStorage = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'df', '-k', '/data')) 'device-storage'
    $report.device.dataStorageDfKiB = $dataStorage.standardOutputPreview
    $packagePath = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'pm', 'path', $packageId) -AllowNonZero) 'preinstall-package-path'
    $packageInstalled = $packagePath.exitCode -eq 0 -and $packagePath.standardOutputPreview -match 'package:'
    $report.preinstalledPackage = [ordered]@{ installed = $packageInstalled; exitCode = $packagePath.exitCode; pathPreview = $packagePath.standardOutputPreview }
    if ($packageInstalled) {
        $packageDump = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'dumpsys', 'package', $packageId) -TimeoutSeconds 30 -AllowNonZero) 'preinstall-package-dump'
        $dumpPreview = $packageDump.standardOutputPreview
        $report.preinstalledPackage.versionCode = if ($dumpPreview -match '(?m)versionCode=(?<value>[^\s]+)') { $Matches.value } else { $null }
        $report.preinstalledPackage.versionName = if ($dumpPreview -match '(?m)versionName=(?<value>[^\s]+)') { $Matches.value } else { $null }
        $report.preinstalledPackage.codePath = if ($dumpPreview -match '(?m)codePath=(?<value>[^\r\n]+)') { $Matches.value.Trim() } else { $null }
        $report.preinstalledPackage.signatureSummaryPresent = $dumpPreview -match '(?im)signatures=|signingInfo='
    }
    if (-not $RunCompatibilityExperiment) {
        $report.status = 'PREFLIGHT_PASSED_NO_DEVICE_WRITE'
    }
    elseif ($packageInstalled) {
        $report.status = 'PREEXISTING_PACKAGE_REFUSED_NO_OVERWRITE'
        $report.errors = @('The CleanProbe package already exists; runner refuses to update, uninstall, clear data, or launch an unknown installed version.')
    }
    else {
        $installResult = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'install', $apkPath) -TimeoutSeconds 180 -AllowNonZero -ReadOnly:$false) 'install-cleanprobe'
        $report.install = [ordered]@{ exitCode = $installResult.exitCode; outputPreview = $installResult.standardOutputPreview; errorPreview = $installResult.standardErrorPreview; success = ($installResult.exitCode -eq 0 -and $installResult.standardOutputPreview -match '(?im)^Success\s*$') }
        if (-not $report.install.success) { throw 'APK install did not report Success.' }
        $installedByRun = $true
        $report.packageInstalledByRunner = $true
        $startResult = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'am', 'force-stop', $packageId) -TimeoutSeconds 20 -AllowNonZero -ReadOnly:$false) 'force-stop-before-launch'
        $launchAttempted = $true
        $launchResult = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'am', 'start', '-W', '-n', $activityComponent) -TimeoutSeconds 30 -AllowNonZero -ReadOnly:$false) 'launch-cleanprobe'
        $report.launch = [ordered]@{ exitCode = $launchResult.exitCode; outputPreview = $launchResult.standardOutputPreview; errorPreview = $launchResult.standardErrorPreview; success = ($launchResult.exitCode -eq 0 -and $launchResult.standardOutputPreview -match '(?im)Status:\s+ok|Complete') }
        $startedApplication = $launchResult.exitCode -eq 0
        if (-not $report.launch.success) { throw 'CleanProbe activity launch did not report a successful completion.' }
        $startedApplication = $true
        $pidResult = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'pidof', $packageId) -TimeoutSeconds 10 -AllowNonZero) 'app-pid-after-launch'
        $applicationPid = Get-PidFromOutput $pidResult.standardOutputPreview
        if ($null -eq $applicationPid) { throw 'CleanProbe PID was not observed after launch.' }
        $report.applicationPid = $applicationPid
        for ($second = 0; $second -le $ObserveSeconds; $second++) {
            if ($second -gt 0) { Start-Sleep -Seconds 1 }
            $sample = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'pidof', $packageId) -TimeoutSeconds 10 -AllowNonZero) ('pid-sample-' + $second)
            $samplePid = Get-PidFromOutput $sample.standardOutputPreview
            $report.pidSamples += [ordered]@{ elapsedSeconds = $second; pid = $samplePid; commandExitCode = $sample.exitCode }
            if ($null -eq $samplePid) { break }
        }
        $logResult = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'logcat', '-d', '-v', 'threadtime', ('--pid=' + $applicationPid)) -TimeoutSeconds 30) 'app-logcat-pid-bound'
        $appLogPath = Join-Path $logDirectory 'app-logcat-pid-bound.log'
        [IO.File]::WriteAllText($appLogPath, $logResult.standardOutputPreview, [Text.UTF8Encoding]::new($false))
        $fullLogFromCommand = Join-Path $workspaceRoot $logResult.stdoutPath
        if (Test-Path -LiteralPath $fullLogFromCommand -PathType Leaf) { Copy-Item -LiteralPath $fullLogFromCommand -Destination $appLogPath -Force }
        $appLogText = [IO.File]::ReadAllText($appLogPath)
        $report.appLog = [ordered]@{ path = [IO.Path]::GetRelativePath($workspaceRoot, $appLogPath); sha256 = (Get-FileHash -LiteralPath $appLogPath -Algorithm SHA256).Hash; bytes = (Get-Item -LiteralPath $appLogPath).Length; pid = $applicationPid; capturedWithoutLogcatClear = $true }
        $report.xrMarkerCount = @([regex]::Matches($appLogText, 'JIANGNAN_XR_CHUNK')).Count
        $report.gardenCallbackCount = @([regex]::Matches($appLogText, 'JIANGNAN_GARDEN_CALLBACK')).Count
        $report.fatalSignatureObserved = $appLogText -match '(?im)(FATAL EXCEPTION|AndroidRuntime:|SIGSEGV|linker.*failed|abort message)'
        $report.status = if ($report.xrMarkerCount -gt 0) { 'DIAGNOSTIC_XR_MARKERS_CAPTURED_HUMAN_CHECK_REQUIRED' } else { 'DIAGNOSTIC_APP_STARTED_NO_XR_MARKER_HUMAN_CHECK_REQUIRED' }
    }
}
catch {
    $report.status = if ($report.status -eq 'STARTING') { 'PREFLIGHT_OR_EXPERIMENT_FAILED' } else { $report.status }
    $report.errors += $_.Exception.ToString()
}
finally {
    if ($launchAttempted) {
        try {
            $stopResult = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'am', 'force-stop', $packageId) -TimeoutSeconds 20 -AllowNonZero -ReadOnly:$false) 'cleanup-force-stop'
            $afterStop = Add-CommandEvidence (Invoke-GuardedAdb -Arguments @('-s', $ExpectedSerial, 'shell', 'pidof', $packageId) -TimeoutSeconds 10 -AllowNonZero) 'cleanup-pid-check'
            $report.cleanup = [ordered]@{ forceStopExitCode = $stopResult.exitCode; pidAfterForceStop = (Get-PidFromOutput $afterStop.standardOutputPreview); packageRetained = $true; packageInstalledByRunner = $installedByRun; uninstallPerformed = $false; dataCleared = $false }
        }
        catch { $cleanupErrors.Add($_.Exception.ToString()) }
    }
    else {
        $report.cleanup = [ordered]@{ forceStopExitCode = $null; pidAfterForceStop = $null; packageRetained = $true; uninstallPerformed = $false; dataCleared = $false; noAppStartedByRunner = $true }
    }
    $report.cleanupErrors = @($cleanupErrors)
    $report.commandResults = @($commandResults)
    $report.hostKeyMetadataAfter = Get-HostKeyMetadata
    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    try { Assert-ServerIdentity; $report.serverStillSame = $true } catch { $report.serverStillSame = $false; $report.errors += ('Final server guard: ' + $_.Exception.Message) }
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 14), [Text.UTF8Encoding]::new($false))
}

Write-Output ('Physical CleanProbe runner: ' + $report.status)
Write-Output ('Evidence: ' + $reportPath)
Write-Output ('Server still same: ' + $report.serverStillSame)
