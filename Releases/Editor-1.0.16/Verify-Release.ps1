[CmdletBinding()]
param(
    [string]$ReleaseDirectory = 'D:\VR_PICO\Releases\Editor-1.0.16',
    [string]$OutputReportPath
)

$ErrorActionPreference = 'Stop'
$releaseRoot = [IO.Path]::GetFullPath($ReleaseDirectory)
$releasePrefix = $releaseRoot.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
$manifestPath = Join-Path $releaseRoot 'ReleaseManifest.json'
$checksumsPath = Join-Path $releaseRoot 'SHA256SUMS.txt'

function Resolve-ReleaseFile([string]$RelativePath) {
    $resolved = [IO.Path]::GetFullPath((Join-Path $releaseRoot $RelativePath))
    if (!$resolved.StartsWith($releasePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "File leaves the release directory: $RelativePath"
    }
    $ancestor = $resolved
    while ($ancestor -and $ancestor -ne $releaseRoot) {
        if ((Test-Path -LiteralPath $ancestor) -and
            ((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Linked release content: $RelativePath"
        }
        $ancestor = [IO.Path]::GetDirectoryName($ancestor)
    }
    return $resolved
}

function Read-ReleaseJson([string]$RelativePath) {
    Get-Content -LiteralPath (Resolve-ReleaseFile $RelativePath) -Raw | ConvertFrom-Json
}

function Assert-ArchiveFiles([string]$ArchivePath, [object[]]$ExpectedFiles) {
    $expected = @{}
    foreach ($file in $ExpectedFiles) { $expected.Add($file.path.Replace('\', '/'), $file.sha256) }
    $archive = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
    $seen = @{}
    try {
        foreach ($entry in $archive.Entries) {
            if (!$entry.Name) { continue }
            $name = $entry.FullName.Replace('\', '/')
            if (!$expected.ContainsKey($name)) { throw "Unexpected archive file: $name" }
            $seen.Add($name, $true)
            $stream = $entry.Open()
            try { $sha256 = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($sha256 -ine $expected[$name]) { throw "Archive hash differs: $name" }
        }
        if ($seen.Count -ne $expected.Count) { throw "Archive file count differs: $ArchivePath" }
    }
    finally { $archive.Dispose() }
    return $seen.Count
}

$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$checksumFiles = @{}
foreach ($line in Get-Content -LiteralPath $checksumsPath) {
    if ($line -notmatch '^([a-fA-F0-9]{64})  (.+)$') { throw "Invalid SHA256SUMS entry: $line" }
    $relative = $Matches[2]
    $hash = $Matches[1]
    $checksumFiles.Add($relative, $hash)
    $path = Resolve-ReleaseFile $relative
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $hash) {
        throw "Release file hash differs: $relative"
    }
}
foreach ($file in $manifest.files) {
    $path = Resolve-ReleaseFile $file.path
    if (!$checksumFiles.ContainsKey($file.path) -or $checksumFiles[$file.path] -ine $file.sha256 -or
        (Get-Item -LiteralPath $path).Length -ne $file.bytes) { throw "Manifest file differs: $($file.path)" }
}

$stageResults = foreach ($stage in $manifest.stages) {
    $parity = Read-ReleaseJson "$($stage.evidence)/BuildParity.json"
    $windows = Read-ReleaseJson "$($stage.evidence)/WindowsPackage.json"
    $runtime = Read-ReleaseJson "$($stage.evidence)/FreshDirectorySmoke/FreshDirectorySmoke.json"
    $storage = Read-ReleaseJson "$($stage.evidence)/Storage/Acceptance.json"
    if ($parity.status -ne 'PASSED' -or !$parity.sourceMatchesBothBuilds -or !$parity.sourceMatchesSyntheticRun -or
        $windows.status -ne 'PASSED' -or $runtime.status -notlike 'PASSED*' -or $storage.status -notlike 'PASSED*' -or
        !$parity.apk.signatureV2 -or !$parity.apk.zipalign4 -or !$parity.apk.certificateMatchesV12 -or
        $stage.versionCode -ne $parity.apk.versionCode -or
        !$runtime.originalWorkSlotUnchanged -or !$storage.formalWorkSlotUnchanged -or
        $runtime.ownedProcessesRemaining -or $storage.ownedProcessesRemaining -or $runtime.cases.Count -ne 5) {
        throw "Stage evidence failed: $($stage.id)"
    }
    foreach ($case in $runtime.cases) {
        if ($case.status -ne 'PASSED' -or $case.processExitCode -ne 0 -or $case.buildGuid -ne $parity.windowsBuildGuid) {
            throw "Runtime identity differs: $($stage.id) $($case.role)"
        }
    }
    foreach ($case in @($storage.writeProcess, $storage.readProcess)) {
        if ($case.status -ne 'PASSED' -or $case.exitCode -ne 0 -or $case.buildGuid -ne $parity.windowsBuildGuid) {
            throw "Storage identity differs: $($stage.id)"
        }
    }
    $windowsCount = Assert-ArchiveFiles (Resolve-ReleaseFile $stage.windows) $windows.files
    $projectFiles = (Read-ReleaseJson "$($stage.evidence)/WindowsBuild.json").sourceInventory
    $androidFiles = (Read-ReleaseJson "$($stage.evidence)/AndroidBuild.json").sourceInventory
    $projectMap = @{}
    foreach ($file in $projectFiles) { $projectMap.Add($file.path.Replace('\', '/'), $file.sha256) }
    if ($projectMap.Count -ne $androidFiles.Count -or $projectMap.Count -ne $parity.sourceFiles) {
        throw "Project count differs: $($stage.id)"
    }
    foreach ($file in $androidFiles) {
        if ($projectMap[$file.path.Replace('\', '/')] -ine $file.sha256) { throw "Platform source mismatch: $($file.path)" }
    }
    $source = [IO.Compression.ZipFile]::OpenRead((Resolve-ReleaseFile $stage.source))
    try {
        $sourceCount = 0
        foreach ($entry in $source.Entries) {
            $name = $entry.FullName.Replace('\', '/')
            if (!$name.StartsWith('Project/')) { continue }
            $projectPath = $name.Substring(8)
            if (!$projectMap.ContainsKey($projectPath)) { continue }
            $stream = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($hash -ine $projectMap[$projectPath]) { throw "Frozen source mismatch: $name" }
            $sourceCount++
        }
        if ($sourceCount -ne $projectMap.Count) { throw "Frozen source count differs: $($stage.id)" }
    }
    finally { $source.Dispose() }
    $apk = [IO.Compression.ZipFile]::OpenRead((Resolve-ReleaseFile $stage.apk))
    try {
        foreach ($required in $parity.apk.checkedEntries) {
            $entry = $apk.GetEntry($required.path)
            if (!$entry -or $entry.Length -ne $required.bytes) { throw "APK entry differs: $($required.path)" }
            $stream = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($hash -ine $required.sha256) { throw "APK entry hash differs: $($required.path)" }
        }
    }
    finally { $apk.Dispose() }
    [ordered]@{
        stage = $stage.id
        windowsBuildGuid = $parity.windowsBuildGuid
        androidBuildGuid = $parity.apk.guid
        androidVersionCode = $parity.apk.versionCode
        projectFilesCompared = $sourceCount
        windowsZipFilesCompared = $windowsCount
        playerProcessesPassed = 7
    }
}
$result = [ordered]@{
    status = 'PASSED'
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    checksumFilesVerified = $checksumFiles.Count
    artifacts = $manifest.artifacts.Count
    stages = @($stageResults)
    scope = 'Offline release hashes, archive contents and recorded software evidence'
    physicalAcceptance = '用户按随包验收表执行'
}
if ($OutputReportPath) {
    $reportPath = Resolve-ReleaseFile $OutputReportPath
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($reportPath))
    $result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $reportPath -Encoding utf8NoBOM
}
[pscustomobject]$result
