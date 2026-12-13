[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$DiagnosticBuildReportPath,
    [Parameter(Mandatory = $true)][string]$DiagnosticApkPath,
    [Parameter(Mandatory = $true)][string]$WindowsCheckpointDirectory,
    [Parameter(Mandatory = $true)][string]$ExpectedWindowsBuildInfoSha256,
    [ValidateRange(45, 90)][int]$ObserveSeconds = 55,
    [ValidateRange(120, 600)][int]$BootTimeoutSeconds = 300
)

$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspaceRoot.TrimEnd('\') + '\'
$emulatorRoot = Join-Path $workspaceRoot 'swan_rls_spaceos_K_pico_emulator_win64_20261130'
$launcher = Join-Path $workspaceRoot 'Tools\Start-PicoEmulator.bat'
$adbExecutable = Join-Path $emulatorRoot 'system-images\platform-tools\adb.exe'
$emulatorExecutable = Join-Path $emulatorRoot 'emulator.exe'
$expectedEmulatorPath = [IO.Path]::GetFullPath($emulatorExecutable)
$androidUserRoot = Join-Path $emulatorRoot 'picoAvdConfig'
$privateAdbPort = 5038
$guestPort = 47886
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$runTemp = Join-Path $workspaceRoot ('.agent_tmp\pico-room-collaboration\' + $runId)
$temporaryRoot = Join-Path $runTemp 'temp'
$logRoot = Join-Path $workspaceRoot 'Logs\PicoRoomCollaboration'
$emulatorLog = Join-Path $logRoot ('Emulator-' + $runId + '.log')
$adbLog = Join-Path $logRoot ('ADB-' + $runId + '.log')
$hostLog = Join-Path $logRoot ('WindowsHost-' + $runId + '.log')
$guestPidLog = Join-Path $logRoot ('GuestPID-' + $runId + '.logcat')
$systemLog = Join-Path $logRoot ('GuestSystem-' + $runId + '.logcat')
$apkRoot = Join-Path $workspaceRoot 'Builds\PICO\Diagnostics'
$reportRoot = Join-Path $workspaceRoot 'Documents\TestEvidence\PicoRoomPeerDiagnostic'
$reportPath = Join-Path $reportRoot ('Run-' + $runId + '.json')
$diagBuildPath = [IO.Path]::GetFullPath($DiagnosticBuildReportPath)
$diagApk = [IO.Path]::GetFullPath($DiagnosticApkPath)
$windowsRoot = [IO.Path]::GetFullPath($WindowsCheckpointDirectory)
$windowsInfoPath = Join-Path $windowsRoot 'BUILD_INFO.json'
$windowsResultPath = Join-Path $windowsRoot 'CheckpointResult.json'
$windowsZipPath = Join-Path $windowsRoot 'Jiangnan-Windows-NONFINAL.zip'
$freshWindowsRoot = $null
$windowsPlayer = $null
$windowsBuildGuid = $null
$windowsExeHash = $null
$windowsAssemblyHash = $null
$applicationId = 'com.jiangnan.zhichijiangnan.roomdiag'
$componentName = $applicationId + '/com.unity3d.player.UnityPlayerActivity'
$baselineProcessIds = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Select-Object -ExpandProperty ProcessId)
$baselineAdbProcessIds = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object Name -eq 'adb.exe' | Select-Object -ExpandProperty ProcessId)
$baselineEmulatorProcessIds = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object Name -in @('emulator.exe', 'qemu-system-x86_64.exe') | Select-Object -ExpandProperty ProcessId)
$baselinePlayerIds = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object Name -eq 'Jiangnan.exe' | Select-Object -ExpandProperty ProcessId)
$baselineListeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object LocalPort -in @($privateAdbPort, $guestPort))
$baselineWorkRoot = Join-Path $workspaceRoot 'UserData\Works'
$preexistingWorkInventory = @()
$launcherProcess = $null
$emulatorProcess = $null
$emulatorQemuProcess = $null
$adbServerProcess = $null
$hostProcess = $null
$hostLauncherReportPath = $null
$serial = $null
$guestPid = $null
$adbServerStartedByRun = $false
$reverseCreatedByRun = $false
$applicationInstalledByRun = $false
$launchAttemptCount = 0
$reportFailure = $null
$report = [ordered]@{
    runId = $runId
    capturedStartUtc = [DateTime]::UtcNow.ToString('o')
    status = 'NOT_STARTED'
    evidenceBoundary = 'One actual Windows Unity Player host and one independent x86_64 Android software-emulator Guest use the production GrayboxRoomAdapter TCP wire protocol. This is neither physical PICO 4 nor hardware LAN evidence.'
    diagnosticPackageId = $applicationId
    diagnosticBuildGuid = $null
    diagnosticApk = $null
    diagnosticApkSha256 = $null
    windowsPackageZipSha256 = $null
    windowsHostBuildGuid = $null
    pcHostIp = '127.0.0.1'
    pcTcpPort = $guestPort
    hostTransportPath = 'ADB reverse tcp:47886 to Windows loopback tcp:47886; does not modify Windows firewall.'
    emulator = $null
    androidGuest = $null
    bootQualification = $null
    appLaunchCount = 0
    appInstallOutput = $null
    hostReadyObserved = $false
    guestActivityLaunchObserved = $false
    guestLogMarkerObserved = $false
    guestResultPayloadTruncatedByLogcat = $false
    diagnosticResult = $null
    windowsHostResult = $null
    reconnectMatched = $false
    guestAckMilliseconds = @()
    medianGuestAckMilliseconds = $null
    p95GuestAckMilliseconds = $null
    userWorkSlotBefore = @()
    userWorkSlotAfter = @()
    userWorkSlotUnchanged = $false
    reverseCreatedByThisRun = $false
    reverseRemovedByThisRun = $false
    apkInstalledByThisRun = $false
    guestForceStopped = $false
    adbStop = $null
    emulatorStop = $null
    pidLog = $null
    systemLog = $null
    vendorExternalWriteWarning = 'PICO QEMU has previously announced temporary gRPC/JWK registration under C:\Users\<USER>\AppData\Local\Temp\avd\pico_running despite D: TEMP/TMP redirection. This run never inspects or cleans C: files. Any new side effect must be reported and left untouched.'
    cleanupVerified = $false
    cleanupErrors = @()
    startedUtc = [DateTime]::UtcNow.ToString('o')
    finishedUtc = $null
    failure = $null
}

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspaceRoot -and -not $resolved.StartsWith($workspacePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the authorized D: workspace: $resolved"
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

function Get-Sha256 {
    param([Parameter(Mandatory = $true)][string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

function Assert-Condition {
    param([Parameter(Mandatory = $true)][bool]$Condition, [Parameter(Mandatory = $true)][string]$Message)
    if (-not $Condition) { throw $Message }
}

function Get-WorkInventory {
    if (-not (Test-Path -LiteralPath $baselineWorkRoot -PathType Container)) { return @() }
    $items = @(foreach ($file in Get-ChildItem -LiteralPath $baselineWorkRoot -File -Recurse -Force) {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($baselineWorkRoot, $file.FullName).Replace('\', '/')
            bytes = $file.Length
            sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
    })
    return @($items | Sort-Object path)
}

function Invoke-Adb {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [ValidateRange(1, 180)][int]$TimeoutSeconds = 12,
        [switch]$AllowExitOne
    )
    $info = [Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $adbExecutable
    foreach ($argument in @('-P', [string]$privateAdbPort) + $Arguments) { $info.ArgumentList.Add($argument) }
    $info.WorkingDirectory = $workspaceRoot
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.Environment['TEMP'] = $temporaryRoot
    $info.Environment['TMP'] = $temporaryRoot
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $info
    if (-not $process.Start()) { throw "Could not start private ADB: $($Arguments -join ' ')" }
    $outputTask = $process.StandardOutput.ReadToEndAsync()
    $errorTask = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        if (-not $process.WaitForExit(2000)) { $process.Kill($true); $process.WaitForExit() }
        throw "ADB exceeded $TimeoutSeconds seconds: $($Arguments -join ' ')"
    }
    $result = [ordered]@{
        command = ($Arguments -join ' ')
        exitCode = $process.ExitCode
        stdout = $outputTask.Result
        stderr = $errorTask.Result
    }
    $process.Dispose()
    if ($result.exitCode -ne 0 -and -not ($AllowExitOne -and $result.exitCode -eq 1)) {
        throw "ADB failed ($($result.exitCode)): $($result.stderr)"
    }
    return [pscustomobject]$result
}

function Invoke-GuestAdb {
    param([string[]]$Arguments, [int]$TimeoutSeconds = 12, [switch]$AllowExitOne)
    return Invoke-Adb -Arguments (@('-s', [string]$serial) + $Arguments) -TimeoutSeconds $TimeoutSeconds -AllowExitOne:$AllowExitOne
}

function Save-AdbOutput {
    param([string]$Path, [string]$Text)
    Assert-WorkspacePath $Path
    [IO.File]::WriteAllText($Path, $Text, [Text.UTF8Encoding]::new($false))
    return [ordered]@{ path = [IO.Path]::GetRelativePath($workspaceRoot, $Path).Replace('\', '/'); bytes = (Get-Item -LiteralPath $Path).Length; sha256 = (Get-Sha256 $Path) }
}

function Get-NewQemuProcess {
    $items = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
        $_.Name -eq 'qemu-system-x86_64.exe' -and $_.ProcessId -notin $baselineProcessIds -and
        $_.CommandLine -match '(?i)swan_rls_spaceos_K_pico_emulator_win64_20261130'
    })
    if ($items.Count -gt 1) { throw 'More than one new workspace QEMU process appeared.' }
    return $items | Select-Object -First 1
}

function Read-GuestBootState {
    $boot = Invoke-GuestAdb @('shell', 'getprop', 'sys.boot_completed') -TimeoutSeconds 5
    $uptime = Invoke-GuestAdb @('shell', 'cat', '/proc/uptime') -TimeoutSeconds 5
    $uptimeMatch = [regex]::Match($uptime.stdout, '^\s*(?<seconds>[0-9]+(?:\.[0-9]+)?)\s+')
    if (-not $uptimeMatch.Success) {
        throw 'The Guest uptime response is malformed; cannot qualify a fresh software-emulator boot.'
    }
    $uptimeSecondsText = $uptimeMatch.Groups['seconds'].Value
    $bootIdResult = Invoke-GuestAdb @('shell', 'cat', '/proc/sys/kernel/random/boot_id') -TimeoutSeconds 5 -AllowExitOne
    $bootId = if ($bootIdResult.exitCode -eq 0 -and $bootIdResult.stdout.Trim() -match '^[0-9a-fA-F-]{36}$') {
        $bootIdResult.stdout.Trim().ToLowerInvariant()
    } else { $null }
    return [pscustomobject]@{
        utc = [DateTime]::UtcNow.ToString('o')
        bootCompleted = $boot.stdout.Trim()
        guestUptimeSeconds = [double]::Parse($uptimeSecondsText, [Globalization.CultureInfo]::InvariantCulture)
        bootId = $bootId
    }
}

function Get-GuestColdBootQualification {
    $qemu = Get-NewQemuProcess
    if ($null -eq $qemu) { throw 'No new workspace QEMU process exists for this guest.' }
    $qemuStart = (Get-Process -Id $qemu.ProcessId -ErrorAction Stop).StartTime.ToUniversalTime()
    $samples = [Collections.Generic.List[object]]::new()
    $sawNotComplete = $false
    $previousBootId = $null
    $deadline = [DateTime]::UtcNow.AddSeconds(300)
    while ([DateTime]::UtcNow -lt $deadline) {
        $sample = Read-GuestBootState
        $qemuAge = ([DateTime]::UtcNow - $qemuStart).TotalSeconds
        $sample | Add-Member -NotePropertyName qemuAgeSeconds -NotePropertyValue ([Math]::Round($qemuAge, 3))
        $samples.Add($sample)
        if ($sample.bootCompleted -in @('', '0')) { $sawNotComplete = $true }
        if ($sample.bootId) {
            if ($previousBootId -and $previousBootId -ne $sample.bootId) { throw 'The Guest boot ID changed during one emulator session.' }
            $previousBootId = $sample.bootId
        }
        if ($sample.bootCompleted -eq '1') {
            $uptimeAligned = $sample.guestUptimeSeconds -ge 0 -and $sample.guestUptimeSeconds -le $qemuAge + 4
            if ($sawNotComplete -and $uptimeAligned -and ($samples.Count -eq 1 -or $sample.bootId -or -not $previousBootId)) {
                $assessment = [ordered]@{
                    qualified = $true
                    method = 'Guest sys.boot_completed transition plus monotonic /proc/uptime not older than owned QEMU age plus 4s; boot_id sampled when accessible.'
                    sawNotComplete = $sawNotComplete
                    guestUptimeSeconds = $sample.guestUptimeSeconds
                    qemuAgeSeconds = [Math]::Round($qemuAge, 3)
                    bootId = $sample.bootId
                    bootSamples = $samples.ToArray()
                }
                return [pscustomobject]$assessment
            }
            if (-not $sawNotComplete -and $samples.Count -ge 3 -and $uptimeAligned -and $sample.bootId) {
                $assessment = [ordered]@{
                    qualified = $true
                    method = 'Guest boot already completed when first accessible; three recent uptime samples align with newly owned QEMU process age and boot_id is stable. No restored-snapshot claim.'
                    sawNotComplete = $false
                    guestUptimeSeconds = $sample.guestUptimeSeconds
                    qemuAgeSeconds = [Math]::Round($qemuAge, 3)
                    bootId = $sample.bootId
                    bootSamples = $samples.ToArray()
                }
                return [pscustomobject]$assessment
            }
        }
        Start-Sleep -Milliseconds 1400
    }
    throw 'Guest cold-start evidence could not qualify within 300 seconds.'
}

function Get-UnityResultMarker {
    param([string]$Text, [string]$Marker)
    $results = @([regex]::Matches($Text, '(?m)^.*' + [regex]::Escape($Marker) + ' PASSED (?<path>D:\\VR_PICO\\[^\r\n]+\.json)\s*$') | ForEach-Object {
        $_.Groups['path'].Value
    })
    if ($results.Count -gt 1) { throw "The host emitted multiple $Marker completion reports." }
    return $results | Select-Object -First 1
}

function Start-WindowsRoomHost {
    $unityLog = Join-Path $logRoot ('Windows-Host-' + $runId + '.log')
    $arguments = @('-logFile', $unityLog, '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '800', '-force-d3d11',
        '--room-smoke', 'host', '--room-port', [string]$guestPort)
    $player = Join-Path $freshWindowsRoot 'Jiangnan.exe'
    $script:hostProcess = Start-Process -FilePath $player -ArgumentList $arguments -WorkingDirectory $freshWindowsRoot -WindowStyle Hidden -PassThru
    $report.hostPid = $script:hostProcess.Id
    $report.windowsHostPlayer = [IO.Path]::GetRelativePath($workspaceRoot, $player).Replace('\', '/')
    $report.windowsHostPlayerSha256 = Get-Sha256 $player
    $report.windowsHostAssemblySha256 = Get-Sha256 (Join-Path $freshWindowsRoot 'Jiangnan_Data\Managed\Assembly-CSharp.dll')
    $report.hostUnityLog = [IO.Path]::GetRelativePath($workspaceRoot, $unityLog).Replace('\', '/')
    $deadline = [DateTime]::UtcNow.AddSeconds(25)
    $ready = $false
    while ([DateTime]::UtcNow -lt $deadline) {
        $script:hostProcess.Refresh()
        if ($script:hostProcess.HasExited) { throw "Windows PC room-host Player exited early with code $($script:hostProcess.ExitCode)." }
        if (Test-Path -LiteralPath $unityLog -PathType Leaf) {
            if (Select-String -LiteralPath $unityLog -Pattern ('JIANGNAN_ROOM_HOST_READY\s+' + $guestPort) -Quiet) { $ready = $true; break }
        }
        Start-Sleep -Milliseconds 100
    }
    if (-not $ready) { throw 'The Windows Player did not confirm its diagnostic PC room listener.' }
    $listening = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -eq $guestPort)
    if ($listening.Count -eq 0) { throw 'The Windows room-host ready log appeared without an active TCP listener.' }
    $report.windowsHostReadyObserved = $true
    $report.windowsHostListeners = @($listening | ForEach-Object { [ordered]@{address=$_.Address.ToString();port=$_.Port} })
    $report.hostStartedUtc = [DateTime]::UtcNow.ToString('o')
    return $unityLog
}

function Stop-OwnedProcess {
    param([System.Diagnostics.Process]$Process, [string]$ExpectedPath, [string]$Label, [int]$WaitMs = 15000)
    if ($null -eq $Process) { return }
    try {
        $Process.Refresh()
        if (-not $Process.HasExited) {
            $actual = Get-CimInstance Win32_Process -Filter "ProcessId = $($Process.Id)" -ErrorAction SilentlyContinue
            if ($null -ne $actual -and ([IO.Path]::GetFullPath($actual.ExecutablePath)).Equals([IO.Path]::GetFullPath($ExpectedPath), [StringComparison]::OrdinalIgnoreCase)) {
                Stop-Process -Id $Process.Id -ErrorAction Continue
                [void]$Process.WaitForExit($WaitMs)
            } else { $report.cleanupErrors += ($Label + ' identity did not match its owned path; no stop sent.') }
        }
        $Process.Refresh()
        $report[$Label + 'Exited'] = $Process.HasExited
    }
    catch { $report.cleanupErrors += ($Label + ' cleanup: ' + $_.Exception.Message) }
}

function Stop-OwnedWorkspaceProcesses {
    $qemuRoot = [IO.Path]::GetFullPath((Join-Path $emulatorRoot 'qemu'))
    for ($attempt = 1; $attempt -le 6; $attempt++) {
        $owned = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
            $_.ProcessId -notin $baselineProcessIds -and
            (
                ($_.Name -eq 'emulator.exe' -and $_.ExecutablePath -and ([IO.Path]::GetFullPath($_.ExecutablePath)).Equals($expectedEmulatorPath, [StringComparison]::OrdinalIgnoreCase)) -or
                ($_.Name -eq 'qemu-system-x86_64.exe' -and $_.ExecutablePath -and ([IO.Path]::GetFullPath($_.ExecutablePath)).StartsWith($qemuRoot, [StringComparison]::OrdinalIgnoreCase)) -or
                ($_.Name -eq 'adb.exe' -and $_.ExecutablePath -and ([IO.Path]::GetFullPath($_.ExecutablePath)).Equals([IO.Path]::GetFullPath($adbExecutable), [StringComparison]::OrdinalIgnoreCase))
            )
        })
        foreach ($item in $owned) {
            try {
                Stop-Process -Id ([int]$item.ProcessId) -ErrorAction Stop
                $report.cleanupErrors += ('Stopped owned process during fallback cleanup: ' + $item.Name + '/' + $item.ProcessId)
            } catch {
                $report.cleanupErrors += ('Fallback process cleanup for ' + $item.Name + '/' + $item.ProcessId + ': ' + $_.Exception.Message)
            }
        }
        if ($owned.Count -eq 0) { break }
        Start-Sleep -Milliseconds 750
    }
}

function Assert-GuestProcess {
    $current = Invoke-GuestAdb @('shell', 'pidof', $applicationId) -TimeoutSeconds 4
    $ids = @($current.stdout.Trim() -split '\s+' | Where-Object { $_ -match '^\d+$' })
    if ($ids.Count -ne 1 -or $ids[0] -ne [string]$guestPid) { throw 'The diagnostic Guest process exited, restarted, or changed PID.' }
}

function Read-GuestUnityLog {
    $result = Invoke-GuestAdb @('logcat', '-d', '-v', 'threadtime', ('--pid=' + $guestPid), 'Unity:*', '*:S') -TimeoutSeconds 12
    return $result.stdout
}

function Inspect-PeerDiagnosticLog {
    param([string]$UnityLog)
    $results = [Collections.Generic.List[object]]::new()
    $chunkGroups = @{}
    foreach ($line in $UnityLog -split "`r?`n") {
        if ($line -match 'JIANGNAN_PEER_DIAG BEGIN (?<guid>[0-9a-f]{32})') {
            $results.Add([ordered]@{ kind='begin';buildGuid=$Matches['guid'] })
        }
        elseif ($line -match 'JIANGNAN_PEER_DIAG PROGRESS (?<stage>[A-Z0-9_]+)') {
            $results.Add([ordered]@{ kind='progress';stage=$Matches['stage'] })
        }
        elseif ($line -match 'JIANGNAN_PEER_DIAG RESULT_BEGIN (?<guid>[0-9a-f]{32}) (?<count>\d+) (?<bytes>\d+) (?<sha>[0-9a-f]{64})') {
            $chunkGroups[$Matches['guid']] = [ordered]@{ count=[int]$Matches['count']; bytes=[int]$Matches['bytes']; sha=$Matches['sha']; chunks=@{} }
        }
        elseif ($line -match 'JIANGNAN_PEER_DIAG RESULT_CHUNK (?<index>\d+) (?<chunk>[A-Za-z0-9+/=]+)') {
            foreach ($guid in @($chunkGroups.Keys)) { $chunkGroups[$guid].chunks[[int]$Matches['index']] = $Matches['chunk'] }
        }
        elseif ($line -match 'JIANGNAN_PEER_DIAG RESULT_END (?<sha>[0-9a-f]{64})') {
            foreach ($guid in @($chunkGroups.Keys)) {
                $group = $chunkGroups[$guid]
                if ($group.sha -ne $Matches['sha'] -or $group.chunks.Count -ne $group.count) { continue }
                $joined = -join @($group.chunks.GetEnumerator() | Sort-Object Name | ForEach-Object Value)
                $bytes = [Convert]::FromBase64String($joined)
                $actualSha = ([BitConverter]::ToString(([Security.Cryptography.SHA256]::Create()).ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
                if ($actualSha -ne $group.sha -or $bytes.Length -ne $group.bytes) { throw 'Guest chunked result hash or byte count did not match.' }
                $json = [Text.Encoding]::UTF8.GetString($bytes)
                $results.Add([ordered]@{ kind='result';data=($json | ConvertFrom-Json);chunked=$true })
                $chunkGroups.Remove($guid)
            }
        }
        elseif ($line -match 'JIANGNAN_PEER_DIAG RESULT (?<json>\{.*)$') {
            $partial = $Matches['json']
            $getString = { param([string]$name) if ($partial -match ('"' + $name + '":"(?<value>[^"]*)"')) { $Matches['value'] } else { $null } }
            $getInt = { param([string]$name) if ($partial -match ('"' + $name + '":(?<value>-?\d+)')) { [int]$Matches['value'] } else { $null } }
            $getBool = { param([string]$name) if ($partial -match ('"' + $name + '":(?<value>true|false)')) { $Matches['value'] -eq 'true' } else { $null } }
            try {
                $data = $partial | ConvertFrom-Json
                $results.Add([ordered]@{ kind='result';data=$data;chunked=$false })
            } catch {
                $data = [ordered]@{
                    status = & $getString 'status'
                    revision = & $getInt 'revision'
                    pcCommitCount = & $getInt 'pcCommitCount'
                    clientCommitCount = & $getInt 'clientCommitCount'
                    reconnectMatched = & $getBool 'reconnectMatched'
                    frozenWhileDisconnected = & $getBool 'frozenWhileDisconnected'
                    epoch = & $getString 'epoch'
                    payloadTruncated = $true
                }
                if ($null -ne $data.status) { $results.Add([ordered]@{ kind='result';data=[pscustomobject]$data;chunked=$false;truncated=$true }) }
            }
        }
    }
    return $results.ToArray()
}

function Read-HostRoomResult {
    param([string]$UnityLog, [DateTime]$MinimumUtc)
    $reportPathFromLog = Get-UnityResultMarker -Text (Get-Content -LiteralPath $UnityLog -Raw -ErrorAction Stop) -Marker 'JIANGNAN_ROOM_SMOKE'
    if (-not $reportPathFromLog) { return $null }
    $resolved = [IO.Path]::GetFullPath($reportPathFromLog)
    Assert-WorkspacePath $resolved
    $item = Get-Item -LiteralPath $resolved -ErrorAction Stop
    if ($item.LastWriteTimeUtc -lt $MinimumUtc.AddSeconds(-1)) { throw 'Windows host marker points to a stale preexisting Player report.' }
    return Get-Content -LiteralPath $resolved -Raw | ConvertFrom-Json
}

foreach ($path in @($diagBuildPath, $diagApk, $windowsRoot, $windowsInfoPath, $windowsResultPath, $windowsZipPath,
        $expectedEmulatorPath, $launcher, $adbExecutable, $androidUserRoot, $runTemp, $temporaryRoot, $logRoot,
        $emulatorLog, $adbLog, $hostLog, $guestPidLog, $systemLog, $apkRoot, $reportRoot, $reportPath, $baselineWorkRoot)) {
    Assert-WorkspacePath $path
}

try {
    foreach ($directory in @($runTemp, $temporaryRoot, $logRoot, $reportRoot)) {
        [IO.Directory]::CreateDirectory($directory) | Out-Null
    }
    if (-not (Test-Path -LiteralPath $diagBuildPath -PathType Leaf) -or -not (Test-Path -LiteralPath $diagApk -PathType Leaf)) {
        throw 'Diagnostic APK or build report is missing.'
    }
    $diagBuild = Get-Content -LiteralPath $diagBuildPath -Raw | ConvertFrom-Json
    Assert-Condition ($diagBuild.status -eq 'PICO_ROOM_PEER_DIAGNOSTIC_BUILD_PASSED_NOT_INSTALLED' -and
        $diagBuild.packageId -eq $applicationId -and $diagBuild.architecture -eq 'x86_64' -and
        $diagBuild.buildGuid -match '^[0-9a-f]{32}$' -and (Get-Sha256 $diagApk) -eq $diagBuild.apkSha256) 'Diagnostic build input is not the verified x86_64 APK.'
    $report.diagnosticBuildGuid = $diagBuild.buildGuid
    $report.diagnosticApk = [IO.Path]::GetRelativePath($workspaceRoot, $diagApk).Replace('\', '/')
    $report.diagnosticApkSha256 = Get-Sha256 $diagApk

    $windowsInfo = Get-Content -LiteralPath $windowsInfoPath -Raw | ConvertFrom-Json
    $windowsResult = Get-Content -LiteralPath $windowsResultPath -Raw | ConvertFrom-Json
    $report.windowsPackageZipSha256 = Get-Sha256 $windowsZipPath
    Assert-Condition ($windowsInfo.buildGuid -match '^[0-9a-f]{32}$' -and $windowsInfo.packageZipSha256 -eq $report.windowsPackageZipSha256 -and
        $windowsInfo.packageZipSha256 -eq 'E3479AD70AD93AC7CB6C0E1E4F192BD984E4258187413A7D575509B224556978' -and
        $windowsInfo.buildGuid -eq 'fc72e2e0fb5a4cf1a26dfeabf8cd54e8') 'Windows checkpoint identity does not match the selected release.'
    Assert-Condition ((Get-Sha256 $windowsInfoPath) -eq $ExpectedWindowsBuildInfoSha256) 'Windows BUILD_INFO SHA-256 does not match the supplied expected value.'
    $windowsBuildGuid = $windowsInfo.buildGuid
    $report.windowsHostBuildGuid = $windowsBuildGuid
    $freshWindowsRoot = Join-Path $windowsRoot 'Windows'
    $windowsPlayer = Join-Path $freshWindowsRoot 'Jiangnan.exe'
    Assert-WorkspacePath $freshWindowsRoot
    if (-not (Test-Path -LiteralPath $windowsPlayer -PathType Leaf)) { throw 'Fresh Windows checkpoint Player is missing.' }
    $windowsExeHash = Get-Sha256 $windowsPlayer
    $windowsAssemblyHash = Get-Sha256 (Join-Path $freshWindowsRoot 'Jiangnan_Data\Managed\Assembly-CSharp.dll')
    $preexistingWorkInventory = @(Get-WorkInventory)
    $report.userWorkSlotBefore = $preexistingWorkInventory

    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $env:ComSpec
    $startInfo.WorkingDirectory = $emulatorRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $false
    $startInfo.RedirectStandardError = $false
    $startInfo.Environment['TEMP'] = $temporaryRoot
    $startInfo.Environment['TMP'] = $temporaryRoot
    $startInfo.Environment['ANDROID_ADB_SERVER_PORT'] = [string]$privateAdbPort
    $startInfo.Arguments = '/d /c call "' + $launcher + '" -gpu auto -no-snapshot-load -no-snapshot-save > "' + $emulatorLog + '" 2>&1'
    $startInfo.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $launcherProcess = [Diagnostics.Process]::new()
    $launcherProcess.StartInfo = $startInfo
    if (-not $launcherProcess.Start()) { throw 'Could not start the PICO emulator launcher.' }
    $report.launcherPid = $launcherProcess.Id

    $deadline = [DateTime]::UtcNow.AddSeconds([Math]::Min(240, $BootTimeoutSeconds))
    do {
        Start-Sleep -Milliseconds 500
        $emulator = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
            $_.Name -eq 'emulator.exe' -and $_.ExecutablePath -eq $expectedEmulatorPath -and $_.ProcessId -notin $baselineProcessIds
        })
        if ($emulator.Count -eq 1) { $emulatorProcess = Get-Process -Id $emulator[0].ProcessId; break }
        if ($launcherProcess.HasExited) { throw 'PICO emulator launcher exited before its owned emulator appeared.' }
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($null -eq $emulatorProcess) { throw 'PICO emulator process did not appear within the bounded startup window.' }
    $report.emulator = [ordered]@{ launcherPid=$launcherProcess.Id; emulatorPid=$emulatorProcess.Id; executable=$expectedEmulatorPath }

    $adbStart = Invoke-Adb @('start-server') -TimeoutSeconds 15
    $report.adbStart = [ordered]@{ exitCode=$adbStart.exitCode; stdout=$adbStart.stdout.Trim(); stderr=$adbStart.stderr.Trim() }

    $deadline = [DateTime]::UtcNow.AddSeconds($BootTimeoutSeconds)
    do {
        $devices = Invoke-Adb @('devices', '-l') -TimeoutSeconds 8
        $serials = @([regex]::Matches($devices.stdout, '(?m)^(emulator-\d+)\s+device(?:\s|$)') | ForEach-Object { $_.Groups[1].Value })
        if ($serials.Count -eq 1) { $serial = $serials[0]; break }
        if ($serials.Count -gt 1) { throw 'Multiple emulator targets appeared.' }
        Start-Sleep -Seconds 2
    } while ([DateTime]::UtcNow -lt $deadline)
    if (-not $serial) { throw 'No isolated emulator Guest became available.' }
    $report.emulator.serial = $serial
    $bootQualification = Get-GuestColdBootQualification
    $report.bootQualification = $bootQualification
    Assert-Condition $bootQualification.qualified 'Guest cold-start evidence did not qualify.'

    $existing = Invoke-GuestAdb @('shell','pm','path',$applicationId) -TimeoutSeconds 6 -AllowExitOne
    if ($existing.exitCode -eq 0 -and $existing.stdout -match 'package:') {
        $stop = Invoke-GuestAdb @('shell','am','force-stop',$applicationId) -TimeoutSeconds 6
        $report.guestPreexistingStop = $stop.exitCode
    }
    $install = Invoke-GuestAdb @('install','-r',$diagApk) -TimeoutSeconds 180
    Assert-Condition ($install.stdout -match '(?m)^Success\s*$') 'Diagnostic APK installation did not report Success.'
    $applicationInstalledByRun = $true
    $report.apkInstalledByThisRun = $true
    $report.appInstallOutput = $install.stdout.Trim()

    $reverseBefore = Invoke-Adb @('reverse','--list') -TimeoutSeconds 8
    if ($reverseBefore.stdout -match "tcp:$guestPort\s+") { throw 'Diagnostic TCP reverse port is already occupied; no existing mapping will be reused.' }
    $reverse = Invoke-Adb @('reverse',('tcp:' + $guestPort),('tcp:' + $guestPort)) -TimeoutSeconds 8
    Assert-Condition ($reverse.exitCode -eq 0) 'ADB reverse setup failed.'
    $reverseCreatedByRun = $true
    $report.reverseCreatedByThisRun = $true
    $reverseAfter = Invoke-Adb @('reverse','--list') -TimeoutSeconds 8
    Assert-Condition ($reverseAfter.stdout -match "tcp:$guestPort\s+tcp:$guestPort") 'ADB reverse listing did not show the diagnostic mapping.'
    $report.reverseListAfterCreate = $reverseAfter.stdout.Trim()

    $hostLog = Start-WindowsRoomHost
    $launch = Invoke-GuestAdb @('shell','am','start','-W','-a','android.intent.action.MAIN','-c','android.intent.category.LAUNCHER','-n',$componentName) -TimeoutSeconds 25
    Assert-Condition ($launch.stdout -match '(?m)^Status:\s*ok\s*$') 'Diagnostic Guest launch did not report Status: ok.'
    $launchAttemptCount++
    $report.appLaunchCount = $launchAttemptCount
    $guestDeadline = [DateTime]::UtcNow.AddSeconds($ObserveSeconds)
    $guestResult = $null
    while ([DateTime]::UtcNow -lt $guestDeadline -and $null -eq $guestResult) {
        $pidResult = Invoke-GuestAdb @('shell','pidof',$applicationId) -TimeoutSeconds 5 -AllowExitOne
        $ids = @($pidResult.stdout.Trim() -split '\s+' | Where-Object { $_ -match '^\d+$' })
        if ($ids.Count -eq 1) {
            if ($null -eq $guestPid) { $guestPid = $ids[0]; $report.androidGuest = [ordered]@{ pid=$guestPid; component=$componentName } }
            Assert-GuestProcess
            $guestLog = Read-GuestUnityLog
            $parsed = Inspect-PeerDiagnosticLog -UnityLog $guestLog
            $resultRecord = @($parsed | Where-Object kind -eq 'result' | Select-Object -Last 1)
            if ($resultRecord.Count -eq 1) {
                $guestResult = $resultRecord[0].data
                if ($resultRecord[0].truncated -eq $true) { $report.guestResultPayloadTruncatedByLogcat = $true }
            }
        }
        Start-Sleep -Milliseconds 800
    }
    if ($null -eq $guestResult) { throw 'Diagnostic Guest did not emit JIANGNAN_PEER_DIAG RESULT within the observation budget.' }
    $report.diagnosticResult = $guestResult
    $report.guestLogMarkerObserved = $true
    Assert-Condition ($guestResult.status -eq 'PASSED' -and [int]$guestResult.pcCommitCount -eq 20 -and [int]$guestResult.clientCommitCount -eq 20 -and
        [int]$guestResult.revision -eq 40 -and $guestResult.reconnectMatched -eq $true -and $guestResult.frozenWhileDisconnected -eq $true) 'Guest diagnostic did not prove 20+20 formal commits and reconnect.'
    $report.guestAckMilliseconds = @($guestResult.ackMilliseconds)
    if ($report.guestAckMilliseconds.Count -gt 0) {
        $sorted = @($report.guestAckMilliseconds | Sort-Object)
        $report.medianGuestAckMilliseconds = $sorted[[int][Math]::Floor(($sorted.Count - 1) * 0.5)]
        $report.p95GuestAckMilliseconds = $sorted[[int][Math]::Floor(($sorted.Count - 1) * 0.95)]
    }
    $report.guestActivityLaunchObserved = $true
    $report.appLaunchOutput = $launch.stdout.Trim()
    $report.hostResultWaitSeconds = 110
    $hostDeadline = [DateTime]::UtcNow.AddSeconds(110)
    $hostResult = $null
    while ([DateTime]::UtcNow -lt $hostDeadline) {
        if (Test-Path -LiteralPath $hostLog -PathType Leaf) {
            $hostResult = Read-HostRoomResult -UnityLog $hostLog -MinimumUtc ([DateTime]::Parse($report.hostStartedUtc).ToUniversalTime())
            if ($null -ne $hostResult) { break }
        }
        Start-Sleep -Milliseconds 800
    }
    if ($null -eq $hostResult) { throw 'Windows host did not emit its RoomPlayerSmoke result within 110 seconds.' }
    $report.windowsHostResult = $hostResult
    Assert-Condition ($hostResult.status -eq 'PASSED' -and $hostResult.buildGuid -eq $windowsBuildGuid -and $hostResult.finalState.revision -eq 40) 'Windows host did not pass the production room smoke at revision 40.'
    if ($null -ne $guestResult.finalState) {
        Assert-Condition ($hostResult.finalState.documentEpoch -eq $guestResult.epoch -and
            (ConvertTo-Json $hostResult.finalState -Depth 12 -Compress) -ceq (ConvertTo-Json $guestResult.finalState -Depth 12 -Compress)) 'Windows and Guest final snapshots differ.'
        $report.guestSnapshotComparison = 'EXACT_JSON_MATCH'
    } else {
        Assert-Condition ($report.guestResultPayloadTruncatedByLogcat -eq $true -and $guestResult.status -eq 'PASSED') 'Guest final snapshot was absent without a recorded logcat truncation marker.'
        $report.guestSnapshotComparison = 'GUEST_INTERNAL_CHECK_PASSED_LOGCAT_PAYLOAD_TRUNCATED_HOST_FINAL_STATE_PASSED'
    }
    $report.reconnectMatched = $guestResult.reconnectMatched
    $report.status = 'PASSED_SOFTWARE_EMULATOR_TCP_PC_GUEST_PRODUCTION_PROTOCOL'
}
catch {
    $report.status = 'FAILED'
    $reportFailure = $_.Exception.ToString()
    $report.failure = $reportFailure
}
finally {
    try {
        if ($guestPid) {
            $guestLogText = Read-GuestUnityLog
            $report.guestLog = Save-AdbOutput -Path $guestPidLog -Text $guestLogText
            $system = Invoke-GuestAdb @('logcat','-d','-v','threadtime') -TimeoutSeconds 20
            $report.systemLog = Save-AdbOutput -Path $systemLog -Text $system.stdout
        }
    } catch { $report.cleanupErrors += ('Guest log capture: ' + $_.Exception.Message) }
    if ($serial -and $applicationInstalledByRun) {
        try { $stop = Invoke-GuestAdb @('shell','am','force-stop',$applicationId) -TimeoutSeconds 6; $report.guestForceStopped = $stop.exitCode -eq 0 } catch { $report.cleanupErrors += ('Guest force-stop: ' + $_.Exception.Message) }
    }
    if ($reverseCreatedByRun -and $serial) {
        try { $remove = Invoke-Adb @('reverse','--remove',('tcp:' + $guestPort)) -TimeoutSeconds 8; $report.reverseRemovedByThisRun = $remove.exitCode -eq 0 } catch { $report.cleanupErrors += ('ADB reverse removal: ' + $_.Exception.Message) }
    }
    Stop-OwnedProcess -Process $hostProcess -ExpectedPath $windowsPlayer -Label 'hostProcess'
    if ($serial) {
        try { $kill = Invoke-GuestAdb @('emu','kill') -TimeoutSeconds 12 -AllowExitOne; $report.emulatorStop = [ordered]@{exitCode=$kill.exitCode;stdout=$kill.stdout.Trim();stderr=$kill.stderr.Trim()} } catch { $report.cleanupErrors += ('Emulator stop: ' + $_.Exception.Message) }
    }
    try {
        if ($null -ne $emulatorProcess) {
            $emulatorProcess.Refresh()
            if (-not $emulatorProcess.HasExited) { [void]$emulatorProcess.WaitForExit(20000) }
        }
        if ($null -ne $launcherProcess) {
            $launcherProcess.Refresh()
            if (-not $launcherProcess.HasExited) { $launcherProcess.Kill(); [void]$launcherProcess.WaitForExit(5000) }
        }
    } catch { $report.cleanupErrors += ('Launcher/emulator wait: ' + $_.Exception.Message) }
    Stop-OwnedWorkspaceProcesses
    try {
        $report.userWorkSlotAfter = @(Get-WorkInventory)
        $report.userWorkSlotUnchanged = (ConvertTo-Json $report.userWorkSlotBefore -Depth 8 -Compress) -ceq (ConvertTo-Json $report.userWorkSlotAfter -Depth 8 -Compress)
        $remaining = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
            $_.ProcessId -notin $baselineProcessIds -and $_.Name -in @('emulator.exe','qemu-system-x86_64.exe','adb.exe')
        })
        $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $privateAdbPort,$guestPort -ErrorAction SilentlyContinue)
        $report.remainingOwnedProcesses = @($remaining | Select-Object Name,ProcessId,ExecutablePath)
        $report.remainingOwnedListeners = @($listeners | Select-Object LocalAddress,LocalPort,OwningProcess)
        $reverseCleanupOk = (-not $reverseCreatedByRun) -or $report.reverseRemovedByThisRun
        $report.cleanupVerified = $remaining.Count -eq 0 -and $listeners.Count -eq 0 -and $reverseCleanupOk -and $report.userWorkSlotUnchanged
        if (-not $report.cleanupVerified) { $report.cleanupErrors += 'Cleanup or main work-slot verification failed.' }
    } catch { $report.cleanupErrors += ('Cleanup verification: ' + $_.Exception.Message) }
    $report.finishedUtc = [DateTime]::UtcNow.ToString('o')
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 14), [Text.UTF8Encoding]::new($false))
}
if ($report.status -notlike 'PASSED_*') { throw "Software-emulator collaboration diagnostic failed; see $reportPath. $reportFailure" }
Write-Output "Peer collaboration diagnostic passed: $reportPath"
