$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$buildRoot = Join-Path $workspace 'Builds\Windows\M2'
$executable = Join-Path $buildRoot 'Jiangnan.exe'
$reportRoot = Join-Path $workspace 'Documents\TestEvidence\M3-UndoPlayers'
$logRoot = Join-Path $workspace 'Logs\Player'
$temporaryRoot = Join-Path $workspace '.agent_tmp\player\undo-temp'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$port = 47780
$rootPrefix = $workspace.TrimEnd('\') + '\'
$hostProcess = $null
$clientProcess = $null
$startedAt = [DateTime]::UtcNow
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$report = [ordered]@{
    runId = $runId
    kind = 'Two actual Windows Players; loopback undo/rejection/epoch/rejoin scripted smoke; not PICO, LAN, OS input or performance evidence'
    status = 'FAILED'
    port = $port
    hostPid = $null
    clientPid = $null
    hostExit = $null
    clientExit = $null
    hostLog = "Logs/Player/M3-Undo-Host-$runId.log"
    clientLog = "Logs/Player/M3-Undo-Client-$runId.log"
    buildSha256 = $null
    managedAssemblySha256 = $null
    reportFiles = @()
}

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the workspace: $resolved"
    }
    $current = $resolved
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            $entry = Get-Item -LiteralPath $current -Force
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a linked runtime path: $current" }
        }
        if ($current -eq $workspace) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

foreach ($path in @($buildRoot, $executable, $reportRoot, $logRoot, $temporaryRoot)) { Assert-WorkspacePath $path }
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) { throw 'Current M2 Player is missing.' }
foreach ($entry in Get-ChildItem -LiteralPath $buildRoot -Recurse -Force) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'The Player tree contains a reparse point.' }
}
$listeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -eq $port)
if ($listeners.Count -ne 0) { throw "Port $port is occupied. Do not interrupt another listener." }
foreach ($directory in @($reportRoot, $logRoot, $temporaryRoot)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
$report.buildSha256 = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash
$report.managedAssemblySha256 = (Get-FileHash -LiteralPath (Join-Path $buildRoot 'Jiangnan_Data\Managed\Assembly-CSharp.dll') -Algorithm SHA256).Hash

try {
    $env:TEMP = $temporaryRoot
    $env:TMP = $temporaryRoot
    $common = @('-screen-fullscreen','0','-screen-width','1280','-screen-height','800','-force-d3d11')
    $hostLog = Join-Path $workspace $report.hostLog
    $clientLog = Join-Path $workspace $report.clientLog
    $hostArguments = @('-logFile',$hostLog) + $common + @('--room-smoke','undo-host','--room-port',"$port")
    $clientArguments = @('-logFile',$clientLog) + $common + @('--room-smoke','undo-client','--room-port',"$port")
    $hostProcess = Start-Process -FilePath $executable -ArgumentList $hostArguments -WorkingDirectory $buildRoot -WindowStyle Hidden -PassThru
    $report.hostPid = $hostProcess.Id
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        Start-Sleep -Milliseconds 100
        $hostProcess.Refresh()
        $hostReady = (Test-Path -LiteralPath $hostLog -PathType Leaf) -and (Select-String -LiteralPath $hostLog -Pattern 'JIANGNAN_ROOM_UNDO_HOST_READY' -Quiet)
    } while (-not $hostReady -and -not $hostProcess.HasExited -and [DateTime]::UtcNow -lt $deadline)
    if (-not $hostReady) { throw 'Undo host did not confirm its actual room listener before the deadline.' }
    $clientProcess = Start-Process -FilePath $executable -ArgumentList $clientArguments -WorkingDirectory $buildRoot -WindowStyle Hidden -PassThru
    $report.clientPid = $clientProcess.Id
    $deadline = [DateTime]::UtcNow.AddSeconds(150)
    do {
        Start-Sleep -Milliseconds 200
        $hostProcess.Refresh(); $clientProcess.Refresh()
    } while ((-not $hostProcess.HasExited -or -not $clientProcess.HasExited) -and [DateTime]::UtcNow -lt $deadline)
    if (-not $hostProcess.HasExited -or -not $clientProcess.HasExited) { throw 'The bounded undo Player smoke exceeded 150 seconds.' }
    $hostProcess.WaitForExit(); $clientProcess.WaitForExit()
    $report.hostExit = $hostProcess.ExitCode; $report.clientExit = $clientProcess.ExitCode
    if ($hostProcess.ExitCode -ne 0 -or $clientProcess.ExitCode -ne 0) { throw 'An undo smoke Player returned failure.' }

    $resultFiles = @(Get-ChildItem -LiteralPath $reportRoot -Filter '*.json' -File |
        Where-Object { $_.LastWriteTimeUtc -ge $startedAt -and $_.Name -match '^(undo-host|undo-client)-' })
    if ($resultFiles.Count -ne 2) { throw "Expected exactly two new undo Player reports; found $($resultFiles.Count)." }
    $results = @($resultFiles | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json })
    $hostResult = $results | Where-Object role -eq 'undo-host' | Select-Object -First 1
    $clientResult = $results | Where-Object role -eq 'undo-client' | Select-Object -First 1
    if (@($results | Where-Object status -ne 'PASSED').Count -gt 0 -or
        $null -eq $hostResult -or $null -eq $clientResult -or
        $hostResult.buildGuid -ne $clientResult.buildGuid -or
        $hostResult.finalState.revision -ne 3 -or $clientResult.finalState.revision -ne 3 -or
        $hostResult.finalState.documentEpoch -ne $clientResult.finalState.documentEpoch -or
        $hostResult.finalState.entities.Count -ne 2 -or $clientResult.finalState.entities.Count -ne 2 -or
        (ConvertTo-Json -InputObject $hostResult.finalState -Depth 8 -Compress) -ne
        (ConvertTo-Json -InputObject $clientResult.finalState -Depth 8 -Compress)) {
        throw 'Undo Player reports do not prove one matching final revision-three document.'
    }
    $report.buildGuid = $hostResult.buildGuid
    $report.reportFiles = @($resultFiles | ForEach-Object { [ordered]@{path=[IO.Path]::GetRelativePath($workspace,$_.FullName);sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash} })
    $report.status = 'PASSED'
    Write-Output 'Two Player undo, author-rule refusal, replacement and rejoin smoke passed.'
}
catch {
    $report.error = $_.Exception.ToString()
    throw
}
finally {
    $env:TEMP = $oldTemp; $env:TMP = $oldTmp
    foreach ($ownedProcess in @($hostProcess,$clientProcess)) {
        if ($null -ne $ownedProcess) {
            $ownedProcess.Refresh()
            if (-not $ownedProcess.HasExited -and $ownedProcess.Path -eq $executable) { Stop-Process -Id $ownedProcess.Id -ErrorAction Continue }
        }
    }
    [IO.File]::WriteAllText((Join-Path $reportRoot ("Run-$runId.json")), ($report | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
}
