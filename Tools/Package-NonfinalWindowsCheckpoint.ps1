[CmdletBinding()]
param(
    [ValidateRange(1024, 65534)][int]$SyncPort = 47881,
    [Parameter(Mandatory = $true)][string]$BuildManifestPath
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$prefix = $workspace.TrimEnd('\') + '\'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$buildManifest = [IO.Path]::GetFullPath($BuildManifestPath)
if (-not $buildManifest.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'Build manifest must stay inside D:\VR_PICO.' }
if (-not (Test-Path -LiteralPath $buildManifest -PathType Leaf)) { throw "Build manifest is missing: $buildManifest" }
$selectedBuild = Get-Content -LiteralPath $buildManifest -Raw | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($selectedBuild.output)) { throw 'The selected manifest has no Player output path.' }
$buildRoot = Split-Path -Parent ([IO.Path]::GetFullPath((Join-Path $workspace $selectedBuild.output)))
$destination = Join-Path $workspace ('Releases\Checkpoints\Windows-NONFINAL-' + $runId)
$stagedPlayer = Join-Path $destination 'Windows'
$freshRoot = Join-Path $workspace ('.agent_tmp\checkpoint-fresh\Windows-NONFINAL-' + $runId)
$evidence = Join-Path $destination 'Evidence'
$zipPath = Join-Path $destination 'Jiangnan-Windows-NONFINAL.zip'
$infoPath = Join-Path $destination 'BUILD_INFO.json'
$summaryPath = Join-Path $destination 'CheckpointResult.json'
$checksumPath = Join-Path $destination 'SHA256SUMS.txt'
$launcherSource = Join-Path $workspace 'Tools\Start-NonfinalWindowsCheckpoint.ps1'
$readmeSource = Join-Path $workspace 'Tools\NONFINAL-Windows-Checkpoint-README.md'
$smokeScript = Join-Path $workspace 'Tools\Invoke-NonfinalCheckpointSmoke.ps1'

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the workspace: $resolved"
    }
    $ancestor = $resolved
    while ($ancestor) {
        if (Test-Path -LiteralPath $ancestor) {
            if ((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a reparse point: $ancestor" }
        }
        if ($ancestor -eq $workspace) { break }
        $ancestor = [IO.Path]::GetDirectoryName($ancestor)
    }
}

function Get-Inventory {
    param([Parameter(Mandatory = $true)][string]$Directory)
    return @(foreach ($file in Get-ChildItem -LiteralPath $Directory -Recurse -File -Force) {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($Directory, $file.FullName).Replace('\', '/')
            bytes = $file.Length
            sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
    })
}

foreach ($path in @($buildRoot, $buildManifest, $destination, $stagedPlayer, $freshRoot, $evidence, $zipPath,
        $infoPath, $summaryPath, $checksumPath, $launcherSource, $readmeSource, $smokeScript)) { Assert-WorkspacePath $path }
foreach ($path in @($destination, $freshRoot)) {
    if (Test-Path -LiteralPath $path) { throw "Preserve prior output; requested checkpoint path already exists: $path" }
}
foreach ($path in @($buildManifest, $launcherSource, $readmeSource, $smokeScript)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Required checkpoint input is missing: $path" }
}
foreach ($item in Get-ChildItem -LiteralPath $buildRoot -Recurse -Force) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked build content: $($item.FullName)" }
}
$manifest = Get-Content -LiteralPath $buildManifest -Raw | ConvertFrom-Json
if ($manifest.buildPipelineSuccess -ne $true -or $manifest.compilerErrorCount -ne 0 -or $manifest.picoRuntimeFileCount -ne 0) {
    throw 'The selected build manifest does not prove a clean no-PICO-runtime build.'
}
$expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($entry in $manifest.files) {
    if (-not $expected.Add($entry.path)) { throw "Duplicate build-manifest path: $($entry.path)" }
    $path = [IO.Path]::GetFullPath((Join-Path $buildRoot $entry.path))
    if (-not $path.StartsWith($buildRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Build-manifest path escaped its root.' }
    Assert-WorkspacePath $path
    $file = Get-Item -LiteralPath $path -Force
    if ($file.PSIsContainer -or $file.Length -ne $entry.bytes -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $entry.sha256) {
        throw "A Player file differs from the selected build manifest: $($entry.path)"
    }
}
$sourceFiles = @(Get-ChildItem -LiteralPath $buildRoot -Recurse -File -Force)
if ($sourceFiles.Count -ne $expected.Count) { throw 'The Player has extra or missing files compared with its build manifest.' }

[IO.Directory]::CreateDirectory($destination) | Out-Null
[IO.Directory]::CreateDirectory($evidence) | Out-Null
Copy-Item -LiteralPath $buildRoot -Destination $stagedPlayer -Recurse
Copy-Item -LiteralPath $launcherSource -Destination (Join-Path $stagedPlayer 'Start-NonfinalWindowsCheckpoint.ps1')
foreach ($relative in @('Import-Models.cmd', 'Tools\Import-Model.cjs', 'Documents\CustomModels.md')) {
    $sourceModelTool = Join-Path (Split-Path -Parent $PSScriptRoot) $relative
    $targetModelTool = Join-Path $stagedPlayer $relative
    Assert-WorkspacePath $sourceModelTool
    Assert-WorkspacePath $targetModelTool
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($targetModelTool)) | Out-Null
    Copy-Item -LiteralPath $sourceModelTool -Destination $targetModelTool
}
Copy-Item -LiteralPath $readmeSource -Destination (Join-Path $stagedPlayer 'README_使用说明.md')
Copy-Item -LiteralPath $readmeSource -Destination (Join-Path $destination 'README_使用说明.md')
Copy-Item -LiteralPath $buildManifest -Destination (Join-Path $evidence 'InputBuildManifest.json')
$stagedInventory = @(Get-Inventory $stagedPlayer)
[IO.Compression.ZipFile]::CreateFromDirectory($stagedPlayer, $zipPath, [IO.Compression.CompressionLevel]::Optimal, $false)
[IO.Directory]::CreateDirectory((Split-Path -Parent $freshRoot)) | Out-Null
[IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $freshRoot)
$freshInventory = @(Get-Inventory $freshRoot)
if ($freshInventory.Count -ne $stagedInventory.Count) { throw 'Fresh extraction has a different file count than the staged package.' }
$freshByPath = @{}
foreach ($entry in $freshInventory) { $freshByPath[$entry.path] = $entry }
foreach ($entry in $stagedInventory) {
    $copy = $freshByPath[$entry.path]
    if ($null -eq $copy -or $copy.bytes -ne $entry.bytes -or $copy.sha256 -ne $entry.sha256) { throw "Fresh extraction mismatch: $($entry.path)" }
}
$extractionReport = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = 'ZIP_AND_FRESH_EXTRACTION_HASHES_PASSED'
    boundary = 'Intermediate complete Windows package and exact extraction, not final T01/V1 acceptance.'
    zip = [IO.Path]::GetRelativePath($workspace, $zipPath).Replace('\', '/')
    zipBytes = (Get-Item -LiteralPath $zipPath).Length
    zipSha256 = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    freshRoot = [IO.Path]::GetRelativePath($workspace, $freshRoot).Replace('\', '/')
    playerFiles = $sourceFiles.Count
    packageFiles = $stagedInventory.Count
    allFiles = $stagedInventory
}
[IO.File]::WriteAllText((Join-Path $evidence 'PackageExtraction.json'), ($extractionReport | ConvertTo-Json -Depth 7), [Text.UTF8Encoding]::new($false))

$failure = $null
$smokeReport = $null
try {
    & $smokeScript -FreshPlayerDirectory $freshRoot -EvidenceDirectory $evidence -SyncPort $SyncPort
    $smokeReport = Get-Content -LiteralPath (Join-Path $evidence 'FreshDirectorySmoke.json') -Raw | ConvertFrom-Json
    if ($smokeReport.status -ne 'PASSED_NONFINAL_FRESH_DIRECTORY_SCRIPTED_SMOKES') { throw 'The fresh-directory runtime smoke did not pass.' }
    $launchText = & (Join-Path $freshRoot 'Start-NonfinalWindowsCheckpoint.ps1') -Mode EditorSmoke -WaitForExit -TimeoutMinutes 3
    $launch = $launchText | ConvertFrom-Json
    if ($launch.status -ne 'PROCESS_EXIT_OBSERVED_BEHAVIOR_REQUIRES_LOG_REVIEW' -or $launch.processExitCode -ne 0) {
        throw 'The extracted controlled launcher did not observe a successful Player exit.'
    }
    $launchLog = Get-Content -LiteralPath $launch.playerLog -Raw
    $runtimeMatches = [regex]::Matches($launchLog, '(?m)JIANGNAN_EDITOR_SMOKE PASSED ([^\r\n]+\.json)\s*$')
    if ($runtimeMatches.Count -ne 1) { throw 'The extracted controlled launcher did not emit one passing editor-smoke report.' }
    $runtimePath = $runtimeMatches[0].Groups[1].Value.Trim()
    Assert-WorkspacePath $runtimePath
    $launcherRuntime = Get-Content -LiteralPath $runtimePath -Raw | ConvertFrom-Json
    if ($launcherRuntime.status -ne 'PASSED' -or $launcherRuntime.buildGuid -ne $smokeReport.cases[0].buildGuid) {
        throw 'The controlled launcher ran a different or failing build.'
    }
    $launcherEvidence = Join-Path $evidence 'ControlledLauncher'
    [IO.Directory]::CreateDirectory($launcherEvidence) | Out-Null
    Copy-Item -LiteralPath $launch.reportPath -Destination (Join-Path $launcherEvidence 'Launch.json')
    Copy-Item -LiteralPath $launch.playerLog -Destination (Join-Path $launcherEvidence 'Player.log')
    Copy-Item -LiteralPath $runtimePath -Destination (Join-Path $launcherEvidence 'RuntimeReport.json')
}
catch {
    $failure = $_.Exception.ToString()
    if (Test-Path -LiteralPath (Join-Path $evidence 'FreshDirectorySmoke.json') -PathType Leaf) {
        $smokeReport = Get-Content -LiteralPath (Join-Path $evidence 'FreshDirectorySmoke.json') -Raw | ConvertFrom-Json
    }
}

$sourcePackageLock = Join-Path (Join-Path $workspace $manifest.project) 'Packages\packages-lock.json'
Assert-WorkspacePath $sourcePackageLock
$buildInfo = [ordered]@{
    createdUtc = [DateTime]::UtcNow.ToString('o')
    kind = 'NONFINAL Windows desktop checkpoint; NOT V1 release; NO PICO or final T01-T30 acceptance'
    checkpoint = [IO.Path]::GetFileName($destination)
    buildGuid = if ($smokeReport) { @($smokeReport.cases | ForEach-Object { $_.buildGuid } | Sort-Object -Unique) } else { @() }
    unity = '2022.3.34f1c1'
    unityRevision = '1e17368ca73f'
    platform = 'StandaloneWindows64'
    scriptingBackend = 'Mono'
    graphics = 'Direct3D11 used for these scripted Player smokes; not performance verification'
    picoPackageExcluded = 'com.unity.xr.picoxr'
    sdkResourcesExcluded = $manifest.excludedAssets
    dependencies = (Get-Content -LiteralPath $sourcePackageLock -Raw | ConvertFrom-Json).dependencies
    inputBuildManifest = [IO.Path]::GetRelativePath($workspace, $buildManifest).Replace('\', '/')
    inputBuildManifestSha256 = (Get-FileHash -LiteralPath $buildManifest -Algorithm SHA256).Hash
    playerFileCount = $sourceFiles.Count
    playerBytes = $manifest.totalBytes
    packageFileCount = $stagedInventory.Count
    packageZip = [IO.Path]::GetFileName($zipPath)
    packageZipBytes = (Get-Item -LiteralPath $zipPath).Length
    packageZipSha256 = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    executableSha256 = $manifest.executableSha256
    managedAssemblySha256 = ($manifest.files | Where-Object path -eq 'Jiangnan_Data/Managed/Assembly-CSharp.dll').sha256
    status = if ($failure) { 'PACKAGE_HASHES_PASSED_RUNTIME_SMOKE_FAILED' } else { 'NONFINAL_CHECKPOINT_EXTRACTION_AND_SCRIPTED_SMOKES_PASSED' }
    tests = [ordered]@{
        build = 'PASSED_CLEAN_COMPILE'
        freshExtraction = 'PASSED_HASH_MATCH'
        scriptedDesktop = if ($smokeReport) { $smokeReport.status } else { 'NOT_COMPLETED' }
        controlledLauncher = if ($launch -and $launch.processExitCode -eq 0 -and $launcherRuntime.status -eq 'PASSED') { 'PASSED_EXTRACTED_EDITOR_SMOKE_EXIT_ZERO' } else { 'NOT_COMPLETED' }
        visibleFreshDirectoryGui = 'NOT_EXECUTED'
        physicalPico4 = 'NOT_EXECUTED_NO_DEVICE'
        actualLan = 'NOT_EXECUTED'
        xrWim = 'NOT_EXECUTED'
        performance = 'NOT_EXECUTED'
        finalT01T30 = 'NOT_EXECUTED_AS_FINAL_VERSION'
    }
    evidence = @('Evidence/InputBuildManifest.json', 'Evidence/PackageExtraction.json', 'Evidence/FreshDirectorySmoke.json', 'Evidence/ControlledLauncher/Launch.json', 'Evidence/ControlledLauncher/RuntimeReport.json')
    sourceArchive = 'NOT_INCLUDED_WHILE_SOURCE_EDITS_ARE_ACTIVE'
    normalDataPath = 'UserData/Works beside Jiangnan.exe by default; the controlled launcher accepts an explicit workspace-local -WorkRoot for compatible existing data'
    limitation = 'Normal Windows saves are package-local by default; data migration requires the controlled launcher -WorkRoot option. Scripted editor smoke uses its own random temporary work slot. Current courtyard models remain AI-assisted graybox placeholders.'
}
[IO.File]::WriteAllText($infoPath, ($buildInfo | ConvertTo-Json -Depth 14), [Text.UTF8Encoding]::new($false))
$summary = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = $buildInfo.status
    checkpoint = [IO.Path]::GetRelativePath($workspace, $destination).Replace('\', '/')
    freshDirectory = [IO.Path]::GetRelativePath($workspace, $freshRoot).Replace('\', '/')
    packageZip = [IO.Path]::GetRelativePath($workspace, $zipPath).Replace('\', '/')
    packageZipSha256 = $buildInfo.packageZipSha256
    buildGuid = $buildInfo.buildGuid
    failure = $failure
}
[IO.File]::WriteAllText($summaryPath, ($summary | ConvertTo-Json -Depth 7), [Text.UTF8Encoding]::new($false))
$checksums = foreach ($file in Get-ChildItem -LiteralPath $destination -Recurse -File -Force | Sort-Object FullName) {
    if ($file.FullName -eq $checksumPath) { continue }
    (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetRelativePath($destination, $file.FullName).Replace('\', '/')
}
[IO.File]::WriteAllLines($checksumPath, $checksums, [Text.UTF8Encoding]::new($false))
if ($failure) { throw "Nonfinal checkpoint retained with failure evidence: $destination. $failure" }
Write-Output "NONFINAL checkpoint created and smoke-verified: $destination"
Write-Output "ZIP SHA-256: $($buildInfo.packageZipSha256)"
