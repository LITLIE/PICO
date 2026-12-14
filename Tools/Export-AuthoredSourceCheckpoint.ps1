[CmdletBinding()]
param(
    [ValidateRange(2, 30)][int]$SettleSeconds = 4,
    [Parameter(Mandatory = $true)][switch]$SourceFreezeAcknowledged
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$workspacePrefix = $workspace.TrimEnd('\') + '\'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$stage = Join-Path $workspace ('.agent_tmp\source-export\' + $runId)
$sourceArchive = Join-Path $stage 'SourceProject-NONFINAL.zip'
$freshExtract = Join-Path $stage 'Extracted'
$stageReadme = Join-Path $stage 'README_源码检查点.md'
$stageInventory = Join-Path $stage 'SOURCE_INVENTORY.json'
$stageCheck = Join-Path $stage 'SourceExtractionCheck.json'
$stageBuildInfo = Join-Path $stage 'SOURCE_BUILD_INFO.json'
$stageChecksums = Join-Path $stage 'SHA256SUMS.txt'
$destination = Join-Path $workspace ('Releases\Checkpoints\Source-NONFINAL-' + $runId)
if (-not $SourceFreezeAcknowledged) { throw 'Source export is gated. Root must explicitly confirm that source edits are frozen before running this exporter.' }

$explicitFiles = @(
    'ACTION_GUIDE.md',
    'GOAL_PROMPT.md',
    'Project\README.md',
    'Project\.gitignore',
    'Documents\Progress.md',
    'Documents\TestEvidence\WorkRootCore-20261213T050600Z.json',
    'Documents\TestEvidence\V1-Acceptance-v10.csv',
    'Documents\TestEvidence\V1-Acceptance-v10.md',
    'Documents\TestEvidence\Windows-v10-Visible-Editing-20261213.json',
    'Documents\TestEvidence\Windows-v10-Visible-Editing-20261213.md',
    'Documents\TestEvidence\VisitCore-20261213.json',
    'Documents\TestEvidence\XrViewSmoke\20261212T170751197Z.json',
    'Documents\TestEvidence\XrViewSmoke\20261212T170751197Z-Garden.json',
    'Documents\TestEvidence\XrViewSmoke\20261212T170751197Z-MenuText.png',
    'Documents\TestEvidence\XrViewSmoke\20261212T170751197Z-Overview.png',
    'Documents\TestEvidence\XrViewSmoke\20261212T170751197Z-Window.png',
    'Documents\TestEvidence\XrViewSmoke\20261212T175659083Z.json',
    'Documents\TestEvidence\XrViewSmoke\20261212T175659083Z-Garden.json',
    'Documents\TestEvidence\XrViewSmoke\20261212T175659083Z-MenuText.png',
    'Documents\TestEvidence\XrViewSmoke\20261212T175659083Z-Overview.png',
    'Documents\TestEvidence\XrViewSmoke\20261212T175659083Z-Window.png',
    'Documents\TestEvidence\PhysicalPicoGardenV8-20261212T165031785Z.json',
    'Documents\TestEvidence\PhysicalPicoGardenV8-20261212T165302321Z.json',
    'Documents\TestEvidence\PhysicalPicoGardenV8-20261212T165526247Z.json',
    'Tools\Install-PicoGardenCandidate.ps1',
    'Documents\TestEvidence\DeviceInventory-20261212T161355258Z.json',
    'Documents\TestEvidence\LocomotionCore-20261212T162400Z.json',
    'Documents\TestEvidence\XrViewSmoke\20261212T163512406Z.json',
    'Documents\TestEvidence\XrViewSmoke\20261212T163512406Z-Garden.json',
    'Documents\TestEvidence\XrViewSmoke\20261212T163512406Z-MenuText.png',
    'Documents\Next-Iteration-Plan.md',
    'Documents\Decisions.md',
    'Documents\Environment.md',
    'Documents\Permissions.md',
    'Documents\AI_Use.md',
    'Documents\GardenModelSources.csv',
    'Documents\KnownIssues.md',
    'Documents\Pico4Acceptance.md',
    'Documents\CulturalNotes.md',
    'Documents\ThirdPartyAssets.csv',
    'References\AssetLicenses\NotoSansCJKsc-NOTICE.txt',
    'References\AssetLicenses\NotoSansCJKsc-OFL-1.1.txt',
    'References\AssetLicenses\NotoSansCJKsc-Provenance.md',
    'Documents\M1-Runtime-Check.md',
    'Documents\M2-Room-Contract.md',
    'Documents\M2-Source-Contract.md',
    'Documents\UserGuide.md',
    'Documents\CustomModels.md',
    'Import-Models.cmd',
    'Documents\TestEvidence\V1-Acceptance.csv',
    'Documents\TestEvidence\PhysicalPicoCleanProbe-20261211-Interpretation.md',
    'Documents\TestEvidence\ExistingPicoAdb-20261211T062951756Z.json',
    'Documents\TestEvidence\PhysicalPicoCleanProbe-20261211T062029494Z.json',
    'Documents\TestEvidence\PhysicalPicoRelaunch-20261211T073201161Z.json',
    'Documents\TestEvidence\PhysicalPicoXrDecode-20261211T083214110Z.json',
    'Documents\TestEvidence\PhysicalPicoRuntimeState-20261211T074319649Z.json',
    'Documents\TestEvidence\BuildAutomationRoslyn-20261211T092111611Z.json',
    'Documents\TestEvidence\AndroidBuildLogValidationTests-20261211T091416329Z.json',
    'Documents\TestEvidence\AndroidBuildLogValidationTests-20261211T093948216Z.json',
    'Documents\TestEvidence\SourceArchiveCoreTests-20261211T095400Z.json',
    'Documents\TestEvidence\PhysicalPicoGardenCandidate-20261211T102617162Z.json',
    'Documents\TestEvidence\PhysicalPicoGardenScreen-20261211T110647031Z.json',
    'Documents\TestEvidence\PhysicalPicoGardenScreen-20261211T111202973Z.json',
    'Documents\TestEvidence\PhysicalPicoGardenScreen-20261211T111202973Z.png',
    'Documents\TestEvidence\PhysicalPicoPowerState-20261211T123623502Z.json',
    'Documents\TestEvidence\Pico-A8110-528-SdkCompatibility-20261210.md',
    'Documents\TestEvidence\M2-BuildManifest-Current.json',
    'Documents\TestEvidence\M2-OfflineCoreTests.json',
    'Documents\TestEvidence\WindowsCleanSettingsExcluded-20261209T080714934Z.json',
    'Documents\TestEvidence\WindowsCleanSettingsExcluded-20261210T010102471Z.json',
    'Documents\TestEvidence\WindowsCleanCandidate-VisibleSmoke-20261209.md',
    'Documents\TestEvidence\M5-PC-Observation-20261209.md',
    'Documents\TestEvidence\PicoGardenRoomBuild-20261209T120457975Z.json',
    'Documents\TestEvidence\PicoGardenRoomBuild-20261209T145107432Z.json',
    'Documents\TestEvidence\PicoGardenRoomBuild-20261209T152446496Z.json',
    'Documents\TestEvidence\PicoGardenRoomBuild-20261210T024026484Z.json',
    'Documents\TestEvidence\SourceAndroidRebuild-20261210.md',
    'Documents\TestEvidence\AndroidStartupReview-20261210.md',
    'Documents\TestEvidence\PicoGardenRoomColdStart-20261210.md',
    'Documents\TestEvidence\PicoColdStartHarnessReview-20261210.md',
    'Documents\TestEvidence\PicoGardenRoomEmulator\Run-20261210T025807573Z.json',
    'Documents\TestEvidence\M5-Garden-Layout-20261210.json',
    'Documents\TestEvidence\M5-Garden-Authority-20261210.json',
    'Documents\TestEvidence\PicoGardenRoomEmulator\Run-20261209T153017575Z.json',
    'Documents\TestEvidence\XrViewSmoke\20261209T154216574Z.json',
    'Documents\TestEvidence\XrViewSmoke\20261209T154216574Z.json.sha256',
    'Documents\TestEvidence\XrViewSmoke\20261210T032005320Z.json',
    'Documents\TestEvidence\XrViewSmoke\20261210T032005320Z.json.sha256',
    'Documents\TestEvidence\XrViewSmoke\20261210T032005320Z-Garden.json',
    'Documents\TestEvidence\PicoXrProbeParserTests.json',
    'Documents\TestEvidence\M4-VisitorSafety-FirstAttempt.json',
    'Documents\TestEvidence\M4-RejectedLease-FirstAttempt.json',
    'Documents\TestEvidence\M4-RejectedLeaseRelay-FirstAttempt.json',
    'Documents\TestEvidence\M1-PicoIntegrationEmulator-XR.md',
    'Tools\Export-AuthoredSourceCheckpoint.ps1',
    'Documents\TestEvidence\PostV6-SourceStatus.md',
    'Documents\TestEvidence\PostV6-CoreTests-20261210T123000000Z.json',
    'Documents\TestEvidence\VRTextFixDesign.md',
    'Documents\TestEvidence\XrMenuRoslynCompile-20261210T122603041Z.json',
    'Documents\TestEvidence\PicoGardenRoomInputPlans\V6-JoinAndCopy.json',
    'Tools\PicoEmulatorRoomTapApproval.md',
    'Tools\Source-Checkpoint-README.md',
    'Tools\NONFINAL-Windows-Checkpoint-README.md',
    'Tools\Nonfinal-Garden-Release-README.md'
)

$toolFiles = @(
    'Import-Model.cjs',
    'Get-PicoDeviceInfo.ps1',
    'Query-ExistingPicoAdb.ps1',
    'Invoke-PhysicalPicoCleanProbe.ps1',
    'Invoke-ExistingCleanProbeRelaunch.ps1',
    'Invoke-PhysicalPicoGardenCandidate.ps1',
    'Capture-PhysicalPicoGardenScreen.ps1',
    'Capture-PhysicalPicoStartupState.ps1',
    'Capture-PhysicalPicoRuntimeState.ps1',
    'Decode-PhysicalPicoXrLog.ps1',
    'Test-BuildAutomationRoslynCompile.ps1',
    'Invoke-M1WindowsBuild.ps1',
    'Invoke-M3EditorPlayerSmoke.ps1',
    'Invoke-M3UndoPlayerSmoke.ps1',
    'Invoke-NonfinalCheckpointSmoke.ps1',
    'Invoke-OfflineCoreTests.ps1',
    'Invoke-PicoEmulatorApkSmoke.ps1',
    'Invoke-PicoFreeWindowsBuild.ps1',
    'Invoke-PicoGardenRoomBuild.ps1',
    'AndroidBuildLogValidation.ps1',
    'Test-AndroidBuildLogValidation.ps1',
    'Invoke-PicoIntegrationCleanOpenXrBuild.ps1',
    'Invoke-PicoIntegrationOpenXrBuild.ps1',
    'Invoke-RoomPlayerSmoke.ps1',
    'Invoke-XrViewSmoke.ps1',
    'New-M2BuildManifest.ps1',
    'Package-GrayboxCheckpoint.ps1',
    'Package-NonfinalWindowsCheckpoint.ps1',
    'Verify-SourceCheckpointRebuild.ps1',
    'Publish-NonfinalGardenCandidate.ps1',
    'Stage-M1WindowsSmoke.ps1',
    'Start-M1WindowsPlayer.ps1',
    'Start-M2VisiblePlayer.ps1',
    'Start-NonfinalWindowsCheckpoint.ps1',
    'Start-WindowsCleanCandidate.ps1',
    'Invoke-WindowsWorkRootSmoke.ps1',
    'Start-PicoEmulator.bat',
    'Test-PicoXrProbeParsing.ps1'
)

$excludedAssetPaths = @(
    'Resources/PICOProjectSetting.asset',
    'Resources/PICOProjectSetting.asset.meta',
    'Resources/PXR_PlatformSetting.asset',
    'Resources/PXR_PlatformSetting.asset.meta',
    'Resources/PXR_ProjectSetting.asset',
    'Resources/PXR_ProjectSetting.asset.meta',
    'XR/Loaders/PXR_Loader.asset',
    'XR/Loaders/PXR_Loader.asset.meta',
    'XR/Settings/PXR_Settings.asset',
    'XR/Settings/PXR_Settings.asset.meta'
)

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($workspacePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Source export path escaped the authorized workspace: $resolved"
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
}

function Assert-NoTreeReparsePoints {
    foreach ($rootRelative in @('Project\Assets', 'Project\Packages', 'Project\ProjectSettings', 'Validation')) {
        $rootPath = Join-Path $workspace $rootRelative
        Assert-WorkspacePath $rootPath
        foreach ($item in Get-ChildItem -LiteralPath $rootPath -Recurse -Force) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "A source tree developed a linked path during collection: $($item.FullName)"
            }
        }
    }
}

function Add-SourceFile {
    param(
        [Parameter(Mandatory = $true)][string]$WorkspaceRelativePath,
        [Parameter(Mandatory = $true)][string]$ArchiveRelativePath,
        [Parameter(Mandatory = $true)][string]$Reason
    )
    $sourcePath = [IO.Path]::GetFullPath((Join-Path $workspace $WorkspaceRelativePath))
    Assert-WorkspacePath $sourcePath
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) { throw "Selected source file is missing: $WorkspaceRelativePath" }
    if ($ArchiveRelativePath.StartsWith('/') -or $ArchiveRelativePath.Contains('..') -or $ArchiveRelativePath.Contains('\')) {
        throw "Unsafe archive relative path: $ArchiveRelativePath"
    }
    $extension = [IO.Path]::GetExtension($sourcePath)
    if ($extension -match '(?i)^\.(?:apk|aab|dll|exe|zip|7z|aar|jar|unitypackage|so)$') {
        throw "Binary or vendor package content is not allowed in the source archive: $WorkspaceRelativePath"
    }
    $target = Join-Path $stage ($ArchiveRelativePath.Replace('/', [IO.Path]::DirectorySeparatorChar))
    Assert-WorkspacePath $target
    $parent = Split-Path -Parent $target
    [IO.Directory]::CreateDirectory($parent) | Out-Null
    Copy-Item -LiteralPath $sourcePath -Destination $target
    $hash = (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash
    $key = $ArchiveRelativePath.Replace('\', '/')
    if ($sourceMap.Contains($key)) { throw "Duplicate source archive path: $key" }
    $sourceMap[$key] = [ordered]@{
        archivePath = $key
        sourcePath = [IO.Path]::GetRelativePath($workspace, $sourcePath).Replace('\', '/')
        bytes = (Get-Item -LiteralPath $sourcePath).Length
        sha256Before = $hash
        sha256AfterCopy = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
        reason = $Reason
    }
}

foreach ($path in @($workspace, $stage, $destination)) { Assert-WorkspacePath $path }
if (Test-Path -LiteralPath $stage -PathType Container) { throw "Source export staging path already exists: $stage" }
if (Test-Path -LiteralPath $destination) { throw "Source checkpoint destination already exists: $destination" }
$activeUnity = @(Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'Unity.exe' })
if ($activeUnity.Count -gt 0) { throw 'Unity is running; wait until all source edits/imports settle before exporting.' }
[IO.Directory]::CreateDirectory($stage) | Out-Null
$sourceMap = @{}

foreach ($rootRelative in @('Project\Assets', 'Project\Packages', 'Project\ProjectSettings', 'Validation')) {
    $rootPath = Join-Path $workspace $rootRelative
    Assert-WorkspacePath $rootPath
    $reparse = @(Get-ChildItem -LiteralPath $rootPath -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint })
    if ($reparse.Count -gt 0) { throw "Selected source tree contains a reparse point: $($reparse[0].FullName)" }
}

foreach ($file in Get-ChildItem -LiteralPath (Join-Path $workspace 'Project\Assets') -Recurse -File -Force) {
    $relative = [IO.Path]::GetRelativePath((Join-Path $workspace 'Project\Assets'), $file.FullName).Replace('\', '/')
    if ($excludedAssetPaths -ccontains $relative) { continue }
    Add-SourceFile -WorkspaceRelativePath ([IO.Path]::GetRelativePath($workspace, $file.FullName)) -ArchiveRelativePath ('Project/Assets/' + $relative) -Reason 'Authored Unity assets/scripts/scenes; non-vendor content.'
}

foreach ($rootRelative in @('Project\Packages', 'Project\ProjectSettings', 'Validation')) {
    $sourceRoot = Join-Path $workspace $rootRelative
    $archiveRoot = $rootRelative.Replace('\', '/')
    foreach ($file in Get-ChildItem -LiteralPath $sourceRoot -Recurse -File -Force) {
        $relative = [IO.Path]::GetRelativePath($sourceRoot, $file.FullName).Replace('\', '/')
        Add-SourceFile -WorkspaceRelativePath ([IO.Path]::GetRelativePath($workspace, $file.FullName)) -ArchiveRelativePath ($archiveRoot + '/' + $relative) -Reason 'Unity project dependency/configuration or authored validation source.'
    }
}

foreach ($relative in $explicitFiles) {
    if ($relative.StartsWith('Tools\') -and $toolFiles -contains ([IO.Path]::GetFileName($relative))) { continue }
    Add-SourceFile -WorkspaceRelativePath $relative -ArchiveRelativePath $relative.Replace('\', '/') -Reason 'Selected current project guide, source, build evidence or disclosure.'
}
foreach ($name in $toolFiles) {
    Add-SourceFile -WorkspaceRelativePath ('Tools\' + $name) -ArchiveRelativePath ('Tools/' + $name) -Reason 'Selected authored build/validation utility; emulator binaries and launcher excluded.'
}

$allStageFiles = @(Get-ChildItem -LiteralPath $stage -Recurse -File -Force)
$badContent = @($allStageFiles | Where-Object {
    $_.FullName -match '(?i)\\(Library|Temp|Logs|Builds|Build|\.private|\.agent_cache|swan_rls_spaceos_K_pico_emulator_win64|PackageCache)(\\|$)' -or
    $_.Extension -match '(?i)^\.(apk|aab|dll|exe|zip|7z|aar|jar|unitypackage|so)$'
})
if ($badContent.Count -gt 0) { throw "Excluded generated/vendor content unexpectedly entered source staging: $($badContent[0].FullName)" }
$picoVendorHits = @($allStageFiles | Where-Object {
    $_.FullName -match '(?i)\\(PXR_Loader\.asset|PXR_Settings\.asset|PICOProjectSetting\.asset|PXR_PlatformSetting\.asset|PXR_ProjectSetting\.asset)(\.meta)?$'
})
if ($picoVendorHits.Count -gt 0) { throw "Vendor-script-backed PICO settings were included: $($picoVendorHits[0].FullName)" }

$packageManifest = Get-Content -LiteralPath (Join-Path $workspace 'Project\Packages\manifest.json') -Raw | ConvertFrom-Json
$picoDependency = $packageManifest.dependencies.'com.unity.xr.picoxr'
if ([string]::IsNullOrWhiteSpace($picoDependency) -or $picoDependency -notmatch 'e0740bf309b26a0b9adae33c506514569bfe5d38') {
    throw 'The source package coordinate is absent or no longer pinned to the reviewed immutable PICO Integration SDK commit.'
}

$excludedRoots = @(
    'Project/Library/', 'Project/Temp/', 'Project/Logs/', 'Project/UserSettings/',
    'Builds/', 'Releases/', 'Logs/', '.agent_cache/', '.private/', 'Imports/',
    'UserData/', 'swan_rls_spaceos_K_pico_emulator_win64/',
    'Project/Library/PackageCache/com.unity.xr.picoxr@*',
    'SDK-copy archives and vendor source clones',
    'Generated/retained vendor settings assets listed below',
    'Generated Windows Players, APKs and other binaries'
)

$readme = @"
# Source archive

Status: **NONFINAL source checkpoint; not a verified reproducible release**.

The archive contains selected authored Unity assets, source, Packages metadata, ProjectSettings, tests, build utilities and current development documents. It also includes the unmodified, OFL-licensed Noto Sans CJK SC font and the complete license. It excludes executable products, Library/Temp/Logs, user data, caches, emulator packages, private files, and PICO vendor source/binary/cache copies.

## PICO Integration SDK boundary

`Project/Packages/manifest.json` and `packages-lock.json` preserve the official PICO Integration SDK coordinate pinned to immutable commit `e0740bf309b26a0b9adae33c506514569bfe5d38`. The user explicitly accepted the terms on 2026-12-09. Any person who accesses/restores that dependency must independently review and accept the applicable official terms; the SDK and its vendor source are not included in this archive and this archive does not grant redistribution permission.

The following vendor-script-backed settings files and their `.meta` records were excluded only from this archive. The active project was not edited:

$(($excludedAssetPaths | ForEach-Object { '- `Project/Assets/' + $_ } ) -join "`n")

Other `PXR_*` package references or the package coordinate are metadata only; no SDK package cache, source clone, archive, runtime DLL/SO/AAR or emulator binary is present in this ZIP. `SOURCE_INVENTORY.json` enumerates every included file and the exclusions.

## Rebuild attempt guide

1. Extract into a new directory under `D:\VR_PICO` and use Unity `2022.3.34f1c1`.
2. Let Unity Package Manager resolve the pinned dependencies. If restoring `com.unity.xr.picoxr`, first review/accept the official terms for the environment and fetch from the declared official repository; never copy the dependency into this ZIP.
3. Run the extracted Tools/Invoke-OfflineCoreTests.ps1 with -SourceDirectory pointing to this extracted root and -OutputReportPath pointing to a new report under D:\VR_PICO\Documents\TestEvidence. The script records every actual source input hash.
4. Run the extracted Tools/Invoke-PicoFreeWindowsBuild.ps1 with -ExcludePicoGeneratedSettings and -SourceProjectPath pointing to this extracted Project directory. It builds an isolated clone into a new timestamped D:\VR_PICO\Builds\Windows directory and records source hashes. Run Package-NonfinalWindowsCheckpoint.ps1 with -BuildManifestPath pointing to that new build report to test a fresh extraction.
5. For the packaged Windows data path, use Tools/Invoke-WindowsWorkRootSmoke.ps1 with the fresh extracted Player directory. It writes the 12m sample only beside that extracted Player, exits, reloads it in a second process, and checks that the formal workspace slot stayed byte-identical.
6. Android rebuilding requires the declared SDK dependency to be restored separately under its applicable terms. Run the extracted Tools/Invoke-PicoGardenRoomBuild.ps1 with -SourceProjectPath, -CachedPicoPackagePath for the verified immutable SDK tree, and a new -VersionCode. It prepares OpenXR and regenerates excluded vendor settings only in the isolated clone. Build success and dependency hashes are separate from physical PICO testing.

This metadata describes export time. Consult a separately timestamped post-export verification or candidate BUILD_INFO for independent rebuild evidence from this exact ZIP, when present. Restoring with inventoried existing official caches can demonstrate an independent project rebuild on this machine, not bit-identical outputs or arbitrary clean-machine acquisition. True PICO 4 behavior, physical PC↔PICO LAN and performance require device testing.

## Project disclosure

The current courtyard and modules are AI-assisted procedural Unity models. The offline generator and vertex-pigment shader are included; the build bakes reusable meshes. See Documents/AI_Use.md, Documents/GardenModelSources.csv, and References/AssetLicenses for exact disclosure and license notices. No third-party art pack is included. This archive does not declare course compliance or V1 completion.
"@
[IO.File]::WriteAllText($stageReadme, $readme, [Text.UTF8Encoding]::new($false))
$readmeArchive = 'README_源码检查点.md'
$sourceMap[$readmeArchive] = [ordered]@{
    archivePath = $readmeArchive
    sourcePath = 'generated in this export from reviewed scoped notes'
    bytes = (Get-Item -LiteralPath $stageReadme).Length
    sha256Before = (Get-FileHash -LiteralPath $stageReadme -Algorithm SHA256).Hash
    sha256AfterCopy = (Get-FileHash -LiteralPath $stageReadme -Algorithm SHA256).Hash
    reason = 'Authored NONFINAL export README, SDK terms/reproducibility boundary and rebuild instructions.'
}

Start-Sleep -Seconds $SettleSeconds
Assert-NoTreeReparsePoints
$sourceStable = $true
foreach ($entry in $sourceMap.Values) {
    if ($entry.sourcePath -eq 'generated in this export from reviewed scoped notes') { continue }
    $path = Join-Path $workspace ($entry.sourcePath.Replace('/', '\'))
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or
        (Get-Item -LiteralPath $path).Length -ne $entry.bytes -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $entry.sha256Before) {
        $sourceStable = $false
        throw "A selected source file changed during checkpoint collection: $($entry.sourcePath)"
    }
    $stagedPath = Join-Path $stage ($entry.archivePath.Replace('/', [IO.Path]::DirectorySeparatorChar))
    if ((Get-FileHash -LiteralPath $stagedPath -Algorithm SHA256).Hash -ne $entry.sha256AfterCopy) {
        throw "Staged source content changed before archive creation: $($entry.archivePath)"
    }
}

$selectedRootMap = @{}
foreach ($rootRelative in @('Project\Assets', 'Project\Packages', 'Project\ProjectSettings', 'Validation')) {
    $sourceRoot = Join-Path $workspace $rootRelative
    $archiveRoot = $rootRelative.Replace('\', '/')
    foreach ($file in Get-ChildItem -LiteralPath $sourceRoot -Recurse -File -Force) {
        $relative = [IO.Path]::GetRelativePath($sourceRoot, $file.FullName).Replace('\', '/')
        if ($rootRelative -eq 'Project\Assets' -and $excludedAssetPaths -ccontains $relative) { continue }
        $archivePath = $archiveRoot + '/' + $relative
        $selectedRootMap[$archivePath] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
}
foreach ($archivePath in $selectedRootMap.Keys) {
    if (-not $sourceMap.Contains($archivePath) -or $sourceMap[$archivePath].sha256Before -ne $selectedRootMap[$archivePath]) {
        throw "A source file was added or changed during collection: $archivePath"
    }
}
foreach ($entry in $sourceMap.Values | Where-Object { $_.archivePath -match '^(Project/Assets|Project/Packages|Project/ProjectSettings|Validation)/' }) {
    if (-not $selectedRootMap.Contains($entry.archivePath)) { throw "A selected source file disappeared during collection: $($entry.archivePath)" }
}

$inventory = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = 'NONFINAL_AUTHORED_SOURCE_CHECKPOINT'
    unity = '2022.3.34f1c1'
    sourceFiles = @($sourceMap.Values | Sort-Object archivePath)
    excludedRoots = $excludedRoots
    excludedVendorAssets = $excludedAssetPaths
    vendorBinaryOrSourceArchiveCount = 0
    sourceStableBeforeArchive = $sourceStable
    selectedTreeFileCount = $selectedRootMap.Count
    selectedTreeStableAcrossCollection = $true
    packageCoordinate = [ordered]@{
        package = 'com.unity.xr.picoxr'
        version = $picoDependency
        immutableCommit = 'e0740bf309b26a0b9adae33c506514569bfe5d38'
        sourceCodeIncluded = $false
        userTermsAcceptedUtc = '2026-12-09 (user explicitly accepted; every archive recipient must independently review applicable terms)'
    }
    buildRelation = [ordered]@{
        relatedHistoricalWindowsBuildGuid = 'ab3f20674a5e412f98199907b2317edb'
        historicalWindowsBuildManifest = 'Documents/TestEvidence/WindowsCleanSettingsExcluded-20261209T080714934Z.json'
        claimsVersionMatchToHistoricalWindowsBuild = $false
        independentlyRebuiltFromThisArchive = $false
        verifiedReproducible = $false
        note = 'These sources are a new active-project checkpoint. They may contain newer edits than the historical Windows build; no version match or extracted-archive rebuild is claimed.'
    }
}
[IO.File]::WriteAllText($stageInventory, ($inventory | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))

[IO.Directory]::CreateDirectory($freshExtract) | Out-Null
$archive = [IO.Compression.ZipFile]::Open($sourceArchive, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($entry in $sourceMap.Values | Sort-Object archivePath) {
        $filePath = Join-Path $stage ($entry.archivePath.Replace('/', [IO.Path]::DirectorySeparatorChar))
        $zipEntry = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive, $filePath, $entry.archivePath, [IO.Compression.CompressionLevel]::Optimal)
    }
    $inventoryEntry = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $archive, $stageInventory, 'SOURCE_INVENTORY.json', [IO.Compression.CompressionLevel]::Optimal)
}
finally { $archive.Dispose() }

$completedArchive = [IO.Compression.ZipFile]::OpenRead($sourceArchive)
try {
    if ($completedArchive.Entries.Count -ne $sourceMap.Count + 1) { throw 'Completed source ZIP entry count differs from inventory.' }
    foreach ($entry in $sourceMap.Values) {
        $completedEntry = $completedArchive.GetEntry($entry.archivePath)
        if ($null -eq $completedEntry -or $completedEntry.Length -ne $entry.bytes) {
            throw "Completed ZIP entry length differs from inventory: $($entry.archivePath)"
        }
    }
}
finally { $completedArchive.Dispose() }

[IO.Compression.ZipFile]::ExtractToDirectory($sourceArchive, $freshExtract)
$extractionRecords = [Collections.Generic.List[object]]::new()
foreach ($entry in $sourceMap.Values | Sort-Object archivePath) {
    $path = Join-Path $freshExtract ($entry.archivePath.Replace('/', [IO.Path]::DirectorySeparatorChar))
    Assert-WorkspacePath $path
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Extracted source entry is missing: $($entry.archivePath)" }
    $length = (Get-Item -LiteralPath $path).Length
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    if ($length -ne $entry.bytes -or $hash -ne $entry.sha256AfterCopy) { throw "Extracted source entry hash mismatch: $($entry.archivePath)" }
    $extractionRecords.Add([ordered]@{path=$entry.archivePath;bytes=$length;sha256=$hash;matches=$true})
}
$extractedInventoryPath = Join-Path $freshExtract 'SOURCE_INVENTORY.json'
if (-not (Test-Path -LiteralPath $extractedInventoryPath -PathType Leaf) -or
    (Get-FileHash -LiteralPath $extractedInventoryPath -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $stageInventory -Algorithm SHA256).Hash) {
    throw 'Fresh extracted source inventory does not match the staged inventory.'
}

Start-Sleep -Seconds $SettleSeconds
Assert-NoTreeReparsePoints
foreach ($entry in $sourceMap.Values) {
    if ($entry.sourcePath -eq 'generated in this export from reviewed scoped notes') { continue }
    $path = Join-Path $workspace ($entry.sourcePath.Replace('/', '\'))
    if ((Get-Item -LiteralPath $path).Length -ne $entry.bytes -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $entry.sha256Before) {
        throw "Selected project source changed while ZIP was created: $($entry.sourcePath)"
    }
}

$check = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = 'SOURCE_ZIP_AND_FRESH_EXTRACTION_HASHES_PASSED_NONFINAL'
    sourceArchive = 'SourceProject-NONFINAL.zip'
    sourceArchiveBytes = (Get-Item -LiteralPath $sourceArchive).Length
    sourceArchiveSha256 = (Get-FileHash -LiteralPath $sourceArchive -Algorithm SHA256).Hash
    extractedDirectory = 'Extracted'
    sourceFileCount = $sourceMap.Count
    extractedSourceFileCount = $extractionRecords.Count
    archiveInventoryFile = 'SOURCE_INVENTORY.json'
    allExtractedSourceHashesMatch = $true
    sourceHashesStableBeforeAndAfterExport = $true
    sourceWasIndependentlyRebuilt = $false
    entries = $extractionRecords.ToArray()
}
[IO.File]::WriteAllText($stageCheck, ($check | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
$destinationPrefix = $destination.TrimEnd('\') + '\'
foreach ($item in Get-ChildItem -LiteralPath $destination -Recurse -Force -ErrorAction SilentlyContinue) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Destination tree contains a linked path: $($item.FullName)" }
}

[IO.Directory]::CreateDirectory($destination) | Out-Null
$finalZip = Join-Path $destination 'SourceProject-NONFINAL.zip'
$finalInventory = Join-Path $destination 'SOURCE_INVENTORY.json'
$finalCheck = Join-Path $destination 'SourceExtractionCheck.json'
$finalReadme = Join-Path $destination 'README_源码检查点.md'
$finalInfo = Join-Path $destination 'SOURCE_BUILD_INFO.json'
$finalChecksumsPath = Join-Path $destination 'SHA256SUMS.txt'
Copy-Item -LiteralPath $sourceArchive -Destination $finalZip
Copy-Item -LiteralPath $stageInventory -Destination $finalInventory
Copy-Item -LiteralPath $stageCheck -Destination $finalCheck
Copy-Item -LiteralPath $stageReadme -Destination $finalReadme
$finalBuildInfo = [ordered]@{
    status = 'NONFINAL_SOURCE_CHECKPOINT_NOT_INDEPENDENTLY_REBUILT'
    createdUtc = [DateTime]::UtcNow.ToString('o')
    unity = '2022.3.34f1c1'
    package = [ordered]@{name='com.unity.xr.picoxr';commit='e0740bf309b26a0b9adae33c506514569bfe5d38';vendorPackageBundled=$false;termsAcceptanceDate='2026-12-09'}
    sourceArchive = 'SourceProject-NONFINAL.zip'
    sourceArchiveBytes = (Get-Item -LiteralPath $finalZip).Length
    sourceArchiveSha256 = (Get-FileHash -LiteralPath $finalZip -Algorithm SHA256).Hash
    sourceFileCount = $sourceMap.Count
    excludedAssets = $excludedAssetPaths
    excludedGeneratedAndPrivateRoots = $excludedRoots
    relatedHistoricalWindowsBuildGuid = 'ab3f20674a5e412f98199907b2317edb'
    claimsVersionMatchToHistoricalWindowsBuild = $false
    independentlyRebuiltFromArchive = $false
    reproducibilityClaim = 'NOT_ESTABLISHED'
    tests = [ordered]@{zipCreate='PASSED';freshExtractionHashCheck='PASSED';offlineCoreTestsFromExtractedArchive='NOT_RUN';windowsRebuildFromExtractedArchive='NOT_RUN';androidRebuildFromExtractedArchive='NOT_RUN'}
    finalV1Release = $false
}
[IO.File]::WriteAllText($finalInfo, ($finalBuildInfo | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
$checksums = foreach ($file in Get-ChildItem -LiteralPath $destination -File -Recurse -Force | Sort-Object FullName) {
    if ($file.FullName -eq $finalChecksumsPath) { continue }
    (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetRelativePath($destination, $file.FullName).Replace('\', '/')
}
[IO.File]::WriteAllLines($finalChecksumsPath, $checksums, [Text.UTF8Encoding]::new($false))
$checksumFailures = [Collections.Generic.List[string]]::new()
foreach ($line in Get-Content -LiteralPath $finalChecksumsPath) {
    if ($line.Length -lt 68) { $checksumFailures.Add("Malformed checksum line: $line"); continue }
    $expectedHash = $line.Substring(0, 64)
    $relative = $line.Substring(66)
    $path = [IO.Path]::GetFullPath((Join-Path $destination ($relative.Replace('/', [IO.Path]::DirectorySeparatorChar))))
    if (-not $path.StartsWith($destinationPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        $checksumFailures.Add("Checksum path escaped checkpoint: $relative"); continue
    }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { $checksumFailures.Add("Missing checkpoint file: $relative"); continue }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expectedHash) {
        $checksumFailures.Add("Checkpoint hash mismatch: $relative")
    }
}
if ($checksumFailures.Count -gt 0) { throw ($checksumFailures -join "`n") }
if ((Get-FileHash -LiteralPath (Join-Path $destination 'SourceProject-NONFINAL.zip') -Algorithm SHA256).Hash -ne $finalBuildInfo.sourceArchiveSha256) {
    throw 'Final source archive hash differs from SOURCE_BUILD_INFO.json.'
}
Write-Output "NONFINAL authored source checkpoint created: $destination"
Write-Output "Source ZIP SHA-256: $($finalBuildInfo.sourceArchiveSha256)"
Write-Output "Source files: $($sourceMap.Count); extraction hashes verified: $($extractionRecords.Count)"
Write-Output 'Independent build from extracted source: NOT RUN; reproducibility is not claimed.'
