[CmdletBinding()]
param(
    [switch]$Approved
)

$ErrorActionPreference = 'Stop'

if (-not $Approved) {
    throw 'Windows Player is not authorized. Obtain explicit approval for Documents\Windows-Player-Request.md, then pass -Approved.'
}

$workspaceRoot = [System.IO.Path]::GetFullPath('D:\VR_PICO')
foreach ($incidentRelativePath in @(
    'Documents\TestEvidence\M1-ExternalWriteIncident.pending.json',
    'Documents\TestEvidence\M1-Rebuild2-ExternalWriteIncident.pending.json'
)) {
    if (Test-Path -LiteralPath (Join-Path $workspaceRoot $incidentRelativePath)) {
        throw 'Unity-related execution is stopped after an external-write incident. Resolve the exact pending scope before a Player launch.'
    }
}
$buildDirectory = [System.IO.Path]::GetFullPath((Join-Path $workspaceRoot '.agent_tmp\M1-WindowsFresh'))
$playerExecutable = [System.IO.Path]::GetFullPath((Join-Path $buildDirectory 'Jiangnan.exe'))
$unityPlayerLibrary = [System.IO.Path]::GetFullPath((Join-Path $buildDirectory 'UnityPlayer.dll'))
$dataDirectory = [System.IO.Path]::GetFullPath((Join-Path $buildDirectory 'Jiangnan_Data'))
$monoDirectory = [System.IO.Path]::GetFullPath((Join-Path $buildDirectory 'MonoBleedingEdge'))
$logDirectory = [System.IO.Path]::GetFullPath((Join-Path $workspaceRoot 'Logs\Player'))
$playerLog = [System.IO.Path]::GetFullPath((Join-Path $logDirectory 'M1-Windows.log'))
$temporaryDirectory = [System.IO.Path]::GetFullPath((Join-Path $workspaceRoot '.agent_tmp\player\temp'))
$workspaceRootWithSeparator = $workspaceRoot.TrimEnd('\') + '\'

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)

    $fullPath = [System.IO.Path]::GetFullPath($Path)
    if ($fullPath -ne $workspaceRoot -and -not $fullPath.StartsWith($workspaceRootWithSeparator, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the authorized workspace: $fullPath"
    }

    $currentPath = $fullPath
    while ($currentPath) {
        if (Test-Path -LiteralPath $currentPath) {
            $pathEntry = Get-Item -LiteralPath $currentPath -Force
            if (($pathEntry.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing a reparse point in a Player path: $currentPath"
            }
        }

        if ($currentPath -eq $workspaceRoot) {
            break
        }

        $currentPath = [System.IO.Path]::GetDirectoryName($currentPath)
    }
}

foreach ($path in @($buildDirectory, $playerExecutable, $unityPlayerLibrary, $dataDirectory, $monoDirectory, $logDirectory, $playerLog, $temporaryDirectory)) {
    Assert-WorkspacePath -Path $path
}

if (-not (Test-Path -LiteralPath $workspaceRoot -PathType Container)) {
    throw "Workspace root not found: $workspaceRoot"
}
if (-not (Test-Path -LiteralPath $buildDirectory -PathType Container)) {
    throw "Windows M1 build directory not found: $buildDirectory"
}
if (-not (Test-Path -LiteralPath $playerExecutable -PathType Leaf)) {
    throw "Windows Player executable not found: $playerExecutable"
}
if (-not (Test-Path -LiteralPath $unityPlayerLibrary -PathType Leaf)) {
    throw "Required UnityPlayer.dll not found: $unityPlayerLibrary"
}
foreach ($requiredDirectory in @($dataDirectory, $monoDirectory)) {
    if (-not (Test-Path -LiteralPath $requiredDirectory -PathType Container)) {
        throw "Required Player companion directory not found: $requiredDirectory"
    }
}

foreach ($scanRoot in @($buildDirectory, $logDirectory, $temporaryDirectory)) {
    if (Test-Path -LiteralPath $scanRoot -PathType Container) {
        foreach ($entry in Get-ChildItem -LiteralPath $scanRoot -Force -Recurse -ErrorAction Stop) {
            if (($entry.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing a Player input/output tree containing a reparse point: $($entry.FullName)"
            }
        }
    }
}

[System.IO.Directory]::CreateDirectory($logDirectory) | Out-Null
[System.IO.Directory]::CreateDirectory($temporaryDirectory) | Out-Null
Assert-WorkspacePath -Path $logDirectory
Assert-WorkspacePath -Path $temporaryDirectory

$playerArguments = @(
    '-logFile', $playerLog,
    '-screen-fullscreen', '0',
    '-screen-width', '1280',
    '-screen-height', '800',
    '-force-d3d11'
)

$processEnvironment = @{
    TEMP = $temporaryDirectory
    TMP = $temporaryDirectory
}
$previousEnvironment = @{}
foreach ($name in $processEnvironment.Keys) {
    $previousEnvironment[$name] = [System.Environment]::GetEnvironmentVariable($name, 'Process')
}

try {
    foreach ($name in $processEnvironment.Keys) {
        [System.Environment]::SetEnvironmentVariable($name, $processEnvironment[$name], 'Process')
    }

    $playerProcess = Start-Process -FilePath $playerExecutable -ArgumentList $playerArguments -WorkingDirectory $buildDirectory -WindowStyle Normal -PassThru
}
finally {
    foreach ($name in $previousEnvironment.Keys) {
        [System.Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
    }
}

Write-Output ("M1 Windows Player started with PID " + $playerProcess.Id)
Write-Output "Player log: $playerLog"
