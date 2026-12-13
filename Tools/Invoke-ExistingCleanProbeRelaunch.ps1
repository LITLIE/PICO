[CmdletBinding()]
param(
    [string]$ExpectedSerial = 'PICO_DEVICE_SERIAL',
    [int]$ServerPort = 5037,
    [int]$ExpectedServerPid = 32880,
    [int]$ObserveSeconds = 15
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$adbPath = 'D:\AndroidSdk\Sdk\platform-tools\adb.exe'
$expectedAdbSha256 = '957E46B8615F7AF5B7292A2DDABE98D2E61940C3FB2B0545756507F080613E71'
$serverAddress = '127.0.0.1'
$packageId = 'com.jiangnan.picointegrationprobe'
$activityComponent = "$packageId/com.unity3d.player.UnityPlayerActivity"
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$logDirectory = Join-Path $workspaceRoot ('Logs\PhysicalPicoRelaunch\' + $runId)
$reportDirectory = Join-Path $workspaceRoot 'Documents\TestEvidence'
$reportPath = Join-Path $reportDirectory ('PhysicalPicoRelaunch-' + $runId + '.json')
$records = [Collections.Generic.List[object]]::new()
$launchAttempted = $false

function Assert-Server {
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $ServerPort -ErrorAction SilentlyContinue | Where-Object LocalAddress -eq $serverAddress)
    if ($listeners.Count -ne 1 -or [int]$listeners[0].OwningProcess -ne $ExpectedServerPid) { throw 'Existing ADB server listener guard failed.' }
    $processInfo = Get-CimInstance Win32_Process -Filter "ProcessId = $ExpectedServerPid"
    if ($null -eq $processInfo -or $processInfo.Name -ne 'adb.exe' -or [IO.Path]::GetFullPath($processInfo.ExecutablePath) -ine [IO.Path]::GetFullPath($adbPath)) { throw 'Existing ADB server process guard failed.' }
    if ((Get-FileHash -LiteralPath $adbPath -Algorithm SHA256).Hash -cne $expectedAdbSha256) { throw 'Existing ADB server hash guard failed.' }
}

function Invoke-Adb {
    param([Parameter(Mandatory = $true)][string[]]$Arguments,[int]$TimeoutSeconds = 30,[bool]$ReadOnly = $true,[string]$Label)
    Assert-Server
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $adbPath
    $startInfo.WorkingDirectory = $workspaceRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @('-H',$serverAddress,'-P',[string]$ServerPort,'-s',$ExpectedSerial) + $Arguments) { $startInfo.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $startedUtc = [DateTime]::UtcNow.ToString('o')
    try {
        [void]$process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) { $process.Kill($true); [void]$process.WaitForExit(5000); throw "ADB command timeout: $($Arguments -join ' ')" }
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        Assert-Server
        $safeLabel = $Label -replace '[^A-Za-z0-9_.-]', '_'
        $stdoutPath = Join-Path $logDirectory ($safeLabel + '.stdout.txt')
        $stderrPath = Join-Path $logDirectory ($safeLabel + '.stderr.txt')
        [IO.File]::WriteAllText($stdoutPath,$stdout,[Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText($stderrPath,$stderr,[Text.UTF8Encoding]::new($false))
        $record = [ordered]@{label=$Label;arguments=@($Arguments);startedUtc=$startedUtc;endedUtc=[DateTime]::UtcNow.ToString('o');exitCode=$process.ExitCode;readOnly=$ReadOnly;stdoutPath=[IO.Path]::GetRelativePath($workspaceRoot,$stdoutPath);stderrPath=[IO.Path]::GetRelativePath($workspaceRoot,$stderrPath);stdoutSha256=(Get-FileHash $stdoutPath -Algorithm SHA256).Hash;stderrSha256=(Get-FileHash $stderrPath -Algorithm SHA256).Hash;stdoutBytes=([Text.Encoding]::UTF8.GetByteCount($stdout));stderrBytes=([Text.Encoding]::UTF8.GetByteCount($stderr));stdout=$stdout;stderr=$stderr}
        $records.Add($record)
        return [pscustomobject]$record
    }
    finally { $process.Dispose() }
}

foreach ($path in @($logDirectory,$reportDirectory)) { [void][IO.Directory]::CreateDirectory($path) }
$report = [ordered]@{kind='Fresh relaunch of installed physical CleanProbe while investigating white loading spinner';startedUtc=[DateTime]::UtcNow.ToString('o');serial=$ExpectedSerial;serverEndpoint="$serverAddress`:$ServerPort";serverPid=$ExpectedServerPid;serverSha256=$expectedAdbSha256;packageId=$packageId;activityComponent=$activityComponent;observeSeconds=$ObserveSeconds;prePid=$null;launch=$null;applicationPid=$null;pidSamples=@();activityStateBefore=$null;activityStateAfter=$null;logcat=$null;xrMarkerCount=0;decodedObservationCount=0;cleanup=$null;commands=@();status='STARTING';errors=@();serverStartedOrStoppedByScript=$false;uninstallPerformed=$false;dataCleared=$false;deviceSettingsChanged=$false}
try {
    $state = Invoke-Adb @('get-state') 15 $true 'get-state'
    $serial = Invoke-Adb @('get-serialno') 15 $true 'get-serialno'
    if ($serial.stdout.Trim() -cne $ExpectedSerial) { throw "Serial guard mismatch: $($serial.stdout.Trim())" }
    $before = Invoke-Adb @('shell','dumpsys','activity','activities') 30 $true 'activity-before'
    $report.activityStateBefore = $before.stdout
    $pre = Invoke-Adb @('shell','pidof',$packageId) 15 $true 'pid-before'
    $report.prePid = $pre.stdout.Trim()
    $stopBefore = Invoke-Adb @('shell','am','force-stop',$packageId) 20 $false 'force-stop-before'
    $launchAttempted = $true
    $launch = Invoke-Adb @('shell','am','start','-W','-n',$activityComponent) 30 $false 'launch'
    $report.launch = [ordered]@{exitCode=$launch.exitCode;stdout=$launch.stdout;stderr=$launch.stderr;success=($launch.exitCode -eq 0 -and $launch.stdout -match '(?im)Status:\s+ok|Complete')}
    $pidResult = Invoke-Adb @('shell','pidof',$packageId) 15 $true 'pid-after-launch'
    $appPid = @($pidResult.stdout -split '\s+' | Where-Object { $_ -match '^\d+$' } | Select-Object -First 1)
    if ($appPid.Count -eq 0) { throw 'No process PID after fresh launch.' }
    $report.applicationPid = [int]$appPid[0]
    for ($second = 0; $second -le $ObserveSeconds; $second++) {
        if ($second -gt 0) { Start-Sleep -Seconds 1 }
        $sample = Invoke-Adb @('shell','pidof',$packageId) 15 $true ('pid-sample-' + $second)
        $samplePid = @($sample.stdout -split '\s+' | Where-Object { $_ -match '^\d+$' } | Select-Object -First 1)
        $report.pidSamples += [ordered]@{requestedElapsedSeconds=$second;observedPid=if($samplePid.Count -gt 0){[int]$samplePid[0]}else{$null};commandExitCode=$sample.exitCode;capturedUtc=$sample.endedUtc}
    }
    $after = Invoke-Adb @('shell','dumpsys','activity','activities') 30 $true 'activity-after'
    $report.activityStateAfter = $after.stdout
    $log = Invoke-Adb @('shell','logcat','-d','-v','threadtime',('--pid=' + $report.applicationPid)) 30 $true 'logcat-pid-bound'
    $logPath = Join-Path $logDirectory 'app-logcat-pid-bound.log'
    [IO.File]::WriteAllText($logPath,$log.stdout,[Text.UTF8Encoding]::new($false))
    $report.logcat = [ordered]@{path=[IO.Path]::GetRelativePath($workspaceRoot,$logPath);sha256=(Get-FileHash $logPath -Algorithm SHA256).Hash;bytes=(Get-Item $logPath).Length;pid=$report.applicationPid;capturedWithoutClear=$true}
    $report.xrMarkerCount=@([regex]::Matches($log.stdout,'JIANGNAN_XR_CHUNK')).Count
    $report.status='FRESH_RELAUNCH_CAPTURED_HUMAN_CHECK_REQUIRED'
}
catch { $report.status='FRESH_RELAUNCH_FAILED';$report.errors+=($_.Exception.ToString()) }
finally {
    if ($launchAttempted) {
        try {
            $stop = Invoke-Adb @('shell','am','force-stop',$packageId) 20 $false 'cleanup-force-stop'
            $afterPid = Invoke-Adb @('shell','pidof',$packageId) 15 $true 'cleanup-pid'
            $report.cleanup=[ordered]@{forceStopExitCode=$stop.exitCode;pidAfterForceStop=$afterPid.stdout.Trim();packageRetained=$true;uninstallPerformed=$false;dataCleared=$false}
        } catch { $report.errors+=('Cleanup: ' + $_.Exception.Message);$report.cleanup=[ordered]@{cleanupAttempted=$true;error=$_.Exception.Message;packageRetained=$true;uninstallPerformed=$false;dataCleared=$false} }
    }
    $report.commands=@($records|ForEach-Object{ $copy=[ordered]@{};foreach($property in $_.PSObject.Properties){if($property.Name -notin @('stdout','stderr')){$copy[$property.Name]=$property.Value}};$copy })
    $report.endedUtc=[DateTime]::UtcNow.ToString('o')
    try { Assert-Server;$report.serverStillSame=$true } catch { $report.serverStillSame=$false;$report.errors+=('Final server guard: '+$_.Exception.Message) }
    [IO.File]::WriteAllText($reportPath,($report|ConvertTo-Json -Depth 14),[Text.UTF8Encoding]::new($false))
}
Write-Output ('Relaunch status: ' + $report.status)
Write-Output ('Evidence: ' + $reportPath)
Write-Output ('Server still same: ' + $report.serverStillSame)
