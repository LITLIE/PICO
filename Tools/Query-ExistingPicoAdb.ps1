[CmdletBinding()]
param(
    [string]$ExpectedSerial = 'PICO_DEVICE_SERIAL',
    [int]$ServerPort = 5037,
    [int]$ExpectedServerPid = 32880,
    [switch]$IncludeProbePackageStatus
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$serverAddress = '127.0.0.1'
$expectedServerPath = 'D:\AndroidSdk\Sdk\platform-tools\adb.exe'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$reportDirectory = Join-Path $workspaceRoot 'Documents\TestEvidence'
$reportPath = Join-Path $reportDirectory ('ExistingPicoAdb-' + $runId + '.json')
$commands = [Collections.Generic.List[object]]::new()
$properties = [ordered]@{}
$report = [ordered]@{
    kind = 'Read-only PICO query through an existing ADB smart-socket service'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    serverEndpoint = "$serverAddress`:$ServerPort"
    expectedServerPid = $ExpectedServerPid
    serverPid = $null
    serverPath = $expectedServerPath
    serverSha256 = $null
    expectedSerial = $ExpectedSerial
    selectedUsbSerial = $null
    deviceEnumeration = @()
    deviceProperties = $properties
    dataStorageDfKiB = $null
    probePackageName = 'com.jiangnan.picointegrationprobe'
    probePackageStatus = 'NOT_QUERIED'
    probePackagePath = $null
    probePackageDetails = $null
    commands = @()
    serverStartedOrStoppedByScript = $false
    installOrLaunchPerformed = $false
    deviceSettingsChanged = $false
    status = 'STARTING'
    errors = @()
}

function Read-ExactBytes {
    param([IO.Stream]$Stream, [int]$Count)
    $buffer = [byte[]]::new($Count)
    $offset = 0
    while ($offset -lt $Count) {
        $read = $Stream.Read($buffer, $offset, $Count - $offset)
        if ($read -le 0) { throw 'ADB socket closed before the frame completed.' }
        $offset += $read
    }
    return ,$buffer
}

function Send-Request {
    param([IO.Stream]$Stream, [string]$Service)
    $payload = [Text.Encoding]::ASCII.GetBytes($Service)
    if ($payload.Length -gt 0xffff) { throw 'ADB request exceeds framing limit.' }
    $prefix = [Text.Encoding]::ASCII.GetBytes($payload.Length.ToString('X4'))
    $Stream.Write($prefix, 0, $prefix.Length)
    $Stream.Write($payload, 0, $payload.Length)
    $Stream.Flush()
}

function Read-LengthPayload {
    param([IO.Stream]$Stream, [int]$Limit)
    $lengthText = [Text.Encoding]::ASCII.GetString((Read-ExactBytes $Stream 4))
    $length = 0
    if (-not [int]::TryParse($lengthText, [Globalization.NumberStyles]::HexNumber, [Globalization.CultureInfo]::InvariantCulture, [ref]$length) -or $length -lt 0 -or $length -gt $Limit) {
        throw "Invalid ADB length frame: $lengthText"
    }
    return [Text.Encoding]::UTF8.GetString((Read-ExactBytes $Stream $length))
}

function Read-Status {
    param([IO.Stream]$Stream)
    $status = [Text.Encoding]::ASCII.GetString((Read-ExactBytes $Stream 4))
    if ($status -eq 'OKAY') { return [pscustomobject]@{ status = 'OKAY'; message = $null } }
    if ($status -eq 'FAIL') {
        return [pscustomobject]@{ status = 'FAIL'; message = (Read-LengthPayload $Stream 65536) }
    }
    throw "Unexpected ADB status: $status"
}

function Assert-ServerIdentity {
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $ServerPort -ErrorAction SilentlyContinue | Where-Object LocalAddress -eq $serverAddress)
    if ($listeners.Count -ne 1) { throw "Expected one loopback listener on port $ServerPort; found $($listeners.Count)." }
    if ([int]$listeners[0].OwningProcess -ne $ExpectedServerPid) { throw 'ADB server PID changed; refusing query.' }
    $process = Get-CimInstance Win32_Process -Filter "ProcessId = $ExpectedServerPid"
    if ($null -eq $process -or $process.Name -ne 'adb.exe') { throw 'Expected ADB process is absent.' }
    if ([IO.Path]::GetFullPath($process.ExecutablePath) -ine [IO.Path]::GetFullPath($expectedServerPath)) { throw "ADB server path mismatch: $($process.ExecutablePath)" }
    $hash = (Get-FileHash -LiteralPath $expectedServerPath -Algorithm SHA256).Hash
    if ($null -ne $report.serverSha256 -and $hash -cne $report.serverSha256) { throw 'ADB server binary hash changed during query.' }
    $report.serverSha256 = $hash
    $report.serverPid = $ExpectedServerPid
}

function Open-Connection {
    Assert-ServerIdentity
    $client = [Net.Sockets.TcpClient]::new()
    $client.ReceiveTimeout = 15000
    $client.SendTimeout = 5000
    $client.Connect($serverAddress, $ServerPort)
    $stream = $client.GetStream()
    $stream.ReadTimeout = 15000
    $stream.WriteTimeout = 5000
    Assert-ServerIdentity
    return [pscustomobject]@{ client = $client; stream = $stream }
}

function Invoke-HostService {
    param([string]$Service, [int]$Limit = 65536)
    $started = [DateTime]::UtcNow.ToString('o')
    $connection = Open-Connection
    try {
        Send-Request $connection.stream $Service
        $status = Read-Status $connection.stream
        if ($status.status -ne 'OKAY') {
            $commands.Add([ordered]@{ startedUtc = $started; endedUtc = [DateTime]::UtcNow.ToString('o'); operation = $Service; status = $status.status; message = $status.message; readOnly = $true })
            return $status
        }
        $payload = Read-LengthPayload $connection.stream $Limit
        $commands.Add([ordered]@{ startedUtc = $started; endedUtc = [DateTime]::UtcNow.ToString('o'); operation = $Service; status = 'OKAY'; payload = $payload; readOnly = $true })
        return [pscustomobject]@{ status = 'OKAY'; message = $null; payload = $payload }
    }
    finally { $connection.client.Dispose() }
}

function Invoke-ExactShell {
    param([string]$Serial, [string]$Command)
    $selector = Invoke-HostService 'host-usb:get-serialno' 4096
    if ($selector.status -ne 'OKAY') { throw "USB selector failed: $($selector.message)" }
    if ($selector.payload.Trim() -cne $Serial) { throw 'USB selector changed; shell query stopped.' }
    $started = [DateTime]::UtcNow.ToString('o')
    $connection = Open-Connection
    try {
        Send-Request $connection.stream ('host:transport:' + $Serial)
        $transport = Read-Status $connection.stream
        if ($transport.status -ne 'OKAY') { throw "Exact transport rejected: $($transport.message)" }
        Send-Request $connection.stream ('shell:' + $Command)
        $shell = Read-Status $connection.stream
        if ($shell.status -ne 'OKAY') { throw "Shell query rejected: $($shell.message)" }
        $memory = [IO.MemoryStream]::new()
        $buffer = [byte[]]::new(8192)
        try {
            while ($true) {
                $read = $connection.stream.Read($buffer, 0, $buffer.Length)
                if ($read -le 0) { break }
                if ($memory.Length + $read -gt 2MB) { throw 'Shell output exceeded the bounded capture size.' }
                $memory.Write($buffer, 0, $read)
            }
            $output = [Text.Encoding]::UTF8.GetString($memory.ToArray()).TrimEnd("`r", "`n")
            $commands.Add([ordered]@{ startedUtc = $started; endedUtc = [DateTime]::UtcNow.ToString('o'); operation = 'shell:' + $Command; transport = 'host:transport:' + $Serial; readOnly = $true; output = $output })
            return $output
        }
        finally { $memory.Dispose() }
    }
    finally { $connection.client.Dispose() }
}

try {
    [void][IO.Directory]::CreateDirectory($reportDirectory)
    Assert-ServerIdentity
    $usb = Invoke-HostService 'host-usb:get-serialno' 4096
    if ($usb.status -ne 'OKAY') { throw "USB selector returned $($usb.status): $($usb.message)" }
    $serial = $usb.payload.Trim()
    $report.selectedUsbSerial = $serial
    if ($serial -cne $ExpectedSerial) { throw "USB selector serial '$serial' does not match expected '$ExpectedSerial'." }
    $listing = Invoke-HostService 'host:devices-l' 65536
    if ($listing.status -ne 'OKAY') { throw "Device listing returned $($listing.status): $($listing.message)" }
    $rows = @(
        foreach ($line in ($listing.payload -split '\r?\n')) {
            if ($line -match '^\s*(?<serial>\S+)\s+(?<state>\S+)(?:\s+(?<details>.*))?$') {
                [ordered]@{ serial = $Matches.serial; state = $Matches.state; details = $Matches.details; selected = ($Matches.serial -ceq $serial) }
            }
        }
    )
    $report.deviceEnumeration = $rows
    $target = @($rows | Where-Object { $_.serial -ceq $serial })
    if ($target.Count -ne 1 -or $target[0].state -ne 'device') { throw "Selected serial is not online (state=$($target[0].state))." }
    foreach ($name in @('ro.product.manufacturer','ro.product.model','ro.build.display.id','ro.build.version.release','ro.build.version.sdk','ro.build.version.incremental','ro.pvr.version','ro.pico.os.version')) {
        $properties[$name] = Invoke-ExactShell $serial ('getprop ' + $name)
    }
    $report.dataStorageDfKiB = Invoke-ExactShell $serial 'df -k /data'
    if ($IncludeProbePackageStatus) {
        $packagePathOutput = Invoke-ExactShell $serial 'pm path com.jiangnan.picointegrationprobe'
        $commands.Add([ordered]@{ operation = 'shell:pm path com.jiangnan.picointegrationprobe'; readOnly = $true; transport = 'USB selected exact serial'; output = $packagePathOutput })
        $packagePathMatch = [regex]::Match($packagePathOutput, '(?m)^package:(?<path>.+)$')
        if ($packagePathMatch.Success) {
            $report.probePackageStatus = 'INSTALLED'
            $report.probePackagePath = $packagePathMatch.Groups['path'].Value.Trim()
            $report.probePackageDetails = Invoke-ExactShell $serial 'dumpsys package com.jiangnan.picointegrationprobe'
            $commands.Add([ordered]@{ operation = 'shell:dumpsys package com.jiangnan.picointegrationprobe'; readOnly = $true; transport = 'USB selected exact serial'; outputOmitted = $true })
        }
        else {
            $report.probePackageStatus = 'NOT_INSTALLED'
        }
    }
    if ($properties['ro.product.manufacturer'] -notmatch '(?i)^pico$' -or $properties['ro.product.model'] -cne 'A8110') {
        throw 'Selected USB device is not the previously inventoried PICO 4 Enterprise A8110.'
    }
    $report.status = if ($IncludeProbePackageStatus) { 'READ_ONLY_PICO_INFO_AND_PROBE_PACKAGE_STATUS_COMPLETE' } else { 'READ_ONLY_PICO_INFO_COMPLETE' }
}
catch {
    $report.status = 'READ_ONLY_QUERY_FAILED'
    $report.errors = @($_.Exception.ToString())
}
finally {
    $report.deviceProperties = $properties
    $report.commands = @($commands)
    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    try { Assert-ServerIdentity; $report.serverStillSame = $true } catch { $report.serverStillSame = $false }
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
}

Write-Output ('Existing ADB PICO query: ' + $report.status)
Write-Output ('Evidence: ' + $reportPath)
Write-Output ('Existing server left running: ' + $report.serverStillSame)
if ($report.errors.Count -gt 0) { Write-Output ($report.errors -join '; ') }
