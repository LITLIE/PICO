[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$FreshPlayerDirectory,
    [Parameter(Mandatory = $true)][string]$EvidenceDirectory,
    [ValidateRange(1024, 65534)][int]$SyncPort = 47881
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$prefix = $workspace.TrimEnd('\') + '\'
$playerDirectory = [IO.Path]::GetFullPath($FreshPlayerDirectory)
$evidence = [IO.Path]::GetFullPath($EvidenceDirectory)
$executable = Join-Path $playerDirectory 'Jiangnan.exe'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$logRoot = Join-Path $evidence 'PlayerLogs'
$reportRoot = Join-Path $evidence 'RuntimeReports'
$temporaryRoot = Join-Path $workspace ('.agent_tmp\checkpoint-smoke\' + $runId)
$summaryPath = Join-Path $evidence 'FreshDirectorySmoke.json'
$ownedProcesses = [Collections.Generic.List[object]]::new()
$caseResults = [Collections.Generic.List[object]]::new()
$oldTemp = [Environment]::GetEnvironmentVariable('TEMP', 'Process')
$oldTmp = [Environment]::GetEnvironmentVariable('TMP', 'Process')
$oldWorkRoot = [Environment]::GetEnvironmentVariable('JIANGNAN_WORK_ROOT', 'Process')

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the workspace: $resolved"
    }
    $ancestor = $resolved
    while ($ancestor) {
        if (Test-Path -LiteralPath $ancestor) {
            if ((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing a linked path: $ancestor"
            }
        }
        if ($ancestor -eq $workspace) { break }
        $ancestor = [IO.Path]::GetDirectoryName($ancestor)
    }
}

function Get-MainWorkSnapshot {
    $directory = Join-Path $workspace 'UserData\Works'
    if (-not (Test-Path -LiteralPath $directory -PathType Container)) { return @() }
    $items = foreach ($file in Get-ChildItem -LiteralPath $directory -File -Recurse -Force) {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($directory, $file.FullName).Replace('\', '/')
            bytes = $file.Length
            sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
    }
    return @($items | Sort-Object { $_.path })
}

function Start-SmokePlayer {
    param([Parameter(Mandatory = $true)][string]$Label, [Parameter(Mandatory = $true)][string[]]$SmokeArguments)
    $log = Join-Path $logRoot "$Label-$runId.log"
    $arguments = @('-logFile', $log, '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '800', '-force-d3d11') + $SmokeArguments
    $process = Start-Process -FilePath $executable -ArgumentList $arguments -WorkingDirectory $playerDirectory -WindowStyle Hidden -PassThru
    $entry = [pscustomobject]@{ label = $Label; process = $process; pid = $process.Id; log = $log; arguments = $arguments }
    $ownedProcesses.Add($entry)
    return $entry
}

function Wait-SmokeExit {
    param([Parameter(Mandatory = $true)]$Entry, [Parameter(Mandatory = $true)][int]$TimeoutSeconds)
    if (-not $Entry.process.WaitForExit($TimeoutSeconds * 1000)) { throw "Owned Player $($Entry.label) exceeded $TimeoutSeconds seconds." }
    $Entry.process.Refresh()
    if ($Entry.process.ExitCode -ne 0) { throw "Owned Player $($Entry.label) exited $($Entry.process.ExitCode)." }
}

function Read-OwnedRuntimeReport {
    param([Parameter(Mandatory = $true)]$Entry, [Parameter(Mandatory = $true)][string]$Role)
    if (-not (Test-Path -LiteralPath $Entry.log -PathType Leaf)) { throw "Owned Player log missing: $($Entry.log)" }
    $logText = Get-Content -LiteralPath $Entry.log -Raw
    $marker = if ($Role -eq 'offline-editor') { 'JIANGNAN_EDITOR_SMOKE' } else { 'JIANGNAN_ROOM_SMOKE' }
    $matches = [regex]::Matches($logText, ('(?m)' + $marker + ' PASSED ([^\r\n]+\.json)\s*$'))
    if ($matches.Count -ne 1) { throw "Expected one passing $marker report path in the owned $($Entry.label) log; found $($matches.Count)." }
    $runtimePath = [IO.Path]::GetFullPath($matches[0].Groups[1].Value.Trim())
    Assert-WorkspacePath $runtimePath
    if (-not $runtimePath.StartsWith((Join-Path $workspace 'Documents\TestEvidence').TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The Player report path is outside its documented test-evidence area.'
    }
    $runtime = Get-Content -LiteralPath $runtimePath -Raw | ConvertFrom-Json
    if ($runtime.status -ne 'PASSED' -or $runtime.role -ne $Role -or [string]::IsNullOrWhiteSpace($runtime.buildGuid)) {
        throw "The owned $($Entry.label) runtime report lacks a passing result, role or GUID."
    }
    $copiedPath = Join-Path $reportRoot ($Entry.label + '-' + [IO.Path]::GetFileName($runtimePath))
    Copy-Item -LiteralPath $runtimePath -Destination $copiedPath
    $caseResults.Add([ordered]@{
        label = $Entry.label
        role = $runtime.role
        status = $runtime.status
        pid = $Entry.pid
        processExitCode = $Entry.process.ExitCode
        buildGuid = $runtime.buildGuid
        finalRevision = $runtime.finalState.revision
        finalEpoch = $runtime.finalState.documentEpoch
        checks = @($runtime.checks)
        log = [IO.Path]::GetRelativePath($evidence, $Entry.log).Replace('\', '/')
        logSha256 = (Get-FileHash -LiteralPath $Entry.log -Algorithm SHA256).Hash
        originalReport = [IO.Path]::GetRelativePath($workspace, $runtimePath).Replace('\', '/')
        copiedReport = [IO.Path]::GetRelativePath($evidence, $copiedPath).Replace('\', '/')
        runtimeReportSha256 = (Get-FileHash -LiteralPath $copiedPath -Algorithm SHA256).Hash
    })
    return $runtime
}

function Invoke-PairSmoke {
    param([Parameter(Mandatory = $true)][string]$Label, [Parameter(Mandatory = $true)][int]$Port, [switch]$Undo)
    $listeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -eq $Port)
    if ($listeners.Count) { throw "Port $Port is occupied; no existing listener will be interrupted." }
    $hostRole = if ($Undo) { 'undo-host' } else { 'host' }
    $clientRole = if ($Undo) { 'undo-client' } else { 'client' }
    $readyMarker = if ($Undo) { 'JIANGNAN_ROOM_UNDO_HOST_READY' } else { 'JIANGNAN_ROOM_HOST_READY' }
    $hostPlayer = Start-SmokePlayer "$Label-host" @('--room-smoke', $hostRole, '--room-port', [string]$Port)
    $deadline = [DateTime]::UtcNow.AddSeconds(25)
    $ready = $false
    do {
        Start-Sleep -Milliseconds 100
        $hostPlayer.process.Refresh()
        $ready = (Test-Path -LiteralPath $hostPlayer.log -PathType Leaf) -and (Select-String -LiteralPath $hostPlayer.log -Pattern $readyMarker -Quiet)
    } while (-not $ready -and -not $hostPlayer.process.HasExited -and [DateTime]::UtcNow -lt $deadline)
    if (-not $ready) { throw "The owned $Label host did not confirm its listener." }
    $clientPlayer = Start-SmokePlayer "$Label-client" @('--room-smoke', $clientRole, '--room-port', [string]$Port)
    Wait-SmokeExit $clientPlayer 180
    Wait-SmokeExit $hostPlayer 30
    $hostResult = Read-OwnedRuntimeReport $hostPlayer $hostRole
    $clientResult = Read-OwnedRuntimeReport $clientPlayer $clientRole
    $expectedRevision = if ($Undo) { 3 } else { 40 }
    if ($hostResult.buildGuid -ne $clientResult.buildGuid -or
        $hostResult.finalState.documentEpoch -ne $clientResult.finalState.documentEpoch -or
        $hostResult.finalState.revision -ne $expectedRevision -or $clientResult.finalState.revision -ne $expectedRevision -or
        (ConvertTo-Json -InputObject $hostResult.finalState -Depth 12 -Compress) -cne
        (ConvertTo-Json -InputObject $clientResult.finalState -Depth 12 -Compress)) {
        throw "The $Label reports differ in build GUID, epoch, expected revision or final document."
    }
}

foreach ($path in @($playerDirectory, $evidence, $executable, $logRoot, $reportRoot, $temporaryRoot, $summaryPath)) { Assert-WorkspacePath $path }
if (Test-Path -LiteralPath $summaryPath) { throw "A prior smoke summary exists; do not overwrite it: $summaryPath" }
foreach ($required in @('Jiangnan.exe', 'UnityPlayer.dll', 'Jiangnan_Data\Managed\Assembly-CSharp.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $playerDirectory $required) -PathType Leaf)) { throw "A required fresh Player file is missing: $required" }
}
foreach ($item in Get-ChildItem -LiteralPath $playerDirectory -Recurse -Force) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked fresh Player content: $($item.FullName)" }
}
foreach ($directory in @($evidence, $logRoot, $reportRoot, $temporaryRoot)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
$mainBefore = @(Get-MainWorkSnapshot)
$baselinePlayers = @(Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'Jiangnan.exe' } | Select-Object ProcessId, ExecutablePath)
$failure = $null
$mainUnchanged = $false
try {
    [Environment]::SetEnvironmentVariable('TEMP', $temporaryRoot, 'Process')
    [Environment]::SetEnvironmentVariable('TMP', $temporaryRoot, 'Process')
    [Environment]::SetEnvironmentVariable('JIANGNAN_WORK_ROOT', $null, 'Process')
    $editorPlayer = Start-SmokePlayer 'offline-editor' @('--editor-smoke')
    Wait-SmokeExit $editorPlayer 150
    $editorResult = Read-OwnedRuntimeReport $editorPlayer 'offline-editor'
    Invoke-PairSmoke 'sync' $SyncPort
    Invoke-PairSmoke 'undo' ($SyncPort + 1) -Undo
    $guids = @($caseResults | ForEach-Object { $_.buildGuid } | Sort-Object -Unique)
    if ($guids.Count -ne 1) { throw 'The three suites did not run the same build GUID.' }
    $mainAfter = @(Get-MainWorkSnapshot)
    $mainUnchanged = (ConvertTo-Json -InputObject $mainBefore -Depth 6 -Compress) -ceq (ConvertTo-Json -InputObject $mainAfter -Depth 6 -Compress)
    if (-not $mainUnchanged) { throw 'The normal work-slot before/after inventory differs; preserve it and investigate without rewriting.' }
}
catch {
    $failure = $_.Exception.ToString()
}
finally {
    [Environment]::SetEnvironmentVariable('TEMP', $oldTemp, 'Process')
    [Environment]::SetEnvironmentVariable('TMP', $oldTmp, 'Process')
    [Environment]::SetEnvironmentVariable('JIANGNAN_WORK_ROOT', $oldWorkRoot, 'Process')
    foreach ($entry in $ownedProcesses) {
        $entry.process.Refresh()
        if (-not $entry.process.HasExited) {
            $actual = Get-CimInstance Win32_Process -Filter "ProcessId = $($entry.pid)"
            if ($actual.ExecutablePath -eq $executable) { Stop-Process -Id $entry.pid -ErrorAction Continue }
        }
    }
}

$afterPlayers = @(Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'Jiangnan.exe' } | Select-Object ProcessId, ExecutablePath)
$summary = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = if ($failure) { 'FAILED' } else { 'PASSED_NONFINAL_FRESH_DIRECTORY_SCRIPTED_SMOKES' }
    boundary = 'Freshly extracted complete Windows Player; actual Unity processes with scripted input, localhost TCP and a random temporary editor test work slot. Normal Windows saves default beside the extracted Player. Not visible GUI, PICO, LAN, performance or final T01/V1 acceptance.'
    executable = [IO.Path]::GetRelativePath($workspace, $executable).Replace('\', '/')
    executableSha256 = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash
    managedAssemblySha256 = (Get-FileHash -LiteralPath (Join-Path $playerDirectory 'Jiangnan_Data\Managed\Assembly-CSharp.dll') -Algorithm SHA256).Hash
    ports = @($SyncPort, ($SyncPort + 1))
    temporaryDirectory = [IO.Path]::GetRelativePath($workspace, $temporaryRoot).Replace('\', '/')
    originalWorkSlotUnchanged = $mainUnchanged
    originalWorkSlotBefore = $mainBefore
    preexistingPlayers = $baselinePlayers
    afterPlayers = $afterPlayers
    ownedPids = @($ownedProcesses | ForEach-Object { $_.pid })
    ownedProcessesRemaining = @($afterPlayers | Where-Object { $ownedProcesses.pid -contains $_.ProcessId }).Count
    cases = $caseResults.ToArray()
    physicalPico4 = 'NOT_EXECUTED_NO_DEVICE'
    visibleGui = 'NOT_EXECUTED_IN_THIS_FRESH_DIRECTORY_RUN'
    performance = 'NOT_EXECUTED'
    externalWriteAudit = 'NOT_PERFORMED; explicit Player logs/temp and test data are on D:; engine/driver/OS external state not inventoried.'
    failure = $failure
}
[IO.File]::WriteAllText($summaryPath, ($summary | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
if ($failure) { throw "Nonfinal fresh-directory smoke failed; evidence: $summaryPath. $failure" }
Write-Output "Fresh-directory scripted smoke passed; evidence: $summaryPath"
