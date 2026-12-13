[CmdletBinding()]
param(
    [ValidateRange(1, 90)][int]$SuiteTimeoutSeconds = 90
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspace.TrimEnd('\') + '\'
$checkpoint = [IO.Path]::GetFullPath((Join-Path $workspace 'Releases\Checkpoints\Windows-NONFINAL-20261210T032433124Z'))
$playerRoot = Join-Path $checkpoint 'Windows'
$executable = Join-Path $playerRoot 'Jiangnan.exe'
$assembly = Join-Path $playerRoot 'Jiangnan_Data\Managed\Assembly-CSharp.dll'
$buildInfoPath = Join-Path $checkpoint 'BUILD_INFO.json'
$manifestPath = Join-Path $checkpoint 'Evidence\InputBuildManifest.json'
$packageExtractionPath = Join-Path $checkpoint 'Evidence\PackageExtraction.json'
$templateReferenceReportPath = Join-Path $checkpoint 'Evidence\RuntimeReports\sync-host-host-20261210T032451196Z.json'
$zipPath = Join-Path $checkpoint 'Jiangnan-Windows-NONFINAL.zip'
$sourceAdapterPath = Join-Path $workspace 'Project\Assets\_Project\Runtime\Networking\GrayboxRoomAdapter.cs'
$sourceCatalogPath = Join-Path $workspace 'Project\Assets\_Project\Runtime\Domain\EditorAssetLibrary.cs'
$port = 47887
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$logRoot = Join-Path $workspace 'Logs\CheckpointHandshakeRejection'
$reportRoot = Join-Path $workspace 'Documents\TestEvidence\CheckpointHandshakeRejection'
$temporaryRoot = Join-Path $workspace ('.agent_tmp\checkpoint-handshake-rejection\' + $runId)
$tempDirectory = Join-Path $temporaryRoot 'temp'
$hostLog = Join-Path $logRoot ('Host-' + $runId + '.log')
$clientLog = Join-Path $logRoot ('Client-' + $runId + '.log')
$reportPath = Join-Path $reportRoot ('Run-' + $runId + '.json')
$hostProcess = $null
$clientProcess = $null
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$baselinePlayerIds = @()
$baselineListeners = @()
$report = [ordered]@{
    runId = $runId
    status = 'FAILED'
    kind = 'Actual Windows checkpoint Player raw TCP handshake rejection plus existing loopback suite; not PICO UI, Wi-Fi LAN, XR input, or performance evidence'
    boundary = 'The raw probes use loopback TCP against the actual Windows Player. The subsequent two-Player suite is the existing scripted Windows smoke path. Neither is a physical PICO 4 test.'
    checkpoint = 'Releases/Checkpoints/Windows-NONFINAL-20261210T032433124Z'
    port = $port
    buildGuid = $null
    executableSha256 = $null
    managedAssemblySha256 = $null
    packageZipSha256 = $null
    buildInfoSha256 = $null
    sourceIdentity = $null
    hostPid = $null
    clientPid = $null
    hostLog = $null
    clientLog = $null
    handshakeProbeElapsedMilliseconds = $null
    handshakeProbes = @()
    hostReport = $null
    clientReport = $null
    reportFiles = @()
    finalSnapshotSha256 = $null
    userWorkSlotBefore = @()
    userWorkSlotAfter = @()
    userWorkSlotUnchanged = $false
    ownedProcessCleanup = $null
    ownedListenerCleanup = $null
    temporaryDirectory = [IO.Path]::GetRelativePath($workspace, $temporaryRoot).Replace('\', '/')
    temporaryState = $null
    cleanupVerified = $false
    startedUtc = [DateTime]::UtcNow.ToString('o')
    finishedUtc = $null
    error = $null
}

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($workspacePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside D:\VR_PICO: $resolved"
    }
    $ancestor = $resolved
    while ($ancestor) {
        if (Test-Path -LiteralPath $ancestor) {
            $item = Get-Item -LiteralPath $ancestor -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing a reparse point: $ancestor"
            }
        }
        if ($ancestor -eq $workspace) { break }
        $ancestor = [IO.Path]::GetDirectoryName($ancestor)
    }
    return $resolved
}

function Assert-NoReparseTree {
    param([Parameter(Mandatory = $true)][string]$Root)
    Assert-WorkspacePath $Root | Out-Null
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) { throw "Directory is missing: $Root" }
    foreach ($entry in Get-ChildItem -LiteralPath $Root -Force -Recurse) {
        if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Refusing linked content: $($entry.FullName)"
        }
    }
}

function Get-Sha256 {
    param([Parameter(Mandatory = $true)][string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant()
}

function Read-JsonFile {
    param([Parameter(Mandatory = $true)][string]$Path)
    return Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
}

function Get-WorkInventory {
    $root = Join-Path $workspace 'UserData\Works'
    Assert-WorkspacePath $root | Out-Null
    if (-not (Test-Path -LiteralPath $root -PathType Container)) { return @() }
    Assert-NoReparseTree $root
    $items = @()
    foreach ($file in Get-ChildItem -LiteralPath $root -File -Recurse -Force | Sort-Object FullName) {
        $items += [ordered]@{
            path = [IO.Path]::GetRelativePath($workspace, $file.FullName).Replace('\', '/')
            bytes = $file.Length
            sha256 = Get-Sha256 $file.FullName
        }
    }
    return $items
}

function New-HelloJson {
    param(
        [int]$ProtocolVersion,
        [string]$ApplicationVersion,
        [string]$CatalogVersion,
        [string]$SessionId,
        [string]$TemplateId,
        [int]$TemplateVersion
    )
    $value = [ordered]@{
        protocolVersion = $ProtocolVersion
        kind = 1
        applicationVersion = $ApplicationVersion
        catalogVersion = $CatalogVersion
        sessionId = $SessionId
        documentEpoch = $null
        clientId = 'raw-handshake-probe'
        templateId = $TemplateId
        templateVersion = $TemplateVersion
    }
    return ($value | ConvertTo-Json -Compress -Depth 8)
}

function Write-Frame {
    param([Parameter(Mandatory = $true)][Net.Sockets.NetworkStream]$Stream, [Parameter(Mandatory = $true)][string]$Message)
    $body = [Text.UTF8Encoding]::new($false, $true).GetBytes($Message)
    if ($body.Length -lt 1 -or $body.Length -gt 1048576) { throw 'Handshake frame body is outside the protocol limit.' }
    $header = [byte[]]@(
        [byte](($body.Length -shr 24) -band 255),
        [byte](($body.Length -shr 16) -band 255),
        [byte](($body.Length -shr 8) -band 255),
        [byte]($body.Length -band 255)
    )
    $Stream.Write($header, 0, 4)
    $Stream.Write($body, 0, $body.Length)
    $Stream.Flush()
}

function Read-Exact {
    param([Parameter(Mandatory = $true)][Net.Sockets.NetworkStream]$Stream, [Parameter(Mandatory = $true)][byte[]]$Buffer, [int]$Offset, [int]$Count)
    $remaining = $Count
    $destination = $Offset
    while ($remaining -gt 0) {
        $received = $Stream.Read($Buffer, $destination, $remaining)
        if ($received -le 0) { throw 'The host closed the connection before a complete response frame was read.' }
        $remaining -= $received
        $destination += $received
    }
}

function Read-Frame {
    param([Parameter(Mandatory = $true)][Net.Sockets.NetworkStream]$Stream)
    $header = [byte[]]::new(4)
    Read-Exact $Stream $header 0 4
    $bodyLength = ([uint32]$header[0] -shl 24) -bor ([uint32]$header[1] -shl 16) -bor ([uint32]$header[2] -shl 8) -bor [uint32]$header[3]
    if ($bodyLength -lt 1 -or $bodyLength -gt 1048576) { throw "Invalid response frame length: $bodyLength" }
    $body = [byte[]]::new([int]$bodyLength)
    Read-Exact $Stream $body 0 $body.Length
    return [Text.UTF8Encoding]::new($false, $true).GetString($body)
}

function Wait-StreamClosed {
    param([Parameter(Mandatory = $true)][Net.Sockets.NetworkStream]$Stream)
    $single = [byte[]]::new(1)
    $extra = 0
    while ($true) {
        $count = $Stream.Read($single, 0, 1)
        if ($count -eq 0) { return [ordered]@{ closed = $true; extraBytes = $extra } }
        $extra += $count
        if ($extra -gt 0) { throw 'The host sent data after the handshake error frame.' }
    }
}

function Invoke-RawHandshakeProbe {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [Parameter(Mandatory = $true)][string]$SentJson,
        [Parameter(Mandatory = $true)][string]$ExpectedReasonPart,
        [Parameter(Mandatory = $true)][System.Diagnostics.Stopwatch]$SuiteClock
    )
    if ($SuiteClock.Elapsed.TotalSeconds -ge 15) { throw 'Handshake rejection probes exceeded their 15-second bound.' }
    $started = $SuiteClock.Elapsed.TotalMilliseconds
    $tcp = [Net.Sockets.TcpClient]::new()
    $tcp.ReceiveTimeout = 2000
    $tcp.SendTimeout = 2000
    try {
        $tcp.Connect('127.0.0.1', $port)
        $stream = $tcp.GetStream()
        $stream.ReadTimeout = 2000
        $stream.WriteTimeout = 2000
        Write-Frame $stream $SentJson
        $receivedJson = Read-Frame $stream
        $received = $receivedJson | ConvertFrom-Json
        if ([int]$received.kind -ne 3 -or [bool]$received.accepted -ne $false) {
            throw "Probe '$Label' did not receive an Error(kind=3, accepted=false) response."
        }
        if ([string]::IsNullOrWhiteSpace([string]$received.reason) -or -not ([string]$received.reason).Contains($ExpectedReasonPart, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Probe '$Label' returned an unclear reason: $($received.reason)"
        }
        $closed = Wait-StreamClosed $stream
        if (-not $closed.closed) { throw "Probe '$Label' did not observe host closure." }
        Start-Sleep -Milliseconds 100
        return [ordered]@{
            label = $Label
            expectedReasonPart = $ExpectedReasonPart
            sentJson = $SentJson
            sent = $SentJson | ConvertFrom-Json
            receivedJson = $receivedJson
            received = $received
            responseIdentity = [ordered]@{
                kind = [int]$received.kind
                accepted = [bool]$received.accepted
                reason = [string]$received.reason
                clientId = $received.clientId
                sourceClientId = $received.sourceClientId
                sessionId = $received.sessionId
                documentEpoch = $received.documentEpoch
                applicationVersion = $received.applicationVersion
                catalogVersion = $received.catalogVersion
                templateId = $received.templateId
                templateVersion = $received.templateVersion
            }
            hostClosed = $true
            elapsedMilliseconds = [Math]::Round($SuiteClock.Elapsed.TotalMilliseconds - $started, 3)
        }
    }
    finally {
        if ($null -ne $stream) { $stream.Dispose() }
        $tcp.Dispose()
    }
}

function Read-PlayerReport {
    param([Parameter(Mandatory = $true)][string]$LogPath, [Parameter(Mandatory = $true)][DateTime]$MinimumUtc)
    $text = Get-Content -LiteralPath $LogPath -Raw -Encoding UTF8
    $matches = [Regex]::Matches($text, 'JIANGNAN_ROOM_SMOKE\s+(?<status>PASSED|FAILED)\s+(?<path>[^\r\n]+)')
    if ($matches.Count -eq 0) { throw "No JIANGNAN_ROOM_SMOKE marker found in $LogPath" }
    $marker = $matches[$matches.Count - 1]
    $markerStatus = $marker.Groups['status'].Value
    $pathText = $marker.Groups['path'].Value.Trim()
    $resolved = [IO.Path]::GetFullPath($pathText)
    Assert-WorkspacePath $resolved | Out-Null
    $item = Get-Item -LiteralPath $resolved -ErrorAction Stop
    if ($item.LastWriteTimeUtc -lt $MinimumUtc.AddSeconds(-1)) { throw "Player marker points to stale report: $resolved" }
    $playerReport = Read-JsonFile $resolved
    $playerStartedUtc = $playerReport.startedUtc
    if ($playerReport.status -ne $markerStatus) {
        throw "Player marker/report status differs: $resolved"
    }
    return [ordered]@{ path = [IO.Path]::GetRelativePath($workspace, $resolved).Replace('\', '/'); report = $playerReport; markerStatus = $markerStatus; sha256 = Get-Sha256 $resolved }
}

function Get-SnapshotHash {
    param([Parameter(Mandatory = $true)]$Snapshot)
    $json = $Snapshot | ConvertTo-Json -Compress -Depth 40
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.UTF8Encoding]::new($false).GetBytes($json)
        $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '')
    }
    finally { $sha.Dispose() }
    return [ordered]@{ sha256 = $hash; json = $json }
}

function Get-ListenerRows {
    return @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -eq $port | ForEach-Object { [ordered]@{ address = $_.Address.ToString(); port = $_.Port } })
}

function Get-RunTemporaryState {
    $resolvedRoot = Assert-WorkspacePath $temporaryRoot
    $expectedRoot = [IO.Path]::GetFullPath((Join-Path $workspace ('.agent_tmp\checkpoint-handshake-rejection\' + $runId)))
    $parentPrefix = [IO.Path]::GetFullPath((Join-Path $workspace '.agent_tmp\checkpoint-handshake-rejection')).TrimEnd('\') + '\'
    if ($resolvedRoot -ne $expectedRoot -or -not $resolvedRoot.StartsWith($parentPrefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Refusing to inventory a non-run-specific temporary path: $resolvedRoot" }
    $exists = Test-Path -LiteralPath $resolvedRoot
    $entries = @()
    if ($exists) {
        if (-not (Test-Path -LiteralPath $resolvedRoot -PathType Container)) { throw "Run-specific temporary path is not a directory: $resolvedRoot" }
        foreach ($entry in Get-ChildItem -LiteralPath $resolvedRoot -Force -Recurse | Sort-Object FullName) {
            $reparse = (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)
            $entries += [ordered]@{ path = [IO.Path]::GetRelativePath($resolvedRoot, $entry.FullName).Replace('\', '/'); directory = $entry.PSIsContainer; reparsePoint = $reparse; bytes = if ($entry.PSIsContainer -or $reparse) { $null } else { $entry.Length }; sha256 = if ($entry.PSIsContainer -or $reparse) { $null } else { Get-Sha256 $entry.FullName } }
        }
    }
    return [ordered]@{ path = [IO.Path]::GetRelativePath($workspace, $resolvedRoot).Replace('\', '/'); exists = $exists; retained = $exists; entries = @($entries); disposition = 'Retained for manual workspace review; this script does not remove temporary files.' }
}

function Stop-OwnedPlayer {
    param([Parameter(Mandatory = $true)]$Process)
    if ($null -eq $Process) { return $false }
    try { $Process.Refresh() } catch { return $false }
    if ($Process.HasExited) { return $false }
    $path = $null
    try { $path = $Process.MainModule.FileName } catch { }
    if ($path -ne $executable) { throw "Refusing to stop a process not owned by this run: PID $($Process.Id) path $path" }
    Stop-Process -Id $Process.Id -ErrorAction Stop
    try { $Process.WaitForExit(5000) | Out-Null } catch { }
    return $true
}

foreach ($path in @($checkpoint, $playerRoot, $executable, $assembly, $buildInfoPath, $manifestPath, $packageExtractionPath, $zipPath,
        $templateReferenceReportPath, $sourceAdapterPath, $sourceCatalogPath, $logRoot, $reportRoot, $temporaryRoot, $tempDirectory, $hostLog, $clientLog, $reportPath)) {
    Assert-WorkspacePath $path | Out-Null
}
Assert-NoReparseTree $checkpoint
foreach ($directory in @($logRoot, $reportRoot, $temporaryRoot, $tempDirectory)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }

try {
    if (-not (Test-Path -LiteralPath $buildInfoPath -PathType Leaf) -or -not (Test-Path -LiteralPath $manifestPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $packageExtractionPath -PathType Leaf) -or -not (Test-Path -LiteralPath $zipPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $executable -PathType Leaf) -or -not (Test-Path -LiteralPath $assembly -PathType Leaf)) {
        throw 'The fixed Windows checkpoint is incomplete.'
    }
    $buildInfoHash = Get-Sha256 $buildInfoPath
    if ($buildInfoHash -ne '9577F6D53F7BC2B5A7CB2EA532076D884506EC72D3DA527AF8D0C25EC58AD3C3') { throw "Unexpected BUILD_INFO SHA-256: $buildInfoHash" }
    $buildInfo = Read-JsonFile $buildInfoPath
    if ($buildInfo.buildGuid -ne 'fc72e2e0fb5a4cf1a26dfeabf8cd54e8') { throw 'The checkpoint build GUID is not the selected build.' }
    $zipHash = Get-Sha256 $zipPath
    if ($zipHash -ne 'E3479AD70AD93AC7CB6C0E1E4F192BD984E4258187413A7D575509B224556978') { throw "Unexpected Windows ZIP SHA-256: $zipHash" }
    $manifest = Read-JsonFile $manifestPath
    if ($buildInfo.inputBuildManifestSha256 -ne (Get-Sha256 $manifestPath)) { throw 'Input manifest SHA-256 is not bound by BUILD_INFO.' }
    $packageExtraction = Read-JsonFile $packageExtractionPath
    if ($packageExtraction.status -ne 'ZIP_AND_FRESH_EXTRACTION_HASHES_PASSED' -or $packageExtraction.zipSha256 -ne $zipHash) {
        throw 'Package extraction evidence is not bound to the selected Windows ZIP.'
    }
    $manifestExe = [string]$manifest.executableSha256
    $manifestAssembly = [string](($manifest.files | Where-Object { $_.path -eq 'Jiangnan_Data/Managed/Assembly-CSharp.dll' }).sha256)
    $packageExe = [string](($packageExtraction.allFiles | Where-Object { $_.path -eq 'Jiangnan.exe' }).sha256)
    $packageAssembly = [string](($packageExtraction.allFiles | Where-Object { $_.path -eq 'Jiangnan_Data/Managed/Assembly-CSharp.dll' }).sha256)
    $exeHash = Get-Sha256 $executable
    $assemblyHash = Get-Sha256 $assembly
    if ($exeHash -ne $buildInfo.executableSha256 -or $exeHash -ne $manifestExe -or $exeHash -ne $packageExe -or
        $assemblyHash -ne $buildInfo.managedAssemblySha256 -or $assemblyHash -ne $manifestAssembly -or $assemblyHash -ne $packageAssembly) {
        throw 'The Player executable or managed assembly is not bound to BUILD_INFO and InputBuildManifest.'
    }
    $sourceAdapter = Get-Content -LiteralPath $sourceAdapterPath -Raw -Encoding UTF8
    $sourceCatalog = Get-Content -LiteralPath $sourceCatalogPath -Raw -Encoding UTF8
    $applicationMatch = [Regex]::Match($sourceAdapter, 'ApplicationVersion\s*=\s*"(?<value>[^"]+)"')
    $catalogMatch = [Regex]::Match($sourceCatalog, 'Version\s*=\s*"(?<value>[^"]+)"')
    if (-not $applicationMatch.Success -or -not $catalogMatch.Success) { throw 'Could not read the built protocol/catalog identities from source.' }
    $templateReferenceReport = Read-JsonFile $templateReferenceReportPath
    if ($templateReferenceReport.status -ne 'PASSED' -or $templateReferenceReport.role -ne 'host' -or
        $templateReferenceReport.buildGuid -ne $buildInfo.buildGuid -or $templateReferenceReport.finalState.revision -ne 40 -or
        [string]::IsNullOrWhiteSpace([string]$templateReferenceReport.finalState.templateId) -or $templateReferenceReport.finalState.templateVersion -lt 1) {
        throw 'The template reference report is not a successful report for this exact checkpoint Player.'
    }
    $templateId = [string]$templateReferenceReport.finalState.templateId
    $templateVersion = [int]$templateReferenceReport.finalState.templateVersion
    $applicationVersion = $applicationMatch.Groups['value'].Value
    $catalogVersion = $catalogMatch.Groups['value'].Value
    $report.buildGuid = $buildInfo.buildGuid
    $report.executableSha256 = $exeHash
    $report.managedAssemblySha256 = $assemblyHash
    $report.packageZipSha256 = $zipHash
    $report.buildInfoSha256 = $buildInfoHash
    $report.sourceIdentity = [ordered]@{ applicationVersion = $applicationVersion; catalogVersion = $catalogVersion; templateId = $templateId; templateVersion = $templateVersion; templateReferenceReport = [IO.Path]::GetRelativePath($workspace, $templateReferenceReportPath).Replace('\', '/'); applicationCatalogSourceFiles = (@($sourceAdapterPath, $sourceCatalogPath) | ForEach-Object { [IO.Path]::GetRelativePath($workspace, $_).Replace('\', '/') }) }
    $report.userWorkSlotBefore = @(Get-WorkInventory)
    $baselinePlayerIds = @(Get-CimInstance Win32_Process -Filter "Name = 'Jiangnan.exe'" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty ProcessId)
    $baselineListeners = @(Get-ListenerRows)
    if (@($baselineListeners).Count -gt 0) { throw "Port $port is already occupied; refusing to interrupt another listener." }
    $oldTemp = $env:TEMP; $oldTmp = $env:TMP
    $env:TEMP = $tempDirectory; $env:TMP = $tempDirectory
    $common = @('-logFile', $hostLog, '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '800', '-force-d3d11')
    $hostStartUtc = [DateTime]::UtcNow
    $hostProcess = Start-Process -FilePath $executable -ArgumentList ($common + @('--room-smoke', 'host', '--room-port', [string]$port)) -WorkingDirectory $playerRoot -WindowStyle Hidden -PassThru
    $report.hostPid = $hostProcess.Id; $report.hostLog = [IO.Path]::GetRelativePath($workspace, $hostLog).Replace('\', '/')
    $readyDeadline = [DateTime]::UtcNow.AddSeconds(30)
    while ([DateTime]::UtcNow -lt $readyDeadline) {
        $hostProcess.Refresh()
        if ($hostProcess.HasExited) { throw "Host Player exited before readiness with code $($hostProcess.ExitCode)." }
        if ((Test-Path -LiteralPath $hostLog -PathType Leaf) -and (Select-String -LiteralPath $hostLog -Pattern ('JIANGNAN_ROOM_HOST_READY\s+' + $port) -Quiet)) { break }
        Start-Sleep -Milliseconds 100
    }
    if (-not (Test-Path -LiteralPath $hostLog -PathType Leaf) -or -not (Select-String -LiteralPath $hostLog -Pattern ('JIANGNAN_ROOM_HOST_READY\s+' + $port) -Quiet)) { throw 'Host Player did not report the expected listener.' }
    $suiteClock = [Diagnostics.Stopwatch]::StartNew()
    $baseHello = @{ app = $applicationVersion; catalog = $catalogVersion; session = $null; template = $templateId; version = $templateVersion }
    $specs = @(
        [ordered]@{ label = 'protocol-version'; protocol = 2; app = $baseHello.app; catalog = $baseHello.catalog; session = $null; template = $baseHello.template; version = $baseHello.version; reason = 'Protocol version 1' },
        [ordered]@{ label = 'application-version'; protocol = 1; app = $baseHello.app + '-wrong'; catalog = $baseHello.catalog; session = $null; template = $baseHello.template; version = $baseHello.version; reason = 'application version' },
        [ordered]@{ label = 'catalog-version'; protocol = 1; app = $baseHello.app; catalog = $baseHello.catalog + '-wrong'; session = $null; template = $baseHello.template; version = $baseHello.version; reason = 'asset catalog version' },
        [ordered]@{ label = 'template-id'; protocol = 1; app = $baseHello.app; catalog = $baseHello.catalog; session = $null; template = $baseHello.template + '.wrong'; version = $baseHello.version; reason = 'room template' },
        [ordered]@{ label = 'template-version'; protocol = 1; app = $baseHello.app; catalog = $baseHello.catalog; session = $null; template = $baseHello.template; version = $baseHello.version + 1; reason = 'room template' },
        [ordered]@{ label = 'session-id'; protocol = 1; app = $baseHello.app; catalog = $baseHello.catalog; session = '00000000000000000000000000000000'; template = $baseHello.template; version = $baseHello.version; reason = 'room session changed' }
    )
    foreach ($spec in $specs) {
        $sent = New-HelloJson $spec.protocol $spec.app $spec.catalog $spec.session $spec.template $spec.version
        $result = Invoke-RawHandshakeProbe -Label $spec.label -SentJson $sent -ExpectedReasonPart $spec.reason -SuiteClock $suiteClock
        $report.handshakeProbes += $result
        $hostProcess.Refresh()
        if ($hostProcess.HasExited) { throw "Host Player exited after raw probe '$($spec.label)'." }
    }
    $report.handshakeProbeElapsedMilliseconds = [Math]::Round($suiteClock.Elapsed.TotalMilliseconds, 3)
    if ($suiteClock.Elapsed.TotalSeconds -ge 15) { throw 'Handshake probe phase exceeded 15 seconds.' }
    $clientStartUtc = [DateTime]::UtcNow
    $clientProcess = Start-Process -FilePath $executable -ArgumentList (@('-logFile', $clientLog, '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '800', '-force-d3d11', '--room-smoke', 'client', '--room-port', [string]$port)) -WorkingDirectory $playerRoot -WindowStyle Hidden -PassThru
    $report.clientPid = $clientProcess.Id; $report.clientLog = [IO.Path]::GetRelativePath($workspace, $clientLog).Replace('\', '/')
    $suiteDeadline = [DateTime]::UtcNow.AddSeconds($SuiteTimeoutSeconds)
    while ([DateTime]::UtcNow -lt $suiteDeadline) {
        $hostProcess.Refresh(); $clientProcess.Refresh()
        if ($hostProcess.HasExited -and $clientProcess.HasExited) { break }
        Start-Sleep -Milliseconds 200
    }
    $hostProcess.Refresh(); $clientProcess.Refresh()
    if (-not $hostProcess.HasExited -or -not $clientProcess.HasExited) { throw "The two-Player suite exceeded $SuiteTimeoutSeconds seconds." }
    if ($hostProcess.ExitCode -ne 0 -or $clientProcess.ExitCode -ne 0) { throw "Two-Player suite exited with host=$($hostProcess.ExitCode), client=$($clientProcess.ExitCode)." }
    $hostResult = Read-PlayerReport $hostLog $hostStartUtc
    $clientResult = Read-PlayerReport $clientLog $clientStartUtc
    $report.hostReport = $hostResult.report
    $report.clientReport = $clientResult.report
    $report.reportFiles = @([ordered]@{ path = $hostResult.path; sha256 = $hostResult.sha256 }, [ordered]@{ path = $clientResult.path; sha256 = $clientResult.sha256 })
    if ($hostResult.report.status -ne 'PASSED' -or $clientResult.report.status -ne 'PASSED' -or
        $hostResult.report.buildGuid -ne $buildInfo.buildGuid -or $clientResult.report.buildGuid -ne $buildInfo.buildGuid -or
        $hostResult.report.finalState.revision -ne 40 -or $clientResult.report.finalState.revision -ne 40) {
        throw 'The existing two-Player suite did not produce two matching PASSED revision-40 reports.'
    }
    $hostSnapshot = Get-SnapshotHash $hostResult.report.finalState
    $clientSnapshot = Get-SnapshotHash $clientResult.report.finalState
    if ($hostSnapshot.sha256 -ne $clientSnapshot.sha256 -or $hostResult.report.finalState.documentEpoch -ne $clientResult.report.finalState.documentEpoch) { throw 'Host and client final snapshots are not identical.' }
    $report.finalSnapshotSha256 = $hostSnapshot.sha256
    $report.status = 'PASSED_WINDOWS_RAW_HANDSHAKE_REJECTIONS_AND_LOOPBACK_RECONNECT'
}
catch {
    $report.error = $_.Exception.ToString()
    throw
}
finally {
    [Environment]::SetEnvironmentVariable('TEMP', $oldTemp, 'Process')
    [Environment]::SetEnvironmentVariable('TMP', $oldTmp, 'Process')
    $stopped = @()
    foreach ($owned in @($hostProcess, $clientProcess)) {
        if ($null -ne $owned) {
            try { if (Stop-OwnedPlayer $owned) { $stopped += $owned.Id } } catch { $report.error = ($report.error + "`nCleanup: " + $_.Exception.Message).Trim() }
        }
    }
    $spawnedPids = @($report.hostPid, $report.clientPid) | Where-Object { $null -ne $_ }
    try {
        $report.ownedProcessCleanup = [ordered]@{ spawnedPids = @($spawnedPids); stoppedPids = @($stopped); remainingNonBaseline = @(Get-CimInstance Win32_Process -Filter "Name = 'Jiangnan.exe'" -ErrorAction SilentlyContinue | Where-Object { $baselinePlayerIds -notcontains $_.ProcessId } | Select-Object ProcessId,CommandLine) }
    }
    catch {
        $report.ownedProcessCleanup = [ordered]@{ spawnedPids = @($spawnedPids); stoppedPids = @($stopped); remainingNonBaseline = $null; error = $_.Exception.Message }
        if ([string]::IsNullOrWhiteSpace([string]$report.error)) { $report.error = 'Could not verify owned Player cleanup: ' + $_.Exception.Message } else { $report.error += "`nCould not verify owned Player cleanup: " + $_.Exception.Message }
    }
    try {
        $remainingListeners = @(Get-ListenerRows)
        $report.ownedListenerCleanup = [ordered]@{ port = $port; baseline = $baselineListeners; remaining = $remainingListeners; verified = (@($remainingListeners).Count -eq 0) }
    }
    catch {
        $remainingListeners = $null
        $report.ownedListenerCleanup = [ordered]@{ port = $port; baseline = $baselineListeners; remaining = $null; verified = $false; error = $_.Exception.Message }
        if ([string]::IsNullOrWhiteSpace([string]$report.error)) { $report.error = 'Could not verify listener cleanup: ' + $_.Exception.Message } else { $report.error += "`nCould not verify listener cleanup: " + $_.Exception.Message }
    }
    try {
        $report.userWorkSlotAfter = @(Get-WorkInventory)
        $beforeJson = ConvertTo-Json -InputObject @($report.userWorkSlotBefore) -Compress -Depth 20
        $afterJson = ConvertTo-Json -InputObject @($report.userWorkSlotAfter) -Compress -Depth 20
        $report.userWorkSlotUnchanged = ($beforeJson -ceq $afterJson)
        if (-not $report.userWorkSlotUnchanged) {
            $slotError = 'The formal UserData work slot changed during the diagnostic.'
            if ([string]::IsNullOrWhiteSpace([string]$report.error)) { $report.error = $slotError } else { $report.error += "`n$slotError" }
            $report.status = 'FAILED'
        }
    }
    catch {
        $report.userWorkSlotUnchanged = $false
        $slotError = 'Could not verify the formal UserData work slot after the diagnostic: ' + $_.Exception.Message
        if ([string]::IsNullOrWhiteSpace([string]$report.error)) { $report.error = $slotError } else { $report.error += "`n$slotError" }
        $report.status = 'FAILED'
    }
    try { $report.temporaryState = Get-RunTemporaryState }
    catch {
        $report.temporaryState = [ordered]@{ path = $report.temporaryDirectory; exists = $null; retained = $null; entries = @(); error = $_.Exception.Message; disposition = 'State inventory failed; no temporary files were removed.' }
        if ([string]::IsNullOrWhiteSpace([string]$report.error)) { $report.error = 'Could not inventory retained workspace temporary data: ' + $_.Exception.Message } else { $report.error += "`nCould not inventory retained workspace temporary data: " + $_.Exception.Message }
        $report.status = 'FAILED'
    }
    $remainingPlayerProcesses = if ($null -eq $report.ownedProcessCleanup) { 1 } else { @($report.ownedProcessCleanup.remainingNonBaseline).Count }
    $listenerCleanupPassed = ($null -ne $report.ownedListenerCleanup -and $report.ownedListenerCleanup.verified)
    $report.cleanupVerified = ($remainingPlayerProcesses -eq 0 -and $listenerCleanupPassed)
    if (-not $report.cleanupVerified) {
        if ([string]::IsNullOrWhiteSpace([string]$report.error)) { $report.error = 'Owned Player or TCP listener cleanup verification failed.' } else { $report.error += "`nOwned Player or TCP listener cleanup verification failed." }
        $report.status = 'FAILED'
    }
    if ($report.status -eq 'PASSED_WINDOWS_RAW_HANDSHAKE_REJECTIONS_AND_LOOPBACK_RECONNECT' -and $report.cleanupVerified -and
        $report.userWorkSlotUnchanged -and $null -ne $report.temporaryState -and $report.temporaryState.exists) {
        $report.status = 'PASSED_WITH_WORKSPACE_TEMP_RETAINED'
    }
    $report.finishedUtc = [DateTime]::UtcNow.ToString('o')
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 50), [Text.UTF8Encoding]::new($false))
    Write-Output ($report | ConvertTo-Json -Depth 8 -Compress)
}
