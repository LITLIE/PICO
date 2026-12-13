[CmdletBinding()]
param(
    [switch]$RunReadOnlyQuery,
    [switch]$IncludeRuntimeInventory,
    [ValidateRange(1, 65535)]
    [int]$ServerPort = 5037
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$adbPath = 'D:\unity\2022.3.34f1c1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe'
$expectedAdbSha256 = 'E79DC8FC3C6385192BDCCD7FF7EABE3D5C1EC292475A06B04D82759F07655982'
$serverAddress = '127.0.0.1'
$serverPort = $ServerPort
$logDirectory = Join-Path $workspaceRoot 'Logs\ADB'
$reportDirectory = Join-Path $workspaceRoot 'Documents\TestEvidence'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$reportPath = Join-Path $reportDirectory ('ExistingAdbDeviceInfo-' + $runId + '.json')
$maxPayloadBytes = 2MB
$deviceShellTimeoutMs = 15000
$serverPid = $null
$commands = [Collections.Generic.List[object]]::new()
$runtimePackages = @()
$safeDumpsysPackageNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$deviceProperties = [ordered]@{}
$errorText = $null

$propertyNames = @(
    'ro.serialno',
    'ro.build.display.id',
    'ro.build.version.release',
    'ro.build.version.sdk',
    'ro.build.fingerprint',
    'ro.build.version.incremental',
    'ro.pvr.version',
    'ro.pico.os.version'
)
$identityPropertyNames = @('ro.product.manufacturer', 'ro.product.model')

$safeShellCommands = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($propertyName in $propertyNames) {
    [void]$safeShellCommands.Add('getprop ' + $propertyName)
}
foreach ($propertyName in $identityPropertyNames) {
    [void]$safeShellCommands.Add('getprop ' + $propertyName)
}
[void]$safeShellCommands.Add('df -k /data')
[void]$safeShellCommands.Add('pm list packages')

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

        if ($currentPath -eq $workspaceRoot) { break }
        $currentPath = [IO.Path]::GetDirectoryName($currentPath)
    }
}

function Get-VerifiedServerProcess {
    $allListeners = @(Get-NetTCPConnection -State Listen -LocalPort $serverPort -ErrorAction SilentlyContinue)
    if ($allListeners.Count -ne 1 -or $allListeners[0].LocalAddress -ne $serverAddress) {
        $listenerSummary = ($allListeners | ForEach-Object { $_.LocalAddress + ':' + $_.LocalPort + ' pid=' + $_.OwningProcess }) -join '; '
        if ([string]::IsNullOrWhiteSpace($listenerSummary)) { $listenerSummary = '(none)' }
        throw "Expected exactly one existing ADB listener on ${serverAddress}:$serverPort; observed $listenerSummary. No ADB service was started or stopped."
    }

    $listenerPid = [int]$allListeners[0].OwningProcess
    $process = Get-CimInstance Win32_Process -Filter "ProcessId = $listenerPid"
    if ($null -eq $process -or $process.Name -ne 'adb.exe') {
        throw "The existing loopback listener is not the expected ADB process (PID $listenerPid)."
    }

    $actualPath = [IO.Path]::GetFullPath([string]$process.ExecutablePath)
    if (-not [StringComparer]::OrdinalIgnoreCase.Equals($actualPath, [IO.Path]::GetFullPath($adbPath))) {
        throw "The existing ADB process path does not match the inventoried Unity ADB: $actualPath"
    }

    $actualHash = (Get-FileHash -LiteralPath $actualPath -Algorithm SHA256).Hash
    if ($actualHash -ne $expectedAdbSha256) {
        throw 'The existing ADB binary hash changed; refusing to connect.'
    }

    return [pscustomobject]@{
        pid = $listenerPid
        executablePath = $actualPath
        sha256 = $actualHash
        commandLine = [string]$process.CommandLine
    }
}

function Read-ExactBytes {
    param(
        [Parameter(Mandatory = $true)][IO.Stream]$Stream,
        [Parameter(Mandatory = $true)][int]$Count
    )

    $buffer = [byte[]]::new($Count)
    $offset = 0
    while ($offset -lt $Count) {
        $read = $Stream.Read($buffer, $offset, $Count - $offset)
        if ($read -le 0) { throw 'ADB socket closed before the framed response was complete.' }
        $offset += $read
    }
    return ,$buffer
}

function Send-AdbRequest {
    param(
        [Parameter(Mandatory = $true)][IO.Stream]$Stream,
        [Parameter(Mandatory = $true)][string]$Service
    )

    $payload = [Text.Encoding]::ASCII.GetBytes($Service)
    if ($payload.Length -gt 0xFFFF) { throw 'ADB smart-socket request exceeded its framing limit.' }
    $prefix = [Text.Encoding]::ASCII.GetBytes($payload.Length.ToString('X4'))
    $Stream.Write($prefix, 0, $prefix.Length)
    $Stream.Write($payload, 0, $payload.Length)
    $Stream.Flush()
}

function Read-AdbStatus {
    param([Parameter(Mandatory = $true)][IO.Stream]$Stream)

    $status = [Text.Encoding]::ASCII.GetString((Read-ExactBytes -Stream $Stream -Count 4))
    if ($status -eq 'OKAY') { return }
    if ($status -eq 'FAIL') {
        $lengthText = [Text.Encoding]::ASCII.GetString((Read-ExactBytes -Stream $Stream -Count 4))
        $length = 0
        if (-not [int]::TryParse($lengthText, [Globalization.NumberStyles]::HexNumber, [Globalization.CultureInfo]::InvariantCulture, [ref]$length) -or $length -lt 0 -or $length -gt 65536) {
            throw 'ADB returned an invalid bounded FAIL frame.'
        }
        $message = [Text.Encoding]::UTF8.GetString((Read-ExactBytes -Stream $Stream -Count $length))
        throw "ADB service rejected the request: $message"
    }
    throw "ADB returned an unexpected smart-socket status: $status"
}

function Read-LengthPayload {
    param(
        [Parameter(Mandatory = $true)][IO.Stream]$Stream,
        [Parameter(Mandatory = $true)][int]$Limit
    )

    $lengthText = [Text.Encoding]::ASCII.GetString((Read-ExactBytes -Stream $Stream -Count 4))
    $length = 0
    if (-not [int]::TryParse($lengthText, [Globalization.NumberStyles]::HexNumber, [Globalization.CultureInfo]::InvariantCulture, [ref]$length) -or $length -lt 0 -or $length -gt $Limit) {
        throw "ADB returned an invalid or oversized payload length: $lengthText"
    }
    return [Text.Encoding]::UTF8.GetString((Read-ExactBytes -Stream $Stream -Count $length))
}

function New-VerifiedAdbConnection {
    $verified = Get-VerifiedServerProcess
    if ($script:serverPid -ne $null -and $verified.pid -ne $script:serverPid) {
        throw 'The existing ADB server PID changed during the query; stopping further device access.'
    }
    if ($script:serverPid -eq $null) { $script:serverPid = $verified.pid }

    $client = [Net.Sockets.TcpClient]::new([Net.Sockets.AddressFamily]::InterNetwork)
    $client.ReceiveTimeout = $deviceShellTimeoutMs
    $client.SendTimeout = 5000
    try {
        $client.Connect($serverAddress, $serverPort)
        $stream = $client.GetStream()
        $stream.ReadTimeout = $deviceShellTimeoutMs
        $stream.WriteTimeout = 5000

        $confirmed = Get-VerifiedServerProcess
        if ($confirmed.pid -ne $script:serverPid -or $confirmed.sha256 -ne $expectedAdbSha256) {
            throw 'The ADB listener identity changed while opening the connection.'
        }

        return [pscustomobject]@{ client = $client; stream = $stream }
    }
    catch {
        $client.Dispose()
        throw
    }
}

function Invoke-HostDevicesList {
    $started = [DateTime]::UtcNow.ToString('o')
    $connection = New-VerifiedAdbConnection
    try {
        Send-AdbRequest -Stream $connection.stream -Service 'host:devices-l'
        Read-AdbStatus -Stream $connection.stream
        $output = Read-LengthPayload -Stream $connection.stream -Limit 65536
        $entry = [ordered]@{
            startedUtc = $started
            endedUtc = [DateTime]::UtcNow.ToString('o')
            operation = 'host:devices-l'
            output = $output
        }
        $commands.Add($entry)
        return $output
    }
    finally {
        $connection.client.Dispose()
    }
}

function Invoke-HostUsbSerial {
    $started = [DateTime]::UtcNow.ToString('o')
    $connection = New-VerifiedAdbConnection
    try {
        Send-AdbRequest -Stream $connection.stream -Service 'host-usb:get-serialno'
        Read-AdbStatus -Stream $connection.stream
        $serial = (Read-LengthPayload -Stream $connection.stream -Limit 4096).Trim()
        if ([string]::IsNullOrWhiteSpace($serial) -or $serial -match '[\r\n\x00]') {
            throw 'ADB USB-only serial selector returned an empty or malformed serial.'
        }
        $commands.Add([ordered]@{
            startedUtc = $started
            endedUtc = [DateTime]::UtcNow.ToString('o')
            operation = 'host-usb:get-serialno'
            selectedUsbSerial = $serial
        })
        return $serial
    }
    finally {
        $connection.client.Dispose()
    }
}

function Get-DeviceRows {
    param([Parameter(Mandatory = $true)][string]$Output)

    $rows = [Collections.Generic.List[object]]::new()
    foreach ($line in ($Output -split '\r?\n')) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $parts = $line.Trim() -split '\s+', 3
        if ($parts.Count -lt 2) { continue }
        $rows.Add([pscustomobject]@{
            serial = $parts[0]
            state = $parts[1]
            details = if ($parts.Count -ge 3) { $parts[2] } else { '' }
            selectedUsbTarget = $false
            selectionNote = 'Not selected by the USB-only selector.'
        })
    }
    return $rows.ToArray()
}

function Assert-SelectedUsbTarget {
    param([Parameter(Mandatory = $true)][string]$ExpectedSerial)

    $currentUsbSerial = Invoke-HostUsbSerial
    if ($currentUsbSerial -cne $ExpectedSerial) {
        throw 'The USB-only ADB selector no longer points to the expected serial; no device shell command was sent.'
    }

    $listing = Invoke-HostDevicesList
    $rows = @(Get-DeviceRows -Output $listing)
    $matchingRows = @($rows | Where-Object { $_.serial -ceq $ExpectedSerial })
    foreach ($row in $rows) {
        if ($row.serial -ceq $ExpectedSerial) {
            $row.selectedUsbTarget = $true
            $row.selectionNote = if ($row.state -eq 'device') {
                'Selected by host-usb:get-serialno and verified online.'
            }
            else {
                'Selected by host-usb:get-serialno, but not online; device shell access is blocked.'
            }
        }
    }
    $script:report.deviceEnumeration = $rows
    $script:report.unselectedTransportRows = @($rows | Where-Object { -not $_.selectedUsbTarget })
    $script:report.selectedUsbSerial = $ExpectedSerial

    if ($matchingRows.Count -ne 1 -or $matchingRows[0].state -ne 'device') {
        throw 'The USB-selected serial must appear exactly once in ADB enumeration with state=device; no device shell command was sent.'
    }
}

function Read-ShellOutput {
    param([Parameter(Mandatory = $true)][IO.Stream]$Stream)

    $memory = [IO.MemoryStream]::new()
    $buffer = [byte[]]::new(8192)
    try {
        while ($true) {
            try { $read = $Stream.Read($buffer, 0, $buffer.Length) }
            catch [IO.IOException] { throw 'ADB device shell did not finish before the read timeout.' }
            if ($read -le 0) { break }
            if ($memory.Length + $read -gt $maxPayloadBytes) { throw 'ADB device shell response exceeded the bounded capture size.' }
            $memory.Write($buffer, 0, $read)
        }
        return [Text.Encoding]::UTF8.GetString($memory.ToArray())
    }
    finally {
        $memory.Dispose()
    }
}

function Invoke-UsbShellQuery {
    param(
        [Parameter(Mandatory = $true)][string]$Command,
        [switch]$OmitOutputFromEvidence
    )

    $isFixedReadOnlyCommand = $safeShellCommands.Contains($Command)
    $dumpsysMatch = [regex]::Match($Command, '^dumpsys package (?<name>[A-Za-z0-9_.]+)$')
    $isAllowlistedDumpsys = $dumpsysMatch.Success -and $safeDumpsysPackageNames.Contains($dumpsysMatch.Groups['name'].Value)
    if (-not $isFixedReadOnlyCommand -and -not $isAllowlistedDumpsys) {
        throw 'The requested Android shell command is not on the fixed read-only whitelist or selected-package allowlist.'
    }

    $started = [DateTime]::UtcNow.ToString('o')
    Assert-SelectedUsbTarget -ExpectedSerial $script:targetSerial
    $connection = New-VerifiedAdbConnection
    try {
        Send-AdbRequest -Stream $connection.stream -Service ('host:transport:' + $script:targetSerial)
        Read-AdbStatus -Stream $connection.stream
        Send-AdbRequest -Stream $connection.stream -Service ('shell:' + $Command)
        Read-AdbStatus -Stream $connection.stream
        $output = Read-ShellOutput -Stream $connection.stream
        $entry = [ordered]@{
            startedUtc = $started
            endedUtc = [DateTime]::UtcNow.ToString('o')
            transportSelector = 'host:transport:' + $script:targetSerial
            command = $Command
            readOnly = $true
        }
        if ($OmitOutputFromEvidence) { $entry.outputOmitted = $true }
        else { $entry.output = $output }
        $commands.Add($entry)
        return $output.TrimEnd("`r", "`n")
    }
    finally {
        $connection.client.Dispose()
    }
}

foreach ($path in @($logDirectory, $reportDirectory, $reportPath)) { Assert-WorkspacePath -Path $path }
if (-not (Test-Path -LiteralPath $adbPath -PathType Leaf)) { throw "Fixed Unity ADB not found: $adbPath" }
if ((Get-FileHash -LiteralPath $adbPath -Algorithm SHA256).Hash -ne $expectedAdbSha256) { throw 'Fixed Unity ADB hash changed; refusing to query.' }

$report = [ordered]@{
    kind = 'Read-only PICO capability inventory through an already-running local ADB server'
    authorization = 'Previously recorded user authorization: necessary V1 ADB/device queries and deployment/testing; keep outputs in D:\VR_PICO.'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    adbPath = $adbPath
    adbSha256 = $expectedAdbSha256
    serverEndpoint = "${serverAddress}:$serverPort"
    serverPid = $null
    existingServerOnly = $true
    serverStartedByScript = $false
    serverStoppedByScript = $false
    device = $null
    deviceEnumeration = @()
    selectedUsbSerial = $null
    unselectedTransportRows = @()
    deviceProperties = $deviceProperties
    dataStorageDfKiB = $null
    runtimePackageNames = @()
    packageDetails = @()
    commands = @()
    status = 'PREFLIGHT_ONLY'
    readOnly = $true
    installOrLaunchPerformed = $false
    osOrSettingsChanged = $false
    errors = @()
}

if (-not $RunReadOnlyQuery) {
    $null = Get-VerifiedServerProcess
    Write-Output 'Read-only preflight passed. No ADB client or device command was sent; use -RunReadOnlyQuery to query the existing service.'
    return
}

try {
    [void][IO.Directory]::CreateDirectory($logDirectory)
    [void][IO.Directory]::CreateDirectory($reportDirectory)

    $verifiedServer = Get-VerifiedServerProcess
    $serverPid = $verifiedServer.pid
    $targetListing = Invoke-HostDevicesList
    $rows = @(Get-DeviceRows -Output $targetListing)
    $report.deviceEnumeration = $rows

    $script:targetSerial = Invoke-HostUsbSerial
    $report.selectedUsbSerial = $script:targetSerial
    $selectedRows = @($rows | Where-Object { $_.serial -ceq $script:targetSerial })
    foreach ($row in $rows) {
        if ($row.serial -ceq $script:targetSerial) {
            $row.selectedUsbTarget = $true
            $row.selectionNote = 'Selected by host-usb:get-serialno.'
        }
    }
    $report.deviceEnumeration = $rows
    $report.unselectedTransportRows = @($rows | Where-Object { -not $_.selectedUsbTarget })
    if ($selectedRows.Count -ne 1 -or $selectedRows[0].state -ne 'device') {
        throw 'The USB-only selected serial must appear exactly once in ADB enumeration with state=device.'
    }

    foreach ($propertyName in $identityPropertyNames) {
        $deviceProperties[$propertyName] = Invoke-UsbShellQuery -Command ('getprop ' + $propertyName)
    }

    if ($deviceProperties['ro.product.manufacturer'] -notmatch '(?i)^pico$' -or $deviceProperties['ro.product.model'] -cne 'A8110') {
        throw 'The selected USB device is not the previously inventoried PICO 4 Enterprise A8110. Further queries are stopped.'
    }

    foreach ($propertyName in $propertyNames) {
        $deviceProperties[$propertyName] = Invoke-UsbShellQuery -Command ('getprop ' + $propertyName)
    }

    $report.device = [ordered]@{
        serial = $script:targetSerial
        model = $deviceProperties['ro.product.model']
        manufacturer = $deviceProperties['ro.product.manufacturer']
        transport = 'USB-only host-usb:get-serialno, validated in host:devices-l, then selected with host:transport:<serial>'
    }
    $report.deviceProperties = $deviceProperties
    $report.dataStorageDfKiB = Invoke-UsbShellQuery -Command 'df -k /data'

    if ($IncludeRuntimeInventory) {
        $packageOutput = Invoke-UsbShellQuery -Command 'pm list packages' -OmitOutputFromEvidence
        $runtimePattern = '(?i)(openxr|picoxr|picovr|pico|pvr|pxr)'
        $knownProductPackages = @(
            'com.jiangnan.picointegrationprobe',
            'com.jiangnan.zhichijiangnan',
            'com.jiangnan.zhichijiangnan.roomdiag'
        )
        $packageNames = @(
            foreach ($line in ($packageOutput -split '\r?\n')) {
                if ($line -match '^\s*package:(?<name>[A-Za-z0-9_.]+)\s*$') {
                    $name = $Matches.name
                    if ($name -match $runtimePattern -or $knownProductPackages -ccontains $name) { $name }
                }
            }
        ) | Sort-Object -Unique
        $runtimePackages = @($packageNames)
        $commands[$commands.Count - 1].filteredPackageCount = $runtimePackages.Count
        $commands[$commands.Count - 1].filteredPackageNames = $runtimePackages
        if ($runtimePackages.Count -gt 64) {
            throw 'Filtered runtime package count exceeded the 64-package inspection limit; no package details were queried.'
        }
        foreach ($packageName in $runtimePackages) {
            if ($packageName -notmatch '^[A-Za-z0-9_.]+$' -or ($packageName -notmatch $runtimePattern -and $knownProductPackages -cnotcontains $packageName)) {
                throw 'A filtered package name failed the strict dumpsys allowlist validation.'
            }
            [void]$safeDumpsysPackageNames.Add($packageName)
        }
        $packageDetails = [Collections.Generic.List[object]]::new()
        foreach ($packageName in $runtimePackages) {
            $detailOutput = Invoke-UsbShellQuery -Command ('dumpsys package ' + $packageName)
            $packageDetails.Add([ordered]@{ packageName = $packageName; output = $detailOutput })
        }
        $report.runtimePackageNames = $runtimePackages
        $report.packageDetails = @($packageDetails)
    }

    $report.serverPid = $serverPid
    $report.status = if ($IncludeRuntimeInventory) { 'READ_ONLY_DEVICE_AND_RUNTIME_INVENTORY_COMPLETE' } else { 'READ_ONLY_DEVICE_INVENTORY_COMPLETE' }
}
catch {
    $errorText = $_.Exception.ToString()
    $report.status = 'READ_ONLY_QUERY_FAILED'
    $report.errors = @($errorText)
}
finally {
    $report.commands = @($commands)
    $report.deviceProperties = $deviceProperties
    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    $report.sha256 = (Get-FileHash -LiteralPath $adbPath -Algorithm SHA256).Hash
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
}

Write-Output ('Read-only ADB inventory: ' + $report.status)
Write-Output ('Evidence: ' + $reportPath)
if ($null -ne $errorText) { throw $errorText }
