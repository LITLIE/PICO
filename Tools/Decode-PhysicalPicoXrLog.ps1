[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$LogPath,
    [string]$ExpectedBuildGuid = '9777f9b9c96b484c8b144c88be3c2a6b'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$fullLogPath = [IO.Path]::GetFullPath($LogPath)
if (-not $fullLogPath.StartsWith($workspaceRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Log path must remain inside D:\VR_PICO.' }
if (-not (Test-Path -LiteralPath $fullLogPath -PathType Leaf)) { throw "Log file not found: $fullLogPath" }
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$reportPath = Join-Path $workspaceRoot ('Documents\TestEvidence\PhysicalPicoXrDecode-' + $runId + '.json')
$text = [IO.File]::ReadAllText($fullLogPath)
$parseErrors = [Collections.Generic.List[string]]::new()
$observations = [Collections.Generic.List[object]]::new()
$chunksBySample = @{}
foreach ($match in [regex]::Matches($text, '(?m)JIANGNAN_XR_CHUNK (?<json>\{.*\})\s*$')) {
    try {
        $chunk = $match.Groups['json'].Value | ConvertFrom-Json
        $key = [string]$chunk.sample
        if (-not $chunksBySample.ContainsKey($key)) { $chunksBySample[$key] = [Collections.Generic.List[object]]::new() }
        $chunksBySample[$key].Add($chunk)
    }
    catch { $parseErrors.Add('Invalid chunk JSON: ' + $_.Exception.Message) }
}
foreach ($key in $chunksBySample.Keys) {
    $chunks = @($chunksBySample[$key] | Sort-Object part)
    if ($chunks.Count -eq 0 -or $chunks[0].count -lt 1 -or $chunks[0].count -gt 32 -or $chunks.Count -ne $chunks[0].count) {
        $parseErrors.Add("Incomplete sample $key")
        continue
    }
    $valid = $true
    for ($index = 0; $index -lt $chunks.Count; $index++) {
        if ($chunks[$index].part -ne $index -or $chunks[$index].count -ne $chunks.Count -or [string]$chunks[$index].sample -ne $key) { $valid = $false; break }
    }
    if (-not $valid) { $parseErrors.Add("Invalid part ordering for sample $key"); continue }
    try {
        $encoded = ($chunks | ForEach-Object data) -join ''
        $json = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded))
        $observation = $json | ConvertFrom-Json
        if ([string]$observation.sampleCount -ne $key) { throw 'sampleCount mismatch' }
        if ([string]$observation.buildGuid -ine $ExpectedBuildGuid) { throw "build GUID mismatch: $($observation.buildGuid)" }
        $observations.Add($observation)
    }
    catch { $parseErrors.Add("Invalid encoded sample $key`: $($_.Exception.Message)") }
}
$orderedObservations = @($observations | Sort-Object { [int]$_.sampleCount })
$summary = [ordered]@{
    kind = 'Offline decode of physical PICO CleanProbe JIANGNAN_XR_CHUNK log'
    logPath = [IO.Path]::GetRelativePath($workspaceRoot, $fullLogPath)
    logSha256 = (Get-FileHash -LiteralPath $fullLogPath -Algorithm SHA256).Hash
    expectedBuildGuid = $ExpectedBuildGuid
    chunkMarkerCount = @([regex]::Matches($text, 'JIANGNAN_XR_CHUNK')).Count
    decodedObservationCount = $observations.Count
    parseErrors = @($parseErrors)
    sampleNumbers = @($orderedObservations | ForEach-Object { $_.sampleCount })
    minimumElapsedSeconds = if ($observations.Count -gt 0) { ($orderedObservations | Measure-Object elapsedSeconds -Minimum).Minimum } else { $null }
    maximumElapsedSeconds = if ($observations.Count -gt 0) { ($orderedObservations | Measure-Object elapsedSeconds -Maximum).Maximum } else { $null }
    displaySubsystemCounts = @($observations | ForEach-Object { $_.displaySubsystemCount } | Sort-Object -Unique)
    runningDisplaySubsystemCounts = @($observations | ForEach-Object { $_.runningDisplaySubsystemCount } | Sort-Object -Unique)
    inputSubsystemCounts = @($observations | ForEach-Object { $_.inputSubsystemCount } | Sort-Object -Unique)
    runningInputSubsystemCounts = @($observations | ForEach-Object { $_.runningInputSubsystemCount } | Sort-Object -Unique)
    cameraStereoEnabledValues = @($observations | ForEach-Object { $_.cameraStereoEnabled } | Sort-Object -Unique)
    headTrackedValues = @($observations | ForEach-Object { $_.headTracked } | Sort-Object -Unique)
    leftHandTrackedValues = @($observations | ForEach-Object { $_.leftHandTracked } | Sort-Object -Unique)
    rightHandTrackedValues = @($observations | ForEach-Object { $_.rightHandTracked } | Sort-Object -Unique)
    firstSample = if ($orderedObservations.Count -gt 0) { $orderedObservations[0] } else { $null }
    lastSample = if ($orderedObservations.Count -gt 0) { $orderedObservations[$orderedObservations.Count - 1] } else { $null }
    classification = if ($observations.Count -eq 0) { 'NO_DECODED_XR_SAMPLE' } elseif (@($observations | Where-Object { $_.runningDisplaySubsystemCount -gt 0 -or $_.runningInputSubsystemCount -gt 0 -or $_.cameraStereoEnabled -or $_.headTracked -or $_.leftHandTracked -or $_.rightHandTracked }).Count -gt 0) { 'XR_RUNTIME_SIGNAL_OBSERVED_HUMAN_CHECK_REQUIRED' } else { 'UNITY_TELEMETRY_WITHOUT_RUNNING_XR_OR_TRACKING' }
    status = if ($parseErrors.Count -eq 0) { 'PASSED' } else { 'PARSE_ERRORS' }
}
[IO.File]::WriteAllText($reportPath, ($summary | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
Write-Output ('Decode status: ' + $summary.status)
Write-Output ('Evidence: ' + $reportPath)
Write-Output ('Classification: ' + $summary.classification)
