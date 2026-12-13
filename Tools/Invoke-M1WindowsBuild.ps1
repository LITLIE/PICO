[CmdletBinding()]
param([ValidateSet('M1','M2')][string]$Stage = 'M1')

$ErrorActionPreference = 'Stop'

$workspaceRoot = [System.IO.Path]::GetFullPath('D:\VR_PICO')
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
foreach ($incidentRelativePath in @(
    'Documents\TestEvidence\M1-ExternalWriteIncident.pending.json',
    'Documents\TestEvidence\M1-Rebuild2-ExternalWriteIncident.pending.json'
)) {
    if (Test-Path -LiteralPath (Join-Path $workspaceRoot $incidentRelativePath)) {
        throw 'Unity execution is stopped after an external-write incident. Resolve the exact new path scope with the user before another run.'
    }
}
$unityExecutable = Join-Path $workspaceRoot '..\unity\2022.3.34f1c1\Editor\Unity.exe'
$projectPath = Join-Path $workspaceRoot 'Project'
$editorLog = Join-Path $workspaceRoot ("Logs\Unity-$Stage-$runId.log")
$crashReportPath = Join-Path $workspaceRoot 'Logs\Crashes'
$temporaryRoot = Join-Path $workspaceRoot '.agent_tmp\unity'
$cacheRoot = Join-Path $workspaceRoot '.agent_cache\upm'
$resolvedUnityExecutable = [System.IO.Path]::GetFullPath($unityExecutable)
$resolvedProjectPath = [System.IO.Path]::GetFullPath($projectPath)
$resolvedLogPath = [System.IO.Path]::GetFullPath($editorLog)
$resolvedCrashReportPath = [System.IO.Path]::GetFullPath($crashReportPath)
$resolvedTemporaryRoot = [System.IO.Path]::GetFullPath($temporaryRoot)
$resolvedCacheRoot = [System.IO.Path]::GetFullPath($cacheRoot)
$resolvedBuildOutput = [System.IO.Path]::GetFullPath((Join-Path $workspaceRoot ("Builds\Windows\$Stage")))
$rootWithSeparator = $workspaceRoot.TrimEnd('\') + '\'

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)

    $fullPath = [System.IO.Path]::GetFullPath($Path)
    if ($fullPath -ne $workspaceRoot -and -not $fullPath.StartsWith($rootWithSeparator, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the authorized workspace: $fullPath"
    }

    $currentPath = $fullPath
    while ($currentPath) {
        if (Test-Path -LiteralPath $currentPath) {
            $pathEntry = Get-Item -LiteralPath $currentPath -Force
            if (($pathEntry.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing a reparse point in an output path: $currentPath"
            }
        }

        if ($currentPath -eq $workspaceRoot) {
            break
        }

        $currentPath = [System.IO.Path]::GetDirectoryName($currentPath)
    }
}

foreach ($targetPath in @($resolvedProjectPath, $resolvedLogPath, $resolvedCrashReportPath, $resolvedTemporaryRoot, $resolvedCacheRoot, $resolvedBuildOutput)) {
    Assert-WorkspacePath -Path $targetPath
}

foreach ($scanRoot in @($resolvedProjectPath, $resolvedTemporaryRoot, $resolvedCacheRoot, $resolvedBuildOutput, (Split-Path -Parent $resolvedLogPath))) {
    if (Test-Path -LiteralPath $scanRoot -PathType Container) {
        foreach ($pathEntry in Get-ChildItem -LiteralPath $scanRoot -Recurse -Force -ErrorAction Stop) {
            if (($pathEntry.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing an output tree containing a reparse point: $($pathEntry.FullName)"
            }
        }
    }
}

foreach ($directoryPath in @(
    (Split-Path -Parent $resolvedLogPath),
    $resolvedCrashReportPath,
    (Join-Path $resolvedTemporaryRoot 'temp'),
    $resolvedCacheRoot,
    (Join-Path $resolvedCacheRoot 'npm'),
    (Join-Path $resolvedCacheRoot 'packages')
)) {
    $resolvedDirectoryPath = [System.IO.Path]::GetFullPath($directoryPath)
    Assert-WorkspacePath -Path $resolvedDirectoryPath

    [System.IO.Directory]::CreateDirectory($resolvedDirectoryPath) | Out-Null
}

$processEnvironment = @{
    TEMP = (Join-Path $resolvedTemporaryRoot 'temp')
    TMP = (Join-Path $resolvedTemporaryRoot 'temp')
    UPM_CACHE_ROOT = $resolvedCacheRoot
    UPM_NPM_CACHE_PATH = (Join-Path $resolvedCacheRoot 'npm')
    UPM_CACHE_PATH = (Join-Path $resolvedCacheRoot 'packages')
}
$previousEnvironment = @{}
foreach ($name in $processEnvironment.Keys) {
    $previousEnvironment[$name] = [System.Environment]::GetEnvironmentVariable($name, 'Process')
    [System.Environment]::SetEnvironmentVariable($name, $processEnvironment[$name], 'Process')
}

try {
    if (-not (Test-Path -LiteralPath $resolvedUnityExecutable -PathType Leaf)) {
        throw "Unity Editor executable not found: $resolvedUnityExecutable"
    }

    if (-not (Test-Path -LiteralPath $resolvedProjectPath -PathType Container)) {
        throw "Unity project folder not found: $resolvedProjectPath"
    }

    $unityArguments = @(
        '-batchmode',
        '-nographics',
        '-quit',
        '-projectPath', $resolvedProjectPath,
        '-buildTarget', 'Win64',
        '-executeMethod', $(if ($Stage -eq 'M2') { 'Jiangnan.Editor.BuildAutomation.BuildWindowsRoomGraybox' } else { 'Jiangnan.Editor.BuildAutomation.BuildWindowsGraybox' }),
        '-logFile', $resolvedLogPath,
        '-crash-report-folder', $resolvedCrashReportPath
    )

    $unityProcess = Start-Process -FilePath $resolvedUnityExecutable -ArgumentList $unityArguments -WorkingDirectory $workspaceRoot -WindowStyle Hidden -PassThru
    Write-Output ("Unity build process started with PID " + $unityProcess.Id)
    $unityProcess.WaitForExit()
    $unityExitCode = $unityProcess.ExitCode
}
finally {
    foreach ($name in $previousEnvironment.Keys) {
        [System.Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
    }
}

if ($unityExitCode -ne 0) {
    throw "Unity returned exit code $unityExitCode. Read the in-workspace log at $resolvedLogPath."
}

if (-not (Test-Path -LiteralPath $resolvedLogPath -PathType Leaf)) {
    throw "Unity returned success without creating its requested in-workspace log: $resolvedLogPath"
}

$logContents = Get-Content -LiteralPath $resolvedLogPath -Raw
$compilerErrors = @([regex]::Matches($logContents, '(?im)^.*\berror CS\d+\s*:.*$') | ForEach-Object Value)
if ($compilerErrors.Count -gt 0) {
    throw ("Unity log contains C# compiler errors despite its process return code:`n" + ($compilerErrors -join "`n"))
}

if ($logContents -notmatch 'Build Finished, Result:\s*Success\.') {
    throw "Unity did not record a successful Unity BuildPipeline result in $resolvedLogPath."
}

Write-Output "Unity $Stage graybox build passed; unique log: $resolvedLogPath"
