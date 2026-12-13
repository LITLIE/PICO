[CmdletBinding()]
param(
    [ValidateSet('Normal', 'EditorSmoke', 'SyncHost', 'SyncClient', 'UndoHost', 'UndoClient')]
    [string]$Mode = 'Normal',
    [string]$WorkRoot,
    [ValidateRange(1024, 65535)][int]$Port = 47881,
    [switch]$WaitForExit,
    [ValidateRange(1, 120)][int]$TimeoutMinutes = 5
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspace.TrimEnd('\') + '\'
$playerDirectory = [IO.Path]::GetFullPath($PSScriptRoot)
$executable = Join-Path $playerDirectory 'Jiangnan.exe'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$logDirectory = Join-Path $workspace 'Logs\NonfinalCheckpoints'
$temporaryDirectory = Join-Path $workspace ('.agent_tmp\nonfinal-player\' + $runId)
$playerLog = Join-Path $logDirectory "Player-$Mode-$runId.log"
$effectiveWorkRoot = $null
if (-not [string]::IsNullOrWhiteSpace($WorkRoot)) {
    if (-not [IO.Path]::IsPathFullyQualified($WorkRoot)) { throw '-WorkRoot must be a fully qualified workspace path.' }
    $effectiveWorkRoot = [IO.Path]::GetFullPath($WorkRoot)
}
if ($effectiveWorkRoot -and $Mode -ne 'Normal') { throw '-WorkRoot is supported only for a normal interactive Player launch.' }
$reportDirectory = Join-Path $workspace 'Documents\TestEvidence\NonfinalCheckpointLaunches'
$reportPath = Join-Path $reportDirectory "Launch-$Mode-$runId.json"

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($workspacePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "This controlled checkpoint may run only after extraction under D:\VR_PICO: $resolved"
    }
    $ancestor = $resolved
    while ($ancestor) {
        if (Test-Path -LiteralPath $ancestor) {
            $item = Get-Item -LiteralPath $ancestor -Force
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a reparse point: $ancestor" }
        }
        if ($ancestor -eq $workspace) { break }
        $ancestor = [IO.Path]::GetDirectoryName($ancestor)
    }
}

foreach ($path in @($playerDirectory, $executable, $logDirectory, $temporaryDirectory, $playerLog, $reportDirectory, $reportPath) + @($effectiveWorkRoot | Where-Object { $_ })) {
    Assert-WorkspacePath $path
}
foreach ($required in @('Jiangnan.exe', 'UnityPlayer.dll', 'Jiangnan_Data\Managed\Assembly-CSharp.dll', 'MonoBleedingEdge\EmbedRuntime\mono-2.0-bdwgc.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $playerDirectory $required) -PathType Leaf)) { throw "A required Player file is missing: $required" }
}
foreach ($item in Get-ChildItem -LiteralPath $playerDirectory -Recurse -Force) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked Player content: $($item.FullName)" }
}
foreach ($directory in @($logDirectory, $temporaryDirectory, $reportDirectory)) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
}

$arguments = @('-logFile', $playerLog, '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '800', '-force-d3d11')
if ($Mode -eq 'EditorSmoke') { $arguments += '--editor-smoke' }
elseif ($Mode -ne 'Normal') {
    $roles = @{ SyncHost = 'host'; SyncClient = 'client'; UndoHost = 'undo-host'; UndoClient = 'undo-client' }
    $arguments += @('--room-smoke', $roles[$Mode], '--room-port', [string]$Port)
}
$oldTemp = [Environment]::GetEnvironmentVariable('TEMP', 'Process')
$oldTmp = [Environment]::GetEnvironmentVariable('TMP', 'Process')
$oldWorkRoot = [Environment]::GetEnvironmentVariable('JIANGNAN_WORK_ROOT', 'Process')
try {
    [Environment]::SetEnvironmentVariable('TEMP', $temporaryDirectory, 'Process')
    [Environment]::SetEnvironmentVariable('TMP', $temporaryDirectory, 'Process')
    # Clear any inherited override by default so the Player consistently uses its
    # package-local UserData folder. An explicit workspace-only path opts into a
    # pre-existing work slot for compatibility checks.
    [Environment]::SetEnvironmentVariable('JIANGNAN_WORK_ROOT', $effectiveWorkRoot, 'Process')
    $windowStyle = if ($Mode -eq 'Normal') { 'Normal' } else { 'Hidden' }
    $process = Start-Process -FilePath $executable -ArgumentList $arguments -WorkingDirectory $playerDirectory -WindowStyle $windowStyle -PassThru
}
finally {
    [Environment]::SetEnvironmentVariable('TEMP', $oldTemp, 'Process')
    [Environment]::SetEnvironmentVariable('TMP', $oldTmp, 'Process')
    [Environment]::SetEnvironmentVariable('JIANGNAN_WORK_ROOT', $oldWorkRoot, 'Process')
}

$report = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = 'STARTED_PENDING_EXIT_AND_BEHAVIOR_VERIFICATION'
    kind = 'NONFINAL Windows checkpoint launcher; not final V1 acceptance'
    mode = $Mode
    pid = $process.Id
    executable = $executable
    executableSha256 = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash
    managedAssemblySha256 = (Get-FileHash -LiteralPath (Join-Path $playerDirectory 'Jiangnan_Data\Managed\Assembly-CSharp.dll') -Algorithm SHA256).Hash
    playerLog = $playerLog
    temporaryDirectory = $temporaryDirectory
    dataBoundary = if ($effectiveWorkRoot) {
        "This process explicitly uses the workspace work root $effectiveWorkRoot through JIANGNAN_WORK_ROOT."
    } elseif ($Mode -eq 'EditorSmoke') {
        'The existing Player editor suite uses a new random D:\VR_PICO\.agent_tmp\EditorWorkSmoke\<guid> work slot and removes only that test slot. It does not save the main UserData slot.'
    } elseif ($Mode -eq 'Normal') {
        'The packaged Player defaults to UserData\Works beside Jiangnan.exe. A compatible workspace slot can be selected explicitly with -WorkRoot; no user profile path is used.'
    } else {
        'The existing room suite operates an in-memory document on the explicitly supplied loopback test port and does not save the normal work slot.'
    }
    port = if ($Mode -in @('SyncHost', 'SyncClient', 'UndoHost', 'UndoClient')) { $Port } else { $null }
    externalWriteAudit = 'NOT_PERFORMED; application-controlled logs/data/temp are on D:, but Unity/driver/OS side effects are not proven absent.'
}
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 6), [Text.UTF8Encoding]::new($false))
if ($WaitForExit) {
    $exited = $process.WaitForExit($TimeoutMinutes * 60000)
    $process.Refresh()
    $report.finishedUtc = [DateTime]::UtcNow.ToString('o')
    $report.status = if ($exited) { 'PROCESS_EXIT_OBSERVED_BEHAVIOR_REQUIRES_LOG_REVIEW' } else { 'PROCESS_TIMEOUT_STILL_RUNNING' }
    $report.processExitCode = if ($exited) { $process.ExitCode } else { $null }
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 6), [Text.UTF8Encoding]::new($false))
}
$report.reportPath = $reportPath
$report | ConvertTo-Json -Depth 6 -Compress
