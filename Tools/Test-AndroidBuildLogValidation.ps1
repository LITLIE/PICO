[CmdletBinding()]
param(
    [string]$HistoricalLogPath = (Join-Path ([IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))) 'Logs\PicoIntegrationClean\Unity-Android-Build-20261209T062440669Z.log')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$workspaceRoot = 'D:\VR_PICO'
$testRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\')
$helperPath = Join-Path $PSScriptRoot 'AndroidBuildLogValidation.ps1'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$reportPath = Join-Path $workspaceRoot ('Documents\TestEvidence\AndroidBuildLogValidationTests-' + $runId + '.json')
$historicalLogPath = [IO.Path]::GetFullPath($HistoricalLogPath)
$expectedHistoricalLogHash = '6E1F4B3D23A0A6384BBAAB34338CEB89985FFFB984B89F8D3CF3CD82F98CF919'
$checks = [Collections.Generic.List[object]]::new()
$report = [ordered]@{
    kind = 'Offline Unity Android build-log gate fixtures and preserved build-log regression; no Unity, ADB, Player, or device execution'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    status = 'NOT_EXECUTED'
    helperPath = [IO.Path]::GetRelativePath($workspaceRoot, $helperPath)
    helperSha256 = (Get-FileHash -LiteralPath $helperPath -Algorithm SHA256).Hash
    testScriptSha256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
    historicalLogPath = if ($historicalLogPath.StartsWith($workspaceRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { [IO.Path]::GetRelativePath($workspaceRoot, $historicalLogPath) } else { $historicalLogPath }
    historicalLogSha256 = $null
    historicalValidation = $null
    checks = @()
    errors = @()
}

function Require-LogCheck {
    param([string]$Name, [bool]$Passed)
    $checks.Add([ordered]@{ name = $Name; passed = $Passed })
    if (-not $Passed) { throw "Android build-log validation test failed: $Name" }
}

try {
    . $helperPath
    $success = 'Build Finished, Result: Success.'
    $healthyBuild = "Unity Editor 2022.3.34f1c1`nBuild complete`n$success"
    $healthy = Get-UnityAndroidLogValidation -Text $healthyBuild -RequireBuildSuccess
    Require-LogCheck 'Healthy BuildPipeline success is accepted' ($healthy.accepted -and $healthy.buildPipelineSuccessObserved)
    $prepare = Get-UnityAndroidLogValidation -Text 'JIANGNAN_PICO_OPENXR_PREPARED'
    Require-LogCheck 'Preparation does not require a BuildPipeline success marker' ($prepare.accepted -and -not $prepare.requireBuildSuccess)
    $missingSuccess = Get-UnityAndroidLogValidation -Text 'Build was started.' -RequireBuildSuccess
    Require-LogCheck 'Required BuildPipeline success cannot be missing' (-not $missingSuccess.accepted -and $missingSuccess.failureReasons -contains 'BuildPipeline success marker missing')
    $compiler = Get-UnityAndroidLogValidation -Text "Assets/Build.cs(3,2): error CS0103: Missing symbol`n$success" -RequireBuildSuccess
    Require-LogCheck 'C# compiler errors override a success marker' (-not $compiler.accepted -and $compiler.compilerErrorCount -eq 1)
    $nullReference = Get-UnityAndroidLogValidation -Text "NullReferenceException: Object reference not set to an instance of an object`n  at Unity.XR.PXR.Editor.PXR_BuildProcessor.OnPreprocessBuild`n$success" -RequireBuildSuccess
    Require-LogCheck 'Preprocess NullReferenceException overrides a success marker' (-not $nullReference.accepted -and $nullReference.exceptionCount -eq 1)
    $invalidOperation = Get-UnityAndroidLogValidation -Text "System.InvalidOperationException: Invalid state`n$success" -RequireBuildSuccess
    Require-LogCheck 'Namespaced InvalidOperationException is rejected' (-not $invalidOperation.accepted -and $invalidOperation.exceptionCount -eq 1)
    $buildFailed = Get-UnityAndroidLogValidation -Text "UnityEditor.Build.BuildFailedException: Invalid configuration`n$success" -RequireBuildSuccess
    Require-LogCheck 'Namespaced BuildFailedException is rejected' (-not $buildFailed.accepted -and $buildFailed.exceptionCount -eq 1)
    $unhandled = Get-UnityAndroidLogValidation -Text "Unhandled Exception: System.Exception: callback failed`n$success" -RequireBuildSuccess
    Require-LogCheck 'Unhandled exception header is rejected' (-not $unhandled.accepted -and $unhandled.exceptionCount -eq 1)
    $sdkError = Get-UnityAndroidLogValidation -Text "PXR SDK validation failed: stereo settings missing`n$success" -RequireBuildSuccess
    Require-LogCheck 'PXR SDK validation failure is rejected' (-not $sdkError.accepted -and $sdkError.validationErrorCount -eq 1)
    $unresolved = Get-UnityAndroidLogValidation -Text "There are unresolved PXR configuration errors`n$success" -RequireBuildSuccess
    Require-LogCheck 'Unresolved PXR configuration errors are rejected' (-not $unresolved.accepted -and $unresolved.validationErrorCount -eq 1)
    $failureMarker = Get-UnityAndroidLogValidation -Text "Build Finished, Result: Failed.`n$success" -RequireBuildSuccess
    Require-LogCheck 'Contradictory failed and successful build markers are rejected' (-not $failureMarker.accepted -and $failureMarker.validationErrorCount -eq 1)
    $resources = @(
        ' 0.1 kb 0.0% Packages/com.unity.inputsystem/InputSystem/Utilities/ExceptionHelpers.cs',
        ' 0.1 kb 0.0% Packages/vendor/JsonException.cs',
        ' 0.1 kb 0.0% Packages/vendor/System.InvalidOperationException.cs',
        ' 0.1 kb 0.0% Assets/NullReferenceException.cs',
        'UnityEngine.DebugLogHandler:LogException(Exception, Object)',
        $success
    ) -join "`n"
    $resourceListing = Get-UnityAndroidLogValidation -Text $resources -RequireBuildSuccess
    Require-LogCheck 'Resource filenames and stack method names alone do not become exceptions' ($resourceListing.accepted -and $resourceListing.exceptionCount -eq 0)
    $assertThrows = $false
    try { Assert-UnityAndroidLogValidation -Validation $nullReference -Phase 'FixturePhase' -LogPath 'D:\VR_PICO\fixture.log' }
    catch { $assertThrows = $_.Exception.Message.Contains('Logged exceptions: 1') -and $_.Exception.Message.Contains('FixturePhase') }
    Require-LogCheck 'Failed validation stops the wrapper with its phase and cause' $assertThrows
    if (Test-Path -LiteralPath $historicalLogPath -PathType Leaf) {
        $historicalHash = (Get-FileHash -LiteralPath $historicalLogPath -Algorithm SHA256).Hash
        $report.historicalLogSha256 = $historicalHash
        Require-LogCheck 'Historical mixed-exception log has the recorded immutable hash' ($historicalHash -ceq $expectedHistoricalLogHash)
        $historical = Get-UnityAndroidLogValidation -Text ([IO.File]::ReadAllText($historicalLogPath)) -RequireBuildSuccess
        $report.historicalValidation = $historical
        Require-LogCheck 'Actual CleanProbe success log is rejected for its build callback exception' (-not $historical.accepted -and $historical.buildPipelineSuccessObserved -and $historical.exceptionCount -ge 1 -and @($historical.exceptionLines | Where-Object { $_ -match '^NullReferenceException:' }).Count -eq 1)
    }
    else {
        $report.historicalLogUnavailable = $true
        $report.historicalValidation = [ordered]@{ status = 'OPTIONAL_FIXTURE_NOT_PRESENT_IN_SOURCE_EXPORT'; expectedSha256 = $expectedHistoricalLogHash }
        $checks.Add([ordered]@{ name = 'Historical mixed-exception log is optional when excluded from source export'; passed = $true; skipped = $true })
    }
    foreach ($fileName in @('AndroidBuildLogValidation.ps1', 'Invoke-PicoIntegrationCleanOpenXrBuild.ps1', 'Invoke-PicoIntegrationOpenXrBuild.ps1', 'Invoke-PicoGardenRoomBuild.ps1', 'Test-AndroidBuildLogValidation.ps1')) {
        $tokens = $null
        $parseErrors = $null
        $scriptPath = Join-Path $PSScriptRoot $fileName
        $null = [Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$tokens, [ref]$parseErrors)
        Require-LogCheck ("PowerShell syntax: $fileName") ($parseErrors.Count -eq 0)
    }
    $report.status = 'PASSED'
}
catch {
    $report.status = 'FAILED'
    $report.errors += $_.Exception.ToString()
    throw
}
finally {
    $report.checks = @($checks)
    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
    Write-Output ('Android build-log gate checks: ' + $report.status + ' (' + $checks.Count + ')')
    Write-Output ('Evidence: ' + $reportPath)
}
