[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$rootPrefix = $workspaceRoot.TrimEnd('\') + '\'
$buildRoot = Join-Path $workspaceRoot 'Builds\Windows\M2'
$executable = Join-Path $buildRoot 'Jiangnan.exe'
$logRoot = Join-Path $workspaceRoot 'Logs\Player'
$temporaryRoot = Join-Path $workspaceRoot '.agent_tmp\player\temp'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$playerLog = Join-Path $logRoot ("M2-Visible-$runId.log")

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
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a reparse point: $current" }
        }
        if ($current -eq $workspaceRoot) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

foreach ($path in @($buildRoot, $executable, $logRoot, $temporaryRoot, $playerLog)) { Assert-WorkspacePath $path }
foreach ($directory in @($logRoot, $temporaryRoot)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) { throw 'Current M2 Player does not exist.' }
foreach ($entry in Get-ChildItem -LiteralPath $buildRoot -Recurse -Force) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing a Player directory containing a link.' }
}

$oldTemp = $env:TEMP
$oldTmp = $env:TMP
try {
    $env:TEMP = $temporaryRoot
    $env:TMP = $temporaryRoot
    $arguments = @('-logFile', $playerLog, '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '800', '-force-d3d11')
    $process = Start-Process -FilePath $executable -ArgumentList $arguments -WorkingDirectory $buildRoot -WindowStyle Normal -PassThru
}
finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
}

[ordered]@{
    pid = $process.Id
    executable = $executable
    log = [IO.Path]::GetRelativePath($workspaceRoot, $playerLog)
    buildGuid = (Get-ChildItem -LiteralPath (Join-Path $workspaceRoot 'Documents\TestEvidence\M2-Players') -Filter 'host-*.json' -File |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1 | ForEach-Object { (Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json).buildGuid })
    executableSha256 = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash
} | ConvertTo-Json -Compress
