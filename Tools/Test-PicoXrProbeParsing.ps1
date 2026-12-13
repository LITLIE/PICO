[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$workspaceRoot = 'D:\VR_PICO'
$scriptPath = Join-Path $workspaceRoot 'Tools\Invoke-PicoEmulatorApkSmoke.ps1'
$reportPath = Join-Path $workspaceRoot 'Documents\TestEvidence\PicoXrProbeParserTests.json'
$tokens = $null
$parseErrors = $null
$scriptAst = [Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count -gt 0) { throw ($parseErrors.Message -join "`n") }
$startupFunctionAst = $scriptAst.Find({
    param($node)
    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Get-GardenStartupEvidence'
}, $true)
if ($null -eq $startupFunctionAst) { throw 'The production Android startup evidence classifier was not found.' }
. ([scriptblock]::Create($startupFunctionAst.Extent.Text))
$callbackFunctionAst = $scriptAst.Find({
    param($node)
    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Get-GardenSceneCallbacks'
}, $true)
if ($null -eq $callbackFunctionAst) { throw 'The production Garden callback classifier was not found.' }
. ([scriptblock]::Create($callbackFunctionAst.Extent.Text))
$probeBranch = $scriptAst.Find({
    param($node)
    $node -is [Management.Automation.Language.IfStatementAst] -and
        $node.Clauses[0].Item2.Extent.Text.Contains('$xrChunksBySample = @{}')
}, $true)
if ($null -eq $probeBranch) { throw 'The production XR chunk parsing branch was not found.' }
$bodyText = $probeBranch.Clauses[0].Item2.Extent.Text
$parseBody = [scriptblock]::Create($bodyText.Substring(1, $bodyText.Length - 2))
$checks = [Collections.Generic.List[object]]::new()

function Require-ParserCheck {
    param([string]$Name, [bool]$Passed)
    $checks.Add([ordered]@{ name = $Name; passed = $Passed })
    if (-not $Passed) { throw "XR parser check failed: $Name" }
}

function Invoke-ParseFixture {
    param([string]$Text)
    $PicoGardenRoomCandidate = $false
    $report = [ordered]@{ xrProbeParseErrors = @() }
    $logcat = [pscustomobject]@{ standardOutput = $Text }
    $failure = $null
    try { & $parseBody }
    catch { $failure = $_.Exception.Message }
    return [pscustomobject]@{ report = $report; failure = $failure }
}

$sample = [ordered]@{
    buildGuid = 'offline-fixture-not-a-real-build'
    elapsedSeconds = 2.0
    sampleCount = 1
    displaySubsystemCount = 0
    runningDisplaySubsystemCount = 0
    inputSubsystemCount = 0
    runningInputSubsystemCount = 0
    cameraStereoEnabled = $false
    headTracked = $false
    headPositionAvailable = $false
    headPositionMeters = @{ x = 0.0; y = 0.0; z = 0.0 }
    headRotationAvailable = $false
    headRotation = @{ x = 0.0; y = 0.0; z = 0.0; w = 0.0 }
    leftHandTracked = $false
    leftHandPositionAvailable = $false
    leftHandPositionMeters = @{ x = 0.0; y = 0.0; z = 0.0 }
    leftTriggerAvailable = $false
    leftTrigger = 0.0
    leftThumbstickAvailable = $false
    leftThumbstick = @{ x = 0.0; y = 0.0 }
    rightHandTracked = $false
    rightHandPositionAvailable = $false
    rightHandPositionMeters = @{ x = 0.0; y = 0.0; z = 0.0 }
    rightTriggerAvailable = $false
    rightTrigger = 0.0
    rightThumbstickAvailable = $false
    rightThumbstick = @{ x = 0.0; y = 0.0 }
}

function ConvertTo-ProbeLines {
    param($Observation)
    $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($Observation | ConvertTo-Json -Depth 5 -Compress)))
    $chunkCount = [int][Math]::Ceiling($encoded.Length / 640.0)
    $lines = [Collections.Generic.List[string]]::new()
    for ($partIndex = 0; $partIndex -lt $chunkCount; $partIndex++) {
        $offset = $partIndex * 640
        $chunk = [ordered]@{
            sample = $Observation.sampleCount
            part = $partIndex
            count = $chunkCount
            data = $encoded.Substring($offset, [Math]::Min(640, $encoded.Length - $offset))
        }
        $lines.Add('12-09 00:00:00.000  9999  9999 I Unity   : JIANGNAN_XR_CHUNK ' + ($chunk | ConvertTo-Json -Compress))
    }
    return $lines.ToArray()
}

$validLines = @(ConvertTo-ProbeLines $sample)
$result = Invoke-ParseFixture ($validLines -join "`n")
Require-ParserCheck 'Complete flat-schema sample reconstructs without parse errors' ($null -eq $result.failure -and $result.report.xrProbeMarkerCount -eq 1 -and $result.report.xrProbeParseErrors.Count -eq 0)
Require-ParserCheck 'No-XR fixture cannot become a tracking pass' ($result.report.xrGuestRuntimeClassification -eq 'UNITY_GUEST_RUNNING_BUT_OPENXR_DISPLAY_NOT_OBSERVED' -and -not $result.report.xrHeadTrackingObserved)
$result = Invoke-ParseFixture (($validLines | Select-Object -Skip 1) -join "`n")
Require-ParserCheck 'Missing chunk is rejected' ($null -ne $result.failure -and $result.report.xrProbeParseErrors.Count -gt 0)
$duplicateLines = @($validLines)
$duplicateLines[1] = $validLines[0]
$result = Invoke-ParseFixture ($duplicateLines -join "`n")
Require-ParserCheck 'Duplicate part index is rejected' ($null -ne $result.failure -and $result.report.xrProbeParseErrors.Count -gt 0)
$result = Invoke-ParseFixture ('JIANGNAN_XR_CHUNK {"sample":1,"part":0,"count":1,"data":"not valid base64!"}')
Require-ParserCheck 'Invalid Base64 is rejected' ($null -ne $result.failure -and $result.report.xrProbeParseErrors.Count -gt 0)
$wrongIdentity = $validLines -replace '"sample":1', '"sample":2'
$result = Invoke-ParseFixture ($wrongIdentity -join "`n")
Require-ParserCheck 'Encoded sample identity mismatch is rejected' ($null -ne $result.failure -and $result.report.xrProbeParseErrors.Count -gt 0)
$result = Invoke-ParseFixture '12-09 00:00:00.000 1274 1751 I OpenXR-Loader: xrCreateInstance succeeded'
Require-ParserCheck 'Unrelated system XR success cannot supply Guest probe evidence' ($null -ne $result.failure -and $result.report.xrProbeMarkerCount -eq 0)
$nativeStartup = Get-GardenStartupEvidence -LogText "12-09 00:00:00.000 9999 9999 I IL2CPP : JNI_OnLoad`n12-09 00:00:00.001 9999 9999 W Activity: onResume com.unity3d.player.UnityPlayerActivity" -ResumedActivity $true
Require-ParserCheck 'Activity resume plus IL2CPP JNI load proves native startup only' ($nativeStartup.appNativeStartupObserved -and -not $nativeStartup.unityEngineLogObserved -and $nativeStartup.evidenceKind -eq 'RESUMED_UNITYPLAYER_ACTIVITY_AND_IL2CPP_JNI_ONLOAD')
$engineStartup = Get-GardenStartupEvidence -LogText '12-09 00:00:00.000 9999 9999 I Unity : Initialize engine version' -ResumedActivity $true
Require-ParserCheck 'Unity engine marker is separate from native startup' ($engineStartup.unityEngineLogObserved -and $engineStartup.unityStartupObserved -and -not $engineStartup.appNativeStartupObserved)
$activityOnly = Get-GardenStartupEvidence -LogText '12-09 00:00:00.000 9999 9999 W Activity: onResume com.unity3d.player.UnityPlayerActivity' -ResumedActivity $true
Require-ParserCheck 'Activity lifecycle alone does not prove Unity or IL2CPP startup' (-not $activityOnly.unityStartupObserved -and -not $activityOnly.appNativeStartupObserved)
$sample.runningDisplaySubsystemCount = 1
$sample.runningInputSubsystemCount = 1
$sample.headTracked = $true
$sample.leftHandTracked = $true
$result = Invoke-ParseFixture ((ConvertTo-ProbeLines $sample) -join "`n")
Require-ParserCheck 'Synthetic positive fixture retains observed flags without claiming hardware acceptance' ($null -eq $result.failure -and $result.report.xrDisplayObservedRunning -and $result.report.xrInputObservedRunning -and $result.report.xrHeadTrackingObserved -and $result.report.xrControllerTrackingObserved)
$recordedLog = Join-Path $workspaceRoot 'Logs\PicoEmulator\ApkLogcat-20261209T021629240Z.log'
$result = Invoke-ParseFixture ([IO.File]::ReadAllText($recordedLog))
Require-ParserCheck 'Recorded Probe3 Guest log reconstructs seven no-XR samples' ($null -eq $result.failure -and $result.report.xrProbeMarkerCount -eq 7 -and $result.report.xrProbeParseErrors.Count -eq 0 -and -not $result.report.xrDisplayObservedRunning -and -not $result.report.xrInputObservedRunning)
$fixtureGuid = '00112233445566778899aabbccddeeff'
$callbackText = @(
    "Unity: JIANGNAN_GARDEN_CALLBACK scene_awake build=$fixtureGuid scene=M4-PicoGardenRoom focused=False",
    "Unity: JIANGNAN_GARDEN_CALLBACK scene_start build=$fixtureGuid scene=M4-PicoGardenRoom focused=True",
    'Unity: JIANGNAN_GARDEN_CALLBACK stereo_camera_render_callback build=ffeeccbbaa9988776655443322110000 scene=M4-PicoGardenRoom focused=True',
    "Unity: JIANGNAN_GARDEN_CALLBACK stereo_camera_render_callback build=$fixtureGuid scene=Probe focused=True") -join "`n"
$callbacks = @(Get-GardenSceneCallbacks -LogText $callbackText -ExpectedBuildGuid $fixtureGuid)
Require-ParserCheck 'Garden callbacks bind exact build and scene without inferring a stereo frame' ($callbacks.Count -eq 2 -and $callbacks[0].stage -eq 'scene_awake' -and -not $callbacks[0].focused -and $callbacks[1].stage -eq 'scene_start' -and $callbacks[1].focused)
Require-ParserCheck 'No Garden callbacks attributed without an exact expected build GUID' (@(Get-GardenSceneCallbacks -LogText $callbackText -ExpectedBuildGuid '').Count -eq 0)
$output = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = 'PASSED'
    boundary = 'Offline PowerShell production-parser fixtures and an existing Guest log; no Unity, ADB, emulator, input or physical-device execution.'
    productionScriptSha256 = (Get-FileHash -LiteralPath $scriptPath -Algorithm SHA256).Hash
    fixtureScriptSha256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
    recordedLog = [IO.Path]::GetRelativePath($workspaceRoot, $recordedLog)
    recordedLogSha256 = (Get-FileHash -LiteralPath $recordedLog -Algorithm SHA256).Hash
    checks = @($checks)
}
[IO.File]::WriteAllText($reportPath, ($output | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
Write-Output ('XR probe parser offline checks passed: ' + $checks.Count)
