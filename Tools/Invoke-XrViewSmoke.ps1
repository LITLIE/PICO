[CmdletBinding()]
param(
    [ValidateRange(5, 120)][int]$BuildTimeoutMinutes = 90,
    [ValidateRange(15, 600)][int]$RuntimeTimeoutSeconds = 150,
    [string]$SourceProjectPath = 'D:\VR_PICO\Project'
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$prefix = $workspace.TrimEnd('\') + '\'
$sourceProjectRoot = [IO.Path]::GetFullPath($SourceProjectPath)
$sourceRoot = Split-Path -Parent $sourceProjectRoot
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$cloneBase = Join-Path $workspace (".agent_tmp\xr-view-smoke\$runId")
$cloneRoot = Join-Path $cloneBase 'Project'
$outputDirectory = Join-Path $workspace ("Builds\Windows\XrViewSmoke\$runId")
$player = Join-Path $outputDirectory 'Jiangnan.exe'
$evidenceRoot = Join-Path $workspace 'Documents\TestEvidence\XrViewSmoke'
$evidence = Join-Path $evidenceRoot "$runId.json"
$artEvidence = Join-Path $evidenceRoot "$runId-Garden.json"
$menuEvidence = Join-Path $evidenceRoot "$runId-MenuText.png"
$manifestAsset = Join-Path $cloneRoot 'Assets\Resources\XrViewSmokeSourceHashes.json'
$manifestMeta = "$manifestAsset.meta"
$buildLog = Join-Path $workspace "Logs\XrViewSmoke\Build-$runId.log"
$playerLog = Join-Path $workspace "Logs\XrViewSmoke\Player-$runId.log"
$crashDirectory = Join-Path $workspace 'Logs\XrViewSmoke\Crashes'
$processTemp = Join-Path $workspace ".agent_tmp\xr-view-smoke\temp\$runId"
$modelSourceDirectory = Join-Path $workspace 'UserData\Models'
$modelBaselinePath = Join-Path $workspace 'Documents\TestEvidence\Editor-v12-baseline.json'
$modelOutputDirectory = Join-Path $outputDirectory 'UserData\Models'
$upmCache = Join-Path $workspace '.agent_cache\upm'
$gradleCache = Join-Path $workspace '.agent_cache\gradle'
$androidUser = Join-Path $workspace '.agent_cache\android-user'
$unity = 'D:\unity\2022.3.34f1c1\Editor\Unity.exe'
$excludedAssets = @(
    'Resources\PICOProjectSetting.asset', 'Resources\PICOProjectSetting.asset.meta',
    'Resources\PXR_PlatformSetting.asset', 'Resources\PXR_PlatformSetting.asset.meta',
    'Resources\PXR_ProjectSetting.asset', 'Resources\PXR_ProjectSetting.asset.meta'
)
$sourceRoots = @('Project\Assets', 'Project\Packages', 'Project\ProjectSettings', 'Validation\XrViewPlayModeSmoke.cs', 'Validation\GardenPresentationAudit.cs', 'Validation\XrViewSmokeBuild.cs', 'Tools\Invoke-XrViewSmoke.ps1')
$environmentValues = @{
    TEMP = $processTemp
    TMP = $processTemp
    UPM_CACHE_ROOT = $upmCache
    UPM_CACHE_PATH = (Join-Path $upmCache 'packages')
    UPM_NPM_CACHE_PATH = (Join-Path $upmCache 'npm')
    BEE_CACHE_DIRECTORY = (Join-Path $workspace '.agent_cache\bee')
    GRADLE_USER_HOME = $gradleCache
    JIANGNAN_XR_VIEW_SMOKE_OUTPUT = $player
}
$previousEnvironment = @{}
$failure = $null
$buildGuid = $null
$playerExitCode = $null
$report = $null
$imageAudit = $null
$cleanupVerified = $false
$modelPackageFiles = @()

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a file operation outside the authorized workspace: $resolved"
    }
    $current = $resolved
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            $item = Get-Item -LiteralPath $current -Force
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a linked path: $current" }
        }
        if ($current -eq $workspace) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function Get-SourceHashes {
    param([Parameter(Mandatory = $true)][string[]]$Roots)
    $files = [Collections.Generic.List[IO.FileInfo]]::new()
    foreach ($root in $Roots) {
        $path = Join-Path $sourceRoot $root
        if (-not (Test-Path -LiteralPath $path)) { throw "A required source input is missing: $path" }
        if ((Get-Item -LiteralPath $path).PSIsContainer) {
            foreach ($file in Get-ChildItem -LiteralPath $path -Recurse -File -Force) { $files.Add($file) }
        } else { $files.Add((Get-Item -LiteralPath $path)) }
    }
    $items = foreach ($file in $files | Sort-Object FullName -Unique) {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($sourceRoot, $file.FullName).Replace('\', '/')
            bytes = $file.Length
            sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
    }
    return $items
}

function Start-OwnedProcess {
    param([string]$FilePath, [string[]]$Arguments, [string]$WorkingDirectory)
    return Start-Process -FilePath $FilePath -ArgumentList $Arguments -WorkingDirectory $WorkingDirectory -WindowStyle Hidden -PassThru
}

function Get-PngColorSamples {
    param([Parameter(Mandatory = $true)][string]$Path)

    Add-Type -AssemblyName System.Drawing
    $bitmap = [Drawing.Bitmap]::new($Path)
    try {
        $redSamples = 0
        $greenSamples = 0
        for ($row = 0; $row -lt $bitmap.Height; $row += 2) {
            for ($column = 0; $column -lt $bitmap.Width; $column += 2) {
                $pixel = $bitmap.GetPixel($column, $row)
                if ($pixel.R -gt ($pixel.G + 20) -and $pixel.R -gt ($pixel.B + 20)) { $redSamples++ }
                if ($pixel.G -gt ($pixel.R + 20) -and $pixel.G -gt ($pixel.B + 20)) { $greenSamples++ }
            }
        }

        return [ordered]@{
            path = [IO.Path]::GetRelativePath($workspace, $Path).Replace('\', '/')
            sampleStride = 2
            redDominantSamples = $redSamples
            greenDominantSamples = $greenSamples
        }
    }
    finally { $bitmap.Dispose() }
}

foreach ($path in @($cloneBase, $cloneRoot, $outputDirectory, $evidenceRoot, $artEvidence, $menuEvidence, $manifestAsset, $manifestMeta, $buildLog, $playerLog,
    $crashDirectory, $processTemp, $modelSourceDirectory, $modelBaselinePath, $modelOutputDirectory,
    $upmCache, $environmentValues.BEE_CACHE_DIRECTORY, $gradleCache, $androidUser, $sourceProjectRoot, $sourceRoot)) { Assert-WorkspacePath $path }
if (-not (Test-Path -LiteralPath $unity -PathType Leaf)) { throw "Unity Editor is not available at $unity" }
if (-not (Test-Path -LiteralPath (Join-Path $sourceProjectRoot 'Assets') -PathType Container) -or
    -not (Test-Path -LiteralPath (Join-Path $sourceProjectRoot 'Packages') -PathType Container) -or
    -not (Test-Path -LiteralPath (Join-Path $sourceProjectRoot 'ProjectSettings') -PathType Container)) {
    throw "The selected Unity source project is incomplete: $sourceProjectRoot"
}
$baselineModels = @( (Get-Content -LiteralPath $modelBaselinePath -Raw | ConvertFrom-Json).models )
$sourceModelFiles = @(Get-ChildItem -LiteralPath $modelSourceDirectory -File -Filter '*.pmodel' -Force | Sort-Object Name)
if ($baselineModels.Count -ne 6 -or $sourceModelFiles.Count -ne $baselineModels.Count) {
    throw "The smoke test requires the six v12 model packages. Baseline=$($baselineModels.Count), source=$($sourceModelFiles.Count)."
}
$modelPackageFiles = @(
    foreach ($baselineModel in $baselineModels) {
        $sourceFile = Join-Path $modelSourceDirectory ([string]$baselineModel.file)
        Assert-WorkspacePath $sourceFile
        if (-not (Test-Path -LiteralPath $sourceFile -PathType Leaf)) { throw "A v12 model package is missing: $sourceFile" }
        $item = Get-Item -LiteralPath $sourceFile
        $sha256 = (Get-FileHash -LiteralPath $sourceFile -Algorithm SHA256).Hash
        if ($item.Length -ne [long]$baselineModel.bytes -or $sha256 -ine [IO.Path]::GetFileNameWithoutExtension($sourceFile) -or
            -not $baselineModel.hashMatches) {
            throw "A v12 model package no longer matches its baseline record: $sourceFile"
        }
        [ordered]@{
            source = [IO.Path]::GetRelativePath($workspace, $sourceFile).Replace('\', '/')
            destination = $null
            bytes = $item.Length
            sha256 = $sha256
        }
    }
)
if (Test-Path -LiteralPath $cloneRoot) { throw "Refusing to replace existing smoke clone: $cloneRoot" }
if (Test-Path -LiteralPath $outputDirectory) { throw "Refusing to reuse build output directory: $outputDirectory" }
if (Test-Path -LiteralPath $evidence) { throw "Refusing to overwrite prior test evidence: $evidence" }
if (Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'Unity.exe' }) {
    throw 'Another Unity Editor is running; coordinate before building.'
}
$preexistingPlayers = @(Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'Jiangnan.exe' } |
    Select-Object ProcessId, ExecutablePath)
$port = 47927
if (@([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -eq $port).Count -gt 0) {
    throw "The dedicated local visitor-test port $port is already in use."
}

try {
    foreach ($name in $environmentValues.Keys) {
        $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $environmentValues[$name], 'Process')
    }
    foreach ($directory in @((Split-Path -Parent $evidence), (Split-Path -Parent $buildLog), $crashDirectory, $processTemp,
        $upmCache, (Join-Path $upmCache 'packages'), (Join-Path $upmCache 'npm'), $gradleCache, $androidUser)) {
        Assert-WorkspacePath $directory
        [IO.Directory]::CreateDirectory($directory) | Out-Null
    }
    [IO.Directory]::CreateDirectory($cloneRoot) | Out-Null
    foreach ($source in $sourceRoots) {
        $sourcePath = Join-Path $sourceRoot $source
        Assert-WorkspacePath $sourcePath
        if ((Get-Item -LiteralPath $sourcePath).PSIsContainer) {
            foreach ($entry in Get-ChildItem -LiteralPath $sourcePath -Recurse -Force) {
                if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked source content: $($entry.FullName)" }
            }
        }
    }
    $sourceHashes = @(Get-SourceHashes $sourceRoots)
    foreach ($source in @('Project\Assets', 'Project\Packages', 'Project\ProjectSettings')) {
        $sourcePath = Join-Path $sourceRoot $source
        $destination = Join-Path $cloneRoot (Split-Path -Leaf $source)
        Copy-Item -LiteralPath $sourcePath -Destination $destination -Recurse
    }
    foreach ($sourceHash in $sourceHashes | Where-Object { $_.path.StartsWith('Project/', [StringComparison]::Ordinal) }) {
        $copiedPath = Join-Path $cloneRoot $sourceHash.path.Substring('Project/'.Length).Replace('/', '\')
        if (-not (Test-Path -LiteralPath $copiedPath -PathType Leaf) -or
            (Get-FileHash -LiteralPath $copiedPath -Algorithm SHA256).Hash -ne $sourceHash.sha256) {
            throw "Copied authored source differs from the frozen input: $($sourceHash.path)"
        }
    }
    foreach ($excluded in $excludedAssets) {
        $excludedPath = Join-Path $cloneRoot ('Assets\' + $excluded)
        if (Test-Path -LiteralPath $excludedPath) { Remove-Item -LiteralPath $excludedPath -Force }
    }
    $cloneManifestPath = Join-Path $cloneRoot 'Packages\manifest.json'
    $cloneManifest = Get-Content -LiteralPath $cloneManifestPath -Raw | ConvertFrom-Json -AsHashtable
    if ($cloneManifest.dependencies.Contains('com.unity.xr.picoxr')) {
        $cloneManifest.dependencies.Remove('com.unity.xr.picoxr')
        [IO.File]::WriteAllText($cloneManifestPath, ($cloneManifest | ConvertTo-Json -Depth 24), [Text.UTF8Encoding]::new($false))
    }
    $cloneLockPath = Join-Path $cloneRoot 'Packages\packages-lock.json'
    $cloneLock = Get-Content -LiteralPath $cloneLockPath -Raw | ConvertFrom-Json -AsHashtable
    if ($cloneLock.dependencies.Contains('com.unity.xr.picoxr')) {
        $cloneLock.dependencies.Remove('com.unity.xr.picoxr')
        [IO.File]::WriteAllText($cloneLockPath, ($cloneLock | ConvertTo-Json -Depth 24), [Text.UTF8Encoding]::new($false))
    }
    foreach ($source in @('Validation\XrViewPlayModeSmoke.cs', 'Validation\GardenPresentationAudit.cs', 'Validation\XrViewSmokeBuild.cs')) {
        $sourcePath = Join-Path $sourceRoot $source
        $destination = if ($source.EndsWith('XrViewSmokeBuild.cs', [StringComparison]::OrdinalIgnoreCase)) {
            Join-Path $cloneRoot 'Assets\_Project\Editor\XrViewSmokeBuild.cs'
        } else { Join-Path $cloneRoot ('Assets\_Project\Runtime\Validation\' + [IO.Path]::GetFileName($source)) }
        [IO.Directory]::CreateDirectory((Split-Path -Parent $destination)) | Out-Null
        Copy-Item -LiteralPath $sourcePath -Destination $destination
        [IO.File]::WriteAllText("$destination.meta", ("fileFormatVersion: 2`nguid: " + [Guid]::NewGuid().ToString('N') + "`nMonoImporter:`n  externalObjects: {}`n  serializedVersion: 2`n  defaultReferences: []`n  executionOrder: 0`n  icon: {instanceID: 0}`n  userData: `n  assetBundleName: `n  assetBundleVariant: `n"), [Text.UTF8Encoding]::new($false))
    }
    $cloneInputHashes = foreach ($file in Get-ChildItem -LiteralPath $cloneRoot -File -Recurse -Force | Where-Object {
        $_.FullName -ne $manifestAsset -and $_.FullName -ne $manifestMeta
    } | Sort-Object FullName) {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($cloneRoot, $file.FullName).Replace('\', '/')
            bytes = $file.Length
            sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
    }
    $hashManifest = [ordered]@{
        capturedUtc = [DateTime]::UtcNow.ToString('o')
        runId = $runId
        boundary = 'Source hashes cover the selected source-base files copied before sanitizing the clone. Build input hashes cover every sanitized clone file except this self-referential manifest and its Unity metadata. Clone is under D:, SDK-free, and isolated from the main Library.'
        selectedSourceProject = [IO.Path]::GetRelativePath($workspace, $sourceProjectRoot).Replace('\', '/')
        sourceHashes = $sourceHashes
        buildInputHashes = @($cloneInputHashes)
        cloneSanitizations = @($excludedAssets + 'Packages/manifest.json and packages-lock.json: removed com.unity.xr.picoxr entries only')
    }
    [IO.File]::WriteAllText($manifestAsset, ($hashManifest | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
    $manifestGuid = [Guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllText($manifestMeta, "fileFormatVersion: 2`nguid: $manifestGuid`nTextScriptImporter:`n  externalObjects: {}`n  userData: `n  assetBundleName: `n  assetBundleVariant: `n", [Text.UTF8Encoding]::new($false))
    $firstStart = Join-Path $cloneRoot 'Assets'
    $cloneFiles = @(Get-ChildItem -LiteralPath $firstStart -File -Recurse -Force)
    foreach ($file in $cloneFiles) {
        if ($file.FullName -match '\\Resources\\(?:PICOProjectSetting|PXR_PlatformSetting|PXR_ProjectSetting)\.asset(?:\.meta)?$') {
            throw "A PICO script-backed setting was copied into the SDK-free clone: $($file.FullName)"
        }
    }
    $workingDirectory = $cloneBase
    $buildArguments = @('-batchmode', '-nographics', '-quit', '-projectPath', $cloneRoot, '-buildTarget', 'Win64',
        '-executeMethod', 'Jiangnan.Validation.Editor.XrViewSmokeBuild.Build', '-logFile', $buildLog, '-crash-report-folder', $crashDirectory)
    $buildProcess = Start-OwnedProcess $unity $buildArguments $workingDirectory
    if (-not $buildProcess.WaitForExit($BuildTimeoutMinutes * 60000)) {
        if (-not $buildProcess.WaitForExit(30000)) { $buildProcess.Kill($true); $buildProcess.WaitForExit() }
        throw "Isolated Unity smoke build exceeded $BuildTimeoutMinutes minutes."
    }
    if ($buildProcess.ExitCode -ne 0) { throw "Unity smoke build exited $($buildProcess.ExitCode)." }
    $logText = Get-Content -LiteralPath $buildLog -Raw
    if ($logText -match '(?im)^.*\berror CS\d+\s*:.*$') { throw 'Unity smoke build log contains C# compiler errors.' }
    $buildMarker = [regex]::Match($logText, 'JIANGNAN_XR_VIEW_BUILD PASSED ([0-9a-f]+) ')
    if (-not $buildMarker.Success -or -not (Test-Path -LiteralPath $player)) { throw 'Unity did not produce the exact isolated regression Player.' }
    $buildGuid = $buildMarker.Groups[1].Value
    [IO.Directory]::CreateDirectory($outputDirectory) | Out-Null
    Assert-WorkspacePath $modelOutputDirectory
    [IO.Directory]::CreateDirectory($modelOutputDirectory) | Out-Null
    for ($index = 0; $index -lt $modelPackageFiles.Count; $index++) {
        $modelRecord = $modelPackageFiles[$index]
        $sourceFile = Join-Path $workspace $modelRecord.source
        $destination = Join-Path $modelOutputDirectory (Split-Path -Leaf $sourceFile)
        Copy-Item -LiteralPath $sourceFile -Destination $destination
        if ((Get-Item -LiteralPath $destination).Length -ne $modelRecord.bytes -or
            (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ine $modelRecord.sha256) {
            throw "A staged v12 model package failed copy verification: $destination"
        }
        $modelRecord.destination = [IO.Path]::GetRelativePath($workspace, $destination).Replace('\', '/')
    }
    $playerProcess = Start-OwnedProcess $player @('-logFile', $playerLog, '-screen-fullscreen', '0', '-force-d3d11',
        '--xr-view-report', $evidence, '--garden-audit-report', $artEvidence, '--xr-view-port', [string]$port) $outputDirectory
    if (-not $playerProcess.WaitForExit($RuntimeTimeoutSeconds * 1000)) {
        if (-not $playerProcess.WaitForExit(10000)) { $playerProcess.Kill($true); $playerProcess.WaitForExit() }
        throw "Synthetic Unity Player regression exceeded $RuntimeTimeoutSeconds seconds."
    }
    $playerExitCode = $playerProcess.ExitCode
    if ($playerExitCode -ne 0) { throw "Synthetic Unity Player exited with code $playerExitCode." }
    if (-not (Test-Path -LiteralPath $evidence)) { throw 'Synthetic Unity Player exited without writing its report.' }
    $report = Get-Content -LiteralPath $evidence -Raw | ConvertFrom-Json
    if ($report.status -ne 'PASSED' -or $report.buildGuid -ne $buildGuid) { throw 'The runtime report failed or does not match this exact build GUID.' }
    Assert-WorkspacePath $menuEvidence
    if ($report.menuPreviewPng -ine $menuEvidence -or -not (Test-Path -LiteralPath $menuEvidence -PathType Leaf) -or
        $report.menuPreviewSha256 -ine (Get-FileHash -LiteralPath $menuEvidence -Algorithm SHA256).Hash) {
        throw 'The synthetic menu render is missing or does not match the runtime report hash.'
    }
    if (-not (Test-Path -LiteralPath $artEvidence -PathType Leaf)) { throw 'The staged garden mesh audit report was not written.' }
    $artReport = Get-Content -LiteralPath $artEvidence -Raw | ConvertFrom-Json
    if ($artReport.status -ne 'PASSED' -or $artReport.buildGuid -ne $buildGuid) { throw "The staged garden mesh audit did not pass for this exact build: $artEvidence" }

    $propertyToImage = [ordered]@{
        overview = '-Overview.png'
        window = '-Window.png'
        pavilion = '-Pavilion.png'
        shore = '-Shore.png'
        bamboo = '-Bamboo.png'
        paving = '-Paving.png'
        tea = '-Tea.png'
        plum = '-Plum.png'
        pine = '-Pine.png'
        ceramics = '-Ceramics.png'
        lantern = '-Lantern.png'
        taihu = '-Taihu.png'
        blockedWindow = '-BlockedWindow.png'
        miniature = '-Miniature.png'
        texturedPrefab = '-TexturedPrefab.png'
        texturedPrefabUnlit = '-TexturedPrefab-Unlit.png'
        texturedPrefabStandard = '-TexturedPrefab-Standard.png'
        texturedBench = '-TexturedBench.png'
    }
    $actualGardenImages = foreach ($property in $propertyToImage.Keys) {
        $expectedPath = Join-Path $evidenceRoot ($runId + $propertyToImage[$property])
        if ([IO.Path]::GetFullPath([string]$artReport.$property) -cne [IO.Path]::GetFullPath($expectedPath)) {
            throw "The garden audit reported an unexpected image path for $property."
        }
        Get-Item -LiteralPath $expectedPath -ErrorAction Stop
    }
    $imageEntries = @((Get-Item -LiteralPath $menuEvidence)) + @($actualGardenImages)
    foreach ($image in $imageEntries) {
        Assert-WorkspacePath $image.FullName
        if ($image.Length -gt 1048576) { throw "An evidence PNG exceeds 1,048,576 bytes: $($image.FullName)" }
    }
    $uvImageAudits = @(
        (Get-PngColorSamples (Join-Path $evidenceRoot ($runId + '-TexturedPrefab.png'))),
        (Get-PngColorSamples (Join-Path $evidenceRoot ($runId + '-TexturedPrefab-Unlit.png'))),
        (Get-PngColorSamples (Join-Path $evidenceRoot ($runId + '-TexturedPrefab-Standard.png')))
    )
    foreach ($uvImageAudit in $uvImageAudits) {
        if ($uvImageAudit.redDominantSamples -le 100 -or $uvImageAudit.greenDominantSamples -le 100) {
            throw "The saved UV PNG did not contain both texture colors: $($uvImageAudit.path) red=$($uvImageAudit.redDominantSamples), green=$($uvImageAudit.greenDominantSamples)."
        }
    }
    $imageAudit = [ordered]@{
        status = 'PASSED'
        maximumPngBytes = 1048576
        imageCount = $imageEntries.Count
        largestPngBytes = ($imageEntries | Measure-Object -Property Length -Maximum).Maximum
        uvColorSamples = $uvImageAudits
    }
    $artReport | Add-Member -NotePropertyName imageAudit -NotePropertyValue $imageAudit -Force
    [IO.File]::WriteAllText($artEvidence, ($artReport | ConvertTo-Json -Depth 18), [Text.UTF8Encoding]::new($false))

    $finalFiles = @(Get-ChildItem -LiteralPath $outputDirectory -File -Recurse -Force)
    if (-not ($finalFiles | Where-Object Name -eq 'UnityPlayer.dll') -or
        -not ($finalFiles | Where-Object { $_.FullName -match '\\Jiangnan_Data\\Managed\\Assembly-CSharp\.dll$' })) {
        throw 'The isolated Unity Player distribution is missing required runtime files.'
    }
}
catch { $failure = $_.Exception.ToString() }
finally {
    foreach ($name in $previousEnvironment.Keys) { [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process') }
    foreach ($owned in @($buildProcess, $playerProcess)) {
        if ($null -ne $owned) {
            $owned.Refresh()
            if (-not $owned.HasExited) {
                $actual = Get-CimInstance Win32_Process -Filter "ProcessId = $($owned.Id)"
                if ($actual.ExecutablePath -eq $unity -or $actual.ExecutablePath -eq $player) { Stop-Process -Id $owned.Id -ErrorAction Continue }
            }
        }
    }
    $remainingOwned = @()
    foreach ($owned in @($buildProcess, $playerProcess)) {
        if ($null -eq $owned) { continue }
        $actual = Get-CimInstance Win32_Process -Filter "ProcessId = $($owned.Id)"
        if ($actual.ExecutablePath -eq $unity -or $actual.ExecutablePath -eq $player) { $remainingOwned += $owned.Id }
    }
    $remainingListeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -eq $port)
    $cleanupVerified = $remainingOwned.Count -eq 0 -and $remainingListeners.Count -eq 0
    if (-not $cleanupVerified -and -not $failure) { $failure = "Cleanup verification failed: PIDs=$($remainingOwned -join ',') listeners=$($remainingListeners.Count)." }
}

$reportFiles = @()
$stagedRenders = @(Get-ChildItem -LiteralPath $evidenceRoot -Filter "$runId-*.png" -File | Select-Object -ExpandProperty FullName)
foreach ($path in @($buildLog, $playerLog, $artEvidence) + $stagedRenders) {
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        $entry = Get-Item -LiteralPath $path
        $reportFiles += [ordered]@{
            path = [IO.Path]::GetRelativePath($workspace, $path).Replace('\', '/')
            bytes = $entry.Length
            sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
        }
    }
}
if (Test-Path -LiteralPath $outputDirectory -PathType Container) {
    foreach ($entry in Get-ChildItem -LiteralPath $outputDirectory -File -Recurse -Force) {
        $reportFiles += [ordered]@{
            path = [IO.Path]::GetRelativePath($workspace, $entry.FullName).Replace('\', '/')
            bytes = $entry.Length
            sha256 = (Get-FileHash -LiteralPath $entry.FullName -Algorithm SHA256).Hash
        }
    }
}
if (-not (Test-Path -LiteralPath $evidence)) {
    $report = [pscustomobject]@{
        status = 'FAILED'
        role = 'xr-view-synthetic-runtime'
        evidenceKind = 'Synthetic Unity Windows Player runtime harness; not PICO, device tracking, real LAN or performance.'
        buildGuid = $buildGuid
        unityExitCode = $playerExitCode
        sourceHashes = $sourceHashes
        modelPackageFiles = $modelPackageFiles
        cleanupVerified = $cleanupVerified
        failure = $failure
        files = $reportFiles
        reportSha256File = [IO.Path]::GetRelativePath($workspace, "$evidence.sha256").Replace('\', '/')
    }
    [IO.Directory]::CreateDirectory($evidenceRoot) | Out-Null
    [IO.File]::WriteAllText($evidence, ($report | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText("$evidence.sha256", ((Get-FileHash -LiteralPath $evidence -Algorithm SHA256).Hash + "  " + [IO.Path]::GetFileName($evidence) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
} else {
    $report = Get-Content -LiteralPath $evidence -Raw | ConvertFrom-Json
    $report | Add-Member -NotePropertyName buildLog -NotePropertyValue ([IO.Path]::GetRelativePath($workspace, $buildLog).Replace('\', '/')) -Force
    $report | Add-Member -NotePropertyName buildLogSha256 -NotePropertyValue (Get-FileHash -LiteralPath $buildLog -Algorithm SHA256).Hash -Force
    $report | Add-Member -NotePropertyName playerLog -NotePropertyValue ([IO.Path]::GetRelativePath($workspace, $playerLog).Replace('\', '/')) -Force
    $report | Add-Member -NotePropertyName playerLogSha256 -NotePropertyValue (Get-FileHash -LiteralPath $playerLog -Algorithm SHA256).Hash -Force
    $report | Add-Member -NotePropertyName playerPath -NotePropertyValue ([IO.Path]::GetRelativePath($workspace, $player).Replace('\', '/')) -Force
    $report | Add-Member -NotePropertyName playerSha256 -NotePropertyValue (Get-FileHash -LiteralPath $player -Algorithm SHA256).Hash -Force
    $report | Add-Member -NotePropertyName expectedBuildGuid -NotePropertyValue $buildGuid -Force
    $report | Add-Member -NotePropertyName modelPackageFiles -NotePropertyValue $modelPackageFiles -Force
    $report | Add-Member -NotePropertyName files -NotePropertyValue $reportFiles -Force
    $report | Add-Member -NotePropertyName imageAudit -NotePropertyValue $imageAudit -Force
    $report | Add-Member -NotePropertyName failure -NotePropertyValue $failure -Force
    $report | Add-Member -NotePropertyName cleanupVerified -NotePropertyValue $cleanupVerified -Force
    $report | Add-Member -NotePropertyName reportSha256File -NotePropertyValue ([IO.Path]::GetRelativePath($workspace, "$evidence.sha256").Replace('\', '/')) -Force
    [IO.File]::WriteAllText($evidence, ($report | ConvertTo-Json -Depth 18), [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText("$evidence.sha256", ((Get-FileHash -LiteralPath $evidence -Algorithm SHA256).Hash + "  " + [IO.Path]::GetFileName($evidence) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
}
$cloneCleanupStatus = 'NOT_PRESENT'
$cloneCleanupError = $null
if (Test-Path -LiteralPath $cloneBase -PathType Container) {
    if (-not $cleanupVerified) {
        $cloneCleanupStatus = 'PRESERVED_TEST_PROCESS_NOT_VERIFIED_STOPPED'
    }
    else {
        try {
            Assert-WorkspacePath $cloneBase
            $allowedTempRoot = [IO.Path]::GetFullPath((Join-Path $workspace '.agent_tmp\xr-view-smoke')).TrimEnd('\') + '\'
            $resolvedCloneBase = [IO.Path]::GetFullPath($cloneBase).TrimEnd('\') + '\'
            if (-not $resolvedCloneBase.StartsWith($allowedTempRoot, [StringComparison]::OrdinalIgnoreCase)) {
                throw "Refusing to remove a smoke clone outside its task temp root: $resolvedCloneBase"
            }
            $remainingProjectWorkers = @(Get-CimInstance Win32_Process | Where-Object {
                -not [string]::IsNullOrEmpty($_.CommandLine) -and
                $_.CommandLine.IndexOf($cloneRoot, [StringComparison]::OrdinalIgnoreCase) -ge 0
            })
            if ($remainingProjectWorkers.Count -gt 0) {
                $cloneCleanupStatus = 'PRESERVED_PROJECT_WORKER_STILL_RUNNING'
            }
            else {
                Remove-Item -LiteralPath $cloneBase -Recurse -Force
                $cloneCleanupStatus = if (-not (Test-Path -LiteralPath $cloneBase)) { 'REMOVED' } else { 'REMOVE_NOT_VERIFIED' }
            }
        }
        catch {
            $cloneCleanupStatus = 'CLEANUP_FAILED'
            $cloneCleanupError = $_.Exception.Message
        }
    }
}
$report | Add-Member -NotePropertyName workspaceCloneCleanup -NotePropertyValue $cloneCleanupStatus -Force
$report | Add-Member -NotePropertyName workspaceCloneCleanupError -NotePropertyValue $cloneCleanupError -Force
[IO.File]::WriteAllText($evidence, ($report | ConvertTo-Json -Depth 18), [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText("$evidence.sha256", ((Get-FileHash -LiteralPath $evidence -Algorithm SHA256).Hash + "  " + [IO.Path]::GetFileName($evidence) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
if ($failure) { throw "Synthetic Unity XR view smoke failed; preserve outputs and inspect $evidence. $failure" }
if ($cloneCleanupStatus -notin @('REMOVED', 'NOT_PRESENT')) {
    throw "Synthetic Unity XR view passed, but workspace clone cleanup failed; inspect $cloneBase and $evidence. $cloneCleanupError"
}
Write-Output "Synthetic XR view regression passed: $player"
Write-Output "Build GUID: $buildGuid"
Write-Output "Evidence: $evidence"
Write-Output "Garden models and staged renders: $artEvidence"
