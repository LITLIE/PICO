[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$rootPrefix = $workspaceRoot.TrimEnd('\') + '\'
$buildRoot = Join-Path $workspaceRoot 'Builds\Windows\ReleaseCandidate-Clean'
$executable = Join-Path $buildRoot 'Jiangnan.exe'
$logRoot = Join-Path $workspaceRoot 'Logs\WindowsCandidate'
$temporaryRoot = Join-Path $workspaceRoot '.agent_tmp\player\windows-candidate'
$reportRoot = Join-Path $workspaceRoot 'Documents\TestEvidence\WindowsCandidate'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$playerLog = Join-Path $logRoot "Player-$runId.log"
$reportPath = Join-Path $reportRoot "Launch-$runId.json"

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspaceRoot -and -not $resolved.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the workspace: $resolved"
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

foreach ($path in @($buildRoot, $executable, $logRoot, $temporaryRoot, $reportRoot, $playerLog, $reportPath)) {
    Assert-WorkspacePath $path
}
foreach ($directory in @($logRoot, $temporaryRoot, $reportRoot)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) { throw 'The clean Windows candidate executable is missing.' }
foreach ($entry in Get-ChildItem -LiteralPath $buildRoot -Recurse -Force) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked Player content: $($entry.FullName)" }
}
$activePlayer = Get-CimInstance Win32_Process | Where-Object {
    $_.Name -eq 'Jiangnan.exe' -and $_.ExecutablePath -eq $executable
}
if ($activePlayer) { throw "The candidate is already running as PID $($activePlayer.ProcessId)." }

$oldTemp = [Environment]::GetEnvironmentVariable('TEMP', 'Process')
$oldTmp = [Environment]::GetEnvironmentVariable('TMP', 'Process')
$oldWorkRoot = [Environment]::GetEnvironmentVariable('JIANGNAN_WORK_ROOT', 'Process')
$process = $null
try {
    [Environment]::SetEnvironmentVariable('TEMP', $temporaryRoot, 'Process')
    [Environment]::SetEnvironmentVariable('TMP', $temporaryRoot, 'Process')
    [Environment]::SetEnvironmentVariable('JIANGNAN_WORK_ROOT', $null, 'Process')
    $arguments = @('-logFile', $playerLog, '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '800', '-force-d3d11')
    $process = Start-Process -FilePath $executable -ArgumentList $arguments -WorkingDirectory $buildRoot -WindowStyle Normal -PassThru
}
finally {
    [Environment]::SetEnvironmentVariable('TEMP', $oldTemp, 'Process')
    [Environment]::SetEnvironmentVariable('TMP', $oldTmp, 'Process')
    [Environment]::SetEnvironmentVariable('JIANGNAN_WORK_ROOT', $oldWorkRoot, 'Process')
}

$report = [ordered]@{
    runId = $runId
    status = 'STARTED_PENDING_VISIBLE_SMOKE'
    kind = 'Fresh clean Windows candidate Player launch; not final V1 release acceptance'
    pid = $process.Id
    executable = [IO.Path]::GetRelativePath($workspaceRoot, $executable)
    executableSha256 = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash
    playerLog = [IO.Path]::GetRelativePath($workspaceRoot, $playerLog)
    reportPath = [IO.Path]::GetRelativePath($workspaceRoot, $reportPath)
    startedUtc = [DateTime]::UtcNow.ToString('o')
    temporaryRoot = [IO.Path]::GetRelativePath($workspaceRoot, $temporaryRoot)
    dataRoot = (Join-Path $buildRoot 'UserData\Works')
    externalWriteAudit = 'NOT_PERFORMED; process-controlled TEMP/TMP and Unity Player log are on D:, while OS/driver state was not fully inventoried.'
}
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 6), [Text.UTF8Encoding]::new($false))
$report | ConvertTo-Json -Compress
