[CmdletBinding()]
param(
    [string]$ExpectedSerial = 'PICO_DEVICE_SERIAL',
    [int]$ServerPort = 5037,
    [int]$ExpectedServerPid = 32880,
    [ValidateRange(1, 24)]
    [int]$MaximumRuntimePackageDetails = 12
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$adbPath = 'D:\AndroidSdk\Sdk\platform-tools\adb.exe'
$expectedAdbSha256 = '957E46B8615F7AF5B7292A2DDABE98D2E61940C3FB2B0545756507F080613E71'
$serverAddress = '127.0.0.1'
$packageIds = @('com.jiangnan.picointegrationprobe', 'com.jiangnan.zhichijiangnan')
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$reportDirectory = Join-Path $workspaceRoot 'Documents\TestEvidence'
$logDirectory = Join-Path $workspaceRoot ('Logs\PhysicalPicoRuntimeState\' + $runId)
$reportPath = Join-Path $reportDirectory ('PhysicalPicoRuntimeState-' + $runId + '.json')
$commandRecords = [Collections.Generic.List[object]]::new()

function Assert-WorkspacePath {
    param([string]$Path)
    $fullPath = [IO.Path]::GetFullPath($Path)
    if ($fullPath -ne $workspaceRoot -and -not $fullPath.StartsWith($workspaceRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Out-of-workspace path: $fullPath" }
    $currentPath = $fullPath
    while ($currentPath) {
        if (Test-Path -LiteralPath $currentPath) {
            $entry = Get-Item -LiteralPath $currentPath -Force
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Refusing reparse point: $currentPath" }
        }
        if ($currentPath -eq $workspaceRoot) { break }
        $currentPath = [IO.Path]::GetDirectoryName($currentPath)
    }
}

function Assert-ExistingAdbServer {
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $ServerPort -ErrorAction SilentlyContinue | Where-Object LocalAddress -eq $serverAddress)
    if ($listeners.Count -ne 1 -or [int]$listeners[0].OwningProcess -ne $ExpectedServerPid) { throw 'Existing ADB server listener guard failed.' }
    $processInfo = Get-CimInstance Win32_Process -Filter "ProcessId = $ExpectedServerPid"
    if ($null -eq $processInfo -or $processInfo.Name -ne 'adb.exe' -or [IO.Path]::GetFullPath($processInfo.ExecutablePath) -ine [IO.Path]::GetFullPath($adbPath)) { throw 'Existing ADB server process identity changed.' }
    if ((Get-FileHash -LiteralPath $adbPath -Algorithm SHA256).Hash -cne $expectedAdbSha256) { throw 'Existing ADB server executable hash changed.' }
}

function Invoke-GuardedReadOnlyAdb {
    param([string[]]$Arguments, [string]$Label, [int]$TimeoutSeconds = 45)
    Assert-ExistingAdbServer
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $adbPath
    $startInfo.WorkingDirectory = $workspaceRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @('-H', $serverAddress, '-P', [string]$ServerPort, '-s', $ExpectedSerial) + $Arguments) { $startInfo.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $startedUtc = [DateTime]::UtcNow.ToString('o')
    try {
        [void]$process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) { $process.Kill($true); [void]$process.WaitForExit(5000); throw "Read-only ADB command exceeded ${TimeoutSeconds}s: $($Arguments -join ' ')" }
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        if ([Text.Encoding]::UTF8.GetByteCount($stdout) -gt 16MB -or [Text.Encoding]::UTF8.GetByteCount($stderr) -gt 2MB) { throw 'ADB output exceeded capture bounds.' }
        Assert-ExistingAdbServer
        $safeLabel = $Label -replace '[^A-Za-z0-9_.-]', '_'
        $stdoutPath = Join-Path $logDirectory ($safeLabel + '.stdout.txt')
        $stderrPath = Join-Path $logDirectory ($safeLabel + '.stderr.txt')
        [IO.File]::WriteAllText($stdoutPath, $stdout, [Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText($stderrPath, $stderr, [Text.UTF8Encoding]::new($false))
        $record = [ordered]@{
            label = $Label
            arguments = @($Arguments)
            startedUtc = $startedUtc
            endedUtc = [DateTime]::UtcNow.ToString('o')
            exitCode = $process.ExitCode
            readOnly = $true
            stdoutPath = [IO.Path]::GetRelativePath($workspaceRoot, $stdoutPath)
            stderrPath = [IO.Path]::GetRelativePath($workspaceRoot, $stderrPath)
            stdoutBytes = [Text.Encoding]::UTF8.GetByteCount($stdout)
            stderrBytes = [Text.Encoding]::UTF8.GetByteCount($stderr)
            stdoutSha256 = (Get-FileHash -LiteralPath $stdoutPath -Algorithm SHA256).Hash
            stderrSha256 = (Get-FileHash -LiteralPath $stderrPath -Algorithm SHA256).Hash
            stdoutPreview = $stdout.Substring(0, [Math]::Min(12000, $stdout.Length))
            stderrPreview = $stderr.Substring(0, [Math]::Min(4000, $stderr.Length))
            output = $stdout
        }
        $commandRecords.Add($record)
        return [pscustomobject]$record
    }
    finally { $process.Dispose() }
}

[void][IO.Directory]::CreateDirectory($reportDirectory)
[void][IO.Directory]::CreateDirectory($logDirectory)
Assert-WorkspacePath $reportPath
Assert-WorkspacePath $logDirectory

$report = [ordered]@{
    kind = 'Read-only physical PICO XR runtime, foreground activity, and system log inventory'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    serverEndpoint = "$serverAddress`:$ServerPort"
    expectedServerPid = $ExpectedServerPid
    adbPath = $adbPath
    adbSha256 = $expectedAdbSha256
    expectedSerial = $ExpectedSerial
    deviceState = $null
    selectedUsbSerial = $null
    deviceEnumeration = $null
    relevantPackages = @()
    packageDetails = @()
    currentPids = @{}
    activityTopPath = $null
    activityDumpPath = $null
    windowDumpPath = $null
    fullLogcatPath = $null
    filteredLogcatPath = $null
    commands = @()
    serverStartedOrStoppedByScript = $false
    appStartedOrStoppedByScript = $false
    settingsChanged = $false
    installOrLaunchPerformed = $false
    status = 'STARTING'
    errors = @()
}

try {
    Assert-ExistingAdbServer
    $usbSelector = Invoke-GuardedReadOnlyAdb -Arguments @('-d', 'get-serialno') -Label 'usb-serial'
    if ($usbSelector.exitCode -ne 0 -or $usbSelector.output.Trim() -cne $ExpectedSerial) { throw "USB-only selector mismatch: '$($usbSelector.output.Trim())'." }
    $report.selectedUsbSerial = $usbSelector.output.Trim()
    $state = Invoke-GuardedReadOnlyAdb -Arguments @('get-state') -Label 'device-state'
    $report.deviceState = $state.output.Trim()
    $listing = Invoke-GuardedReadOnlyAdb -Arguments @('devices', '-l') -Label 'device-enumeration'
    $rows = @(
        foreach ($line in ($listing.output -split '\r?\n')) {
            if ($line.StartsWith('List of devices attached') -or [string]::IsNullOrWhiteSpace($line)) { continue }
            if ($line -match '^\s*(?<serial>\S+)\s+(?<state>\S+)(?:\s+(?<detail>.*))?$') {
                [ordered]@{ serial = $Matches.serial; state = $Matches.state; details = $Matches.detail; selectedUsbTarget = ($Matches.serial -ceq $ExpectedSerial) }
            }
        }
    )
    $report.deviceEnumeration = $rows
    $target = @($rows | Where-Object { $_.serial -ceq $ExpectedSerial })
    if ($target.Count -ne 1 -or $target[0].state -ne 'device') { throw 'USB-selected physical PICO is not exactly one online ADB device.' }
    foreach ($packageId in $packageIds) {
        $pidResult = Invoke-GuardedReadOnlyAdb -Arguments @('shell', 'pidof', $packageId) -Label ('pid-' + $packageId)
        $report.currentPids[$packageId] = [ordered]@{ exitCode = $pidResult.exitCode; value = $pidResult.output.Trim() }
    }
    $packages = Invoke-GuardedReadOnlyAdb -Arguments @('shell', 'pm', 'list', 'packages') -Label 'package-list' -TimeoutSeconds 60
    $filteredPackages = @(
        foreach ($line in ($packages.output -split '\r?\n')) {
            $packageMatch = [regex]::Match($line, '^package:(?<packageName>[A-Za-z0-9_.]+)$')
            if ($packageMatch.Success) {
                $packageName = $packageMatch.Groups['packageName'].Value
                if ($packageName -match '(?i)(openxr|pico\.xr|picoxr|pvr\.xr|pxr)') { $packageName }
            }
        }
    ) | Sort-Object -Unique
    $report.relevantPackages = $filteredPackages
    foreach ($packageName in @($filteredPackages | Where-Object { $_ -match '(?i)openxr|pico\.xr|pvr\.xr|pxr' } | Select-Object -First $MaximumRuntimePackageDetails)) {
        $details = Invoke-GuardedReadOnlyAdb -Arguments @('shell', 'dumpsys', 'package', $packageName) -Label ('runtime-' + $packageName) -TimeoutSeconds 60
        $report.packageDetails += [ordered]@{ packageName = $packageName; stdoutPath = $details.stdoutPath; sha256 = $details.stdoutSha256; preview = $details.stdoutPreview.Substring(0, [Math]::Min(6000, $details.stdoutPreview.Length)); exitCode = $details.exitCode }
    }
    $activityTop = Invoke-GuardedReadOnlyAdb -Arguments @('shell', 'dumpsys', 'activity', 'top') -Label 'activity-top'
    $report.activityTopPath = $activityTop.stdoutPath
    $activityDump = Invoke-GuardedReadOnlyAdb -Arguments @('shell', 'dumpsys', 'activity', 'activities') -Label 'activity-activities'
    $report.activityDumpPath = $activityDump.stdoutPath
    $windowDump = Invoke-GuardedReadOnlyAdb -Arguments @('shell', 'dumpsys', 'window', 'windows') -Label 'window-windows'
    $report.windowDumpPath = $windowDump.stdoutPath
    $fullLogcat = Invoke-GuardedReadOnlyAdb -Arguments @('shell', 'logcat', '-d', '-v', 'threadtime') -Label 'full-logcat' -TimeoutSeconds 90
    $report.fullLogcatPath = $fullLogcat.stdoutPath
    $filteredLogPath = Join-Path $logDirectory 'xr-runtime-logcat-filtered.txt'
    $filteredLines = @($fullLogcat.output -split '\r?\n' | Where-Object { $_ -match '(?i)openxr|xrCreateInstance|XR_ERROR|PXR|PicoXR|picoxr|pvr\.xr|picovr|stereo|vpsservice|JIANGNAN_XR|JNI_OnLoad|Vulkan|OpenGL|failed to load.*(xr|runtime)' })
    [IO.File]::WriteAllLines($filteredLogPath, $filteredLines, [Text.UTF8Encoding]::new($false))
    $report.filteredLogcatPath = [IO.Path]::GetRelativePath($workspaceRoot, $filteredLogPath)
    $report.filteredLogcatLines = $filteredLines.Count
    $report.filteredLogcatSha256 = (Get-FileHash -LiteralPath $filteredLogPath -Algorithm SHA256).Hash
    $report.status = 'READ_ONLY_RUNTIME_AND_STARTUP_DIAGNOSTICS_CAPTURED'
}
catch { $report.status = 'READ_ONLY_RUNTIME_CAPTURE_FAILED'; $report.errors += $_.Exception.ToString() }
finally {
    $report.commands = @($commandRecords | ForEach-Object {
        $copy = [ordered]@{}
        foreach ($property in $_.PSObject.Properties) { if ($property.Name -ne 'output') { $copy[$property.Name] = $property.Value } }
        $copy
    })
    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    try { Assert-ExistingAdbServer; $report.serverStillSame = $true } catch { $report.serverStillSame = $false; $report.errors += ('Final server guard: ' + $_.Exception.Message) }
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 14), [Text.UTF8Encoding]::new($false))
}

Write-Output ('Runtime diagnostics: ' + $report.status)
Write-Output ('Evidence: ' + $reportPath)
Write-Output ('ADB server unchanged: ' + $report.serverStillSame)
