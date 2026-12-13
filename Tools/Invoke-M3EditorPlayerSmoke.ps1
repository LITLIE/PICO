$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$rootPrefix = $workspaceRoot.TrimEnd('\') + '\'
$buildRoot = Join-Path $workspaceRoot 'Builds\Windows\M2'
$executable = Join-Path $buildRoot 'Jiangnan.exe'
$logRoot = Join-Path $workspaceRoot 'Logs\Player'
$temporaryRoot = Join-Path $workspaceRoot '.agent_tmp\player\temp'
$reportRoot = Join-Path $workspaceRoot 'Documents\TestEvidence\M3-Editor'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$playerLog = Join-Path $logRoot ("M3-Editor-$runId.log")
$runReport = Join-Path $reportRoot ("Run-$runId.json")
$editorReport = $null
$playerProcess = $null
$startedAt = [DateTime]::UtcNow
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$report = [ordered]@{
    runId = $runId
    kind = 'Single Windows Unity Player scripted offline editor, undo and D-drive JSON persistence smoke; not visible mouse/keyboard, PICO or performance verification'
    status = 'FAILED'
    playerLog = [IO.Path]::GetRelativePath($workspaceRoot, $playerLog)
    playerExit = $null
    playerBuildGuid = $null
    playerBuildSha256 = $null
    managedAssemblySha256 = $null
    editorReport = $null
    editorReportSha256 = $null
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
                throw "Refusing a reparse point in a runtime input/output path: $current"
            }
        }

        if ($current -eq $workspaceRoot) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

foreach ($path in @($buildRoot, $executable, $logRoot, $temporaryRoot, $reportRoot, $playerLog, $runReport)) {
    Assert-WorkspacePath $path
}
if (-not (Test-Path -LiteralPath $executable -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $buildRoot 'UnityPlayer.dll') -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $buildRoot 'Jiangnan_Data\Managed\Assembly-CSharp.dll') -PathType Leaf)) {
    throw 'The current M2 Windows Player or required companion files are missing.'
}
foreach ($directory in @($logRoot, $temporaryRoot, $reportRoot)) {
    [void][IO.Directory]::CreateDirectory($directory)
}

$report.playerBuildSha256 = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash
$report.managedAssemblySha256 = (Get-FileHash -LiteralPath (Join-Path $buildRoot 'Jiangnan_Data\Managed\Assembly-CSharp.dll') -Algorithm SHA256).Hash
try {
    $env:TEMP = $temporaryRoot
    $env:TMP = $temporaryRoot
    $arguments = @(
        '-logFile', $playerLog,
        '-screen-fullscreen', '0',
        '-screen-width', '1280',
        '-screen-height', '800',
        '-force-d3d11',
        '--editor-smoke'
    )
    $playerProcess = Start-Process -FilePath $executable -ArgumentList $arguments -WorkingDirectory $buildRoot -WindowStyle Hidden -PassThru
    $report.playerPid = $playerProcess.Id
    if (-not $playerProcess.WaitForExit(120000)) {
        throw 'The scripted M3 Player smoke exceeded 120 seconds.'
    }
    $playerProcess.Refresh()
    $report.playerExit = $playerProcess.ExitCode
    if ($playerProcess.ExitCode -ne 0) {
        throw "The M3 Player returned exit code $($playerProcess.ExitCode)."
    }

    $reports = @(Get-ChildItem -LiteralPath $reportRoot -Filter 'Editor-*.json' -File |
        Where-Object { $_.LastWriteTimeUtc -ge $startedAt })
    if ($reports.Count -ne 1) { throw "Expected one new Player editor report; found $($reports.Count)." }
    $editorReport = $reports[0]
    $editorResult = Get-Content -LiteralPath $editorReport.FullName -Raw | ConvertFrom-Json
    if ($editorResult.status -ne 'PASSED' -or [string]::IsNullOrWhiteSpace($editorResult.buildGuid)) {
        throw 'The Player editor report did not record a passing result and build GUID.'
    }

    $report.playerBuildGuid = $editorResult.buildGuid
    $report.editorReport = [IO.Path]::GetRelativePath($workspaceRoot, $editorReport.FullName)
    $report.editorReportSha256 = (Get-FileHash -LiteralPath $editorReport.FullName -Algorithm SHA256).Hash
    $report.editorChecks = @($editorResult.checks)
    $report.status = 'PASSED'
    Write-Output 'M3 scripted offline editor, undo and save recovery smoke passed.'
}
catch {
    $report.error = $_.Exception.ToString()
    throw
}
finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    if ($null -ne $playerProcess) {
        $playerProcess.Refresh()
        if (-not $playerProcess.HasExited -and $playerProcess.Path -eq $executable) {
            Stop-Process -Id $playerProcess.Id -ErrorAction Continue
        }
    }
    [IO.File]::WriteAllText($runReport, ($report | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
}
