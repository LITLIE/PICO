[CmdletBinding()]
param([switch]$DumpGuestAccessibility)

$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$rootPrefix = $workspaceRoot.TrimEnd('\') + '\'
$emulatorRoot = Join-Path $workspaceRoot 'swan_rls_spaceos_K_pico_emulator_win64_20261130'
$launcher = Join-Path $workspaceRoot 'Tools\Start-PicoEmulator.bat'
$emulatorExecutable = Join-Path $emulatorRoot 'emulator.exe'
$adbExecutable = Join-Path $emulatorRoot 'system-images\platform-tools\adb.exe'
$androidUserHome = Join-Path $emulatorRoot 'picoAvdConfig'
$avdHome = Join-Path $androidUserHome 'avd'
$logsRoot = Join-Path $workspaceRoot 'Logs\PicoEmulator'
$evidenceRoot = Join-Path $workspaceRoot 'Documents\TestEvidence'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$runTemporaryRoot = Join-Path $workspaceRoot ('.agent_tmp\pico-emulator\' + $runId)
$temporaryDirectory = Join-Path $runTemporaryRoot 'temp'
$consoleLogPath = Join-Path $logsRoot ("Emulator-$runId.log")
$adbLogPath = Join-Path $logsRoot ("ADB-$runId.log")
$guestUiPath = '/data/local/tmp/jiangnan-guest-ui.xml'
$guestUiReportPath = Join-Path $evidenceRoot ("PicoEmulator-GuestUI-$runId.xml")
$reportPath = Join-Path $evidenceRoot ("PicoEmulator-$runId.json")
$shellProcess = $null
$emulatorProcess = $null
$emulatorSerial = $null
$adbServerPid = $null
$adbCommands = [Collections.Generic.List[object]]::new()
$startedUtc = [DateTime]::UtcNow
$ownedProcessRecords = @()
$baselineProcessIds = @()
$beforeFiles = @()
$report = [ordered]@{
    runId = $runId
    kind = 'PICO Emulator cold boot and read-only system property probe; emulator only, not physical PICO 4 validation'
    status = 'NOT_STARTED'
    approval = 'User authorized trying D:\VR_PICO\Tools\Start-PicoEmulator.bat for validation.'
    workspaceRoot = $workspaceRoot
    emulatorRoot = [IO.Path]::GetRelativePath($workspaceRoot, $emulatorRoot)
    emulatorVersion = '6.3.0 (local package source.properties)'
    emulatorBuildTime = '2026-11-30 14:15 (local package build.info)'
    targetCompatibility = 'This OS 6 emulator represents Project Swan software; it is not a PICO 4 headset or physical tracking validation.'
    launcher = [IO.Path]::GetRelativePath($workspaceRoot, $launcher)
    adbEndpoint = '127.0.0.1:5038'
    emulatorPid = $null
    emulatorSerial = $null
    emulatorExitCode = $null
    adbServerPid = $null
    systemProperties = [ordered]@{}
    testServerState = [ordered]@{
        status = 'NOT_QUERIED'
        endpoint = '127.0.0.1:20178'
        requestOperation = 'get_state (read-only)'
        uiWriteActionsEnabledForProbe = $false
        runtimeInteraction = $null
        relevantCapabilities = [ordered]@{}
        evidenceBoundary = 'Runtime capability descriptors are Host-reported availability only; no Guest XR tracking or input consumption is asserted.'
    }
    guestAccessibility = [ordered]@{
        requested = [bool]$DumpGuestAccessibility
        status = 'NOT_REQUESTED'
        guestPath = if ($DumpGuestAccessibility) { $guestUiPath } else { $null }
        evidencePath = if ($DumpGuestAccessibility) { [IO.Path]::GetRelativePath($workspaceRoot, $guestUiReportPath) } else { $null }
        removedFromGuest = $null
    }
    adbCommands = @()
    packageChanges = @()
    temporaryDirectoryRemoved = $false
    registryModifiedByProbe = $false
    globalEnvironmentModifiedByProbe = $false
    consoleLog = [IO.Path]::GetRelativePath($workspaceRoot, $consoleLogPath)
    adbLog = [IO.Path]::GetRelativePath($workspaceRoot, $adbLogPath)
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
                throw "Refusing a reparse point in an emulator input/output path: $current"
            }
        }

        if ($current -eq $workspaceRoot) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function Get-PackageMetadata {
    return @(Get-ChildItem -LiteralPath $emulatorRoot -Recurse -File -Force -ErrorAction Stop | ForEach-Object {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($emulatorRoot, $_.FullName)
            bytes = $_.Length
            lastWriteUtc = $_.LastWriteTimeUtc.ToString('o')
        }
    })
}

function Get-PackageProcesses {
    $packagePrefix = [IO.Path]::GetFullPath($emulatorRoot).TrimEnd('\') + '\'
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
    $defaultDirectory = Join-Path $env:USERPROFILE '.android'
    $keyPaths = @((Join-Path $defaultDirectory 'adbkey'), (Join-Path $defaultDirectory 'adbkey.pub'))
    return @($keyPaths | ForEach-Object {
        if (Test-Path -LiteralPath $_ -PathType Leaf) {
            $entry = Get-Item -LiteralPath $_
            [ordered]@{ path = $_; exists = $true; bytes = $entry.Length; lastWriteUtc = $entry.LastWriteTimeUtc.ToString('o') }
        }
        else { [ordered]@{ path = $_; exists = $false; bytes = $null; lastWriteUtc = $null } }
    })
}

function Invoke-EmulatorAdb {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)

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
    $startInfo.Environment['ANDROID_HOME'] = $emulatorRoot
    $startInfo.Environment['ANDROID_SDK_ROOT'] = $emulatorRoot
    $startInfo.Environment['ANDROID_SDK_HOME'] = $androidUserHome
    $startInfo.Environment['ANDROID_USER_HOME'] = $androidUserHome
    $startInfo.Environment['ANDROID_AVD_HOME'] = $avdHome
    $startInfo.Environment['ANDROID_EMULATOR_HOME'] = $androidUserHome
    $startInfo.Environment['ANDROID_ADB_SERVER_PORT'] = '5038'
    $startInfo.Environment['ANDROID_ADB_LOG_PATH'] = $adbLogPath
    $startInfo.Environment['USERPROFILE'] = $androidUserHome
    $startInfo.Environment['HOME'] = $androidUserHome
    $startInfo.Environment.Remove('ADB_SERVER_SOCKET') | Out-Null

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $commandStartedUtc = [DateTime]::UtcNow.ToString('o')
    try {
        [void]$process.Start()
        $outputTask = $process.StandardOutput.ReadToEndAsync()
        $errorTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(20000)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw 'An emulator-bundled ADB command exceeded 20 seconds.'
        }

        $result = [ordered]@{
            startedUtc = $commandStartedUtc
            arguments = @($Arguments)
            exitCode = $process.ExitCode
            standardOutput = $outputTask.GetAwaiter().GetResult()
            standardError = $errorTask.GetAwaiter().GetResult()
        }
        $adbCommands.Add($result)
        return $result
    }
    finally { $process.Dispose() }
}

function Read-ExactNetworkBytes {
    param(
        [Parameter(Mandatory = $true)][System.Net.Sockets.NetworkStream]$Stream,
        [Parameter(Mandatory = $true)][ValidateRange(1, 4194304)][int]$ByteCount
    )

    $buffer = [byte[]]::new($ByteCount)
    $offset = 0
    while ($offset -lt $ByteCount) {
        $readCount = $Stream.Read($buffer, $offset, $ByteCount - $offset)
        if ($readCount -le 0) { throw 'The PICO Emulator Test Server closed a partial response.' }
        $offset += $readCount
    }
    return ,$buffer
}

function Invoke-EmulatorReadOnlyStateQuery {
    $client = [System.Net.Sockets.TcpClient]::new()
    $stream = $null
    try {
        $connectTask = $client.ConnectAsync('127.0.0.1', 20178)
        if (-not $connectTask.Wait(3000)) { throw 'The read-only Test Server connection timed out.' }
        $stream = $client.GetStream()
        $stream.ReadTimeout = 5000
        $stream.WriteTimeout = 5000

        $requestId = 'read-state-' + [Guid]::NewGuid().ToString('N')
        $requestJson = [Text.Encoding]::UTF8.GetBytes((@{ version = 1; requestId = $requestId; op = 'get_state' } | ConvertTo-Json -Compress))
        $header = [byte[]]::new(8)
        $commandBytes = [BitConverter]::GetBytes([UInt32]2)
        $lengthBytes = [BitConverter]::GetBytes([UInt32]$requestJson.Length)
        if ([BitConverter]::IsLittleEndian) {
            [Array]::Reverse($commandBytes)
            [Array]::Reverse($lengthBytes)
        }
        [Array]::Copy($commandBytes, 0, $header, 0, 4)
        [Array]::Copy($lengthBytes, 0, $header, 4, 4)
        $stream.Write($header, 0, $header.Length)
        $stream.Write($requestJson, 0, $requestJson.Length)

        $responseHeader = Read-ExactNetworkBytes -Stream $stream -ByteCount 4
        if ([BitConverter]::IsLittleEndian) { [Array]::Reverse($responseHeader) }
        $responseLength = [BitConverter]::ToUInt32($responseHeader, 0)
        if ($responseLength -lt 2 -or $responseLength -gt 4194304) { throw "Unexpected Test Server response size: $responseLength bytes." }
        $responseBody = Read-ExactNetworkBytes -Stream $stream -ByteCount ([int]$responseLength)
        $envelope = [Text.Encoding]::UTF8.GetString($responseBody) | ConvertFrom-Json
        if ($envelope.protocolVersion -ne 1 -or $envelope.requestId -ne $requestId -or $envelope.ok -ne $true) {
            throw 'The Test Server state response did not match protocol v1 and the issued read request.'
        }

        $data = $envelope.data
        $capabilityNames = @('interaction_mode_control_v1','spatial_hand_input_v1','hand_joint_keyframes_v1',
            'gaze_input_v1','guest_pointer_tap_v1','guest_pointer_drag_v1')
        $capabilities = [ordered]@{}
        foreach ($name in $capabilityNames) {
            $descriptor = $data.capabilities.PSObject.Properties[$name]
            if ($null -ne $descriptor) {
                $capabilities[$name] = [ordered]@{
                    supported = [bool]$descriptor.Value.supported
                    version = $descriptor.Value.version
                    reason = $descriptor.Value.reason
                }
            }
            else { $capabilities[$name] = $null }
        }

        $interaction = $null
        if ($null -ne $data.interaction) {
            $interaction = [ordered]@{
                mode = $data.interaction.mode
                trackingModeName = $data.interaction.trackingModeName
                onlineHand = $data.interaction.onlineHand
            }
        }
        return [ordered]@{
            status = 'PASSED_READ_ONLY_HOST_STATE'
            requestId = $requestId
            protocolVersion = $envelope.protocolVersion
            uiControlEnabled = [bool]$data.uiControlEnabled
            advertisedPort = $data.port
            runtimeInteraction = $interaction
            relevantCapabilities = $capabilities
        }
    }
    finally {
        if ($null -ne $stream) { $stream.Dispose() }
        $client.Dispose()
    }
}

function Get-OwnedEmulatorProcesses {
    $result = @()
    foreach ($processInfo in (Get-CimInstance Win32_Process -Filter "Name='emulator.exe'" -ErrorAction SilentlyContinue)) {
        if ($processInfo.ExecutablePath -and [IO.Path]::GetFullPath($processInfo.ExecutablePath).Equals($emulatorExecutable, [StringComparison]::OrdinalIgnoreCase)) {
            $result += [ordered]@{ processId = [int]$processInfo.ProcessId; executablePath = $processInfo.ExecutablePath; commandLine = $processInfo.CommandLine }
        }
    }
    return @($result)
}

foreach ($path in @($emulatorRoot, $launcher, $emulatorExecutable, $adbExecutable, $androidUserHome, $avdHome, $logsRoot, $evidenceRoot, $runTemporaryRoot, $temporaryDirectory, $consoleLogPath, $adbLogPath, $reportPath, $guestUiReportPath)) {
    Assert-WorkspacePath $path
}
if (-not (Test-Path -LiteralPath $emulatorExecutable -PathType Leaf) -or
    -not (Test-Path -LiteralPath $launcher -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $avdHome 'Pico.ini') -PathType Leaf)) {
    throw 'The PICO emulator launcher or its bundled Pico AVD is missing.'
}
if (@(Get-PackageProcesses).Count -gt 0) {
    throw 'A process from this emulator package is already running; it was not touched.'
}
$portListeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -eq 5038)
if ($portListeners.Count -gt 0) { throw 'TCP port 5038 is occupied; the emulator probe will not contact or stop that service.' }
$beforeFiles = Get-PackageMetadata
$baselineProcessIds = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Select-Object -ExpandProperty ProcessId)
$baselinePackageProcesses = @(Get-PackageProcesses)
$defaultAdbKeysBefore = Get-DefaultAdbKeyMetadata
foreach ($directory in @($logsRoot, $evidenceRoot, $temporaryDirectory)) { [void][IO.Directory]::CreateDirectory($directory) }
$report.status = 'STARTING'
$report.startedUtc = $startedUtc.ToString('o')
$report.packageFilesBefore = $beforeFiles
    $report.packageProcessesBefore = $baselinePackageProcesses
    $report.defaultAdbKeyMetadataBefore = $defaultAdbKeysBefore
$report.diskFreeBeforeBytes = (Get-PSDrive D).Free

try {
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $env:ComSpec
    $startInfo.Arguments = '/d /c call "' + $launcher + '" > "' + $consoleLogPath + '" 2>&1'
    $startInfo.WorkingDirectory = $emulatorRoot
    $startInfo.UseShellExecute = $false
    $startInfo.Environment['TEMP'] = $temporaryDirectory
    $startInfo.Environment['TMP'] = $temporaryDirectory
    $startInfo.Environment['AEMU_TEST_SERVER_PORT'] = '20178'
    $startInfo.Environment['AEMU_TEST_SERVER_UI_CONTROL'] = if ($DumpGuestAccessibility) { '1' } else { '0' }
    $shellProcess = [Diagnostics.Process]::new()
    $shellProcess.StartInfo = $startInfo
    [void]$shellProcess.Start()
    $report.launcherPid = $shellProcess.Id

    $deadline = [DateTime]::UtcNow.AddMinutes(5)
    do {
        Start-Sleep -Milliseconds 1000
        $running = @(Get-OwnedEmulatorProcesses)
        $shellProcess.Refresh()
        if ($running.Count -gt 0) {
            $emulatorProcess = Get-Process -Id $running[0].processId -ErrorAction SilentlyContinue
            $report.emulatorPid = $running[0].processId
            $report.emulatorCommandLine = $running[0].commandLine
            break
        }
        if ($shellProcess.HasExited) { throw 'The launcher exited before the emulator process appeared.' }
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($null -eq $emulatorProcess) { throw 'The emulator process did not appear within five minutes.' }

    $version = Invoke-EmulatorAdb -Arguments @('version')
    if ($version.exitCode -ne 0) { throw 'The bundled ADB version query failed.' }
    $report.adbVersion = $version.standardOutput.Trim()

    $serial = $null
    $deviceDeadline = [DateTime]::UtcNow.AddMinutes(4)
    do {
        $devices = Invoke-EmulatorAdb -Arguments @('-P', '5038', 'devices', '-l')
        if ($devices.exitCode -eq 0 -and $devices.standardOutput -match '(?m)^(emulator-\d+)\s+device(?:\s|$)') {
            $serial = $Matches[1]
            break
        }
        $emulatorProcess.Refresh()
        if ($emulatorProcess.HasExited) { throw 'The emulator exited before ADB reported a device.' }
        Start-Sleep -Seconds 2
    } while ([DateTime]::UtcNow -lt $deviceDeadline)
    if (-not $serial) { throw 'No emulator device became available on the isolated ADB server within four minutes.' }
    $emulatorSerial = $serial
    $report.emulatorSerial = $serial

    $bootCompleted = ''
    $bootDeadline = [DateTime]::UtcNow.AddMinutes(4)
    do {
        $boot = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $serial, 'shell', 'getprop', 'sys.boot_completed')
        if ($boot.exitCode -eq 0) { $bootCompleted = $boot.standardOutput.Trim() }
        if ($bootCompleted -eq '1') { break }
        $emulatorProcess.Refresh()
        if ($emulatorProcess.HasExited) { throw 'The emulator exited while Android was booting.' }
        Start-Sleep -Seconds 2
    } while ([DateTime]::UtcNow -lt $bootDeadline)
    if ($bootCompleted -ne '1') { throw 'Android did not report sys.boot_completed=1 within four minutes.' }
    $report.bootCompleted = $true

    foreach ($propertyName in @('ro.product.model','ro.product.manufacturer','ro.build.display.id','ro.build.version.release','ro.build.version.sdk','ro.build.version.incremental','ro.product.cpu.abi','ro.product.cpu.abilist','ro.dalvik.vm.native.bridge','ro.hardware','ro.pvr.version','ro.pico.os.version')) {
        $property = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $serial, 'shell', 'getprop', $propertyName)
        if ($property.exitCode -ne 0) { throw "Could not read emulator property $propertyName." }
        $report.systemProperties[$propertyName] = $property.standardOutput.Trim()
    }
    $storage = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $serial, 'shell', 'df', '-k', '/data')
    if ($storage.exitCode -eq 0) { $report.dataStorageDfKiB = $storage.standardOutput.Trim() }

    $testServerDeadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        try {
            $report.testServerState = Invoke-EmulatorReadOnlyStateQuery
            break
        }
        catch {
            $report.testServerState.status = 'UNAVAILABLE_OR_INVALID_RESPONSE'
            $report.testServerState.error = $_.Exception.Message
            if ([DateTime]::UtcNow -ge $testServerDeadline) { break }
            Start-Sleep -Milliseconds 1000
        }
    } while ([DateTime]::UtcNow -lt $testServerDeadline)

    if ($DumpGuestAccessibility) {
        if ($report.testServerState.status -ne 'PASSED_READ_ONLY_HOST_STATE' -or -not $report.testServerState.uiControlEnabled) {
            throw 'Guest accessibility inspection requires a valid Test Server state with UI control enabled.'
        }
        $uiautomator = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $serial, 'shell', 'uiautomator', 'dump', $guestUiPath)
        $report.guestAccessibility.dumpExitCode = $uiautomator.exitCode
        $report.guestAccessibility.dumpStdout = $uiautomator.standardOutput.Trim()
        $report.guestAccessibility.dumpStderr = $uiautomator.standardError.Trim()
        if ($uiautomator.exitCode -ne 0) { throw 'Android UIAutomator could not dump the Guest accessibility hierarchy.' }
        $guestXml = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $serial, 'shell', 'cat', $guestUiPath)
        if ($guestXml.exitCode -ne 0 -or $guestXml.standardOutput -notmatch '^\s*<\?xml') {
            throw 'The Guest accessibility dump did not return XML.'
        }
        [IO.File]::WriteAllText($guestUiReportPath, $guestXml.standardOutput, [Text.UTF8Encoding]::new($false))
        $report.guestAccessibility.sha256 = (Get-FileHash -LiteralPath $guestUiReportPath -Algorithm SHA256).Hash
        $report.guestAccessibility.status = 'DUMPED_FOR_READ_ONLY_INSPECTION'
        $removeGuestDump = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $serial, 'shell', 'rm', '-f', $guestUiPath)
        $report.guestAccessibility.removeExitCode = $removeGuestDump.exitCode
        $report.guestAccessibility.removedFromGuest = $removeGuestDump.exitCode -eq 0
        if ($removeGuestDump.exitCode -ne 0) { throw 'Guest accessibility XML could not be removed from the emulator temporary directory.' }
    }

    $report.status = 'BOOTED_AND_QUERIED'
    Write-Output ('PICO OS emulator booted and queried: ' + $serial)
}
catch {
    if ($DumpGuestAccessibility -and $emulatorSerial) {
        try {
            $removeGuestDump = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'shell', 'rm', '-f', $guestUiPath)
            $report.guestAccessibility.failureCleanupExitCode = $removeGuestDump.exitCode
            $report.guestAccessibility.removedFromGuest = $removeGuestDump.exitCode -eq 0
        }
        catch { $report.guestAccessibility.failureCleanupError = $_.Exception.Message }
    }
    $report.error = $_.Exception.ToString()
    $report.status = 'FAILED'
    throw
}
finally {
    if ($null -ne $emulatorProcess -and $emulatorSerial) {
        try {
            $stopResult = Invoke-EmulatorAdb -Arguments @('-P', '5038', '-s', $emulatorSerial, 'emu', 'kill')
            $report.emulatorStopCommandExitCode = $stopResult.exitCode
        }
        catch { $report.stopWarning = $_.Exception.Message }
    }

    if ($null -ne $emulatorProcess) {
        $deadline = [DateTime]::UtcNow.AddSeconds(30)
        do {
            $emulatorProcess.Refresh()
            if ($emulatorProcess.HasExited) { break }
            Start-Sleep -Milliseconds 500
        } while ([DateTime]::UtcNow -lt $deadline)
        $emulatorProcess.Refresh()
        if (-not $emulatorProcess.HasExited) {
            $owned = @(Get-OwnedEmulatorProcesses | Where-Object processId -eq $emulatorProcess.Id)
            if ($owned.Count -eq 1 -and $owned[0].executablePath -eq $emulatorExecutable) {
                Stop-Process -Id $emulatorProcess.Id -ErrorAction Continue
                $report.emulatorForceStoppedAfterGracefulTimeout = $true
                [void]$emulatorProcess.WaitForExit(10000)
            }
        }
        $emulatorProcess.Refresh()
        $report.emulatorExited = $emulatorProcess.HasExited
        if ($emulatorProcess.HasExited) { $report.emulatorExitCode = $emulatorProcess.ExitCode }
    }

    if ($null -ne $shellProcess) {
        $shellProcess.Refresh()
        if (-not $shellProcess.HasExited) {
            $shellProcess.WaitForExit(5000) | Out-Null
        }
        if ($shellProcess.HasExited) {
            $shellProcess.Dispose()
        }
    }

    $listenersAfter = @(Get-NetTCPConnection -State Listen -LocalPort 5038 -ErrorAction SilentlyContinue)
    foreach ($listener in $listenersAfter) {
        $owner = Get-CimInstance Win32_Process -Filter ("ProcessId=" + $listener.OwningProcess) -ErrorAction SilentlyContinue
        if ($owner -and $owner.ExecutablePath -eq $adbExecutable -and $listener.OwningProcess -notin $baselineProcessIds) {
            $adbServerPid = [int]$listener.OwningProcess
            $report.adbServerPid = $adbServerPid
            try { [void](Invoke-EmulatorAdb -Arguments @('-P', '5038', 'kill-server')) } catch { $report.adbServerStopWarning = $_.Exception.Message }
            break
        }
    }

    $cleanupCandidates = @(Get-PackageProcesses | Where-Object { $_.processId -notin $baselineProcessIds })
    foreach ($remaining in $cleanupCandidates) {
        $currentProcess = Get-CimInstance Win32_Process -Filter ("ProcessId=" + $remaining.processId) -ErrorAction SilentlyContinue
        $packagePrefix = [IO.Path]::GetFullPath($emulatorRoot).TrimEnd('\') + '\'
        if ($currentProcess -and $currentProcess.ExecutablePath -and
            [IO.Path]::GetFullPath($currentProcess.ExecutablePath).StartsWith($packagePrefix, [StringComparison]::OrdinalIgnoreCase)) {
            Stop-Process -Id $remaining.processId -ErrorAction Continue
        }
    }

    $cleanupDeadline = [DateTime]::UtcNow.AddSeconds(8)
    do {
        $ownedListeners = @(Get-NetTCPConnection -State Listen -LocalPort 5038 -ErrorAction SilentlyContinue | ForEach-Object {
            $listenerOwner = Get-CimInstance Win32_Process -Filter ("ProcessId=" + $_.OwningProcess) -ErrorAction SilentlyContinue
            if ($listenerOwner -and $listenerOwner.ExecutablePath -eq $adbExecutable -and $_.OwningProcess -notin $baselineProcessIds) {
                [pscustomobject]@{ processId = [int]$listenerOwner.ProcessId; executablePath = $listenerOwner.ExecutablePath; commandLine = $listenerOwner.CommandLine }
            }
        })
        foreach ($listenerOwner in $ownedListeners) {
            $report.adbServerCleanupPid = $listenerOwner.processId
            Stop-Process -Id $listenerOwner.processId -Force -ErrorAction SilentlyContinue
        }
        $report.remainingPackageProcesses = @(Get-PackageProcesses | Where-Object { $_.processId -notin $baselineProcessIds })
        $report.port5038ListenersAfterShutdown = @(Get-NetTCPConnection -State Listen -LocalPort 5038 -ErrorAction SilentlyContinue |
            Where-Object { $_.OwningProcess -notin $baselineProcessIds })
        if ($report.remainingPackageProcesses.Count -eq 0 -and $report.port5038ListenersAfterShutdown.Count -eq 0) { break }
        Start-Sleep -Milliseconds 500
    } while ([DateTime]::UtcNow -lt $cleanupDeadline)
    $report.remainingPackageProcesses = @(Get-PackageProcesses | Where-Object { $_.processId -notin $baselineProcessIds })
    $report.port5038ListenersAfterShutdown = @(Get-NetTCPConnection -State Listen -LocalPort 5038 -ErrorAction SilentlyContinue |
        Where-Object { $_.OwningProcess -notin $baselineProcessIds })
    $report.packageProcessesStoppedAfterRun = $cleanupCandidates
    $report.cleanupVerified = $report.remainingPackageProcesses.Count -eq 0 -and $report.port5038ListenersAfterShutdown.Count -eq 0

    $report.adbCommands = @($adbCommands)
    $report.defaultAdbKeyMetadataAfter = Get-DefaultAdbKeyMetadata
    $report.diskFreeAfterBytes = (Get-PSDrive D).Free
    try {
        $afterFiles = Get-PackageMetadata
        $beforeByPath = @{}
        foreach ($file in $beforeFiles) { $beforeByPath[$file.path] = $file }
        foreach ($file in $afterFiles) {
            if (-not $beforeByPath.ContainsKey($file.path)) {
                $report.packageChanges += [ordered]@{ path = $file.path; change = 'added'; bytesAfter = $file.bytes; lastWriteUtcAfter = $file.lastWriteUtc }
            }
            elseif ($beforeByPath[$file.path].bytes -ne $file.bytes -or $beforeByPath[$file.path].lastWriteUtc -ne $file.lastWriteUtc) {
                $report.packageChanges += [ordered]@{
                    path = $file.path
                    change = 'modified'
                    bytesBefore = $beforeByPath[$file.path].bytes
                    bytesAfter = $file.bytes
                    lastWriteUtcBefore = $beforeByPath[$file.path].lastWriteUtc
                    lastWriteUtcAfter = $file.lastWriteUtc
                }
            }
            $beforeByPath.Remove($file.path)
        }
        foreach ($missingPath in $beforeByPath.Keys) { $report.packageChanges += [ordered]@{ path = $missingPath; change = 'missing' } }
    }
    catch { $report.packageMetadataComparisonWarning = $_.Exception.Message }

    if (Test-Path -LiteralPath $runTemporaryRoot -PathType Container) {
        $resolvedTemporaryRoot = [IO.Path]::GetFullPath($runTemporaryRoot)
        if ($resolvedTemporaryRoot.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase) -and
            -not ((Get-Item -LiteralPath $resolvedTemporaryRoot -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $resolvedTemporaryRoot -Recurse -Force
            $report.temporaryDirectoryRemoved = $true
        }
    }

    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
    Write-Output ('PICO Emulator report: ' + $reportPath)
    Write-Output ('PICO Emulator stopped: ' + $report.emulatorExited)
}

if ($report.status -ne 'BOOTED_AND_QUERIED') { throw 'PICO Emulator probe did not complete the boot and system query.' }
