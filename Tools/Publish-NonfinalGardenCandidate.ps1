[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$WindowsCheckpointDirectory,
    [Parameter(Mandatory = $true)][string]$SourceCheckpointDirectory,
    [Parameter(Mandatory = $true)][string]$WindowsBuildReportPath,
    [Parameter(Mandatory = $true)][string]$AndroidBuildReportPath,
    [Parameter(Mandatory = $true)][string]$XrSyntheticReportPath,
    [Parameter(Mandatory = $true)][string]$CoreLogicReportPath,
    [Parameter(Mandatory = $true)][string]$GardenAuditReportPath,
    [Parameter(Mandatory = $true)][string]$EmulatorPreflightReportPath,
    [Parameter(Mandatory = $true)][string]$EmulatorPreflightNotesPath,
    [string]$WindowsVisibleEvidencePath,
    [string]$AndroidIntegrityEvidencePath,
    [string]$Pico4EnvironmentReportPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'Documents\Environment.md')
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspace.TrimEnd('\') + '\'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$destination = Join-Path $workspace ('Releases\Checkpoints\Garden-NONFINAL-' + $runId)
$stage = Join-Path $workspace ('.agent_tmp\garden-candidate-publish\' + $runId)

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

function Resolve-ReportPath {
    param([Parameter(Mandatory = $true)][string]$Path)
    if ([IO.Path]::IsPathRooted($Path)) { return Resolve-WorkspacePath $Path }
    return Resolve-ChildPath $workspace $Path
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

function Assert-InventoryTree {
    param([string]$Root, [object[]]$Entries)
    $expected = @{}
    foreach ($entry in $Entries) {
        $key = $entry.path.Replace('\', '/')
        Assert-Condition (-not $expected.ContainsKey($key)) "Duplicate inventory path: $key"
        $expected[$key] = $entry
        Assert-FileHash (Resolve-ChildPath $Root $key) $entry.sha256 $entry.bytes
    }
    $actual = @(Get-ChildItem -LiteralPath $Root -File -Recurse -Force)
    Assert-Condition ($actual.Count -eq $expected.Count) "Inventory count mismatch under $Root"
    foreach ($file in $actual) {
        $relative = [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\', '/')
        Assert-Condition ($expected.ContainsKey($relative)) "Unexpected file under $Root : $relative"
    }
}

function Assert-ZipEntries {
    param([string]$ArchivePath, [object[]]$Entries)
    $expected = @{}
    foreach ($entry in $Entries) {
        Assert-Condition (-not $expected.ContainsKey($entry.path)) "Duplicate expected ZIP path: $($entry.path)"
        $expected[$entry.path] = $entry
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
    try {
        $seen = @{}
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName.EndsWith('/')) { continue }
            $key = $entry.FullName.Replace('\', '/')
            Assert-Condition (-not $seen.ContainsKey($key)) "Duplicate ZIP path: $key"
            Assert-Condition ($expected.ContainsKey($key)) "Unexpected ZIP path: $key"
            $seen[$key] = $true
            $stream = $entry.Open()
            $algorithm = [Security.Cryptography.SHA256]::Create()
            try { $hash = [Convert]::ToHexString($algorithm.ComputeHash($stream)) }
            finally { $algorithm.Dispose(); $stream.Dispose() }
            Assert-Condition ($entry.Length -eq $expected[$key].bytes -and $hash -eq $expected[$key].sha256) "ZIP entry mismatch: $key"
        }
        Assert-Condition ($seen.Count -eq $expected.Count) "ZIP file count mismatch: $ArchivePath"
    }
    finally { $archive.Dispose() }
}

function Get-ZipEntryHash {
    param([string]$ArchivePath, [string]$EntryName)
    $archive = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
    try {
        $entry = $archive.GetEntry($EntryName)
        if ($null -eq $entry) { throw "Required licensed notice is missing from $ArchivePath : $EntryName" }
        $stream = $entry.Open()
        $algorithm = [Security.Cryptography.SHA256]::Create()
        try { return [ordered]@{bytes=$entry.Length;sha256=[Convert]::ToHexString($algorithm.ComputeHash($stream))} }
        finally { $algorithm.Dispose(); $stream.Dispose() }
    }
    finally { $archive.Dispose() }
}

function Copy-WorkspaceFile {
    param([string]$Source, [string]$Relative, [string]$Hash, [Nullable[long]]$Bytes)
    $sourcePath = Resolve-WorkspacePath $Source
    $targetPath = Resolve-ChildPath $stage $Relative
    Assert-FileHash $sourcePath $Hash $Bytes
    [IO.Directory]::CreateDirectory((Split-Path -Parent $targetPath)) | Out-Null
    Copy-Item -LiteralPath $sourcePath -Destination $targetPath
    Assert-FileHash $targetPath $Hash $Bytes
    return [ordered]@{path=$Relative.Replace('\', '/');bytes=(Get-Item -LiteralPath $targetPath).Length;sha256=$Hash}
}

function Get-InventoryMap {
    param([object[]]$Entries, [string]$Label)
    $result = @{}
    foreach ($entry in $Entries) {
        $key = $entry.path.Replace('\', '/')
        Assert-Condition (-not $result.ContainsKey($key)) "Duplicate $Label input: $key"
        Assert-Condition ($entry.bytes -ge 0 -and $entry.sha256 -match '^[0-9A-Fa-f]{64}$') "Malformed $Label hash entry: $key"
        $result[$key] = $entry
    }
    return $result
}

function Assert-BuildInputsMatchSource {
    param([object[]]$BuildEntries, [hashtable]$SourceMap, [string]$Label)
    $buildMap = Get-InventoryMap $BuildEntries $Label
    Assert-Condition ($buildMap.Count -eq $SourceMap.Count) "$Label input count differs from the packaged authored Project tree."
    foreach ($key in $SourceMap.Keys) {
        Assert-Condition ($buildMap.ContainsKey($key)) "$Label omitted archived Project input: $key"
        Assert-Condition ($buildMap[$key].bytes -eq $SourceMap[$key].bytes -and $buildMap[$key].sha256 -eq $SourceMap[$key].sha256) "$Label Project input differs from the source ZIP: $key"
    }
}

function Add-ReportFile {
    param([Collections.Generic.List[object]]$Collection, [string]$Path, [string]$Hash, [string]$Target)
    $resolved = Resolve-WorkspacePath $Path
    Assert-Condition (Test-Path -LiteralPath $resolved -PathType Leaf) "Evidence file is missing: $resolved"
    Assert-Condition ((Get-Sha256 $resolved) -eq $Hash) "Evidence file hash mismatch: $resolved"
    $Collection.Add([ordered]@{path=$resolved;hash=$Hash;target=$Target})
}

function Write-Json {
    param([string]$Path, [object]$Value)
    [IO.File]::WriteAllText((Resolve-ChildPath $stage $Path), ($Value | ConvertTo-Json -Depth 16), [Text.UTF8Encoding]::new($false))
}

$windowsRoot = Resolve-WorkspacePath $WindowsCheckpointDirectory
$sourceRoot = Resolve-WorkspacePath $SourceCheckpointDirectory
$windowsBuildPath = Resolve-WorkspacePath $WindowsBuildReportPath
$androidBuildPath = Resolve-WorkspacePath $AndroidBuildReportPath
$xrReportPath = Resolve-WorkspacePath $XrSyntheticReportPath
$coreReportPath = Resolve-WorkspacePath $CoreLogicReportPath
$gardenReportPath = Resolve-WorkspacePath $GardenAuditReportPath
$preflightPath = Resolve-WorkspacePath $EmulatorPreflightReportPath
$preflightNotesPath = Resolve-WorkspacePath $EmulatorPreflightNotesPath
$environmentPath = Resolve-WorkspacePath $Pico4EnvironmentReportPath
foreach ($path in @($windowsRoot, $sourceRoot, $windowsBuildPath, $androidBuildPath, $xrReportPath, $coreReportPath, $gardenReportPath,
        $preflightPath, $preflightNotesPath, $environmentPath)) {
    Assert-Condition (Test-Path -LiteralPath $path) "Selected release input is missing: $path"
}
Assert-Condition (-not (Test-Path -LiteralPath $destination)) "Refusing to overwrite a checkpoint: $destination"
Assert-Condition (-not (Test-Path -LiteralPath $stage)) "Refusing to reuse a candidate staging directory: $stage"

$sourceArchivePath = Resolve-ChildPath $sourceRoot 'SourceProject-NONFINAL.zip'
$sourceInventoryPath = Resolve-ChildPath $sourceRoot 'SOURCE_INVENTORY.json'
$sourceInfoPath = Resolve-ChildPath $sourceRoot 'SOURCE_BUILD_INFO.json'
$sourceExtractionPath = Resolve-ChildPath $sourceRoot 'SourceExtractionCheck.json'
$sourceInventory = Read-Json $sourceInventoryPath
$sourceInfo = Read-Json $sourceInfoPath
$sourceExtraction = Read-Json $sourceExtractionPath
$sourceEntries = @($sourceInventory.sourceFiles | ForEach-Object {
    [ordered]@{path=$_.archivePath;bytes=$_.bytes;sha256=$_.sha256AfterCopy}
})
Assert-Condition ($sourceEntries.Count -gt 0 -and $sourceEntries.Count -eq $sourceInfo.sourceFileCount) 'Source archive inventory is absent or inconsistent.'
foreach ($entry in $sourceInventory.sourceFiles) { Assert-Condition ($entry.sha256Before -eq $entry.sha256AfterCopy) "Source archive collection mismatch: $($entry.archivePath)" }
$sourceArchiveHash = Get-Sha256 $sourceArchivePath
Assert-Condition ($sourceArchiveHash -eq $sourceInfo.sourceArchiveSha256 -and (Get-Item -LiteralPath $sourceArchivePath).Length -eq $sourceInfo.sourceArchiveBytes) 'Source archive does not match its export record.'
Assert-Condition ($sourceExtraction.sourceArchiveSha256 -eq $sourceArchiveHash -and $sourceExtraction.allExtractedSourceHashesMatch -eq $true -and
    $sourceExtraction.extractedSourceFileCount -eq $sourceEntries.Count) 'Failed or stale source archive extraction verification.'
$sourceFiles = @($sourceEntries + [ordered]@{path='SOURCE_INVENTORY.json';bytes=(Get-Item -LiteralPath $sourceInventoryPath).Length;sha256=(Get-Sha256 $sourceInventoryPath)})
Assert-ZipEntries $sourceArchivePath $sourceFiles
Assert-Condition ($sourceInventory.vendorBinaryOrSourceArchiveCount -eq 0 -and $sourceInfo.package.vendorPackageBundled -eq $false) 'Source archive is not the vendor-SDK-free authored checkpoint.'
$archiveMap = Get-InventoryMap $sourceEntries 'source archive'
$sourceProjectEntries = @($sourceEntries | Where-Object { $_.path -match '^Project/(Assets|Packages|ProjectSettings)/' })
$sourceProjectMap = Get-InventoryMap @($sourceProjectEntries | ForEach-Object {
    [ordered]@{path=$_.path.Substring('Project/'.Length);bytes=$_.bytes;sha256=$_.sha256}
}) 'source archive Project'
$noticeArchiveEntry = $sourceInventory.sourceFiles | Where-Object { $_.archivePath -eq 'Project/Assets/StreamingAssets/ThirdParty/NotoSansCJKsc-NOTICE.txt' }
$fontArchiveEntry = $sourceInventory.sourceFiles | Where-Object { $_.archivePath -eq 'Project/Assets/Resources/NotoSansCJKsc-Regular.otf' }
Assert-Condition ($null -ne $noticeArchiveEntry -and $null -ne $fontArchiveEntry) 'Source ZIP lacks the licensed Noto Sans font or its notice.'

$windowsBuild = Read-Json $windowsBuildPath
$androidBuild = Read-Json $androidBuildPath
$xrReport = Read-Json $xrReportPath
$coreReport = Read-Json $coreReportPath
$gardenReport = Read-Json $gardenReportPath
$windowsInfo = Read-Json (Resolve-ChildPath $windowsRoot 'BUILD_INFO.json')
$windowsResult = Read-Json (Resolve-ChildPath $windowsRoot 'CheckpointResult.json')
$windowsExtraction = Read-Json (Resolve-ChildPath $windowsRoot 'Evidence/PackageExtraction.json')
$windowsSmoke = Read-Json (Resolve-ChildPath $windowsRoot 'Evidence/FreshDirectorySmoke.json')
$launcherLaunch = Read-Json (Resolve-ChildPath $windowsRoot 'Evidence/ControlledLauncher/Launch.json')
$launcherReport = Read-Json (Resolve-ChildPath $windowsRoot 'Evidence/ControlledLauncher/RuntimeReport.json')
$preflight = Read-Json $preflightPath
$acceptancePath = Resolve-ChildPath $workspace 'Documents/TestEvidence/V1-Acceptance.csv'
$acceptance = @(Import-Csv -LiteralPath $acceptancePath)
$userGuidePath = Resolve-ChildPath $workspace 'Documents/UserGuide.md'
$aiUsePath = Resolve-ChildPath $workspace 'Documents/AI_Use.md'
$assetsCsvPath = Resolve-ChildPath $workspace 'Documents/ThirdPartyAssets.csv'
$culturalPath = Resolve-ChildPath $workspace 'Documents/CulturalNotes.md'
$fontNoticePath = Resolve-ChildPath $workspace 'Project/Assets/StreamingAssets/ThirdParty/NotoSansCJKsc-NOTICE.txt'
$fontOfLPath = Resolve-ChildPath $workspace 'References/AssetLicenses/NotoSansCJKsc-OFL-1.1.txt'
$fontProvenancePath = Resolve-ChildPath $workspace 'References/AssetLicenses/NotoSansCJKsc-Provenance.md'
$windowsZipPath = Resolve-ChildPath $windowsRoot $windowsInfo.packageZip
$androidApkPath = Resolve-ChildPath $workspace $androidBuild.apk

Assert-Condition ($windowsInfo.kind -match 'NONFINAL' -and $windowsInfo.buildGuid) 'Windows checkpoint is not a nonfinal package.'
Assert-Condition ($windowsResult.status -eq 'NONFINAL_CHECKPOINT_EXTRACTION_AND_SCRIPTED_SMOKES_PASSED' -and
    $windowsResult.packageZipSha256 -eq $windowsInfo.packageZipSha256 -and $windowsInfo.buildGuid -eq $windowsResult.buildGuid) 'Windows checkpoint result does not bind its package and build.'
Assert-Condition ($windowsSmoke.status -eq 'PASSED_NONFINAL_FRESH_DIRECTORY_SCRIPTED_SMOKES' -and $windowsSmoke.ownedProcessesRemaining -eq 0 -and
    $windowsSmoke.originalWorkSlotUnchanged -and $windowsSmoke.executableSha256 -eq $windowsInfo.executableSha256 -and
    $windowsSmoke.managedAssemblySha256 -eq $windowsInfo.managedAssemblySha256) 'Windows fresh-directory Player smoke did not pass against the selected executable.'
Assert-Condition (@($windowsSmoke.cases).Count -eq 5 -and @($windowsSmoke.cases | Where-Object { $_.status -eq 'PASSED' -and $_.buildGuid -eq $windowsInfo.buildGuid -and $_.processExitCode -eq 0 }).Count -eq 5) 'Windows checkpoint smoke has a failed or mismatched runtime role.'
Assert-Condition ($launcherReport.status -eq 'PASSED' -and $launcherReport.buildGuid -eq $windowsInfo.buildGuid) 'Windows controlled launcher did not pass against the packaged Player GUID.'
Assert-Condition ($launcherLaunch.processExitCode -eq 0 -and $launcherLaunch.executableSha256 -eq $windowsInfo.executableSha256 -and
    $launcherLaunch.managedAssemblySha256 -eq $windowsInfo.managedAssemblySha256 -and
    $windowsInfo.tests.controlledLauncher -eq 'PASSED_EXTRACTED_EDITOR_SMOKE_EXIT_ZERO') 'Windows controlled launcher references a different extracted package.'
Assert-Condition ($windowsBuild.buildPipelineSuccess -and $windowsBuild.unityExitCode -eq 0 -and $windowsBuild.compilerErrorCount -eq 0 -and
    $windowsBuild.picoRuntimeFileCount -eq 0 -and -not $windowsBuild.picoIntegrationPackageReferenced) 'Windows source build is failed or contains PICO vendor runtime.'
Assert-Condition ($windowsInfo.inputBuildManifestSha256 -eq (Get-Sha256 $windowsBuildPath)) 'Windows package references a different Unity build report.'
$windowsOutput = Split-Path -Parent (Resolve-ChildPath $workspace $windowsBuild.output)
$windowsSourceMap = Get-InventoryMap $windowsBuild.sourceInventory 'Windows build'
$androidSourceMap = Get-InventoryMap $androidBuild.sourceInventory 'Android build'
Assert-BuildInputsMatchSource $windowsBuild.sourceInventory $sourceProjectMap 'Windows'
Assert-BuildInputsMatchSource $androidBuild.sourceInventory $sourceProjectMap 'Android'
Assert-Condition ($windowsSourceMap.Count -eq $androidSourceMap.Count) 'Windows and Android candidates have different authored input counts.'
foreach ($key in $windowsSourceMap.Keys) {
    Assert-Condition ($androidSourceMap.ContainsKey($key) -and $windowsSourceMap[$key].bytes -eq $androidSourceMap[$key].bytes -and
        $windowsSourceMap[$key].sha256 -eq $androidSourceMap[$key].sha256) "Windows and Android candidates do not share the same source input: $key"
}
$sourceName = [IO.Path]::GetFileName($sourceRoot.TrimEnd('\'))
Assert-Condition ($sourceName -match '^Source-NONFINAL-(\d{8}T\d{9}Z)$') 'Source checkpoint directory name does not identify an exporter run.'
$sourceRunId = $Matches[1]
$expectedExtractedProject = Resolve-ChildPath $workspace ('.agent_tmp/source-export/' + $sourceRunId + '/Extracted/Project')
Assert-Condition ((Resolve-ReportPath $windowsBuild.sourceProject) -eq $expectedExtractedProject) 'Windows build source project is not this source ZIP checkpoint extraction.'
Assert-Condition ((Resolve-ReportPath $androidBuild.sourceProject) -eq $expectedExtractedProject) 'Android build source project is not this source ZIP checkpoint extraction.'
Assert-Condition ($androidBuild.sourceProjectUnchanged -eq $true -and $androidBuild.preparationExitCode -eq 0) 'Android isolated build did not verify unchanged source or SDK preparation.'
Assert-Condition ($androidBuild.status -eq 'ANDROID_PICO_GARDEN_BUILD_PASSED_NOT_DEVICE_TESTED' -and $androidBuild.buildPipelineSuccess -and
    $androidBuild.unityExitCode -eq 0 -and $androidBuild.compilerErrors -eq 0 -and $androidBuild.physicalPico4 -eq 'NOT_EXECUTED_NO_DEVICE' -and
    $androidBuild.versionCode -gt 0 -and $androidBuild.packageId -eq 'com.jiangnan.zhichijiangnan') 'Android candidate build is not a passing ARM64 non-device build.'
Assert-Condition ($androidBuild.architecture -eq 'arm64-v8a' -and $androidBuild.assetCatalogVersion -and $androidBuild.applicationProtocolVersion) 'Android package ABI or shared versions are missing.'
Assert-Condition ($windowsInfo.unity -eq $androidBuild.unityVersion -and $windowsInfo.unityRevision) 'The two platforms report different or incomplete Unity versions.'
Assert-Condition ($androidBuild.projectSettingsBeforeSha256 -eq $androidBuild.projectSettingsAfterSha256 -and $androidBuild.mainProjectSettingsBeforeAndAfterMatch) 'Android build did not restore the selected source ProjectSettings.'
Assert-Condition ($androidBuild.packageManifestSha256 -eq $sourceProjectMap['Packages/manifest.json'].sha256 -and
    $androidBuild.sourcePackageLockSha256 -eq $sourceProjectMap['Packages/packages-lock.json'].sha256) 'Android manifest/lock hashes differ from the shared archive.'

$xrInputs = @($xrReport.sources.sourceHashes)
Assert-Condition ($xrReport.role -eq 'xr-view-synthetic-runtime' -and $xrReport.status -eq 'PASSED' -and $xrReport.cleanupVerified -and
    $xrReport.expectedBuildGuid -eq $xrReport.buildGuid -and @($xrReport.cases).Count -ge 16 -and
    @($xrReport.cases.name | Sort-Object -Unique).Count -eq @($xrReport.cases).Count -and
    $xrReport.cases.name -contains 'VR menu checks through local authority and marks prior geometry results historical' -and
    $xrReport.cases.name -contains 'standalone VR confirms or cancels replacing a work before changing its epoch' -and
    @($xrReport.cases | Where-Object status -ne 'PASS').Count -eq 0) 'Selected synthetic XR report is failed, incomplete, or not cleaned up.'
Assert-Condition ($gardenReport.status -eq 'PASSED' -and $gardenReport.buildGuid -eq $xrReport.buildGuid -and
    $gardenReport.chineseFontLoaded -and $gardenReport.towerRaysClearOfVisualGate -eq 9 -and
    $gardenReport.worstCaseAssetTrianglesAt60 -le 200000) 'Same-run Garden presentation audit is failed, has no Chinese font, or fails the recorded asset budget.'
$excludedXrPaths = @($sourceInventory.excludedVendorAssets | ForEach-Object { 'Project/Assets/' + $_.Replace('\', '/') })
$xrSeen = @{}
foreach ($entry in $xrInputs) {
    $key = $entry.path.Replace('\', '/')
    Assert-Condition (-not $xrSeen.ContainsKey($key)) "Duplicate synthetic XR input: $key"
    $xrSeen[$key] = $true
    if ($excludedXrPaths -ccontains $key) { continue }
    Assert-Condition ($archiveMap.ContainsKey($key) -and $archiveMap[$key].sha256 -eq $entry.sha256) "Synthetic XR test used a different or unarchived source: $key"
}
foreach ($key in @($sourceProjectEntries.path) + @('Validation/XrViewPlayModeSmoke.cs', 'Validation/XrViewSmokeBuild.cs',
        'Validation/GardenPresentationAudit.cs', 'Tools/Invoke-XrViewSmoke.ps1')) {
    Assert-Condition ($xrSeen.ContainsKey($key)) "Expected source missing from synthetic XR inputs: $key"
}
Assert-Condition ($gardenReport.assets.Count -ge 12) 'Garden presentation audit omitted the expected asset catalog.'

Assert-Condition ($coreReport.status -eq 'PASSED' -and @($coreReport.diagnostics).Count -eq 0 -and @($coreReport.passedChecks).Count -gt 0) 'Selected offline core report did not pass without diagnostics.'
$coreSeen = @{}
foreach ($entry in $coreReport.sourceHashes) {
    $key = $entry.path.Replace('\', '/')
    Assert-Condition (-not $coreSeen.ContainsKey($key)) "Duplicate offline core source input: $key"
    $coreSeen[$key] = $true
    Assert-Condition ($archiveMap.ContainsKey($key) -and $archiveMap[$key].sha256 -eq $entry.sha256) "Pure logic report input differs from the source archive: $key"
}
Assert-Condition ($coreSeen.ContainsKey('Validation/OfflineTests.cs') -and $coreSeen.Count -ge 30) 'Offline core report has an incomplete source inventory.'
$acceptanceIds = @(1..30 | ForEach-Object { 'T{0:00}' -f $_ })
Assert-Condition (@($acceptance.case_id | Sort-Object) -join ',' -ceq ($acceptanceIds -join ',')) 'The included V1 acceptance matrix is not the 30-case source matrix.'

$windowBuildLog = Resolve-ChildPath $workspace $windowsBuild.unityLog
$androidBuildLog = Resolve-ChildPath $workspace $androidBuild.buildLog
Assert-FileHash $windowBuildLog $windowsBuild.unityLogSha256 $null
Assert-FileHash $androidBuildLog $androidBuild.buildLogSha256 $null
if ($androidBuild.preparationLog -and $androidBuild.preparationLogSha256) {
    Assert-FileHash (Resolve-ChildPath $workspace $androidBuild.preparationLog) $androidBuild.preparationLogSha256 $null
}
$windowsZipHash = Get-Sha256 $windowsZipPath
Assert-Condition ($windowsZipHash -eq $windowsInfo.packageZipSha256 -and (Get-Item -LiteralPath $windowsZipPath).Length -eq $windowsInfo.packageZipBytes) 'Selected Windows ZIP differs from its BUILD_INFO.'
Assert-Condition ($windowsExtraction.zipSha256 -eq $windowsZipHash -and $windowsExtraction.status -eq 'ZIP_AND_FRESH_EXTRACTION_HASHES_PASSED') 'Selected Windows ZIP does not match its extraction report.'
Assert-ZipEntries $windowsZipPath @($windowsExtraction.allFiles)
Assert-InventoryTree $windowsOutput @($windowsBuild.files)
Assert-InventoryTree (Resolve-ChildPath $windowsRoot 'Windows') @($windowsExtraction.allFiles)
$windowPackageMap = Get-InventoryMap $windowsExtraction.allFiles 'Windows ZIP'
foreach ($entry in $windowsBuild.files) {
    Assert-Condition ($windowPackageMap.ContainsKey($entry.path) -and $windowPackageMap[$entry.path].bytes -eq $entry.bytes -and
        $windowPackageMap[$entry.path].sha256 -eq $entry.sha256) "Windows ZIP omitted or changed Unity output $($entry.path)"
}
Assert-Condition ($windowPackageMap['Jiangnan.exe'].sha256 -eq $windowsInfo.executableSha256 -and
    $windowPackageMap['Jiangnan_Data/Managed/Assembly-CSharp.dll'].sha256 -eq $windowsInfo.managedAssemblySha256) 'Packaged Unity Player assembly/executable differs from tested hashes.'
Assert-Condition ($windowsInfo.buildGuid -eq $windowsResult.buildGuid -and $gardenReport.buildGuid -eq $xrReport.buildGuid) 'Windows package results or the same-run XR/art Player GUID differ.'
Assert-FileHash $androidApkPath $androidBuild.apkSha256 $androidBuild.apkBytes
$sourceNoticeHash = [ordered]@{bytes=$noticeArchiveEntry.bytes;sha256=$noticeArchiveEntry.sha256AfterCopy}
$windowsNoticeHash = Get-ZipEntryHash $windowsZipPath 'Jiangnan_Data/StreamingAssets/ThirdParty/NotoSansCJKsc-NOTICE.txt'
$apkNoticeHash = Get-ZipEntryHash $androidApkPath 'assets/ThirdParty/NotoSansCJKsc-NOTICE.txt'
foreach ($notice in @($windowsNoticeHash, $apkNoticeHash)) {
    Assert-Condition ($notice.bytes -eq $sourceNoticeHash.bytes -and $notice.sha256 -eq $sourceNoticeHash.sha256) 'Noto OFL license notice differs among the three candidate packages.'
}
Assert-FileHash $fontNoticePath $sourceNoticeHash.sha256 $sourceNoticeHash.bytes
$assetListText = [IO.File]::ReadAllText($assetsCsvPath)
Assert-Condition ($assetListText -match 'Noto Sans CJK SC Regular' -and $assetListText -match 'OFL-1\.1' -and
    ([IO.File]::ReadAllText($fontNoticePath) -match 'SIL OPEN FONT LICENSE Version 1\.1') -and
    ([IO.File]::ReadAllText($fontOfLPath) -match 'SIL OPEN FONT LICENSE Version 1\.1') -and
    ([IO.File]::ReadAllText($fontProvenancePath) -match '523d033d6cb47f4a80c58a35753646f5c3608a78')) 'Font asset inventory or OFL provenance is incomplete.'

$preflightBuildPath = Resolve-ReportPath $preflight.buildManifest
$preflightBuild = Read-Json $preflightBuildPath
Assert-FileHash $preflightBuildPath $preflight.buildManifestSha256 $null
Assert-Condition ($preflight.status -eq 'FAILED' -and $preflight.buildManifestMatchesApk -eq $true -and
    $preflight.apkSha256 -eq $preflightBuild.apkSha256 -and $preflightBuild.versionCode -eq 5 -and
    $preflight.launchAttempts -eq 0 -and $preflight.installSucceeded -eq $false -and $preflight.coldStartQualification -eq 'NOT_EXECUTED' -and
    $preflight.physicalPico4 -eq 'NOT_EXECUTED_NO_DEVICE') 'Selected v5 report is not a hash-bound historical failed-before-install emulator preflight.'
$preflightNotes = Get-Content -LiteralPath $preflightNotesPath -Raw
Assert-Condition ($preflightNotes -match 'FAILED BEFORE APK INSTALL' -and $preflightNotes -match 'snapshot marker' -and
    $preflightNotes.Contains($preflight.apkSha256)) 'Emulator preflight notes do not match the historical v5 APK or its failed/no-install result.'
Assert-Condition ((Get-Content -LiteralPath $environmentPath -Raw) -match 'PICO 4.{0,100}(OS|system).{0,60}(remain unverified|unknown|待确认)|No physical PICO 4 is available') 'Environment report lacks the unresolved physical PICO 4/OS limitation.'

$sourceSupplementPath = $null
foreach ($candidate in Get-ChildItem -LiteralPath $sourceRoot -Filter 'POST_EXPORT_VERIFICATION.json' -File -Recurse -Force) {
    $candidateReport = Read-Json $candidate.FullName
    if ($candidateReport.status -match '^PASSED_POST_EXPORT_WINDOWS_REBUILD_AND_SCRIPTED_RUNTIME_LINKAGE') { $sourceSupplementPath = $candidate.FullName; break }
}
if ($sourceSupplementPath) {
    $sourceSupplement = Read-Json $sourceSupplementPath
    Assert-Condition ($sourceSupplement.sourceArchive.sha256 -eq $sourceArchiveHash) 'Source post-export supplement refers to a different source ZIP.'
}
$runIdMatch = [regex]::Match([IO.Path]::GetFileName($xrReportPath), '^(\d{8}T\d{9}Z)\.json$')
Assert-Condition ($runIdMatch.Success -and $runIdMatch.Groups[1].Value -eq $xrReport.sources.runId -and
    $gardenReport.buildGuid -eq $xrReport.buildGuid) 'Garden report and XR synthetic report are not a same-run pair.'
Assert-Condition ([IO.Path]::GetFileName($gardenReportPath) -eq ($runIdMatch.Groups[1].Value + '-Garden.json')) 'Garden presentation audit filename does not belong to the selected XR run.'
$gardenRecords = @($xrReport.files | Where-Object { $_.path.EndsWith('/' + [IO.Path]::GetFileName($gardenReportPath), [StringComparison]::Ordinal) })
Assert-Condition ($gardenRecords.Count -eq 1) 'XR wrapper lacks exactly one Garden report hash.'
Assert-FileHash $gardenReportPath $gardenRecords[0].sha256 $gardenRecords[0].bytes
$xrChecksumPath = Resolve-ReportPath $xrReport.reportSha256File
$xrChecksumLine = (Get-Content -LiteralPath $xrChecksumPath -Raw).TrimEnd()
Assert-Condition ($xrChecksumLine -match '^([0-9a-fA-F]{64})  (.+)$') 'Malformed XR synthetic report checksum.'
Assert-Condition ($Matches[2] -eq [IO.Path]::GetFileName($xrReportPath) -and $Matches[1] -eq (Get-Sha256 $xrReportPath)) 'XR synthetic report checksum does not match.'
$windowsEvidenceRoot = Resolve-ChildPath $windowsRoot 'Evidence'
Assert-FileHash (Resolve-ChildPath $windowsEvidenceRoot 'InputBuildManifest.json') $windowsInfo.inputBuildManifestSha256 $null
$windowsEvidence = [Collections.Generic.List[object]]::new()
$windowsFactFiles = @('BUILD_INFO.json', 'CheckpointResult.json', 'Evidence/PackageExtraction.json', 'Evidence/FreshDirectorySmoke.json',
    'Evidence/ControlledLauncher/Launch.json', 'Evidence/ControlledLauncher/RuntimeReport.json', 'Evidence/ControlledLauncher/Player.log')
foreach ($runtimeCase in $windowsSmoke.cases) {
    $runtimePath = Resolve-ChildPath $windowsEvidenceRoot $runtimeCase.copiedReport
    $runtimeLog = Resolve-ChildPath $windowsEvidenceRoot $runtimeCase.log
    Assert-FileHash $runtimePath $runtimeCase.runtimeReportSha256 $null
    Assert-FileHash $runtimeLog $runtimeCase.logSha256 $null
    $runtime = Read-Json $runtimePath
    Assert-Condition ($runtime.status -eq 'PASSED' -and $runtime.role -eq $runtimeCase.role -and $runtime.buildGuid -eq $windowsInfo.buildGuid -and
        $runtime.finalState.revision -eq $runtimeCase.finalRevision) "Packaged Player runtime report diverged: $($runtimeCase.label)"
    $windowsFactFiles += @(('Evidence/' + $runtimeCase.copiedReport), ('Evidence/' + $runtimeCase.log))
}
$windowsChecksums = @{}
foreach ($line in Get-Content -LiteralPath (Resolve-ChildPath $windowsRoot 'SHA256SUMS.txt')) {
    Assert-Condition ($line -match '^([0-9a-fA-F]{64})  (.+)$') 'Malformed Windows checkpoint checksum line.'
    $key = $Matches[2]
    Assert-Condition (-not $windowsChecksums.ContainsKey($key)) "Duplicate Windows checksum key: $key"
    $windowsChecksums[$key] = $Matches[1]
}
foreach ($relative in $windowsFactFiles) {
    Assert-Condition ($windowsChecksums.ContainsKey($relative)) "Windows runtime evidence has no package checksum: $relative"
    Add-ReportFile $windowsEvidence (Resolve-ChildPath $windowsRoot $relative) $windowsChecksums[$relative] ('Evidence/WindowsCheckpoint/' + $relative)
}
$artifacts = [Collections.Generic.List[object]]::new()
$evidenceSources = [Collections.Generic.List[object]]::new()
foreach ($entry in @(
    [ordered]@{path=$windowsZipPath;name='Jiangnan-Windows-NONFINAL.zip';sha=$windowsInfo.packageZipSha256;bytes=$windowsInfo.packageZipBytes},
    [ordered]@{path=$androidApkPath;name='Jiangnan-PICO-NONFINAL-v' + $androidBuild.versionCode + '-ARM64.apk';sha=$androidBuild.apkSha256;bytes=$androidBuild.apkBytes},
    [ordered]@{path=$sourceArchivePath;name='SourceProject-NONFINAL.zip';sha=$sourceInfo.sourceArchiveSha256;bytes=$sourceInfo.sourceArchiveBytes}
)) {
    Assert-FileHash $entry.path $entry.sha $entry.bytes
    $artifacts.Add([ordered]@{name=$entry.name;workspacePath=$entry.path;bytes=$entry.bytes;sha256=$entry.sha})
}
foreach ($item in @(
    [ordered]@{path=$windowsBuildPath;hash=(Get-Sha256 $windowsBuildPath);target='Evidence/Build/WindowsBuild.json'},
    [ordered]@{path=$androidBuildPath;hash=(Get-Sha256 $androidBuildPath);target='Evidence/Build/AndroidBuild.json'},
    [ordered]@{path=$coreReportPath;hash=(Get-Sha256 $coreReportPath);target='Evidence/Logic/CoreTests.json'},
    [ordered]@{path=$xrReportPath;hash=(Get-Sha256 $xrReportPath);target='Evidence/XR/' + [IO.Path]::GetFileName($xrReportPath)},
    [ordered]@{path=$xrChecksumPath;hash=(Get-Sha256 $xrChecksumPath);target='Evidence/XR/' + [IO.Path]::GetFileName($xrChecksumPath)},
    [ordered]@{path=$gardenReportPath;hash=(Get-Sha256 $gardenReportPath);target='Evidence/XR/' + [IO.Path]::GetFileName($gardenReportPath)},
    [ordered]@{path=$preflightPath;hash=(Get-Sha256 $preflightPath);target='Evidence/Emulator/' + [IO.Path]::GetFileName($preflightPath)},
    [ordered]@{path=$preflightBuildPath;hash=$preflight.buildManifestSha256;target='Evidence/Emulator/Historical-v5-Build.json'},
    [ordered]@{path=$preflightNotesPath;hash=(Get-Sha256 $preflightNotesPath);target='Evidence/Emulator/' + [IO.Path]::GetFileName($preflightNotesPath)},
    [ordered]@{path=$windowBuildLog;hash=(Get-Sha256 $windowBuildLog);target='Evidence/Logs/Windows-Unity-Build.log'},
    [ordered]@{path=(Resolve-ReportPath $xrReport.buildLog);hash=$xrReport.buildLogSha256;target='Evidence/Logs/XR-Synthetic-Unity-Build.log'},
    [ordered]@{path=(Resolve-ReportPath $xrReport.playerLog);hash=$xrReport.playerLogSha256;target='Evidence/Logs/XR-Synthetic-Player.log'},
    [ordered]@{path=$androidBuildLog;hash=(Get-Sha256 $androidBuildLog);target='Evidence/Logs/Android-Unity-Build.log'}
)) { $evidenceSources.Add($item) }
foreach ($item in $windowsEvidence) { $evidenceSources.Add($item) }
if ($androidBuild.preparationLog -and $androidBuild.preparationLogSha256) {
    $preparationLog = Resolve-ChildPath $workspace $androidBuild.preparationLog
    $evidenceSources.Add([ordered]@{path=$preparationLog;hash=$androidBuild.preparationLogSha256;target='Evidence/Logs/Android-XR-Preparation.log'})
}
foreach ($entry in $xrReport.files) {
    $name = [IO.Path]::GetFileName($entry.path)
    if ($name -in @(($runIdMatch.Groups[1].Value + '-Overview.png'), ($runIdMatch.Groups[1].Value + '-Window.png'))) {
        Add-ReportFile $evidenceSources (Resolve-ReportPath $entry.path) $entry.sha256 ('Evidence/XR/Render/' + $name)
    }
}
$evidenceSources.Add([ordered]@{path=$userGuidePath;hash=(Get-Sha256 $userGuidePath);target='Documents/UserGuide.md'})
$evidenceSources.Add([ordered]@{path=$aiUsePath;hash=(Get-Sha256 $aiUsePath);target='Documents/AI_Use.md'})
$evidenceSources.Add([ordered]@{path=$assetsCsvPath;hash=(Get-Sha256 $assetsCsvPath);target='Documents/ThirdPartyAssets.csv'})
$evidenceSources.Add([ordered]@{path=$culturalPath;hash=(Get-Sha256 $culturalPath);target='Documents/CulturalNotes.md'})
foreach ($documentName in @('GardenModelSources.csv', 'Pico4Acceptance.md', 'KnownIssues.md')) {
    $document = Resolve-ChildPath $workspace ('Documents/' + $documentName)
    $evidenceSources.Add([ordered]@{path=$document;hash=(Get-Sha256 $document);target=('Documents/' + $documentName)})
}
if ($WindowsVisibleEvidencePath) {
    $supplement = Resolve-WorkspacePath $WindowsVisibleEvidencePath
    $visibleNotes = Get-Content -LiteralPath $supplement -Raw
    Assert-Condition ($visibleNotes.Contains($windowsZipHash) -and $visibleNotes.Contains($windowsInfo.buildGuid)) 'The supplemental Windows observation does not identify the selected ZIP and Player.'
    $evidenceSources.Add([ordered]@{path=$supplement;hash=(Get-Sha256 $supplement);target='Evidence/Supplement/WindowsVisibleObservation.md'})
}
if ($AndroidIntegrityEvidencePath) {
    $supplement = Resolve-WorkspacePath $AndroidIntegrityEvidencePath
    $integrity = Get-Content -LiteralPath $supplement -Raw | ConvertFrom-Json
    Assert-Condition ($integrity.status -eq 'APK_SIGNATURE_AND_MANIFEST_VERIFIED_NOT_INSTALLED' -and $integrity.apkSha256 -eq $androidBuild.apkSha256 -and
        $integrity.buildGuid -eq $androidBuild.buildGuid) 'The supplemental Android signature/manifest report does not verify the selected APK.'
    $evidenceSources.Add([ordered]@{path=$supplement;hash=(Get-Sha256 $supplement);target='Evidence/Supplement/AndroidPackageIntegrity.json'})
}
$evidenceSources.Add([ordered]@{path=$acceptancePath;hash=(Get-Sha256 $acceptancePath);target='Documents/V1-Acceptance.csv'})
$evidenceSources.Add([ordered]@{path=$fontNoticePath;hash=(Get-Sha256 $fontNoticePath);target='ThirdParty/NotoSansCJKsc-NOTICE.txt'})
$evidenceSources.Add([ordered]@{path=$fontOfLPath;hash=(Get-Sha256 $fontOfLPath);target='ThirdParty/NotoSansCJKsc-OFL-1.1.txt'})
$evidenceSources.Add([ordered]@{path=$fontProvenancePath;hash=(Get-Sha256 $fontProvenancePath);target='ThirdParty/NotoSansCJKsc-Provenance.md'})
$evidenceSources.Add([ordered]@{path=(Resolve-ChildPath $sourceRoot 'SOURCE_BUILD_INFO.json');hash=(Get-Sha256 (Resolve-ChildPath $sourceRoot 'SOURCE_BUILD_INFO.json'));target='Evidence/Source/SOURCE_BUILD_INFO.json'})
$evidenceSources.Add([ordered]@{path=(Resolve-ChildPath $sourceRoot 'SOURCE_INVENTORY.json');hash=(Get-Sha256 (Resolve-ChildPath $sourceRoot 'SOURCE_INVENTORY.json'));target='Evidence/Source/SOURCE_INVENTORY.json'})
$evidenceSources.Add([ordered]@{path=$sourceExtractionPath;hash=(Get-Sha256 $sourceExtractionPath);target='Evidence/Source/SourceExtractionCheck.json'})
if ($sourceSupplementPath) { $evidenceSources.Add([ordered]@{path=$sourceSupplementPath;hash=(Get-Sha256 $sourceSupplementPath);target='Evidence/Source/PostExportVerification.json'}) }
$evidenceSources.Add([ordered]@{path=$environmentPath;hash=(Get-Sha256 $environmentPath);target='Evidence/Environment.md'})

$destination = Resolve-WorkspacePath $destination
$stage = Resolve-WorkspacePath $stage
[IO.Directory]::CreateDirectory($stage) | Out-Null
$copiedArtifacts = @()
foreach ($item in $artifacts) { $copiedArtifacts += Copy-WorkspaceFile $item.workspacePath ('Artifacts/' + $item.name) $item.sha256 $item.bytes }
$copiedEvidence = @()
foreach ($item in $evidenceSources) {
    $copiedEvidence += Copy-WorkspaceFile $item.path $item.target $item.hash $null
}
$generatedReadme = @'
# 《咫尺江南》非最终候选检查包

检查点：__CHECKPOINT__

本目录仅绑定 `BUILD_INFO.json` 所列 Windows ZIP、PICO ARM64 APK、源码 ZIP 和所选验证报告。候选产物已构建；它们不代表 V1 最终发布。

## 运行与连接

- Windows：先解压 `Artifacts/Jiangnan-Windows-NONFINAL.zip` 到 `D:\VR_PICO` 下一个新的空目录，再通过其中的 `Start-NonfinalWindowsCheckpoint.ps1` 启动。保留 EXE、`*_Data`、`UnityPlayer.dll`、`UnityCrashHandler64.exe`、`MonoBleedingEdge` 和受控启动器。脚本化的新目录工作流见 `Evidence/WindowsCheckpoint`。
- PICO：`__APK__` 是独立 APK；该构建没有模拟器或 PICO 4 实际安装／启动证据，不要将早期 v5 预检归到它。物理设备可用后，先记录系统版本及适用安装范围，再执行 `Documents/V1-Acceptance.csv` 的设备用例。
- 协作按“PC 主持、PICO 输入同网段 IPv4 和 TCP 端口”设计；真实 PC↔PICO 局域网测试、端口故障恢复、断线和真机恢复未完成。防火墙/网络设置不在本包自动修改。
- 当前沙盘与一比一视图、菜单、园林任务和编辑限制见使用说明；请把 Player 脚本报告视为合成桌面证据，而非头显交互。

## 逐项事实

- Windows Player GUID：`__WINDOWS_GUID__`；独立的 XR / 园林合成 Player GUID：`__XR_GUID__`。两者通过相同归档源码关联，不互相代替运行证据。
- Android：versionCode `__VERSION_CODE__`，包名 `com.jiangnan.zhichijiangnan`。历史 v5 模拟器冷启动预检在安装前失败：`launchAttempts=0`、`installSucceeded=false`，且快照加载信号互相矛盾。这不是本次 APK 的启动结果。
- 物理 PICO 4 未连接，真实系统版本待确认；Android 引擎/控制器/双目交互、WIM、离线流程、性能和舒适度均未验证。
- Windows 新目录脚本回归、循环本机 TCP 同步、撤销、恢复和受控启动器通过所选报告记录；这些不表示真实 LAN、可见鼠标检查或 PICO 测试通过。
- 本次两份构建的全部项目来源输入都与源码 ZIP 匹配。源码 ZIP 的导出/提取记录在 `Evidence/Source`；原导出时 NOT_RUN 字段不会被回写。一次当前机器上的可重建检查不保证字节级重现或独立机器恢复。
- 资产清单和字体 SIL Open Font License 1.1 文本在 `Documents` 与 `ThirdParty`。院落主要模型为 AI 辅助程序化几何，不宣称课程人工原创要求达标；见 `Documents/AI_Use.md`。
- 此候选没有完成 T01–T30 最终矩阵；矩阵中的原始状态已复制到 `Documents/V1-Acceptance.csv`。性能和未经测试的功能继续标记未执行。最终 V1、PICO 4 实机验收及完整资源质量审查仍开放。

详见 `BUILD_INFO.json`、`KnownIssues.md`、`TestSummary.md`、`Documents/UserGuide.md` 和 `ThirdPartyNotices.md`。开发使用说明中的历史构建路径不指代本检查点产物；校验以本目录 `SHA256SUMS.txt` 为准。
'@
$generatedReadme = $generatedReadme.Replace('__CHECKPOINT__', [IO.Path]::GetFileName($destination)).Replace('__APK__', $copiedArtifacts[1].path).
    Replace('__VERSION_CODE__', [string]$androidBuild.versionCode).Replace('__WINDOWS_GUID__', $windowsInfo.buildGuid).Replace('__XR_GUID__', $xrReport.buildGuid)
[IO.File]::WriteAllText((Resolve-ChildPath $stage 'README_非最终候选.md'), $generatedReadme, [Text.UTF8Encoding]::new($false))

$knownIssues = @'
# 已知问题

- 本包为非最终开发候选，并非 V1 验收或 PICO 4 兼容声明。尚无物理 PICO 4，系统版本、光学显示、追踪、控制器、可达性、舒适性和 60 对象长测待设备验证。
- 当前 APK 仅有构建及源码／哈希证据，无当前版本安装或运行证据。历史 v5 冷启动预检由于 VM 快照信号矛盾停于安装前，未任何应用启动。较早版本的结果也不继承到本包。
- Windows 已验证新目录脚本，未完成本版本键鼠逐项可见验收；本机 TCP 不代替 PC↔PICO LAN。真实断线、双向各二十操作、保存、恢复及 1:1 游园需要在真机按矩阵复核。
- 园林几何为 AI 辅助程序化制作，未证明课程要求的主要模型人工原创。审美与历史复原均不在几何任务提示的能力范围。
- Windows 受控数据根仍在 `D:\VR_PICO`；文件、运行依赖与说明需成套保留。源码不含 PICO SDK，本机固定工具链与经许可的匹配依赖仍是重建前提。
- 自制静态模型功能需使用包含转换工具与模型同步协议的双端构建。具体支持范围见对应 Windows 包的说明。
'@
[IO.File]::WriteAllText((Resolve-ChildPath $stage 'KnownIssues.md'), $knownIssues, [Text.UTF8Encoding]::new($false))
$thirdPartyNotices = @'
# 第三方资源和许可

- 随包字体为 Noto Sans CJK SC Regular 2.004，原样来自 Adobe / Noto CJK。许可为 SIL Open Font License 1.1。`ThirdParty/NotoSansCJKsc-NOTICE.txt` 与 Windows ZIP、APK、源码 ZIP 中的通知逐字节一致。完整许可证与出处见同目录，其余资源见 `Documents/ThirdPartyAssets.csv`。
- 源码 ZIP 不含 PICO SDK 源码、缓存或原始 SDK 包。PICO Unity Integration 依赖坐标与 Unity 版本见 `BUILD_INFO.json`；重新取得 SDK 需自行阅读适用条款。本包不额外授予 SDK 转分发许可。Windows 候选构建未纳入 PICO SDK。
- AI 辅助实现和模型披露见 `Documents/AI_Use.md`，文化参考和边界见 `Documents/CulturalNotes.md`。
'@
[IO.File]::WriteAllText((Resolve-ChildPath $stage 'ThirdPartyNotices.md'), $thirdPartyNotices, [Text.UTF8Encoding]::new($false))

$unexecutedAcceptance = @($acceptance | Where-Object status -eq 'NOT_EXECUTED').Count
$summary = [ordered]@{
    status = 'NONFINAL_CANDIDATE_PACKAGED_SELECTED_EVIDENCE_ONLY'
    createdUtc = [DateTime]::UtcNow.ToString('o')
    checkpoint = [IO.Path]::GetFileName($destination)
    candidateBuilds = [ordered]@{windowsCheckpointPlayer=$windowsInfo.buildGuid;xrSyntheticPlayer=$xrReport.buildGuid;androidVersionCode=$androidBuild.versionCode;packageId=$androidBuild.packageId;androidArchitecture=$androidBuild.architecture;sourceArchiveSha256=$sourceArchiveHash}
    artifacts = @($copiedArtifacts)
    evidenceFiles = $copiedEvidence
    inputBinding = [ordered]@{sourceProjectInputCount=$sourceProjectMap.Count;windowsInputsMatchSourceZip=$true;androidInputsMatchSourceZip=$true;windowsAndAndroidInputsIdentical=$true;xrAndGardenSameSyntheticPlayerGuid=$true;windowsCheckpointGuid=$windowsInfo.buildGuid;xrSyntheticGuid=$xrReport.buildGuid;coreChecks=@($coreReport.passedChecks).Count;xrCases=@($xrReport.cases).Count;gardenAssets=@($gardenReport.assets).Count;notoNoticeCopiedUnmodifiedToWindowsApkAndSource=$true}
    testDisposition = [ordered]@{sourceAcceptanceMatrixCases=@($acceptance).Count;stillNotExecuted=$unexecutedAcceptance;windowsFreshDirectory=$windowsSmoke.status;physicalPico4='NOT_EXECUTED_NO_DEVICE';selectedApkInstallOrRuntime='NO_SELECTED_INSTALL_OR_RUNTIME_EVIDENCE';historicalEmulatorV5Preflight='FAILED_BEFORE_APK_INSTALL_NO_V5_APP_INSTALL_OR_LAUNCH';historicalTestInputSha256=$preflight.apkSha256;trueLan='NOT_EXECUTED';xrTracking='SYNTHETIC_WINDOWS_ONLY';performance='NOT_EXECUTED';finalV1='NOT_COMPLETE'}
    boundary = 'Candidate packaging and identity verification only; never final V1 acceptance. No package install, Unity, Player, ADB or emulator operation was executed by this script.'
    failure = $null
}
Write-Json 'CANDIDATE_SUMMARY.json' $summary
$testSummary = @'
# 候选测试摘要

| 范围 | 实际状态 | 证据与边界 |
|---|---|---|
| Windows 清洁构建、完整 ZIP 和新目录脚本 | 通过 | 发布 Player GUID `__WINDOWS_GUID__`；五角色、保存恢复、localhost TCP、撤销重连和受控启动器；不是可见 GUI 或真实 LAN |
| Android ARM64 构建 | 通过构建 | versionCode `__VERSION_CODE__`；无此 APK 安装／运行证据 |
| 同一源码归档重建 | 通过本机两平台构建核对 | 两份源输入各 __INPUTS__ 文件，与 ZIP 逐项相符；不保证字节级重现 |
| 纯逻辑 | __CORE__ 项通过，零诊断 | 归档源码哈希核对；不是 Unity Player |
| XR 合成场景与园林呈现 | __XR_CASES__ 项通过，园林审查通过 | 独立同源 Windows Player GUID `__XR_GUID__`；非 PICO 实机、非真实追踪或性能 |
| 历史 v5 模拟器启动预检 | 安装前失败 | `launchAttempts=0`，`installSucceeded=false`；无 v5 或本候选的应用测试结果 |
| 物理 PICO 4、PC↔PICO LAN、头显性能 | 未执行 | 无设备；OS 未确认，无帧率／延迟推断 |
| 最终验收 T01–T30 | 未结项 | `Documents/V1-Acceptance.csv` 原始状态照录；上述局部证据不提升任何最终用例状态 |
'@
$testSummary = $testSummary.Replace('__WINDOWS_GUID__', $windowsInfo.buildGuid).Replace('__VERSION_CODE__', [string]$androidBuild.versionCode).
    Replace('__INPUTS__', [string]$sourceProjectMap.Count).Replace('__CORE__', [string](@($coreReport.passedChecks).Count)).
    Replace('__XR_CASES__', [string](@($xrReport.cases).Count)).Replace('__XR_GUID__', $xrReport.buildGuid)
[IO.File]::WriteAllText((Resolve-ChildPath $stage 'TestSummary.md'), $testSummary, [Text.UTF8Encoding]::new($false))
$buildInfo = [ordered]@{
    kind = 'NONFINAL_GARDEN_CANDIDATE_CHECKPOINT_NOT_A_FINAL_RELEASE'
    createdUtc = $summary.createdUtc
    unity = $windowsInfo.unity
    unityRevision = $windowsInfo.unityRevision
    windows = [ordered]@{checkpointBuildGuid=$windowsInfo.buildGuid;package=$copiedArtifacts[0].path;sha256=$windowsInfo.packageZipSha256;buildReport='Evidence/Build/WindowsBuild.json';buildManifestSha256=(Get-Sha256 $windowsBuildPath);managedAssemblySha256=$windowsInfo.managedAssemblySha256}
    android = [ordered]@{packageId=$androidBuild.packageId;versionCode=$androidBuild.versionCode;architecture=$androidBuild.architecture;integrationPackage=$androidBuild.package;openXr=$androidBuild.unityOpenXr;protocol=$androidBuild.applicationProtocolVersion;assetCatalog=$androidBuild.assetCatalogVersion;apk=$copiedArtifacts[1].path;apkSha256=$androidBuild.apkSha256;buildReport='Evidence/Build/AndroidBuild.json';physicalPico4='NOT_EXECUTED_NO_DEVICE';selectedApkRuntime='NO_SELECTED_INSTALL_OR_RUNTIME_EVIDENCE';historicalV5EmulatorColdStart='FAILED_BEFORE_APK_INSTALL; zero launches; not an app failure or pass';historicalV5ApkSha256=$preflight.apkSha256}
    source = [ordered]@{archive=$copiedArtifacts[2].path;sha256=$sourceArchiveHash;sourceFiles=$sourceInfo.sourceFileCount;sourceRoot=$sourceName;provenance='Original export metadata is preserved; later extraction builds are separate evidence.'}
    sourceIdentity = [ordered]@{selectedProjectInputs=$sourceProjectMap.Count;windowsMatchesSourceArchive=$true;androidMatchesSourceArchive=$true;windowsAndAndroidInputsIdentical=$true;windowsCheckpointBuildGuid=$windowsInfo.buildGuid;xrReportPath=[IO.Path]::GetFileName($xrReportPath);xrSyntheticBuildGuid=$xrReport.buildGuid;gardenReportPath=[IO.Path]::GetFileName($gardenReportPath);gardenBuildGuid=$gardenReport.buildGuid}
    licenses = [ordered]@{font='Noto Sans CJK SC Regular 2.004';license='SIL Open Font License 1.1';sourceNoticeSha256=$sourceNoticeHash.sha256;windowsNoticeSha256=$windowsNoticeHash.sha256;androidNoticeSha256=$apkNoticeHash.sha256;identicalNoticeInAllThreeArtifacts=$true;provenanceDocument='ThirdParty/NotoSansCJKsc-Provenance.md'}
    verification = [ordered]@{windowsPackageHashAndExtraction=$true;windowsFreshDirectoryScriptedRoles=@($windowsSmoke.cases).Count;windowsPlayerGuid=$windowsInfo.buildGuid;offlineCoreChecks=@($coreReport.passedChecks).Count;syntheticXrCases=@($xrReport.cases).Count;gardenAuditAssets=@($gardenReport.assets).Count;selectedEvidenceHashesRechecked=$true}
    limitations = @('This checkpoint is not the final V1 release.', 'No physical PICO 4 is available; device OS remains unknown.', 'The historical v5 emulator preflight failed before installing its APK; it does not test the selected APK.', 'Synthetic Unity Player/XR reports are not visible GUI, tracked-head/controller, real LAN, comfort or performance evidence.', 'The T01–T30 matrix is preserved with original status values; unexecuted tests remain unexecuted.', 'Garden meshes are AI-assisted procedural geometry; course major-model originality is not established.')
    artifacts = @($copiedArtifacts)
    evidence = @($copiedEvidence)
}
Write-Json 'BUILD_INFO.json' $buildInfo

$checksumsPath = Resolve-ChildPath $stage 'SHA256SUMS.txt'
$checksumLines = foreach ($file in Get-ChildItem -LiteralPath $stage -File -Recurse -Force | Sort-Object FullName) {
    if ($file.FullName -eq $checksumsPath) { continue }
    (Get-Sha256 $file.FullName).ToLowerInvariant() + '  ' + [IO.Path]::GetRelativePath($stage, $file.FullName).Replace('\', '/')
}
[IO.File]::WriteAllLines($checksumsPath, $checksumLines, [Text.UTF8Encoding]::new($false))
$checksumFailures = @()
foreach ($line in Get-Content -LiteralPath $checksumsPath) {
    if ($line -notmatch '^([0-9a-f]{64})  (.+)$') { $checksumFailures += "Malformed checksum line: $line"; continue }
    $targetPath = Resolve-ChildPath $stage $Matches[2]
    if ((Get-Sha256 $targetPath).ToLowerInvariant() -ne $Matches[1]) { $checksumFailures += "Hash mismatch: $($Matches[2])" }
}
if ($checksumFailures.Count -gt 0) { throw ($checksumFailures -join "`n") }
$stage = Resolve-WorkspacePath $stage
$destination = Resolve-WorkspacePath $destination
Assert-Condition (-not (Test-Path -LiteralPath $destination)) "Refusing to replace an existing candidate: $destination"
[IO.Directory]::Move($stage, $destination)
Write-Output "NONFINAL candidate checkpoint created: $destination"
Write-Output "Windows ZIP SHA-256: $($windowsInfo.packageZipSha256)"
Write-Output "PICO ARM64 APK SHA-256: $($androidBuild.apkSha256)"
Write-Output "Source ZIP SHA-256: $sourceArchiveHash"
Write-Output 'Physical PICO 4 and final V1 acceptance remain unverified.'
