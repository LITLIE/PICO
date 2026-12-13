[CmdletBinding()]
param(
    [string]$OutputReportPath = 'D:\VR_PICO\Documents\TestEvidence\ExistingAdbInfoProtocolTests.json'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$reportPath = [IO.Path]::GetFullPath($OutputReportPath)
$rootPrefix = $workspaceRoot + '\'
if ($reportPath -ne $workspaceRoot -and -not $reportPath.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing a report path outside the workspace: $reportPath"
}
$reportDirectory = Split-Path -Parent $reportPath
[IO.Directory]::CreateDirectory($reportDirectory) | Out-Null

$productionPath = Join-Path $workspaceRoot 'Tools\Get-PicoExistingAdbInfo.ps1'
$tokens = $null
$parseErrors = $null
$productionAst = [Management.Automation.Language.Parser]::ParseFile($productionPath, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count -gt 0) { throw ($parseErrors | ForEach-Object Message) -join [Environment]::NewLine }

$requiredFunctions = @(
    'Read-ExactBytes',
    'Send-AdbRequest',
    'Read-AdbStatus',
    'Read-LengthPayload',
    'New-VerifiedAdbConnection',
    'Invoke-HostDevicesList',
    'Invoke-HostUsbSerial',
    'Get-DeviceRows',
    'Assert-SelectedUsbTarget'
)
foreach ($functionName in $requiredFunctions) {
    $functionAst = $productionAst.Find({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $functionName
    }, $true)
    if ($null -eq $functionAst) { throw "Production function not found: $functionName" }
    . ([scriptblock]::Create($functionAst.Extent.Text))
}

$serverAddress = '127.0.0.1'
$serverPid = $null
$deviceShellTimeoutMs = 3000
$expectedAdbSha256 = 'mock'
$commands = [Collections.Generic.List[object]]::new()
$report = [ordered]@{
    status = 'NOT_EXECUTED'
    productionScriptSha256 = (Get-FileHash -LiteralPath $productionPath -Algorithm SHA256).Hash
    parserErrors = $parseErrors.Count
    cases = @()
}

function Get-VerifiedServerProcess {
    return [pscustomobject]@{ pid = 424242; executablePath = 'mock'; sha256 = 'mock'; commandLine = 'mock' }
}

function Start-MockAdbServer {
    param([Parameter(Mandatory = $true)][object[]]$Responses)

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = ([Net.IPEndPoint]$listener.LocalEndpoint).Port
    $state = [hashtable]::Synchronized(@{ Error = $null; Requests = [Collections.Generic.List[string]]::new() })
    $runspace = [Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace()
    $runspace.Open()
    $serverPowerShell = [PowerShell]::Create()
    $serverPowerShell.Runspace = $runspace
    $serverScript = {
        param($MockListener, $MockResponses, $MockState)
        try {
            for ($index = 0; $index -lt $MockResponses.Count; $index++) {
                $client = $MockListener.AcceptTcpClient()
                try {
                    $stream = $client.GetStream()
                    $stream.ReadTimeout = 3000
                    $stream.WriteTimeout = 3000
                    $prefix = [byte[]]::new(4)
                    $offset = 0
                    while ($offset -lt 4) {
                        $read = $stream.Read($prefix, $offset, 4 - $offset)
                        if ($read -le 0) { throw 'Mock server received an incomplete request header.' }
                        $offset += $read
                    }
                    $length = 0
                    $lengthText = [Text.Encoding]::ASCII.GetString($prefix)
                    if (-not [int]::TryParse($lengthText, [Globalization.NumberStyles]::HexNumber, [Globalization.CultureInfo]::InvariantCulture, [ref]$length) -or $length -lt 0 -or $length -gt 65536) {
                        throw "Mock server received invalid request length: $lengthText"
                    }
                    $payload = [byte[]]::new($length)
                    $offset = 0
                    while ($offset -lt $length) {
                        $read = $stream.Read($payload, $offset, $length - $offset)
                        if ($read -le 0) { throw 'Mock server received an incomplete request payload.' }
                        $offset += $read
                    }
                    $request = [Text.Encoding]::UTF8.GetString($payload)
                    $MockState.Requests.Add($request)
                    $response = $MockResponses[$index]
                    if ($request -cne $response.request) {
                        throw "Unexpected mock request '$request'; expected '$($response.request)'."
                    }
                    if ($response.kind -eq 'fail') {
                        $messageBytes = [Text.Encoding]::UTF8.GetBytes([string]$response.message)
                        $status = [Text.Encoding]::ASCII.GetBytes('FAIL')
                        $messageLength = [Text.Encoding]::ASCII.GetBytes($messageBytes.Length.ToString('X4'))
                        $stream.Write($status, 0, $status.Length)
                        $stream.Write($messageLength, 0, $messageLength.Length)
                        $stream.Write($messageBytes, 0, $messageBytes.Length)
                    }
                    else {
                        $responseBytes = [Text.Encoding]::UTF8.GetBytes([string]$response.payload)
                        $status = [Text.Encoding]::ASCII.GetBytes('OKAY')
                        $responseLength = [Text.Encoding]::ASCII.GetBytes($responseBytes.Length.ToString('X4'))
                        $stream.Write($status, 0, $status.Length)
                        $stream.Write($responseLength, 0, $responseLength.Length)
                        if ($responseBytes.Length -gt 0) { $stream.Write($responseBytes, 0, $responseBytes.Length) }
                    }
                    $stream.Flush()
                }
                finally {
                    $client.Dispose()
                }
            }
        }
        catch {
            $MockState.Error = $_.Exception.Message
        }
        finally {
            $MockListener.Stop()
        }
    }
    [void]$serverPowerShell.AddScript($serverScript.ToString()).AddArgument($listener).AddArgument($Responses).AddArgument($state)
    $async = $serverPowerShell.BeginInvoke()
    return [pscustomobject]@{
        Listener = $listener
        Port = $port
        Runspace = $runspace
        PowerShell = $serverPowerShell
        Async = $async
        State = $state
    }
}

function Stop-MockAdbServer {
    param([Parameter(Mandatory = $true)]$Server)
    if (-not $Server.Async.IsCompleted) {
        $Server.Listener.Stop()
        if (-not $Server.Async.AsyncWaitHandle.WaitOne(3000)) { throw 'Mock ADB listener did not stop after its expected requests.' }
    }
    try { [void]$Server.PowerShell.EndInvoke($Server.Async) } finally {
        $Server.PowerShell.Dispose()
        $Server.Runspace.Dispose()
    }
    if ($null -ne $Server.State.Error) { throw $Server.State.Error }
}

function Add-CaseResult {
    param([string]$Name, [bool]$Passed, [string]$Detail)
    $script:report.cases += [ordered]@{ name = $Name; passed = $Passed; detail = $Detail }
    if (-not $Passed) { throw "Protocol case failed: $Name — $Detail" }
}

function Invoke-ProductionCase {
    param(
        [string]$Name,
        [object[]]$Responses,
        [scriptblock]$Action,
        [string]$ExpectedExceptionPattern
    )
    $script:serverPid = $null
    $script:commands = [Collections.Generic.List[object]]::new()
    $script:report.deviceEnumeration = @()
    $script:report.unselectedTransportRows = @()
    $script:report.selectedUsbSerial = $null
    $mock = Start-MockAdbServer -Responses $Responses
    $script:serverPort = $mock.Port
    $passed = $false
    $detail = ''
    try {
        try {
            $result = & $Action
            if (-not [string]::IsNullOrEmpty($ExpectedExceptionPattern)) { throw 'Expected the production function to reject the mock response.' }
            $passed = $true
            $detail = if ($null -eq $result) { 'completed' } else { [string]$result }
        }
        catch {
            if ([string]::IsNullOrEmpty($ExpectedExceptionPattern) -or $_.Exception.Message -notmatch $ExpectedExceptionPattern) { throw }
            $passed = $true
            $detail = $_.Exception.Message
        }
    }
    finally {
        Stop-MockAdbServer -Server $mock
    }
    Add-CaseResult -Name $Name -Passed $passed -Detail $detail
}

try {
    Invoke-ProductionCase -Name 'USB serial success uses OKAY length payload' -Responses @(
        [pscustomobject]@{ request = 'host-usb:get-serialno'; kind = 'okay'; payload = 'USB-SERIAL-1' }
    ) -Action { Invoke-HostUsbSerial }

    Invoke-ProductionCase -Name 'USB serial FAIL frame is rejected' -Responses @(
        [pscustomobject]@{ request = 'host-usb:get-serialno'; kind = 'fail'; message = 'no devices found' }
    ) -Action { Invoke-HostUsbSerial } -ExpectedExceptionPattern 'no devices found'

    Invoke-ProductionCase -Name 'USB selector mismatch stops before device listing' -Responses @(
        [pscustomobject]@{ request = 'host-usb:get-serialno'; kind = 'okay'; payload = 'USB-SERIAL-A' }
    ) -Action {
        Assert-SelectedUsbTarget -ExpectedSerial 'USB-SERIAL-B'
    } -ExpectedExceptionPattern 'no longer points to the expected serial'

    Invoke-ProductionCase -Name 'USB selector chooses PICO row among emulator transports' -Responses @(
        [pscustomobject]@{ request = 'host-usb:get-serialno'; kind = 'okay'; payload = 'USB-SERIAL-PICO' },
        [pscustomobject]@{ request = 'host:devices-l'; kind = 'okay'; payload = "emulator-5556`tdevice product:dm1q model:SM_S9110`nUSB-SERIAL-PICO`tdevice usb:1-2 product:a8110 model:A8110`n" }
    ) -Action {
        Assert-SelectedUsbTarget -ExpectedSerial 'USB-SERIAL-PICO'
        $selected = @($script:report.deviceEnumeration | Where-Object selectedUsbTarget)
        $unselected = @($script:report.unselectedTransportRows)
        if ($selected.Count -ne 1 -or $selected[0].serial -cne 'USB-SERIAL-PICO' -or $unselected.Count -ne 1 -or $unselected[0].serial -cne 'emulator-5556') {
            throw 'USB selection report did not preserve selected and unselected transport rows.'
        }
        'selected=' + $selected[0].serial + ';unselected=' + $unselected[0].serial
    }

    Invoke-ProductionCase -Name 'USB-selected target must be online in ADB list' -Responses @(
        [pscustomobject]@{ request = 'host-usb:get-serialno'; kind = 'okay'; payload = 'USB-SERIAL-PICO' },
        [pscustomobject]@{ request = 'host:devices-l'; kind = 'okay'; payload = "USB-SERIAL-PICO`toffline usb:1-2 product:a8110 model:A8110`n" }
    ) -Action {
        Assert-SelectedUsbTarget -ExpectedSerial 'USB-SERIAL-PICO'
    } -ExpectedExceptionPattern 'state=device'

    $script:report.status = 'PASSED'
}
catch {
    $script:report.status = 'FAILED'
    $script:report.error = $_.Exception.ToString()
    throw
}
finally {
    $script:report.capturedUtc = [DateTime]::UtcNow.ToString('o')
    [IO.File]::WriteAllText($reportPath, ($script:report | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
}

Write-Output ('Existing ADB protocol mock tests: ' + $script:report.status)
Write-Output ('Cases passed: ' + @($script:report.cases | Where-Object passed).Count)
Write-Output ('Evidence: ' + $reportPath)
