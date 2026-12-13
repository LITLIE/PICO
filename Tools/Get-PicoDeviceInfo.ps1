[CmdletBinding()]
param([switch]$RunUsbReadOnlyQuery, [switch]$IncludeGardenPackageStatus)

$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$adbPath = 'D:\unity\2022.3.34f1c1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe'
$expectedAdbSha256 = 'E79DC8FC3C6385192BDCCD7FF7EABE3D5C1EC292475A06B04D82759F07655982'
$logDirectory = Join-Path $workspaceRoot 'Logs\ADB'
$temporaryDirectory = Join-Path $workspaceRoot '.agent_tmp\adb'
$adbHomeDirectory = Join-Path $workspaceRoot '.private\adb'
$androidUserHomeDirectory = Join-Path $adbHomeDirectory '.android'
$reportDirectory = Join-Path $workspaceRoot 'Documents\TestEvidence'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$reportPath = Join-Path $reportDirectory ('DeviceInventory-' + $runId + '.json')
$serverLogPath = Join-Path $logDirectory ('adb-server-' + $runId + '.log')
$adbLogPath = Join-Path $logDirectory ('adb-' + $runId + '.log')
$serverProcess = $null
$serverOutputTask = $null
$serverErrorTask = $null
$serverOwned = $false
$serverStarted = $false
$queries = [Collections.Generic.List[object]]::new()

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)

    $fullPath = [IO.Path]::GetFullPath($Path)
    if ($fullPath -ne $workspaceRoot -and -not $fullPath.StartsWith($workspaceRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the workspace: $fullPath"
    }

    $currentPath = $fullPath
    while ($currentPath) {
        if (Test-Path -LiteralPath $currentPath) {
            $entry = Get-Item -LiteralPath $currentPath -Force
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing a reparse point: $currentPath"
            }
        }

        if ($currentPath -eq $workspaceRoot) {
            break
        }

        $currentPath = [IO.Path]::GetDirectoryName($currentPath)
    }
}

function Get-KeyMetadata {
    $keyPaths = @((Join-Path $androidUserHomeDirectory 'adbkey'), (Join-Path $androidUserHomeDirectory 'adbkey.pub'))
    $result = foreach ($keyPath in $keyPaths) {
        if (Test-Path -LiteralPath $keyPath -PathType Leaf) {
            $metadata = Get-Item -LiteralPath $keyPath
            [ordered]@{ path = $keyPath; exists = $true; length = $metadata.Length; lastWriteUtc = $metadata.LastWriteTimeUtc.ToString('o') }
        }
        else {
            [ordered]@{ path = $keyPath; exists = $false; length = $null; lastWriteUtc = $null }
        }
    }

    return @($result)
}

function Get-DefaultHostKeyMetadata {
    $defaultAndroidDirectory = Join-Path $env:USERPROFILE '.android'
    $keyPaths = @((Join-Path $defaultAndroidDirectory 'adbkey'), (Join-Path $defaultAndroidDirectory 'adbkey.pub'))
    $result = foreach ($keyPath in $keyPaths) {
        if (Test-Path -LiteralPath $keyPath -PathType Leaf) {
            $metadata = Get-Item -LiteralPath $keyPath
            [ordered]@{ path = $keyPath; exists = $true; length = $metadata.Length; lastWriteUtc = $metadata.LastWriteTimeUtc.ToString('o') }
        }
        else {
            [ordered]@{ path = $keyPath; exists = $false; length = $null; lastWriteUtc = $null }
        }
    }

    return @($result)
}

function New-AdbProcess {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)

    $process = [Diagnostics.Process]::new()
    $process.StartInfo.FileName = $adbPath
    $process.StartInfo.WorkingDirectory = $workspaceRoot
    $process.StartInfo.UseShellExecute = $false
    $process.StartInfo.CreateNoWindow = $true
    $process.StartInfo.RedirectStandardOutput = $true
    $process.StartInfo.RedirectStandardError = $true
    foreach ($argument in $Arguments) {
        $process.StartInfo.ArgumentList.Add($argument)
    }

    $process.StartInfo.Environment['TEMP'] = $temporaryDirectory
    $process.StartInfo.Environment['TMP'] = $temporaryDirectory
    $process.StartInfo.Environment['USERPROFILE'] = $adbHomeDirectory
    $process.StartInfo.Environment['HOME'] = $adbHomeDirectory
    $process.StartInfo.Environment['ANDROID_SDK_HOME'] = $adbHomeDirectory
    $process.StartInfo.Environment['ANDROID_USER_HOME'] = $androidUserHomeDirectory
    $process.StartInfo.Environment['ANDROID_ADB_LOG_PATH'] = $adbLogPath
    $process.StartInfo.Environment['ANDROID_ADB_SERVER_PORT'] = '5038'
    $process.StartInfo.Environment.Remove('ADB_SERVER_SOCKET') | Out-Null
    return $process
}

function Invoke-AdbQuery {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)

    $process = New-AdbProcess -Arguments $Arguments
    $startedUtc = [DateTime]::UtcNow.ToString('o')
    try {
        [void]$process.Start()
        $outputTask = $process.StandardOutput.ReadToEndAsync()
        $errorTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(20000)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw 'An owned ADB client query exceeded its 20-second timeout.'
        }

        $query = [ordered]@{
            startedUtc = $startedUtc
            endedUtc = [DateTime]::UtcNow.ToString('o')
            arguments = @($Arguments)
            exitCode = $process.ExitCode
            standardOutput = $outputTask.GetAwaiter().GetResult()
            standardError = $errorTask.GetAwaiter().GetResult()
        }
        $queries.Add($query)
        if ($query.exitCode -ne 0) {
            throw ('ADB query failed with code ' + $query.exitCode + ': ' + $query.standardError.Trim())
        }

        return $query.standardOutput.Trim()
    }
    finally {
        $process.Dispose()
    }
}

foreach ($path in @($logDirectory, $temporaryDirectory, $adbHomeDirectory, $androidUserHomeDirectory, $reportDirectory, $reportPath, $serverLogPath, $adbLogPath)) {
    Assert-WorkspacePath -Path $path
}

if (-not (Test-Path -LiteralPath $adbPath -PathType Leaf)) {
    throw "The fixed Unity-bundled ADB was not found: $adbPath"
}

if ((Get-FileHash -LiteralPath $adbPath -Algorithm SHA256).Hash -ne $expectedAdbSha256) {
    throw 'The fixed ADB binary changed. Re-inventory it rather than selecting another binary implicitly.'
}

$existingListeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -eq 5038)
if ($existingListeners.Count -ne 0) {
    throw 'TCP port 5038 is already in use. This script will not connect to or stop an existing ADB service.'
}

if (-not $RunUsbReadOnlyQuery) {
    Write-Output 'Read-only preflight passed. ADB was not started; use -RunUsbReadOnlyQuery within the approved project scope.'
    return
}

foreach ($directory in @($logDirectory, $temporaryDirectory, $adbHomeDirectory, $androidUserHomeDirectory, $reportDirectory)) {
    [void][IO.Directory]::CreateDirectory($directory)
}

$report = [ordered]@{
    kind = 'Actual Unity-bundled ADB version, USB device enumeration and read-only PICO system query'
    approval = 'User: 批准一切操作，尽量不将产物写入C盘即可'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    adbPath = $adbPath
    adbSha256 = $expectedAdbSha256
    serverEndpoint = 'tcp:127.0.0.1:5038'
    serverPid = $null
    otherAdbServicesTouched = $false
    globalEnvironmentModified = $false
    registryModifiedByScript = $false
    workspaceHostKeyDirectory = [IO.Path]::GetRelativePath($workspaceRoot, $androidUserHomeDirectory)
    workspaceHostKeyMetadataBefore = Get-KeyMetadata
    defaultHostKeyMetadataBefore = Get-DefaultHostKeyMetadata
    defaultHostKeyMetadataAfter = @()
    hostKeyContentsReadByScript = $false
    hostKeyUsedByAdbAuthentication = 'Existing default key may be loaded by ADB; this script never reads, copies or displays the key contents.'
    status = 'STARTING'
    devices = @()
    usbOnlyTransportSelector = $null
    picoCandidates = @()
    systemInfo = $null
    commands = @()
    serverStopped = $false
    serverArguments = @('-L', 'tcp:5038', 'nodaemon', 'server')
    verifiedListeners = @()
    serverLog = [IO.Path]::GetRelativePath($workspaceRoot, $serverLogPath)
    adbLog = [IO.Path]::GetRelativePath($workspaceRoot, $adbLogPath)
}

try {
    $report.adbVersionOutput = Invoke-AdbQuery -Arguments @('version')
    $serverProcess = New-AdbProcess -Arguments @('-L', 'tcp:5038', 'nodaemon', 'server')
    [void]$serverProcess.Start()
    $serverStarted = $true
    $serverOutputTask = $serverProcess.StandardOutput.ReadToEndAsync()
    $serverErrorTask = $serverProcess.StandardError.ReadToEndAsync()
    $report.serverPid = $serverProcess.Id

    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($serverProcess.HasExited) {
            throw 'The dedicated ADB server exited before listening.'
        }

        $listeners = @(Get-NetTCPConnection -State Listen -LocalPort 5038 -ErrorAction SilentlyContinue)
        if ($listeners.Count -gt 0) {
            if (@($listeners | Where-Object { $_.OwningProcess -ne $serverProcess.Id -or $_.LocalAddress -notin @('127.0.0.1','::1') }).Count -gt 0) {
                throw 'Port 5038 was taken by an unexpected process or address; do not use it.'
            }

            $serverOwned = $true
            $report.verifiedListeners = @($listeners | Select-Object LocalAddress,LocalPort,OwningProcess)
            break
        }

        Start-Sleep -Milliseconds 100
    }

    if (-not $serverOwned) {
        throw 'The dedicated ADB server did not open its loopback listener within ten seconds.'
    }

    $listing = Invoke-AdbQuery -Arguments @('-H', '127.0.0.1', '-P', '5038', 'devices', '-l')
    $devices = [Collections.Generic.List[object]]::new()
    foreach ($line in ($listing -split '\r?\n')) {
        if ([string]::IsNullOrWhiteSpace($line) -or $line.StartsWith('List of devices attached')) {
            continue
        }

        if ($line -notmatch '^(?<serial>\S+)\s+(?<state>\S+)(?<detail>.*)$') {
            continue
        }

        $serial = $Matches.serial
        $deviceState = $Matches.state
        $details = $Matches.detail.Trim()
        $devices.Add([ordered]@{ serial = $serial; state = $deviceState; details = $details; usb = $false; transportPath = $null; transportEvidence = $null; identification = $null })
    }

    $report.devices = @($devices)
    if ($devices.Count -eq 0) {
        $report.status = 'NO_DEVICES'
        $report.nextAction = 'Connect and wake the PICO 4 by USB. If prompted, the user must enable/allow debugging on the headset. No installation or OS update was attempted.'
    }
    else {
        $candidates = [Collections.Generic.List[object]]::new()
        foreach ($device in $devices) {
            if ($device.state -ne 'device') {
                continue
            }

            $device.transportPath = Invoke-AdbQuery -Arguments @('-H', '127.0.0.1', '-P', '5038', '-s', $device.serial, 'get-devpath')
            $device.usb = $device.transportPath.StartsWith('usb:', [StringComparison]::OrdinalIgnoreCase)
            if ($device.usb) {
                $device.transportEvidence = 'adb get-devpath usb prefix'
            }
            elseif ($device.transportPath -in @('', 'unknown')) {
                if ($null -eq $report.usbOnlyTransportSelector) {
                    $report.usbOnlyTransportSelector = [ordered]@{ serial = $null; warning = $null }
                    try {
                        $report.usbOnlyTransportSelector.serial = Invoke-AdbQuery -Arguments @('-H', '127.0.0.1', '-P', '5038', '-d', 'get-serialno')
                    }
                    catch {
                        $report.usbOnlyTransportSelector.warning = $_.Exception.Message
                    }
                }
                if ($report.usbOnlyTransportSelector.serial -ceq $device.serial) {
                    $device.usb = $true
                    $device.transportEvidence = 'adb -d get-serialno matched the enumerated device'
                }
            }
            if (-not $device.usb) {
                continue
            }

            $model = Invoke-AdbQuery -Arguments @('-H', '127.0.0.1', '-P', '5038', '-s', $device.serial, 'shell', 'getprop', 'ro.product.model')
            $manufacturer = Invoke-AdbQuery -Arguments @('-H', '127.0.0.1', '-P', '5038', '-s', $device.serial, 'shell', 'getprop', 'ro.product.manufacturer')
            $device.identification = [ordered]@{ model = $model; manufacturer = $manufacturer }
            if (($model + ' ' + $manufacturer) -match '(?i)pico') {
                $candidates.Add($device)
            }
        }

        $report.devices = @($devices)
        $report.picoCandidates = @($candidates)
        if ($candidates.Count -eq 1) {
            $target = $candidates[0]
            $properties = [ordered]@{}
            foreach ($propertyName in @('ro.product.model','ro.product.manufacturer','ro.build.display.id','ro.build.version.release','ro.build.version.sdk','ro.build.fingerprint','ro.build.version.incremental','ro.pvr.version','ro.pico.os.version')) {
                $properties[$propertyName] = Invoke-AdbQuery -Arguments @('-H', '127.0.0.1', '-P', '5038', '-s', $target.serial, 'shell', 'getprop', $propertyName)
            }

            $space = Invoke-AdbQuery -Arguments @('-H', '127.0.0.1', '-P', '5038', '-s', $target.serial, 'shell', 'df', '-k', '/data')
            $report.systemInfo = [ordered]@{ serial = $target.serial; properties = $properties; dataStorageDfKiB = $space }
            if ($IncludeGardenPackageStatus) {
                $packageName = 'com.jiangnan.zhichijiangnan'
                $packagePaths = Invoke-AdbQuery -Arguments @('-H','127.0.0.1','-P','5038','-s',$target.serial,'shell','pm','path',$packageName)
                $details = Invoke-AdbQuery -Arguments @('-H','127.0.0.1','-P','5038','-s',$target.serial,'shell','dumpsys','package',$packageName)
                $packageHashes = @(
                    foreach ($line in ($packagePaths -split '\r?\n')) {
                        if ($line -match '^package:(?<path>/data/app/[A-Za-z0-9_+./=~-]+\.apk)$') {
                            $devicePath = $Matches.path
                            $hashOutput = Invoke-AdbQuery -Arguments @('-H','127.0.0.1','-P','5038','-s',$target.serial,'shell','sha256sum',$devicePath)
                            [ordered]@{ devicePath=$devicePath; sha256sum=$hashOutput }
                        }
                    }
                )
                $report['installedGardenPackage'] = [ordered]@{
                    packageName=$packageName; packagePaths=$packagePaths; details=$details; hashes=$packageHashes
                    readOnly=$true; installedOrLaunched=$false
                }
            }
            $report.status = 'PICO_SYSTEM_QUERIED'
            $report.nextAction = 'Match the actual OS/build to official XR requirements before locking the Unity/XR combination. No installation or OS update was performed.'
        }
        elseif ($candidates.Count -gt 1) {
            $report.status = 'MULTIPLE_PICO_DEVICES'
            $report.nextAction = 'Select the intended target by serial number before a device-specific operation; no full system query was selected automatically.'
        }
        elseif (@($devices | Where-Object state -eq 'unauthorized').Count -gt 0) {
            $report.status = 'USB_AUTHORIZATION_REQUIRED'
            $report.nextAction = 'The user must approve the USB debugging prompt inside the intended headset. This script did not approve it or retry repeatedly.'
        }
        else {
            $report.status = 'NO_AUTHORIZED_USB_PICO'
            $report.nextAction = 'No single authorized USB PICO was identified. Wireless and non-PICO devices were not used for a full system query.'
        }
    }
}
catch {
    $report.status = 'QUERY_FAILED'
    $report.error = $_.Exception.ToString()
    throw
}
finally {
    if ($null -ne $serverProcess -and $serverStarted) {
        try {
            if (-not $serverProcess.HasExited) {
                $currentListeners = @(Get-NetTCPConnection -State Listen -LocalPort 5038 -ErrorAction SilentlyContinue)
                $onlyOwnedListeners = $currentListeners.Count -gt 0 -and @($currentListeners | Where-Object OwningProcess -ne $serverProcess.Id).Count -eq 0
                if ($serverOwned -and $onlyOwnedListeners) {
                    try {
                        [void](Invoke-AdbQuery -Arguments @('-H', '127.0.0.1', '-P', '5038', 'kill-server'))
                        [void]$serverProcess.WaitForExit(5000)
                    }
                    catch {
                        $report.serverCleanupWarning = $_.Exception.Message
                    }
                }

                if (-not $serverProcess.HasExited) {
                    $serverProcess.Kill()
                    $serverProcess.WaitForExit()
                }
            }

            $report.serverStopped = $serverProcess.HasExited
            $serverText = "STDOUT`n" + $serverOutputTask.GetAwaiter().GetResult() + "`nSTDERR`n" + $serverErrorTask.GetAwaiter().GetResult()
            [IO.File]::WriteAllText($serverLogPath, $serverText, [Text.UTF8Encoding]::new($false))
        }
        finally {
            $serverProcess.Dispose()
        }
    }

    $report.commands = @($queries)
    $report.workspaceHostKeyMetadataAfter = Get-KeyMetadata
    $report.defaultHostKeyMetadataAfter = Get-DefaultHostKeyMetadata
    $report.adbLogFileExists = Test-Path -LiteralPath $adbLogPath -PathType Leaf
    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
    Write-Output ('Device inventory status: ' + $report.status)
    Write-Output ('Evidence: ' + $reportPath)
    Write-Output ('Owned 5038 server stopped: ' + $report.serverStopped)
}
