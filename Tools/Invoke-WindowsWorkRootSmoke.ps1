[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$FreshPlayerDirectory,
    [ValidateRange(60, 600)][int]$TimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspace.TrimEnd('\') + '\'
$temporaryPrefix = Join-Path $workspace '.agent_tmp\'
$playerDirectory = [IO.Path]::GetFullPath($FreshPlayerDirectory)
$executable = Join-Path $playerDirectory 'Jiangnan.exe'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$expectedRoot = Join-Path $playerDirectory 'UserData\Works'
$courtyardId = '00000000000000000000000000000001'
$exhibitionId = '00000000000000000000000000000003'
$runRoot = Join-Path $workspace ('.agent_tmp\windows-workroot-smoke\' + $runId)
$logs = Join-Path $workspace ('Logs\WindowsWorkRootSmoke\' + $runId)
$reports = Join-Path $workspace ('Documents\TestEvidence\WindowsWorkRootSmoke\' + $runId)
$summaryPath = Join-Path $reports 'Acceptance.json'
$oldTemp = [Environment]::GetEnvironmentVariable('TEMP', 'Process')
$oldTmp = [Environment]::GetEnvironmentVariable('TMP', 'Process')
$oldWorkRoot = [Environment]::GetEnvironmentVariable('JIANGNAN_WORK_ROOT', 'Process')
$ownedPids = [Collections.Generic.List[int]]::new()

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($workspacePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path escaped the authorized workspace: $resolved"
    }
    $current = $resolved
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            if ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing a reparse point: $current"
            }
        }
        if ($current -eq $workspace) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function Get-TreeSnapshot {
    param([Parameter(Mandatory = $true)][string]$Directory)
    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) { return @() }
    return @(Get-ChildItem -LiteralPath $Directory -File -Recurse -Force | Sort-Object FullName | ForEach-Object {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($Directory, $_.FullName).Replace('\', '/')
            bytes = $_.Length
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        }
    })
}

function Invoke-StorageProcess {
    param([Parameter(Mandatory = $true)][ValidateSet('write', 'read')][string]$Action)
    $logPath = Join-Path $logs ($Action + '.log')
    $runtimeReport = Join-Path $reports ($Action + '.json')
    $arguments = @(
        '-logFile', $logPath,
        '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '800', '-force-d3d11',
        '--work-root-smoke', $Action,
        '--expected-work-root', ('"' + $expectedRoot + '"'),
        '--work-root-report', $runtimeReport
    )
    [Environment]::SetEnvironmentVariable('JIANGNAN_WORK_ROOT', $null, 'Process')
    $process = Start-Process -FilePath $executable -ArgumentList $arguments -WorkingDirectory $playerDirectory -WindowStyle Hidden -PassThru
    $ownedPids.Add($process.Id)
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        $actual = Get-CimInstance Win32_Process -Filter "ProcessId = $($process.Id)"
        if ($actual -and [IO.Path]::GetFullPath($actual.ExecutablePath) -eq $executable) {
            Stop-Process -Id $process.Id -ErrorAction Stop
            $process.WaitForExit()
        }
        throw "The isolated Windows $Action process exceeded $TimeoutSeconds seconds."
    }
    $process.Refresh()
    if ($process.ExitCode -ne 0) { throw "The isolated Windows $Action process exited $($process.ExitCode)." }
    if (-not (Test-Path -LiteralPath $logPath -PathType Leaf) -or -not (Test-Path -LiteralPath $runtimeReport -PathType Leaf)) {
        throw "The isolated Windows $Action process did not leave its log and runtime report."
    }
    $logText = Get-Content -LiteralPath $logPath -Raw
    $escapedReport = [regex]::Escape($runtimeReport)
    if ($logText -notmatch ('JIANGNAN_WORK_ROOT_SMOKE PASSED\s+' + $escapedReport)) {
        throw "The isolated Windows $Action process did not emit its exact pass marker."
    }
    $runtime = Get-Content -LiteralPath $runtimeReport -Raw | ConvertFrom-Json
    if ($runtime.status -ne 'PASSED' -or $runtime.action -ne $Action -or
        $runtime.buildGuid -notmatch '^[0-9a-f]{32}$' -or
        ($hasExhibition -and $runtime.exhibitionProducts -ne 3) -or
        -not [string]::Equals($runtime.root, $expectedRoot, [StringComparison]::OrdinalIgnoreCase) -or
        $runtime.finalState.templateId -ne 'template.jiangnan.courtyard' -or
        $runtime.finalState.templateVersion -ne 1 -or $runtime.finalState.entities.Count -notin @(26, 42)) {
        throw "The isolated Windows $Action runtime report does not prove the expected package-local work state."
    }
    return [ordered]@{
        action = $Action
        status = $runtime.status
        exitCode = $process.ExitCode
        buildGuid = $runtime.buildGuid
        dataRoot = $runtime.root
        report = [IO.Path]::GetRelativePath($workspace, $runtimeReport).Replace('\', '/')
        reportSha256 = (Get-FileHash -LiteralPath $runtimeReport -Algorithm SHA256).Hash
        log = [IO.Path]::GetRelativePath($workspace, $logPath).Replace('\', '/')
        logSha256 = (Get-FileHash -LiteralPath $logPath -Algorithm SHA256).Hash
        finalDocumentId = $runtime.finalState.documentId
        finalEpoch = $runtime.finalState.documentEpoch
        entityCount = $runtime.finalState.entities.Count
        exhibitionProducts = $runtime.exhibitionProducts
        revision = $runtime.finalState.revision
    }
}

foreach ($path in @($playerDirectory, $executable, $expectedRoot, $runRoot, $logs, $reports, $summaryPath)) {
    Assert-WorkspacePath $path
}
if (-not $playerDirectory.StartsWith($temporaryPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The fresh Player must be extracted under the workspace .agent_tmp directory for this disposable data-root test.'
}
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) { throw 'Fresh extracted Windows executable is missing.' }
if (Test-Path -LiteralPath (Join-Path $expectedRoot $courtyardId)) { throw 'The test requires a fresh courtyard slot.' }
if (Test-Path -LiteralPath $runRoot) { throw "Refusing to reuse a prior run directory: $runRoot" }
if (Test-Path -LiteralPath $reports) { throw "Refusing to reuse prior evidence directory: $reports" }
foreach ($item in Get-ChildItem -LiteralPath $playerDirectory -Recurse -Force) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked Player content: $($item.FullName)" }
}
$hasExhibition = Test-Path -LiteralPath (Join-Path $expectedRoot $exhibitionId) -PathType Container
$bundledFiles = @(Get-TreeSnapshot $expectedRoot)
if (Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'Jiangnan.exe' -and $_.ExecutablePath -eq $executable }) {
    throw 'This fresh Windows Player is already running; no process was started.'
}
[IO.Directory]::CreateDirectory($runRoot) | Out-Null
[IO.Directory]::CreateDirectory($logs) | Out-Null
[IO.Directory]::CreateDirectory($reports) | Out-Null
$tempRoot = Join-Path $runRoot 'Temp'
[IO.Directory]::CreateDirectory($tempRoot) | Out-Null
$formalRoot = Join-Path $workspace 'UserData\Works'
$formalBefore = Get-TreeSnapshot $formalRoot
$startedUtc = [DateTime]::UtcNow.ToString('o')
$status = 'FAILED'
$failure = $null
$writeResult = $null
$readResult = $null
$workHashesAfterWrite = @()
$workHashesAfterRead = @()
$formalUnchanged = $false
try {
    [Environment]::SetEnvironmentVariable('TEMP', $tempRoot, 'Process')
    [Environment]::SetEnvironmentVariable('TMP', $tempRoot, 'Process')
    [Environment]::SetEnvironmentVariable('JIANGNAN_WORK_ROOT', $null, 'Process')
    $writeResult = Invoke-StorageProcess 'write'
    $workHashesAfterWrite = @(Get-TreeSnapshot $expectedRoot)
    $newFiles = @($workHashesAfterWrite | Where-Object { $_.path.StartsWith("$courtyardId/") })
    if ($newFiles.Count -ne 2 -or $newFiles.path -notcontains "$courtyardId/manifest.json" -or $newFiles.path -notcontains "$courtyardId/scene.json") {
        throw 'The writer did not produce exactly the isolated work manifest and scene files.'
    }
    $otherFiles = @($workHashesAfterWrite | Where-Object { !$_.path.StartsWith("$courtyardId/") })
    if ((ConvertTo-Json -InputObject $bundledFiles -Depth 6 -Compress) -cne (ConvertTo-Json -InputObject $otherFiles -Depth 6 -Compress)) {
        throw 'The courtyard save modified a bundled work.'
    }
    $readResult = Invoke-StorageProcess 'read'
    $workHashesAfterRead = @(Get-TreeSnapshot $expectedRoot)
    $dataUnchangedAfterRead = (ConvertTo-Json -InputObject $workHashesAfterWrite -Depth 6 -Compress) -ceq
        (ConvertTo-Json -InputObject $workHashesAfterRead -Depth 6 -Compress)
    if (-not $dataUnchangedAfterRead) { throw 'Loading the isolated work changed its saved manifest or scene bytes.' }
    if ($writeResult.buildGuid -ne $readResult.buildGuid) { throw 'The write and read processes did not run the same Windows build.' }
    $formalAfter = Get-TreeSnapshot $formalRoot
    $formalUnchanged = (ConvertTo-Json -InputObject $formalBefore -Depth 6 -Compress) -ceq
        (ConvertTo-Json -InputObject $formalAfter -Depth 6 -Compress)
    if (-not $formalUnchanged) { throw 'The workspace formal work slot changed during the package-local test.' }
    $status = 'PASSED_WINDOWS_PACKAGE_LOCAL_SAVE_EXIT_AND_FRESH_PROCESS_LOAD'
}
catch {
    $failure = $_.Exception.ToString()
    $formalAfter = Get-TreeSnapshot $formalRoot
    $formalUnchanged = (ConvertTo-Json -InputObject $formalBefore -Depth 6 -Compress) -ceq
        (ConvertTo-Json -InputObject $formalAfter -Depth 6 -Compress)
}
finally {
    [Environment]::SetEnvironmentVariable('TEMP', $oldTemp, 'Process')
    [Environment]::SetEnvironmentVariable('TMP', $oldTmp, 'Process')
    [Environment]::SetEnvironmentVariable('JIANGNAN_WORK_ROOT', $oldWorkRoot, 'Process')
}

$remainingOwnedProcesses = @(Get-CimInstance Win32_Process | Where-Object {
    $_.Name -eq 'Jiangnan.exe' -and $_.ProcessId -in $ownedPids
})
$report = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = $status
    scope = 'Fresh Windows Player from a new .agent_tmp extraction; package-local save in process one, exit, load in process two. Not PICO, LAN, visible GUI, or performance acceptance.'
    freshPlayerDirectory = [IO.Path]::GetRelativePath($workspace, $playerDirectory).Replace('\', '/')
    executableSha256 = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash
    managedAssemblySha256 = (Get-FileHash -LiteralPath (Join-Path $playerDirectory 'Jiangnan_Data\Managed\Assembly-CSharp.dll') -Algorithm SHA256).Hash
    expectedPackageLocalWorkRoot = [IO.Path]::GetRelativePath($workspace, $expectedRoot).Replace('\', '/')
    writeProcess = $writeResult
    readProcess = $readResult
    bundledFilesBeforeWrite = $bundledFiles
    packageLocalFilesAfterWrite = $workHashesAfterWrite
    packageLocalFilesAfterRead = $workHashesAfterRead
    formalWorkSlotUnchanged = $formalUnchanged
    formalWorkSlotBefore = $formalBefore
    formalWorkSlotAfter = $formalAfter
    ownedPids = @($ownedPids)
    ownedProcessesRemaining = $remainingOwnedProcesses.Count
    externalWriteAudit = 'Project-controlled logs, reports, TEMP/TMP and test work data target D:\VR_PICO; no full Unity/driver/OS external metadata audit was performed.'
    failure = $failure
}
[IO.File]::WriteAllText($summaryPath, ($report | ConvertTo-Json -Depth 16), [Text.UTF8Encoding]::new($false))
if ($failure) { throw "Windows work-root acceptance failed; evidence: $summaryPath. $failure" }
if ($remainingOwnedProcesses.Count -gt 0) { throw "One or more owned smoke Players remain running; inspect $summaryPath." }
Write-Output "Package-local Windows save/reopen passed: $summaryPath"
