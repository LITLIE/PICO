[CmdletBinding()]
param([string]$FreshPlayerDirectory)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$buildRoot = Join-Path $workspace 'Builds\Windows\M2'
if ($FreshPlayerDirectory) {
    $buildRoot = [IO.Path]::GetFullPath($FreshPlayerDirectory)
    if (!$buildRoot.StartsWith((Join-Path $workspace '.agent_tmp\'), [StringComparison]::OrdinalIgnoreCase)) {
        throw 'An extracted Player must be in the workspace .agent_tmp directory.'
    }
}
$executable = Join-Path $buildRoot 'Jiangnan.exe'
$reportRoot = Join-Path $workspace 'Documents\TestEvidence\M2-Players'
$logRoot = Join-Path $workspace 'Logs\Player'
$temporaryRoot = Join-Path $workspace '.agent_tmp\player\temp'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$port = 47779
$rootPrefix = $workspace.TrimEnd('\') + '\'

foreach ($path in @($buildRoot, $reportRoot, $logRoot, $temporaryRoot)) {
    $resolved = [IO.Path]::GetFullPath($path)
    if (-not $resolved.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'Runtime output path escaped the workspace.' }
    $ancestor = $resolved
    while ($ancestor) {
        if (Test-Path -LiteralPath $ancestor) {
            if ((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a linked runtime path: $ancestor" }
        }
        if ($ancestor -eq $workspace) { break }
        $ancestor = [IO.Path]::GetDirectoryName($ancestor)
    }
    if ($resolved -ne $buildRoot) { [IO.Directory]::CreateDirectory($resolved) | Out-Null }
}
foreach ($entry in Get-ChildItem -LiteralPath $buildRoot -Force -Recurse) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'The player directory contains a link.' }
}
$existingListeners = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
if (@($existingListeners | Where-Object Port -eq $port).Count -gt 0) { throw "Port $port is occupied. Do not interrupt another listener." }
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) { throw 'M2 Windows Player is missing.' }

$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$priorWorkRoot = $env:JIANGNAN_WORK_ROOT
$hostProcess = $null
$clientProcess = $null
$report = [ordered]@{
    runId = $runId
    kind = 'Two actual Windows Players; local loopback scripted input; not PICO/LAN/OS input/performance evidence'
    status = 'FAILED'
    playerDirectory = [IO.Path]::GetRelativePath($workspace, $buildRoot).Replace('\','/')
    hostPid = $null
    clientPid = $null
    hostExit = $null
    clientExit = $null
    hostLog = "Logs/Player/M2-Host-$runId.log"
    clientLog = "Logs/Player/M2-Client-$runId.log"
    managedAssemblySha256 = (Get-FileHash -LiteralPath (Join-Path $buildRoot 'Jiangnan_Data\Managed\Assembly-CSharp.dll') -Algorithm SHA256).Hash
    executableSha256 = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash
    reportFiles = @()
}
try {
    $env:TEMP = $temporaryRoot
    $env:TMP = $temporaryRoot
    $env:JIANGNAN_WORK_ROOT = if ($FreshPlayerDirectory) { Join-Path $buildRoot 'UserData\Works' } else { Join-Path $temporaryRoot "$runId\Works" }
    $startedAt = [DateTime]::UtcNow
    $common = @('-screen-fullscreen','0','-screen-width','1280','-screen-height','800','-force-d3d11')
    $hostLog = Join-Path $workspace $report.hostLog
    $clientLog = Join-Path $workspace $report.clientLog
    $hostArguments = @('-logFile',$hostLog) + $common + @('--room-smoke','host','--room-port',"$port")
    $hostProcess = Start-Process -FilePath $executable -ArgumentList $hostArguments -WorkingDirectory $buildRoot -WindowStyle Hidden -PassThru
    $report.hostPid = $hostProcess.Id
    Write-Output ("M2 host started: PID " + $hostProcess.Id)
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    $hostReady = $false
    do {
        Start-Sleep -Milliseconds 100
        $hostProcess.Refresh()
        if (Test-Path -LiteralPath $hostLog) { $hostReady = Select-String -LiteralPath $hostLog -Pattern 'JIANGNAN_ROOM_HOST_READY' -Quiet }
    } while (-not $hostReady -and -not $hostProcess.HasExited -and [DateTime]::UtcNow -lt $deadline)
    if (-not $hostReady) { throw 'M2 host did not confirm its actual room listener before the deadline.' }

    $clientArguments = @('-logFile',$clientLog) + $common + @('--room-smoke','client','--room-port',"$port")
    $clientProcess = Start-Process -FilePath $executable -ArgumentList $clientArguments -WorkingDirectory $buildRoot -WindowStyle Hidden -PassThru
    $report.clientPid = $clientProcess.Id
    Write-Output ("M2 client started: PID " + $clientProcess.Id)
    $deadline = [DateTime]::UtcNow.AddSeconds(90)
    do {
        Start-Sleep -Milliseconds 200
        $hostProcess.Refresh()
        $clientProcess.Refresh()
    } while ((-not $hostProcess.HasExited -or -not $clientProcess.HasExited) -and [DateTime]::UtcNow -lt $deadline)
    if (-not $hostProcess.HasExited -or -not $clientProcess.HasExited) { throw 'The bounded M2 Player smoke test exceeded 90 seconds.' }
    $hostProcess.WaitForExit()
    $clientProcess.WaitForExit()
    $report.hostExit = $hostProcess.ExitCode
    $report.clientExit = $clientProcess.ExitCode
    if ($hostProcess.ExitCode -ne 0 -or $clientProcess.ExitCode -ne 0) { throw 'A smoke-test Player returned failure.' }

    $resultFiles = @(Get-ChildItem -LiteralPath $reportRoot -Filter '*.json' -File | Where-Object { $_.LastWriteTimeUtc -ge $startedAt -and $_.Name -match '^(host|client)-' })
    if ($resultFiles.Count -ne 2) { throw 'Expected exactly two new per-player reports.' }
    $results = @($resultFiles | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json })
    if (@($results | Where-Object status -ne 'PASSED').Count -gt 0 -or
        (($results.role | Sort-Object) -join ',') -ne 'client,host' -or
        $results[0].buildGuid -notmatch '^[0-9a-f]{32}$' -or $results[0].buildGuid -ne $results[1].buildGuid -or
        $results[0].finalState.documentId -ne $results[1].finalState.documentId -or
        $results[0].finalState.documentEpoch -ne $results[1].finalState.documentEpoch -or
        $results[0].finalState.revision -ne 40 -or $results[1].finalState.revision -ne 40 -or
        $results[0].finalState.entities.Count -ne 1 -or $results[1].finalState.entities.Count -ne 1 -or
        $results[0].finalState.entities[0].entityId -ne $results[1].finalState.entities[0].entityId -or
        (ConvertTo-Json -InputObject $results[0].finalState.entities -Depth 12 -Compress) -cne
        (ConvertTo-Json -InputObject $results[1].finalState.entities -Depth 12 -Compress)) {
        throw 'The two Player reports do not prove one matching revision-40 document.'
    }
    $report.buildGuid = $results[0].buildGuid
    $report.reportFiles = @($resultFiles | ForEach-Object { [ordered]@{path=[IO.Path]::GetRelativePath($workspace,$_.FullName);sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash} })
    $report.status = 'PASSED'
    Write-Output 'Two Player runtime sync/reconnect passed; final document/epoch/entity/revision match.'
}
catch {
    $report.error = $_.Exception.ToString()
    throw
}
finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    $env:JIANGNAN_WORK_ROOT = $priorWorkRoot
    foreach ($ownedProcess in @($hostProcess,$clientProcess)) {
        if ($null -ne $ownedProcess) {
            $ownedProcess.Refresh()
            if (-not $ownedProcess.HasExited -and $ownedProcess.Path -eq $executable) {
                Stop-Process -Id $ownedProcess.Id -ErrorAction Continue
            }
        }
    }
    [IO.File]::WriteAllText((Join-Path $reportRoot ("Run-$runId.json")),($report | ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($false))
}
