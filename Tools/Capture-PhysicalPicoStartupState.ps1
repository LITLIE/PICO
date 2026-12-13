[CmdletBinding()]
param(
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
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$reportDirectory = Join-Path $workspaceRoot 'Documents\TestEvidence'
$logDirectory = Join-Path $workspaceRoot ('Logs\PhysicalPicoStartup\' + $runId)
$reportPath = Join-Path $reportDirectory ('PhysicalPicoStartup-' + $runId + '.json')
$packages = @('com.jiangnan.picointegrationprobe', 'com.jiangnan.zhichijiangnan')
$records = [Collections.Generic.List[object]]::new()

function Assert-ServerIdentity {
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $ServerPort -ErrorAction SilentlyContinue | Where-Object LocalAddress -eq $serverAddress)
    if ($listeners.Count -ne 1 -or [int]$listeners[0].OwningProcess -ne $ExpectedServerPid) {
        throw "Expected existing ADB server $serverAddress`:$ServerPort PID $ExpectedServerPid."
    }
    $process = Get-CimInstance Win32_Process -Filter "ProcessId = $ExpectedServerPid"
    if ($null -eq $process -or $process.Name -ne 'adb.exe' -or [IO.Path]::GetFullPath($process.ExecutablePath) -ine [IO.Path]::GetFullPath($adbPath)) {
        throw 'ADB server executable identity changed.'
    }
    if ((Get-FileHash -LiteralPath $adbPath -Algorithm SHA256).Hash -cne $expectedAdbSha256) {
        throw 'ADB server binary hash changed.'
    }
}

function Invoke-ReadOnlyAdb {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [int]$TimeoutSeconds = 30,
        [string]$Label
    )

    Assert-ServerIdentity
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $adbPath
    $startInfo.WorkingDirectory = $workspaceRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @('-H', $serverAddress, '-P', [string]$ServerPort, '-s', $ExpectedSerial) + $Arguments) {
        $startInfo.ArgumentList.Add($argument)
    }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $startedUtc = [DateTime]::UtcNow.ToString('o')
    try {
        [void]$process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            [void]$process.WaitForExit(5000)
            throw "Read-only ADB command exceeded ${TimeoutSeconds}s: $($Arguments -join ' ')"
        }
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        Assert-ServerIdentity
        $safeLabel = if ([string]::IsNullOrWhiteSpace($Label)) { 'command' } else { $Label -replace '[^A-Za-z0-9_.-]', '_' }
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
            stdoutPath = [IO.Path]::GetRelativePath($workspaceRoot, $stdoutPath)
            stderrPath = [IO.Path]::GetRelativePath($workspaceRoot, $stderrPath)
            stdoutSha256 = (Get-FileHash -LiteralPath $stdoutPath -Algorithm SHA256).Hash
            stderrSha256 = (Get-FileHash -LiteralPath $stderrPath -Algorithm SHA256).Hash
            stdoutBytes = ([Text.Encoding]::UTF8.GetByteCount($stdout))
            stderrBytes = ([Text.Encoding]::UTF8.GetByteCount($stderr))
            stdoutPreview = $stdout.Substring(0, [Math]::Min(8192, $stdout.Length))
            stderrPreview = $stderr.Substring(0, [Math]::Min(8192, $stderr.Length))
            readOnly = $true
        }
        $records.Add($record)
        return [pscustomobject]$record
    }
    finally {
        $process.Dispose()
    }
}

[void][IO.Directory]::CreateDirectory($reportDirectory)
[void][IO.Directory]::CreateDirectory($logDirectory)
$report = [ordered]@{
    kind = 'Read-only physical PICO startup-state capture while user observes a white loading spinner'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    expectedSerial = $ExpectedSerial
    serverEndpoint = "$serverAddress`:$ServerPort"
    expectedServerPid = $ExpectedServerPid
    adbPath = $adbPath
    adbSha256 = $expectedAdbSha256
    userObservation = 'User reports the opened APK remains on a white circular loading indicator; no visual interpretation is made by this script.'
    packagePids = [ordered]@{}
    commands = @()
    serverStartedOrStoppedByScript = $false
    deviceSettingsChanged = $false
    installOrLaunchPerformed = $false
    status = 'STARTING'
    errors = @()
}

try {
    Assert-ServerIdentity
    $report.deviceState = (Invoke-ReadOnlyAdb -Arguments @('get-state') -Label 'get-state').stdoutPreview.Trim()
    $report.deviceSerial = (Invoke-ReadOnlyAdb -Arguments @('get-serialno') -Label 'get-serialno').stdoutPreview.Trim()
    $report.topActivity = (Invoke-ReadOnlyAdb -Arguments @('shell', 'dumpsys', 'activity', 'top') -TimeoutSeconds 30 -Label 'activity-top').stdoutPreview
    $report.activitySummary = (Invoke-ReadOnlyAdb -Arguments @('shell', 'dumpsys', 'activity', 'activities') -TimeoutSeconds 30 -Label 'activity-activities').stdoutPreview
    $report.windowSummary = (Invoke-ReadOnlyAdb -Arguments @('shell', 'dumpsys', 'window', 'windows') -TimeoutSeconds 30 -Label 'window-windows').stdoutPreview
    $report.surfaceSummary = (Invoke-ReadOnlyAdb -Arguments @('shell', 'dumpsys', 'SurfaceFlinger', '--list') -TimeoutSeconds 30 -Label 'surface-list').stdoutPreview
    foreach ($package in $packages) {
        $pidResult = Invoke-ReadOnlyAdb -Arguments @('shell', 'pidof', $package) -TimeoutSeconds 15 -Label ('pid-' + $package)
        $report.packagePids[$package] = [ordered]@{ exitCode = $pidResult.exitCode; pid = $pidResult.stdoutPreview.Trim(); stdoutPath = $pidResult.stdoutPath; stdoutSha256 = $pidResult.stdoutSha256 }
        $packagePid = @($pidResult.stdoutPreview -split '\s+' | Where-Object { $_ -match '^\d+$' } | Select-Object -First 1)
        if ($packagePid.Count -gt 0) {
            $logResult = Invoke-ReadOnlyAdb -Arguments @('shell', 'logcat', '-d', '-v', 'threadtime', ('--pid=' + $packagePid[0])) -TimeoutSeconds 30 -Label ('logcat-' + $package)
            $fullLogText = [IO.File]::ReadAllText((Join-Path $workspaceRoot $logResult.stdoutPath))
            $report.packagePids[$package].logcat = [ordered]@{ pid = [int]$packagePid[0]; path = $logResult.stdoutPath; sha256 = $logResult.stdoutSha256; bytes = $logResult.stdoutBytes; xrMarkerCount = @([regex]::Matches($fullLogText, 'JIANGNAN_XR_CHUNK')).Count; gardenCallbackCount = @([regex]::Matches($fullLogText, 'JIANGNAN_GARDEN_CALLBACK')).Count; fatalSignatureObserved = ($fullLogText -match '(?im)(FATAL EXCEPTION|AndroidRuntime:|SIGSEGV|abort message)') }
        }
    }
    $report.status = 'READ_ONLY_STARTUP_STATE_CAPTURED'
}
catch {
    $report.status = 'READ_ONLY_CAPTURE_FAILED'
    $report.errors += $_.Exception.ToString()
}
finally {
    $report.commands = @($records)
    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    try { Assert-ServerIdentity; $report.serverStillSame = $true } catch { $report.serverStillSame = $false; $report.errors += ('Final server guard: ' + $_.Exception.Message) }
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 15), [Text.UTF8Encoding]::new($false))
}

Write-Output ('Physical startup capture: ' + $report.status)
Write-Output ('Evidence: ' + $reportPath)
Write-Output ('Server still same: ' + $report.serverStillSame)
