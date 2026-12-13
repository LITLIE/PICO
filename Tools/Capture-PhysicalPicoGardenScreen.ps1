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
$packageId = 'com.jiangnan.zhichijiangnan'
$activityComponent = "$packageId/com.unity3d.player.UnityPlayerActivity"
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$logDirectory = Join-Path $workspaceRoot ('Logs\PhysicalPicoGardenScreen\' + $runId)
$reportDirectory = Join-Path $workspaceRoot 'Documents\TestEvidence'
$imagePath = Join-Path $logDirectory 'screen.png'
$reportPath = Join-Path $reportDirectory ('PhysicalPicoGardenScreen-' + $runId + '.json')
$records = [Collections.Generic.List[object]]::new()
$launchAttempted = $false
$report = [ordered]@{
    kind = 'Physical PICO nonfinal Garden candidate one-frame screenshot; not user-confirmed headset view'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    serial = $ExpectedSerial
    serverEndpoint = "127.0.0.1`:$ServerPort"
    serverPid = $ExpectedServerPid
    packageId = $packageId
    apkSha256 = 'E3FB3FD51CF873516C40E398ACDAD4925E2F9899BF15D7E067124377E2411AD6'
    installedVersionCode = $null
    installedTargetSdk = $null
    launch = $null
    screenshot = $null
    cleanup = $null
    commands = @()
    serverStartedOrStoppedByScript = $false
    packageRetained = $true
    packageUninstalled = $false
    dataCleared = $false
    deviceSettingsChanged = $false
    deviceOsChanged = $false
    humanVisualConfirmation = $false
    status = 'STARTING'
    errors = @()
    serverStillSame = $null
    endedUtc = $null
}

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $fullPath = [IO.Path]::GetFullPath($Path)
    if ($fullPath -ne $workspaceRoot -and -not $fullPath.StartsWith($workspaceRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing path outside D:\VR_PICO: $fullPath"
    }
    $currentPath = $fullPath
    while ($currentPath) {
        if (Test-Path -LiteralPath $currentPath) {
            $entry = Get-Item -LiteralPath $currentPath -Force
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing reparse point: $currentPath" }
        }
        if ($currentPath -eq $workspaceRoot) { break }
        $currentPath = [IO.Path]::GetDirectoryName($currentPath)
    }
}

function Assert-ServerIdentity {
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $ServerPort -ErrorAction SilentlyContinue | Where-Object LocalAddress -eq '127.0.0.1')
    if ($listeners.Count -ne 1 -or [int]$listeners[0].OwningProcess -ne $ExpectedServerPid) { throw 'Existing ADB listener identity check failed.' }
    $server = Get-CimInstance Win32_Process -Filter "ProcessId = $ExpectedServerPid"
    if ($null -eq $server -or $server.Name -ne 'adb.exe' -or [IO.Path]::GetFullPath($server.ExecutablePath) -ine [IO.Path]::GetFullPath($adbPath)) { throw 'Existing ADB process identity check failed.' }
    if ((Get-FileHash -LiteralPath $adbPath -Algorithm SHA256).Hash -cne $expectedAdbSha256) { throw 'ADB executable hash check failed.' }
}

function Invoke-AdbCapture {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$Label,
        [int]$TimeoutSeconds = 30,
        [switch]$BinaryStdout,
        [switch]$SkipGuard,
        [switch]$AllowNonZero
    )
    if (-not $SkipGuard) {
        Assert-ServerIdentity
        $serialCheck = Invoke-AdbCapture -Arguments @('get-serialno') -Label ($Label + '-serial-guard') -TimeoutSeconds 15 -SkipGuard
        if ($serialCheck.StdOut.Trim() -cne $ExpectedSerial) { throw "Pinned serial check failed before ${Label}." }
        Assert-ServerIdentity
    }

    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $adbPath
    $startInfo.WorkingDirectory = $workspaceRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.RedirectStandardOutput = $true
    foreach ($argument in (@('-H', '127.0.0.1', '-P', [string]$ServerPort, '-s', $ExpectedSerial) + $Arguments)) { $startInfo.ArgumentList.Add($argument) }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $startedUtc = [DateTime]::UtcNow.ToString('o')
    $output = $null
    $errorText = $null
    try {
        [void]$process.Start()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if ($BinaryStdout) {
            $outputStream = [IO.File]::Open($imagePath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
            try {
                $copyTask = $process.StandardOutput.BaseStream.CopyToAsync($outputStream)
                $copyDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
                while (-not $process.HasExited -or -not $copyTask.IsCompleted) {
                    if ([DateTime]::UtcNow -ge $copyDeadline) {
                        if (-not $process.HasExited) { $process.Kill($true) }
                        [void]$process.WaitForExit(5000)
                        try { $copyTask.GetAwaiter().GetResult() } catch { }
                        throw "ADB binary capture exceeded ${TimeoutSeconds}s: $Label"
                    }
                    Start-Sleep -Milliseconds 50
                }
                $copyTask.GetAwaiter().GetResult()
            }
            finally { $outputStream.Dispose() }
        }
        else {
            $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        }
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            [void]$process.WaitForExit(5000)
            throw "ADB command exceeded ${TimeoutSeconds}s: $Label"
        }
        $errorText = $stderrTask.GetAwaiter().GetResult()
        if (-not $BinaryStdout) { $output = $stdoutTask.GetAwaiter().GetResult() }
        Assert-ServerIdentity
        $record = [ordered]@{
            label = $Label
            arguments = @($Arguments)
            startedUtc = $startedUtc
            endedUtc = [DateTime]::UtcNow.ToString('o')
            exitCode = $process.ExitCode
            standardError = $errorText
        }
        if ($BinaryStdout) {
            $record.stdoutFile = [IO.Path]::GetRelativePath($workspaceRoot, $imagePath)
            $record.stdoutBytes = (Get-Item -LiteralPath $imagePath).Length
            $record.stdoutSha256 = (Get-FileHash -LiteralPath $imagePath -Algorithm SHA256).Hash
        }
        else {
            $record.stdout = $output
        }
        [void]$records.Add([pscustomobject]$record)
        if ($process.ExitCode -ne 0 -and -not $AllowNonZero) { throw "ADB command failed ($($process.ExitCode)): $Label`n$errorText" }
        return [pscustomobject]@{ ExitCode = $process.ExitCode; StdOut = $output; StdErr = $errorText }
    }
    finally { $process.Dispose() }
}

foreach ($path in @($logDirectory, $reportDirectory)) {
    Assert-WorkspacePath $path
    [IO.Directory]::CreateDirectory($path) | Out-Null
    Assert-WorkspacePath $path
}

try {
    Assert-ServerIdentity
    $deviceState = Invoke-AdbCapture -Arguments @('get-state') -Label 'device-state' -TimeoutSeconds 15
    if ($deviceState.StdOut.Trim() -ne 'device') { throw 'Pinned PICO is not ready.' }
    $packagePath = Invoke-AdbCapture -Arguments @('shell', 'pm', 'path', $packageId) -Label 'candidate-package-present' -TimeoutSeconds 20
    $installedPath = [string]$packagePath.StdOut
    if ($installedPath.Trim() -notmatch '^package:/data/app/.+/base\.apk$') { throw 'Expected installed Garden candidate package was not found.' }
    $packageDetails = Invoke-AdbCapture -Arguments @('shell', 'dumpsys', 'package', $packageId) -Label 'candidate-package-identity' -TimeoutSeconds 30
    if ($packageDetails.StdOut -notmatch '(?m)versionCode=6\b' -or $packageDetails.StdOut -notmatch '(?m)targetSdk=32\b') { throw 'Installed package is not the pinned Garden v6 candidate.' }
    $report.installedVersionCode = 6
    $report.installedTargetSdk = 32

    $launchAttempted = $true
    $launch = Invoke-AdbCapture -Arguments @('shell', 'am', 'start', '-W', '-n', $activityComponent) -Label 'launch-candidate' -TimeoutSeconds 45
    $report.launch = [ordered]@{ exitCode = $launch.ExitCode; stdout = $launch.StdOut; success = ($launch.ExitCode -eq 0 -and $launch.StdOut -match '(?im)Status:\s+ok|Complete') }
    if (-not $report.launch.success) { throw 'Candidate Activity launch did not succeed.' }

    Start-Sleep -Seconds 4
    $screenshot = Invoke-AdbCapture -Arguments @('exec-out', 'screencap', '-p') -Label 'device-screen-png' -TimeoutSeconds 30 -BinaryStdout
    $imageBytes = [IO.File]::ReadAllBytes($imagePath)
    $pngSignature = [byte[]](137, 80, 78, 71, 13, 10, 26, 10)
    if ($imageBytes.Length -lt 1024) { throw 'Captured screen output is empty.' }
    for ($signatureIndex = 0; $signatureIndex -lt $pngSignature.Length; $signatureIndex++) {
        if ($imageBytes[$signatureIndex] -ne $pngSignature[$signatureIndex]) { throw 'Captured screen output is not a PNG image.' }
    }
    $report.screenshot = [ordered]@{ path = [IO.Path]::GetRelativePath($workspaceRoot, $imagePath); bytes = $imageBytes.Length; sha256 = (Get-FileHash -LiteralPath $imagePath -Algorithm SHA256).Hash; capturedUtc = [DateTime]::UtcNow.ToString('o') }
    $report.status = 'SCREENSHOT_CAPTURED_NOT_HUMAN_HEADSET_CONFIRMATION'
}
catch {
    $report.status = 'PHYSICAL_SCREEN_CAPTURE_FAILED'
    $report.errors += $_.Exception.ToString()
}
finally {
    if ($launchAttempted) {
        try {
            $stop = Invoke-AdbCapture -Arguments @('shell', 'am', 'force-stop', $packageId) -Label 'cleanup-force-stop-candidate' -TimeoutSeconds 20
            $postStop = Invoke-AdbCapture -Arguments @('shell', 'pidof', $packageId) -Label 'cleanup-candidate-pid' -TimeoutSeconds 15 -AllowNonZero
            if ($postStop.ExitCode -notin @(0, 1) -or -not [string]::IsNullOrWhiteSpace($postStop.StdOut)) { throw 'Candidate process remained after force-stop.' }
            if ($postStop.ExitCode -notin @(0, 1) -or -not [string]::IsNullOrWhiteSpace($postStop.StdOut)) { throw 'Candidate process remained after force-stop.' }
            $report.cleanup = [ordered]@{ forceStopExitCode = $stop.ExitCode; pidAfterForceStop = $postStop.StdOut.Trim(); packageRetained = $true }
        }
        catch {
            $report.errors += ('Force-stop cleanup: ' + $_.Exception.Message)
            $report.cleanup = [ordered]@{ error = $_.Exception.Message; packageRetained = $true }
        }
    }
    try { Assert-ServerIdentity; $report.serverStillSame = $true }
    catch { $report.serverStillSame = $false; $report.errors += ('ADB server final check: ' + $_.Exception.Message) }
    if ($report.status -ne 'SCREENSHOT_CAPTURED_NOT_HUMAN_HEADSET_CONFIRMATION' -and (Test-Path -LiteralPath $imagePath)) {
        Assert-WorkspacePath $imagePath
        $partialImage = Get-Item -LiteralPath $imagePath -Force
        if ($partialImage.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing partial screenshot cleanup through a reparse point.' }
        try { Remove-Item -LiteralPath $imagePath -Force -ErrorAction Stop }
        catch { [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($imagePath, [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs, [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin) }
    }
    $report.commands = @($records)
    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    Assert-WorkspacePath $reportPath
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
}

Write-Output ('Physical screen capture status: ' + $report.status)
Write-Output ('Report: ' + $reportPath)
if ($report.screenshot) { Write-Output ('Screenshot: ' + $imagePath) }
