[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$SourceCheckpointDirectory,
    [Parameter(Mandatory = $true)][string]$ExtractedSourceDirectory,
    [Parameter(Mandatory = $true)][string]$CoreReportPath,
    [Parameter(Mandatory = $true)][string]$WindowsBuildReportPath,
    [Parameter(Mandatory = $true)][string]$WindowsCheckpointDirectory
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspace.TrimEnd('\') + '\'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')

function Resolve-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($workspacePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path escaped the authorized workspace: $resolved"
    }
    $ancestor = $resolved
    while ($ancestor) {
        if (Test-Path -LiteralPath $ancestor) {
            $item = Get-Item -LiteralPath $ancestor -Force
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a reparse point: $ancestor" }
        }
        if ($ancestor -eq $workspace) { break }
        $ancestor = [IO.Path]::GetDirectoryName($ancestor)
    }
    return $resolved
}

function Resolve-ChildPath {
    param([string]$Root, [string]$Relative)
    if ([string]::IsNullOrWhiteSpace($Relative) -or [IO.Path]::IsPathRooted($Relative) -or
        $Relative.Contains(':') -or ($Relative.Replace('\', '/').Split('/') -contains '..')) {
        throw "Unsafe relative path: $Relative"
    }
    $resolved = Resolve-WorkspacePath (Join-Path $Root $Relative.Replace('/', '\'))
    if (-not $resolved.StartsWith($Root.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Relative path escaped its root: $Relative"
    }
    return $resolved
}

function Assert-Condition {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw $Message }
}

function Read-Json {
    param([string]$Path)
    return Get-Content -LiteralPath (Resolve-WorkspacePath $Path) -Raw | ConvertFrom-Json
}

function Get-Sha256 {
    param([string]$Path)
    return (Get-FileHash -LiteralPath (Resolve-WorkspacePath $Path) -Algorithm SHA256).Hash
}

function Assert-FileHash {
    param([string]$Path, [string]$Sha256, [Nullable[long]]$Bytes)
    Assert-Condition (Test-Path -LiteralPath $Path -PathType Leaf) "Required file is missing: $Path"
    if ($null -ne $Bytes) { Assert-Condition ((Get-Item -LiteralPath $Path).Length -eq $Bytes) "File length mismatch: $Path" }
    Assert-Condition ((Get-Sha256 $Path) -eq $Sha256) "SHA-256 mismatch: $Path"
}

function Assert-FileSet {
    param([string]$Root, [object[]]$Entries, [switch]$AllowPackageLocalRuntimeData)
    $expected = @{}
    foreach ($entry in $Entries) {
        $key = $entry.path.Replace('\', '/')
        Assert-Condition (-not $expected.ContainsKey($key)) "Duplicate inventory path: $key"
        $expected[$key] = $true
        Assert-FileHash (Resolve-ChildPath $Root $key) $entry.sha256 $entry.bytes
    }
    $actualFiles = @(Get-ChildItem -LiteralPath $Root -File -Recurse -Force)
    $runtimeDataFiles = [Collections.Generic.List[object]]::new()
    $expectedActualCount = 0
    foreach ($file in $actualFiles) {
        $relative = [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\', '/')
        if ($expected.ContainsKey($relative)) { $expectedActualCount++; continue }
        if ($AllowPackageLocalRuntimeData -and $relative -match '^UserData/Works/[0-9a-fA-F]{32}/(?:manifest\.json|scene\.json|scene\.previous\.json)$') {
            $runtimeDataFiles.Add([ordered]@{path=$relative;bytes=$file.Length;sha256=Get-Sha256 $file.FullName})
            continue
        }
        Assert-Condition $false "Unexpected file under $Root : $relative"
    }
    Assert-Condition ($expectedActualCount -eq $expected.Count) "Missing or unexpected packaged file count under $Root"
    return @($runtimeDataFiles)
}

function Assert-ZipInventory {
    param([string]$Path, [object[]]$Entries)
    $expected = @{}
    foreach ($entry in $Entries) {
        Assert-Condition (-not $expected.ContainsKey($entry.path)) "Duplicate ZIP inventory entry: $($entry.path)"
        $expected[$entry.path] = $entry
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $seen = @{}
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName.EndsWith('/')) { continue }
            $key = $entry.FullName.Replace('\', '/')
            Assert-Condition (-not $seen.ContainsKey($key)) "Duplicate ZIP entry: $key"
            Assert-Condition ($expected.ContainsKey($key)) "Unexpected ZIP entry: $key"
            $seen[$key] = $true
            $stream = $entry.Open()
            $algorithm = [Security.Cryptography.SHA256]::Create()
            try { $hash = [Convert]::ToHexString($algorithm.ComputeHash($stream)) }
            finally { $algorithm.Dispose(); $stream.Dispose() }
            Assert-Condition ($entry.Length -eq $expected[$key].bytes -and $hash -eq $expected[$key].sha256) "ZIP entry mismatch: $key"
        }
        Assert-Condition ($seen.Count -eq $expected.Count) "ZIP inventory count mismatch: $Path"
    }
    finally { $archive.Dispose() }
}

function Assert-ChecksumFile {
    param([string]$Root)
    $checksumPath = Resolve-ChildPath $Root 'SHA256SUMS.txt'
    $seen = @{}
    foreach ($line in Get-Content -LiteralPath $checksumPath) {
        Assert-Condition ($line -match '^([0-9A-Fa-f]{64})  (.+)$') "Malformed checksum record under $Root"
        $hash = $Matches[1]
        $relative = $Matches[2]
        Assert-Condition (-not $seen.ContainsKey($relative)) "Duplicate checksum record: $relative"
        $seen[$relative] = $true
        Assert-FileHash (Resolve-ChildPath $Root $relative) $hash $null
    }
    return $seen.Count
}

function Copy-EvidenceFile {
    param([string]$Source, [string]$Relative)
    $target = Resolve-ChildPath $destination $Relative
    [IO.Directory]::CreateDirectory((Split-Path -Parent $target)) | Out-Null
    Copy-Item -LiteralPath $Source -Destination $target
    Assert-FileHash $target (Get-Sha256 $Source) (Get-Item -LiteralPath $Source).Length
}

$sourceRoot = Resolve-WorkspacePath $SourceCheckpointDirectory
$extractedRoot = Resolve-WorkspacePath $ExtractedSourceDirectory
$corePath = Resolve-WorkspacePath $CoreReportPath
$buildPath = Resolve-WorkspacePath $WindowsBuildReportPath
$windowsRoot = Resolve-WorkspacePath $WindowsCheckpointDirectory
$destination = Resolve-ChildPath $sourceRoot ('PostExportVerification-' + $runId)
Assert-Condition (-not (Test-Path -LiteralPath $destination)) "Verification destination already exists: $destination"
$sourceInfoPath = Resolve-ChildPath $sourceRoot 'SOURCE_BUILD_INFO.json'
$sourceInventoryPath = Resolve-ChildPath $sourceRoot 'SOURCE_INVENTORY.json'
$sourceExtractionPath = Resolve-ChildPath $sourceRoot 'SourceExtractionCheck.json'
$sourceArchivePath = Resolve-ChildPath $sourceRoot 'SourceProject-NONFINAL.zip'
$historicalPaths = @($sourceInfoPath, $sourceInventoryPath, $sourceExtractionPath, $sourceArchivePath, (Resolve-ChildPath $sourceRoot 'README_源码检查点.md'))
$historicalHashes = @($historicalPaths | ForEach-Object { [ordered]@{path=[IO.Path]::GetFileName($_);sha256=Get-Sha256 $_;bytes=(Get-Item -LiteralPath $_).Length} })
$priorChecksumHash = Get-Sha256 (Resolve-ChildPath $sourceRoot 'SHA256SUMS.txt')
$report = [ordered]@{
    verifiedUtc = [DateTime]::UtcNow.ToString('o')
    status = 'NOT_COMPLETED'
    boundary = 'Post-export verification of an extracted-source Windows-only rebuild and scripted Windows runtime evidence. Historical source metadata and ZIP remain unchanged. Not bit-identical builds, Android reproducibility, visible GUI, real LAN, PICO 4, XR, comfort, performance, original-art or final V1 acceptance.'
    sourceCheckpoint = [IO.Path]::GetRelativePath($workspace, $sourceRoot).Replace('\', '/')
    extractedSourceDirectory = [IO.Path]::GetRelativePath($workspace, $extractedRoot).Replace('\', '/')
    windowsCheckpoint = [IO.Path]::GetRelativePath($workspace, $windowsRoot).Replace('\', '/')
    preservedHistoricalInputs = $historicalHashes
    sourceChecksumFileBeforeSupplementSha256 = $priorChecksumHash
    androidRebuildFromArchive = 'NOT_EXECUTED'
    physicalPico4 = 'NOT_EXECUTED_NO_DEVICE'
    fullReproducibilityEstablished = $false
    bitIdenticalBuildClaim = $false
    finalV1Release = $false
    failure = $null
}
$failure = $null
$freshRuntimeDataFiles = @()
[IO.Directory]::CreateDirectory($destination) | Out-Null
try {
    $sourceChecksumCount = Assert-ChecksumFile $sourceRoot
    $sourceInfo = Read-Json $sourceInfoPath
    $inventory = Read-Json $sourceInventoryPath
    $extraction = Read-Json $sourceExtractionPath
    $core = Read-Json $corePath
    $build = Read-Json $buildPath
    $windowsInfo = Read-Json (Resolve-ChildPath $windowsRoot 'BUILD_INFO.json')
    $packageExtraction = Read-Json (Resolve-ChildPath $windowsRoot 'Evidence/PackageExtraction.json')
    $smoke = Read-Json (Resolve-ChildPath $windowsRoot 'Evidence/FreshDirectorySmoke.json')
    $launcher = Read-Json (Resolve-ChildPath $windowsRoot 'Evidence/ControlledLauncher/Launch.json')
    $launcherRuntime = Read-Json (Resolve-ChildPath $windowsRoot 'Evidence/ControlledLauncher/RuntimeReport.json')
    Assert-FileHash $sourceArchivePath $sourceInfo.sourceArchiveSha256 $sourceInfo.sourceArchiveBytes
    Assert-Condition ($extraction.sourceArchiveSha256 -eq $sourceInfo.sourceArchiveSha256) 'Historical extraction and source archive hashes disagree.'
    $sourceEntries = @($inventory.sourceFiles | ForEach-Object { [ordered]@{path=$_.archivePath;bytes=$_.bytes;sha256=$_.sha256AfterCopy} })
    Assert-Condition ($sourceEntries.Count -eq $sourceInfo.sourceFileCount) 'Source inventory count disagrees with historical export metadata.'
    foreach ($entry in $inventory.sourceFiles) { Assert-Condition ($entry.sha256Before -eq $entry.sha256AfterCopy) "Source copy mismatch: $($entry.archivePath)" }
    $archiveEntries = $sourceEntries + @([ordered]@{path='SOURCE_INVENTORY.json';bytes=(Get-Item -LiteralPath $sourceInventoryPath).Length;sha256=Get-Sha256 $sourceInventoryPath})
    Assert-ZipInventory $sourceArchivePath $archiveEntries
    Assert-FileSet $extractedRoot $archiveEntries
    $archiveMap = @{}
    foreach ($entry in $sourceEntries) { $archiveMap[$entry.path] = $entry }
    Assert-Condition ((Resolve-WorkspacePath $core.sourceDirectory) -eq $extractedRoot) 'Core tests did not use the stated extracted source directory.'
    Assert-Condition ($core.status -eq 'PASSED' -and @($core.diagnostics).Count -eq 0 -and @($core.passedChecks).Count -gt 0) 'Extracted-source core tests did not pass cleanly.'
    foreach ($entry in $core.sourceHashes) {
        $key = $entry.path.Replace('\', '/')
        Assert-Condition ($archiveMap.ContainsKey($key) -and $archiveMap[$key].sha256 -eq $entry.sha256) "Core input differs from archived source: $key"
    }
    $recordedProject = Resolve-ChildPath $workspace $build.sourceProject
    Assert-Condition ($recordedProject -eq (Resolve-ChildPath $extractedRoot 'Project')) 'Windows build used a different source project.'
    Assert-Condition ($build.buildPipelineSuccess -and $build.unityExitCode -eq 0 -and $build.compilerErrorCount -eq 0 -and
        $build.picoRuntimeFileCount -eq 0 -and -not $build.picoIntegrationPackageReferenced -and $build.mainAndCloneProjectSettingsMatch) 'Windows build did not meet its clean-build checks.'
    $expectedProjectEntries = @($sourceEntries | Where-Object { $_.path -match '^Project/(Assets|Packages|ProjectSettings)/' })
    Assert-Condition (@($build.sourceInventory).Count -eq $expectedProjectEntries.Count) 'Windows build source count differs from the archive Project tree.'
    $buildSourcePaths = @{}
    foreach ($entry in $build.sourceInventory) {
        $key = 'Project/' + $entry.path.Replace('\', '/')
        Assert-Condition (-not $buildSourcePaths.ContainsKey($key)) "Duplicate Windows source input: $key"
        $buildSourcePaths[$key] = $true
        Assert-Condition ($archiveMap.ContainsKey($key) -and $archiveMap[$key].sha256 -eq $entry.sha256 -and $archiveMap[$key].bytes -eq $entry.bytes) "Windows build input differs from archived source: $key"
    }
    foreach ($entry in $expectedProjectEntries) { Assert-Condition ($buildSourcePaths.ContainsKey($entry.path)) "Archived project input absent from the build report: $($entry.path)" }
    $unityLog = Resolve-ChildPath $workspace $build.unityLog
    Assert-FileHash $unityLog $build.unityLogSha256 $null
    Assert-FileHash (Resolve-ChildPath $windowsRoot 'Evidence/InputBuildManifest.json') (Get-Sha256 $buildPath) $null
    Assert-Condition ($windowsInfo.inputBuildManifestSha256 -eq (Get-Sha256 $buildPath)) 'Windows package references a different build manifest.'
    $buildOutput = Split-Path -Parent (Resolve-ChildPath $workspace $build.output)
    Assert-FileSet $buildOutput @($build.files)
    $buildFileMap = @{}
    foreach ($entry in $build.files) { $buildFileMap[$entry.path] = $entry }
    foreach ($entry in $build.files) { Assert-FileHash (Resolve-ChildPath (Resolve-ChildPath $windowsRoot 'Windows') $entry.path) $entry.sha256 $entry.bytes }
    Assert-Condition ($windowsInfo.playerFileCount -eq @($build.files).Count -and $packageExtraction.playerFiles -eq @($build.files).Count) 'Packaged Player file counts disagree.'
    Assert-Condition ($windowsInfo.executableSha256 -eq $buildFileMap['Jiangnan.exe'].sha256 -and
        $windowsInfo.managedAssemblySha256 -eq $buildFileMap['Jiangnan_Data/Managed/Assembly-CSharp.dll'].sha256) 'Packaged Player version hashes disagree.'
    $windowsZip = Resolve-ChildPath $windowsRoot $windowsInfo.packageZip
    Assert-FileHash $windowsZip $windowsInfo.packageZipSha256 $windowsInfo.packageZipBytes
    Assert-Condition ($packageExtraction.zipSha256 -eq $windowsInfo.packageZipSha256) 'Windows extraction evidence references a different ZIP.'
    Assert-ZipInventory $windowsZip @($packageExtraction.allFiles)
    Assert-FileSet (Resolve-ChildPath $windowsRoot 'Windows') @($packageExtraction.allFiles)
    $freshWindowsRoot = Resolve-ChildPath $workspace $packageExtraction.freshRoot
    $freshRuntimeDataFiles = @(Assert-FileSet $freshWindowsRoot @($packageExtraction.allFiles) -AllowPackageLocalRuntimeData)
    Assert-Condition ($smoke.status -eq 'PASSED_NONFINAL_FRESH_DIRECTORY_SCRIPTED_SMOKES' -and $smoke.originalWorkSlotUnchanged -and $smoke.ownedProcessesRemaining -eq 0 -and @($smoke.cases).Count -eq 5) 'Fresh-directory Windows runtime checks did not pass completely.'
    Assert-Condition ($smoke.executableSha256 -eq $windowsInfo.executableSha256 -and $smoke.managedAssemblySha256 -eq $windowsInfo.managedAssemblySha256) 'Runtime smoke references a different Player.'
    $runtimeSummaries = @()
    foreach ($case in $smoke.cases) {
        Assert-Condition ($case.status -eq 'PASSED' -and $case.processExitCode -eq 0 -and $case.buildGuid -eq $windowsInfo.buildGuid) "Runtime case failed or has a different build GUID: $($case.label)"
        $casePath = Resolve-ChildPath (Resolve-ChildPath $windowsRoot 'Evidence') $case.copiedReport
        $caseLog = Resolve-ChildPath (Resolve-ChildPath $windowsRoot 'Evidence') $case.log
        Assert-FileHash $casePath $case.runtimeReportSha256 $null
        Assert-FileHash $caseLog $case.logSha256 $null
        $runtime = Read-Json $casePath
        Assert-Condition ($runtime.status -eq 'PASSED' -and $runtime.buildGuid -eq $windowsInfo.buildGuid -and $runtime.role -eq $case.role -and $runtime.finalState.revision -eq $case.finalRevision) "Runtime report metadata mismatch: $($case.label)"
        $runtimeSummaries += [ordered]@{label=$case.label;role=$runtime.role;buildGuid=$runtime.buildGuid;revision=$runtime.finalState.revision;checks=@($runtime.checks).Count;reportSha256=$case.runtimeReportSha256;logSha256=$case.logSha256}
    }
    Assert-Condition ($launcher.processExitCode -eq 0 -and $launcherRuntime.status -eq 'PASSED' -and $launcherRuntime.buildGuid -eq $windowsInfo.buildGuid -and
        $launcher.executableSha256 -eq $windowsInfo.executableSha256 -and $launcher.managedAssemblySha256 -eq $windowsInfo.managedAssemblySha256) 'Controlled extracted launcher references a different or failing Player.'
    $windowsChecksumCount = Assert-ChecksumFile $windowsRoot
    foreach ($entry in $historicalHashes) { Assert-FileHash (Resolve-ChildPath $sourceRoot $entry.path) $entry.sha256 $entry.bytes }
    Copy-EvidenceFile $corePath 'Evidence/CoreTests.json'
    Copy-EvidenceFile $buildPath 'Evidence/WindowsBuild.json'
    Copy-EvidenceFile $unityLog 'Evidence/UnityBuild.log'
    Copy-EvidenceFile $PSCommandPath 'Verify-SourceCheckpointRebuild.ps1'
    foreach ($file in Get-ChildItem -LiteralPath (Resolve-ChildPath $windowsRoot 'Evidence') -File -Recurse -Force) {
        $relative = [IO.Path]::GetRelativePath((Resolve-ChildPath $windowsRoot 'Evidence'), $file.FullName).Replace('\', '/')
        Copy-EvidenceFile $file.FullName ('Evidence/WindowsCheckpoint/' + $relative)
    }
    foreach ($relative in @('BUILD_INFO.json', 'CheckpointResult.json', 'SHA256SUMS.txt')) { Copy-EvidenceFile (Resolve-ChildPath $windowsRoot $relative) ('Evidence/WindowsCheckpoint/' + $relative) }
    $report.status = 'PASSED_POST_EXPORT_WINDOWS_REBUILD_AND_SCRIPTED_RUNTIME_LINKAGE_NONFINAL'
    $report.sourceArchive = [ordered]@{name=$sourceInfo.sourceArchive;bytes=$sourceInfo.sourceArchiveBytes;sha256=$sourceInfo.sourceArchiveSha256;selectedFiles=$sourceEntries.Count;zipEntries=$archiveEntries.Count;allZipAndExtractedHashesVerified=$true}
    $report.coreTests = [ordered]@{timestampUtc=$core.timestampUtc;reportSha256=Get-Sha256 $corePath;sourceInputs=@($core.sourceHashes).Count;passedChecks=@($core.passedChecks).Count;diagnostics=@($core.diagnostics).Count;allInputsMatchArchive=$true}
    $report.windowsBuild = [ordered]@{capturedUtc=$build.capturedUtc;reportSha256=Get-Sha256 $buildPath;sourceInputs=@($build.sourceInventory).Count;allProjectInputsMatchArchive=$true;unity=$build.unityVersion;buildGuid=$windowsInfo.buildGuid;files=@($build.files).Count;bytes=$build.totalBytes;managedAssemblySha256=$windowsInfo.managedAssemblySha256;buildStrategy='Extracted authored Project copied to a new isolated clone; PICO Integration dependency and named vendor Resources settings excluded for the Windows build.'}
    $report.windowsPackage = [ordered]@{zip=[IO.Path]::GetRelativePath($workspace, $windowsZip).Replace('\', '/');bytes=$windowsInfo.packageZipBytes;sha256=$windowsInfo.packageZipSha256;packageFiles=@($packageExtraction.allFiles).Count;allZipStagedAndFreshExtractionHashesVerified=$true;freshDirectoryRuntimeDataFiles=$freshRuntimeDataFiles;runtimeDataAllowance='Only manifest.json, scene.json and scene.previous.json under package-local UserData/Works/<32-hex-slot-id> may be added by a Windows Player smoke; packaged files remain individually hash-verified.';existingChecksumRecordsVerified=$windowsChecksumCount}
    $report.runtime = [ordered]@{cases=$runtimeSummaries;controlledLauncherPassed=$true;mainWorkSlotUnchanged=$smoke.originalWorkSlotUnchanged;ownedPlayersRemaining=$smoke.ownedProcessesRemaining;transport='Two actual Windows Unity Players using localhost TCP; no physical LAN or PICO peer';visibleGui='NOT_EXECUTED';performance='NOT_EXECUTED'}
    $report.historicalSourceChecksumRecordsVerified = $sourceChecksumCount
}
catch {
    $failure = $_.Exception.ToString()
    $report.status = 'FAILED_POST_EXPORT_VERIFICATION'
    $report.failure = $failure
}
$report.completedUtc = [DateTime]::UtcNow.ToString('o')
$reportPath = Resolve-ChildPath $destination 'POST_EXPORT_VERIFICATION.json'
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
$readme = @"
# Post-export verification

Verification time: $($report.completedUtc)
Status: $($report.status)

This supplement was created after the original source export. The original source ZIP, inventory, export-time README, SOURCE_BUILD_INFO.json and SourceExtractionCheck.json are preserved. Their NOT_RUN fields describe the state at export time; this separate report records later evidence without backdating it.

The successful scope is one Windows rebuild from the exact extracted authored inputs, clean compilation, ZIP/fresh-extraction hash linkage, five scripted Windows runtime roles, and the controlled extracted launcher. Windows build preparation intentionally removes the PICO package in an isolated clone. Dependencies use the existing approved Unity toolchain and workspace package cache; this is not an independent machine or offline dependency-restore demonstration. Evidence copies and their hashes are retained alongside the report.

No bit-identical build claim is made. Android rebuilding from this source archive, physical PICO 4 behavior, headset controls/tracking/comfort, true LAN collaboration, visible fresh-directory GUI, final performance, original garden art and final V1 acceptance remain unverified. No Unity, Player, emulator or ADB process is started by this verification utility.
"@
[IO.File]::WriteAllText((Resolve-ChildPath $destination 'README_事后复现验证.md'), $readme, [Text.UTF8Encoding]::new($false))
$supplementChecksums = foreach ($file in Get-ChildItem -LiteralPath $destination -File -Recurse -Force | Sort-Object FullName) {
    (Get-Sha256 $file.FullName).ToLowerInvariant() + '  ' + [IO.Path]::GetRelativePath($destination, $file.FullName).Replace('\', '/')
}
[IO.File]::WriteAllLines((Resolve-ChildPath $destination 'SHA256SUMS.txt'), $supplementChecksums, [Text.UTF8Encoding]::new($false))
Assert-ChecksumFile $destination | Out-Null
if ($failure) { throw "Verification failed; preserved report: $reportPath. $failure" }
$rootChecksums = foreach ($file in Get-ChildItem -LiteralPath $sourceRoot -File -Recurse -Force | Sort-Object FullName) {
    if ($file.FullName -eq (Resolve-ChildPath $sourceRoot 'SHA256SUMS.txt')) { continue }
    (Get-Sha256 $file.FullName).ToLowerInvariant() + '  ' + [IO.Path]::GetRelativePath($sourceRoot, $file.FullName).Replace('\', '/')
}
[IO.File]::WriteAllLines((Resolve-ChildPath $sourceRoot 'SHA256SUMS.txt'), $rootChecksums, [Text.UTF8Encoding]::new($false))
Assert-ChecksumFile $sourceRoot | Out-Null
Write-Output "Post-export Windows verification passed: $reportPath"
Write-Output "Original source ZIP SHA-256 retained: $($report.sourceArchive.sha256)"
Write-Output "Windows rebuilt package SHA-256: $($report.windowsPackage.sha256)"
Write-Output 'Android, physical PICO 4, full reproducibility and final V1 acceptance remain unverified.'
