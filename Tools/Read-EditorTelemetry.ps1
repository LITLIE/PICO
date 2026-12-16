[CmdletBinding()]
param(
    [Parameter(Mandatory)][AllowEmptyCollection()][AllowEmptyString()][string[]]$Lines,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{32}$')][string]$ExpectedBuildGuid
)

# Also used on saved logs, without connecting to the headset.
$ErrorActionPreference = 'Stop'
$groups = @{}
$issues = [Collections.Generic.List[string]]::new()
$samples = [Collections.Generic.List[object]]::new()
$fragments = 0
$legacy = 0
$maxBytes = 0
$utf8 = [Text.UTF8Encoding]::new($false,$true)
function Add-VerifiedSample($Value) {
    if ($Value.buildGuid -ine $ExpectedBuildGuid -or $Value.sessionId -notmatch '^[0-9a-f]{32}$' -or
        $Value.intervalSeconds -le 0 -or $Value.elapsedSeconds -lt $Value.intervalSeconds -or
        $null -eq $Value.head -or $null -eq $Value.left -or $null -eq $Value.right) {
        throw 'Wrong build, missing device state or invalid sample clock.'
    }
    $samples.Add($Value)
}
foreach ($line in $Lines) {
    if ($line -cnotmatch 'JIANGNAN_ACCEPTANCE_(CHUNK|SAMPLE)\s+(.+)$') { continue }
    $format = $Matches[1]
    $json = $Matches[2]
    if ($format -eq 'SAMPLE') {
        $legacy++
        try { Add-VerifiedSample ($json | ConvertFrom-Json -ErrorAction Stop) }
        catch { $issues.Add("Incomplete or invalid legacy sample $legacy") }
        continue
    }
    $fragments++
    $maxBytes = [Math]::Max($maxBytes,$utf8.GetByteCount($Matches[0]))
    try {
        $part = $json | ConvertFrom-Json -ErrorAction Stop
        if ($part.sessionId -cnotmatch '^[0-9a-f]{32}$' -or $part.sample -lt 1 -or $part.count -lt 1 -or $part.count -gt 32 -or
            $null -eq $part.part -or $part.part -lt 0 -or $part.part -ge $part.count -or
            $part.data -cnotmatch '^[a-zA-Z0-9+/]{1,640}={0,2}$') { throw 'Bad fragment metadata.' }
        $key = "$($part.sessionId)/$($part.sample)"
        if (!$groups.ContainsKey($key)) { $groups[$key] = [Collections.Generic.List[object]]::new() }
        $groups[$key].Add($part)
    } catch { $issues.Add("Malformed fragment $fragments") }
}
foreach ($key in $groups.Keys) {
    try {
        $parts = @($groups[$key] | Sort-Object part)
        $encoded = [Text.StringBuilder]::new()
        for ($index = 0; $index -lt $parts.Count; $index++) {
            $chunk = $parts[$index]
            if ($chunk.part -ne $index -or $chunk.count -ne $parts.Count) { throw 'Missing, repeated or conflicting part.' }
            [void]$encoded.Append($chunk.data)
        }
        $decoded = $utf8.GetString([Convert]::FromBase64String($encoded.ToString())) | ConvertFrom-Json -ErrorAction Stop
        if ("$($decoded.sessionId)/$($decoded.sample)" -cne $key) { throw 'Session or sequence mismatch.' }
        Add-VerifiedSample $decoded
    } catch { $issues.Add("Rejected sample $key") }
}

function Get-MetricStats([double[]]$Values) {
    if (!$Values.Count) { return $null }
    [Array]::Sort($Values)
    [ordered]@{ count=$Values.Count; minimum=$Values[0]; median=$Values[[Math]::Ceiling(.5 * $Values.Count) - 1]
        p95=$Values[[Math]::Ceiling(.95 * $Values.Count) - 1]; maximum=$Values[-1] }
}

$sorted = @($samples | Sort-Object sessionId,elapsedSeconds)
$sessions = @(foreach ($group in $sorted | Group-Object sessionId) {
    $rows = @($group.Group)
    $duration = 0.0
    $frameCount = 0.0
    $continuous = 0.0
    $longest = 0.0
    $gaps = 0
    $prior = $null
    foreach ($row in $rows) {
        $duration += $row.intervalSeconds
        $frameCount += $row.updateCadenceHz * $row.intervalSeconds
        if ($prior -and (($row.sample -and $row.sample -ne $prior.sample + 1) -or
            [Math]::Abs($row.elapsedSeconds - $row.intervalSeconds - $prior.elapsedSeconds) -gt .05)) {
            $gaps++
            $continuous = 0.0
        }
        if ($row.focused -and $row.displayRunning -and $row.stereo -and $row.ready -and $row.head.trackedAvailable -and $row.head.tracked) {
            $continuous += $row.intervalSeconds
            $longest = [Math]::Max($longest,$continuous)
        } else { $continuous = 0.0 }
        $prior = $row
    }
    $last = $rows[-1]
    [ordered]@{
        sessionId=$group.Name; samples=$rows.Count; observedSeconds=$duration; gaps=$gaps
        longestContinuousTrackedSeconds=$longest; weightedUpdateHz=$frameCount / $duration
        displayHz=Get-MetricStats @($rows | Where-Object { $_.refreshRateAvailable -and $_.refreshRateHz -gt 0 } | ForEach-Object refreshRateHz)
        cpuMs=Get-MetricStats @($rows | Where-Object { $_.frameTimingAvailable -and $_.cpuMilliseconds -gt 0 } | ForEach-Object cpuMilliseconds)
        gpuMs=Get-MetricStats @($rows | Where-Object { $_.frameTimingAvailable -and $_.gpuMilliseconds -gt 0 } | ForEach-Object gpuMilliseconds)
        xrGpuMs=Get-MetricStats @($rows | Where-Object { $_.xrGpuAvailable -and $_.xrGpuMilliseconds -gt 0 } | ForEach-Object xrGpuMilliseconds)
        longestUpdateIntervalMs=($rows | Measure-Object longestFrameMilliseconds -Maximum).Maximum
        sampledUnityPeakBytes=($rows | Measure-Object unityAllocatedBytes -Maximum).Maximum
        firstUnityBytes=$rows[0].unityAllocatedBytes; lastUnityBytes=$last.unityAllocatedBytes
        firstResidentModels=$rows[0].residentModels; lastResidentModels=$last.residentModels
        peakActiveTiles=($rows | Measure-Object activeTiles -Maximum).Maximum
        peakDetailedObjects=($rows | Measure-Object detailedObjects -Maximum).Maximum
        lastJoinMs=if ($null -ne $last.lastJoinMilliseconds -and $last.lastJoinMilliseconds -ge 0) { $last.lastJoinMilliseconds }
    }
})
[pscustomobject]@{
    expectedBuildGuid=$ExpectedBuildGuid; legacyLines=$legacy; fragments=$fragments; maximumFragmentBytes=$maxBytes
    issues=@($issues); sessions=$sessions; samples=$sorted
}
