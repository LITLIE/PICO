param([Parameter(Mandatory = $true)][string]$UnityBuildLog)

$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$rootPrefix = $workspaceRoot.TrimEnd('\') + '\'
$buildRoot = Join-Path $workspaceRoot 'Builds\Windows\M2'
$executablePath = Join-Path $buildRoot 'Jiangnan.exe'
$assemblyPath = Join-Path $buildRoot 'Jiangnan_Data\Managed\Assembly-CSharp.dll'
$testEvidenceRoot = Join-Path $workspaceRoot 'Documents\TestEvidence'
$buildLog = [IO.Path]::GetFullPath($UnityBuildLog)
$manifestPath = Join-Path $testEvidenceRoot 'M2-BuildManifest-Current.json'
$sourceTestPath = Join-Path $testEvidenceRoot 'M2-OfflineCoreTests.json'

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

foreach ($path in @($buildRoot, $executablePath, $assemblyPath, $buildLog, $sourceTestPath, $testEvidenceRoot, $manifestPath)) {
    Assert-WorkspacePath $path
}

if (-not (Test-Path -LiteralPath $buildRoot -PathType Container) -or
    -not (Test-Path -LiteralPath $executablePath -PathType Leaf) -or
    -not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
    throw 'The current M2 Player or one of its required files is missing.'
}

$buildLogText = Get-Content -LiteralPath $buildLog -Raw
if ($buildLogText -notmatch 'Build Finished, Result:\s*Success\.' -or
    [regex]::Matches($buildLogText, '(?im)^.*\berror CS\d+\s*:.*$').Count -ne 0) {
    throw 'The selected Unity log does not prove a clean successful M2 build.'
}

$latestM2Run = Get-ChildItem -LiteralPath (Join-Path $testEvidenceRoot 'M2-Players') -Filter 'Run-*.json' -File |
    Sort-Object LastWriteTimeUtc -Descending | ForEach-Object {
        $candidate = Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json
        if ($candidate.status -eq 'PASSED') { [pscustomobject]@{ File = $_; Report = $candidate } }
    } | Select-Object -First 1
$latestUndoRun = Get-ChildItem -LiteralPath (Join-Path $testEvidenceRoot 'M3-UndoPlayers') -Filter 'Run-*.json' -File |
    Sort-Object LastWriteTimeUtc -Descending | ForEach-Object {
        $candidate = Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json
        if ($candidate.status -eq 'PASSED') { [pscustomobject]@{ File = $_; Report = $candidate } }
    } | Select-Object -First 1
$latestEditorRun = Get-ChildItem -LiteralPath (Join-Path $testEvidenceRoot 'M3-Editor') -Filter 'Run-*.json' -File |
    Sort-Object LastWriteTimeUtc -Descending | ForEach-Object {
        $candidate = Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json
        if ($candidate.status -eq 'PASSED') { [pscustomobject]@{ File = $_; Report = $candidate } }
    } | Select-Object -First 1

if ($null -eq $latestM2Run -or $null -eq $latestUndoRun -or $null -eq $latestEditorRun) {
    throw 'Passing M2, undo and offline-editor runtime reports are all required before creating the current checkpoint manifest.'
}
$buildGuid = $latestM2Run.Report.buildGuid
if ([string]::IsNullOrWhiteSpace($buildGuid) -or
    $latestUndoRun.Report.buildGuid -ne $buildGuid -or
    $latestEditorRun.Report.playerBuildGuid -ne $buildGuid) {
    throw 'The selected M2, undo and editor Player reports must reference the same build GUID.'
}

$executableSha256 = (Get-FileHash -LiteralPath $executablePath -Algorithm SHA256).Hash
$assemblySha256 = (Get-FileHash -LiteralPath $assemblyPath -Algorithm SHA256).Hash
if ($latestUndoRun.Report.buildSha256 -ne $executableSha256 -or
    $latestUndoRun.Report.managedAssemblySha256 -ne $assemblySha256 -or
    $latestEditorRun.Report.playerBuildSha256 -ne $executableSha256 -or
    $latestEditorRun.Report.managedAssemblySha256 -ne $assemblySha256) {
    throw 'One or more runtime reports reference a different executable or managed assembly hash.'
}

$buildFiles = @(Get-ChildItem -LiteralPath $buildRoot -Recurse -File -Force -ErrorAction Stop | ForEach-Object {
    $relativePath = [IO.Path]::GetRelativePath($buildRoot, $_.FullName).Replace('\', '/')
    [ordered]@{
        path = $relativePath
        bytes = $_.Length
        sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
    }
})
$buildBytes = [long](($buildFiles | ForEach-Object { [long]$_.bytes } | Measure-Object -Sum).Sum)

foreach ($entry in Get-ChildItem -LiteralPath $buildRoot -Recurse -Force -ErrorAction Stop) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a link in the build package: $($entry.FullName)" }
}

$m2RunPath = [IO.Path]::GetRelativePath($workspaceRoot, $latestM2Run.File.FullName).Replace('\', '/')
$undoRunPath = [IO.Path]::GetRelativePath($workspaceRoot, $latestUndoRun.File.FullName).Replace('\', '/')
$editorRunPath = [IO.Path]::GetRelativePath($workspaceRoot, $latestEditorRun.File.FullName).Replace('\', '/')
$manifest = [ordered]@{
    kind = 'Current intermediate Windows Player build and desktop runtime evidence'
    status = 'PASSED_INTERMEDIATE_DESKTOP_CHECKPOINT'
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    buildGuid = $buildGuid
    unity = '2022.3.34f1c1'
    unityRevision = '1e17368ca73f'
    platform = 'StandaloneWindows64'
    backend = 'Mono'
    picoDevice = 'NOT_EXECUTED_NO_PHYSICAL_DEVICE'
    unityBuildLog = [IO.Path]::GetRelativePath($workspaceRoot, $buildLog).Replace('\', '/')
    unityBuildLogSha256 = (Get-FileHash -LiteralPath $buildLog -Algorithm SHA256).Hash
    dualPlayerEvidence = $m2RunPath
    dualPlayerEvidenceSha256 = (Get-FileHash -LiteralPath $latestM2Run.File.FullName -Algorithm SHA256).Hash
    undoEvidence = $undoRunPath
    undoEvidenceSha256 = (Get-FileHash -LiteralPath $latestUndoRun.File.FullName -Algorithm SHA256).Hash
    editorSmokeEvidence = $editorRunPath
    editorSmokeEvidenceSha256 = (Get-FileHash -LiteralPath $latestEditorRun.File.FullName -Algorithm SHA256).Hash
    offlineCoreEvidence = [IO.Path]::GetRelativePath($workspaceRoot, $sourceTestPath).Replace('\', '/')
    offlineCoreEvidenceSha256 = (Get-FileHash -LiteralPath $sourceTestPath -Algorithm SHA256).Hash
    executableSha256 = $executableSha256
    assemblySha256 = $assemblySha256
    buildFileCount = $buildFiles.Count
    buildBytes = $buildBytes
    buildFiles = $buildFiles
}

[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
Write-Output ("Current M2 manifest written: $manifestPath")
Write-Output ("Build GUID: $buildGuid; files: $($buildFiles.Count); bytes: $buildBytes")
