function Get-UnityAndroidLogValidation {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][AllowEmptyString()][string]$Text,
        [switch]$RequireBuildSuccess
    )

    $compilerErrors = @([regex]::Matches($Text, '(?im)^[^\r\n]*\berror CS\d+[ \t]*:[^\r\n]*\r?$') | ForEach-Object Value)
    $exceptionLines = @([regex]::Matches($Text, '(?im)^[ \t]*(?:\[[^\]\r\n]{1,80}\][ \t]*)*(?:Unhandled[ \t]+)?(?:[A-Za-z_]\w*\.)*(?:[A-Za-z_]\w*Exception|Exception)[ \t]*:[^\r\n]*\r?$') | ForEach-Object Value)
    $validationErrors = @([regex]::Matches($Text, '(?im)^[ \t]*(?:\[[^\]\r\n]{1,80}\][ \t]*)*(?:PXR SDK validation failed:|There are unresolved PXR configuration errors|There are unresolved OpenXR configuration errors|Error building Player|Build Finished, Result:[ \t]*(?:Failed|Cancelled)\b|Aborting batchmode due to failure)[^\r\n]*\r?$') | ForEach-Object Value)
    $successObserved = [regex]::IsMatch($Text, '(?im)^[ \t]*Build Finished, Result:[ \t]*Success\.[ \t]*\r?$')
    $failureReasons = [Collections.Generic.List[string]]::new()
    if ($compilerErrors.Count -gt 0) { $failureReasons.Add('C# compiler errors: ' + $compilerErrors.Count) }
    if ($exceptionLines.Count -gt 0) { $failureReasons.Add('Logged exceptions: ' + $exceptionLines.Count) }
    if ($validationErrors.Count -gt 0) { $failureReasons.Add('SDK/build validation errors: ' + $validationErrors.Count) }
    if ($RequireBuildSuccess -and -not $successObserved) { $failureReasons.Add('BuildPipeline success marker missing') }
    return [pscustomobject][ordered]@{
        accepted = $failureReasons.Count -eq 0
        requireBuildSuccess = [bool]$RequireBuildSuccess
        buildPipelineSuccessObserved = $successObserved
        compilerErrorCount = $compilerErrors.Count
        exceptionCount = $exceptionLines.Count
        validationErrorCount = $validationErrors.Count
        failureReasons = @($failureReasons)
        compilerErrors = $compilerErrors
        exceptionLines = $exceptionLines
        validationErrors = $validationErrors
    }
}

function Assert-UnityAndroidLogValidation {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]$Validation,
        [Parameter(Mandatory = $true)][string]$Phase,
        [Parameter(Mandatory = $true)][string]$LogPath
    )

    if (-not $Validation.accepted) {
        $details = @($Validation.compilerErrors) + @($Validation.exceptionLines) + @($Validation.validationErrors)
        $excerpt = @($details | Select-Object -First 8) -join [Environment]::NewLine
        throw "Unity Android phase $Phase failed log validation: $($Validation.failureReasons -join '; '). Log: $LogPath`n$excerpt"
    }
}
