[CmdletBinding()]
param(
    [ValidateRange(5, 120)][int]$TimeoutMinutes = 90,
    [switch]$ExcludePicoGeneratedSettings,
    [string]$SourceProjectPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'Project')
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$rootPrefix = $workspace.TrimEnd('\') + '\'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$mainProject = [IO.Path]::GetFullPath($SourceProjectPath)
$cloneName = 'pico-free-windows-' + $runId
$project = Join-Path $workspace ('.agent_tmp\' + $cloneName + '\Project')
$unity = 'D:\unity\2022.3.34f1c1\Editor\Unity.exe'
$outputRelative = 'Builds\Windows\ReleaseCandidate-' + $runId
$outputDirectory = Join-Path $workspace $outputRelative
$output = Join-Path $outputDirectory 'Jiangnan.exe'
$logDirectory = Join-Path $workspace 'Logs\WindowsCleanBuild'
$logLabel = if ($ExcludePicoGeneratedSettings) { 'Unity-Windows-Clean-SettingsExcluded' } else { 'Unity-Windows-Clean' }
$log = Join-Path $logDirectory "$logLabel-$runId.log"
$crashDirectory = Join-Path $logDirectory 'Crashes'
$temp = Join-Path $workspace ".agent_tmp\windows-clean-temp\$runId"
$cache = Join-Path $workspace '.agent_cache\upm'
$reportDirectory = Join-Path $workspace 'Documents\TestEvidence'
$reportLabel = if ($ExcludePicoGeneratedSettings) { 'WindowsCleanSettingsExcluded' } else { 'WindowsCleanBuild' }
$reportPath = Join-Path $reportDirectory "$reportLabel-$runId.json"
$excludedAssetPaths = @(
    'Resources\PICOProjectSetting.asset',
    'Resources\PICOProjectSetting.asset.meta',
    'Resources\PXR_PlatformSetting.asset',
    'Resources\PXR_PlatformSetting.asset.meta',
    'Resources\PXR_ProjectSetting.asset',
    'Resources\PXR_ProjectSetting.asset.meta'
)

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing an output outside the workspace: $resolved"
    }
    $current = $resolved
    while ($current -and $current.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        if (Test-Path -LiteralPath $current) {
            $entry = Get-Item -LiteralPath $current -Force
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing a reparse point: $current" }
        }
        if ($current -eq $workspace) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function Get-RelativePathCompat {
    # Older Windows PowerShell lacks the .NET Core relative-path helper; Substring is equivalent here.
    param([Parameter(Mandatory = $true)][string]$Base, [Parameter(Mandatory = $true)][string]$Full)
    $prefix = [IO.Path]::GetFullPath($Base).TrimEnd('\') + '\'
    $resolved = [IO.Path]::GetFullPath($Full)
    if (-not $resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $resolved }
    return $resolved.Substring($prefix.Length)
}

function ConvertTo-HashtableDeep {
    param($InputObject)
    if ($null -eq $InputObject) { return $null }
    if ($InputObject -is [System.Collections.IDictionary]) {
        $copy = [ordered]@{}
        foreach ($key in $InputObject.Keys) { $copy[$key] = ConvertTo-HashtableDeep $InputObject[$key] }
        return $copy
    }
    if ($InputObject -is [psobject] -and $InputObject.PSObject.Properties.Count -gt 0 -and
        -not ($InputObject -is [string]) -and -not ($InputObject -is [ValueType])) {
        $table = [ordered]@{}
        foreach ($property in $InputObject.PSObject.Properties) {
            $table[$property.Name] = ConvertTo-HashtableDeep $property.Value
        }
        return $table
    }
    if ($InputObject -is [System.Collections.IEnumerable] -and -not ($InputObject -is [string])) {
        return @(foreach ($item in $InputObject) { ConvertTo-HashtableDeep $item })
    }
    return $InputObject
}

function ConvertFrom-JsonCompat {
    # Windows PowerShell 5.1 has no ConvertFrom-Json hashtable switch; recurse instead.
    param([Parameter(Mandatory = $true, ValueFromPipeline = $true)][string]$Json)
    return ConvertTo-HashtableDeep ($Json | ConvertFrom-Json)
}

function Get-RelativeFileHashes {
    param([Parameter(Mandatory = $true)][string]$Directory)
    $items = [Collections.Generic.List[object]]::new()
    foreach ($file in Get-ChildItem -LiteralPath $Directory -File -Recurse -Force) {
        $relative = (Get-RelativePathCompat $Directory $file.FullName).Replace('\', '/')
        $items.Add([ordered]@{
            path = $relative
            bytes = $file.Length
            sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        })
    }
    return ,$items.ToArray()
}

foreach ($path in @($mainProject, $project, $outputDirectory, $logDirectory, $crashDirectory, $temp, $cache, $reportDirectory)) {
    Assert-WorkspacePath $path
}
if (-not (Test-Path -LiteralPath $mainProject -PathType Container)) { throw "Main Unity source project not found: $mainProject" }
if (-not (Test-Path -LiteralPath $unity -PathType Leaf)) { throw "Unity Editor not found: $unity" }
if (Test-Path -LiteralPath $project) { throw "Refusing to reuse an existing isolated project clone: $project" }
if (Test-Path -LiteralPath $outputDirectory) { throw "Refusing to reuse an existing Player output directory: $outputDirectory" }
if (Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'Unity.exe' }) { throw 'Another Unity Editor process is running; no build was started.' }

foreach ($root in @('Assets', 'Packages', 'ProjectSettings')) {
    $sourcePath = Join-Path $mainProject $root
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Container)) { throw "Main project is missing $root." }
    $linkedEntries = @(Get-ChildItem -LiteralPath $sourcePath -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint })
    if ($linkedEntries.Count -gt 0) { throw "Refusing to copy linked main-project content: $($linkedEntries[0].FullName)" }
}
[IO.Directory]::CreateDirectory($project) | Out-Null
foreach ($root in @('Assets', 'Packages', 'ProjectSettings')) {
    Copy-Item -LiteralPath (Join-Path $mainProject $root) -Destination $project -Recurse
}
$cloneManifestPath = Join-Path $project 'Packages\manifest.json'
$cloneManifest = Get-Content -LiteralPath $cloneManifestPath -Raw | ConvertFrom-JsonCompat
if (-not $cloneManifest.dependencies.Contains('com.unity.xr.picoxr')) { throw 'The main source no longer pins the PICO package expected by this clean Windows build.' }
$cloneManifest.dependencies.Remove('com.unity.xr.picoxr')
[IO.File]::WriteAllText($cloneManifestPath, ($cloneManifest | ConvertTo-Json -Depth 20), [Text.UTF8Encoding]::new($false))
$cloneLockPath = Join-Path $project 'Packages\packages-lock.json'
$cloneLock = Get-Content -LiteralPath $cloneLockPath -Raw | ConvertFrom-JsonCompat
if (-not $cloneLock.dependencies.Contains('com.unity.xr.picoxr')) { throw 'The source package lock does not contain the pinned PICO package.' }
$cloneLock.dependencies.Remove('com.unity.xr.picoxr')
[IO.File]::WriteAllText($cloneLockPath, ($cloneLock | ConvertTo-Json -Depth 24), [Text.UTF8Encoding]::new($false))
if ($ExcludePicoGeneratedSettings) {
    foreach ($relative in $excludedAssetPaths) {
        $excludedPath = Join-Path (Join-Path $project 'Assets') $relative
        if (Test-Path -LiteralPath $excludedPath -PathType Leaf) { Remove-Item -LiteralPath $excludedPath -Force }
    }
}

$reparsePoints = @(Get-ChildItem -LiteralPath $project -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint })
if ($reparsePoints.Count -gt 0) { throw "Prepared clone contains a reparse point: $($reparsePoints[0].FullName)" }

$mainAssets = Join-Path $mainProject 'Assets'
$cloneAssets = Join-Path $project 'Assets'
$mainAssetFiles = @(Get-ChildItem -LiteralPath $mainAssets -File -Recurse -Force)
$cloneAssetFiles = @(Get-ChildItem -LiteralPath $cloneAssets -File -Recurse -Force)
$excludedSourceAssetCount = @($mainAssetFiles | Where-Object {
    $ExcludePicoGeneratedSettings -and $excludedAssetPaths -ccontains (Get-RelativePathCompat $mainAssets $_.FullName)
}).Count
$expectedCloneAssetCount = $mainAssetFiles.Count - $excludedSourceAssetCount
if ($cloneAssetFiles.Count -ne $expectedCloneAssetCount) { throw 'The clean clone Asset file count differs from the main project and the explicitly excluded SDK settings.' }
foreach ($relative in $excludedAssetPaths) {
    $path = Join-Path $cloneAssets $relative
    if ($ExcludePicoGeneratedSettings -and (Test-Path -LiteralPath $path)) { throw "An SDK-generated setting slated for exclusion remains in the clone: $relative" }
    if (-not $ExcludePicoGeneratedSettings -and -not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "The original clone is missing an asset outside its exclusion mode: $relative" }
}
foreach ($file in $mainAssetFiles) {
    $relative = (Get-RelativePathCompat $mainAssets $file.FullName)
    $cloneFile = Join-Path $cloneAssets $relative
    if ($ExcludePicoGeneratedSettings -and $excludedAssetPaths -ccontains $relative) { continue }
    if (-not (Test-Path -LiteralPath $cloneFile -PathType Leaf)) { throw "A main-project asset is absent from the clone: $relative" }
    if ((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne
        (Get-FileHash -LiteralPath $cloneFile -Algorithm SHA256).Hash) {
        throw "A cloned authored asset differs from the main project: $relative"
    }
}

$mainSettingsHash = (Get-FileHash -LiteralPath (Join-Path $mainProject 'ProjectSettings\ProjectSettings.asset') -Algorithm SHA256).Hash
$sourceInventory = foreach ($sourceDirectory in @('Assets', 'Packages', 'ProjectSettings')) {
    foreach ($sourceFile in Get-ChildItem -LiteralPath (Join-Path $mainProject $sourceDirectory) -File -Recurse -Force) {
        [ordered]@{
            path = (Get-RelativePathCompat $mainProject $sourceFile.FullName).Replace('\', '/')
            bytes = $sourceFile.Length
            sha256 = (Get-FileHash -LiteralPath $sourceFile.FullName -Algorithm SHA256).Hash
        }
    }
}
$cloneSettingsHash = (Get-FileHash -LiteralPath (Join-Path $project 'ProjectSettings\ProjectSettings.asset') -Algorithm SHA256).Hash
if ($mainSettingsHash -ne $cloneSettingsHash) { throw 'ProjectSettings differs between main project and clean clone.' }

$manifestPath = Join-Path $project 'Packages\manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-JsonCompat
if ($manifest.dependencies.Contains('com.unity.xr.picoxr')) { throw 'The clone still references the PICO Integration SDK package.' }
$mainManifestPath = Join-Path $mainProject 'Packages\manifest.json'
$mainManifest = Get-Content -LiteralPath $mainManifestPath -Raw | ConvertFrom-JsonCompat
$mainManifest.dependencies.Remove('com.unity.xr.picoxr')
if (($mainManifest | ConvertTo-Json -Depth 20) -cne ($manifest | ConvertTo-Json -Depth 20)) {
    throw 'The clone manifest differs beyond removing the PICO Integration SDK package.'
}
$lockPath = Join-Path $project 'Packages\packages-lock.json'
$lock = Get-Content -LiteralPath $lockPath -Raw | ConvertFrom-JsonCompat
if ($lock.dependencies.Contains('com.unity.xr.picoxr')) { throw 'The clone lock still contains the PICO Integration SDK package.' }
$mainLockPath = Join-Path $mainProject 'Packages\packages-lock.json'
$mainLock = Get-Content -LiteralPath $mainLockPath -Raw | ConvertFrom-JsonCompat
$mainLock.dependencies.Remove('com.unity.xr.picoxr')
if (($mainLock | ConvertTo-Json -Depth 20) -cne ($lock | ConvertTo-Json -Depth 20)) {
    throw 'The clone package lock differs beyond removing the PICO Integration SDK package.'
}

foreach ($directory in @($outputDirectory, $logDirectory, $crashDirectory, $temp, $reportDirectory)) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    Assert-WorkspacePath $directory
}
$upmCache = Join-Path $cache 'packages'
$upmNpmCache = Join-Path $cache 'npm'
foreach ($directory in @($cache, $upmCache, $upmNpmCache)) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    Assert-WorkspacePath $directory
}

$environment = @{
    TEMP = $temp
    TMP = $temp
    UPM_CACHE_ROOT = $cache
    UPM_CACHE_PATH = $upmCache
    UPM_NPM_CACHE_PATH = $upmNpmCache
    BEE_CACHE_DIRECTORY = (Join-Path $workspace '.agent_cache\bee')
    JIANGNAN_WINDOWS_ROOM_OUTPUT = $output
}
$previousEnvironment = @{}
foreach ($name in $environment.Keys) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $environment[$name], 'Process')
}

$unityArguments = @(
    '-batchmode', '-nographics', '-quit',
    '-projectPath', $project,
    '-buildTarget', 'Win64',
    '-executeMethod', 'Jiangnan.Editor.BuildAutomation.BuildWindowsRoomGraybox',
    '-logFile', $log,
    '-crash-report-folder', $crashDirectory
)
$failure = $null
$exitCode = $null
$logText = $null
$windowsBuildGuid = $null
try {
    $process = Start-Process -FilePath $unity -ArgumentList $unityArguments -WorkingDirectory $workspace -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit($TimeoutMinutes * 60000)) {
        if (-not $process.WaitForExit(30000)) { $process.Kill($true); $process.WaitForExit() }
        throw "Unity exceeded the $TimeoutMinutes-minute timeout."
    }
    $exitCode = $process.ExitCode
    if ($exitCode -ne 0) { throw "Unity exited with code $exitCode." }
    if (-not (Test-Path -LiteralPath $log -PathType Leaf)) { throw 'Unity returned without its requested D: build log.' }
    $logText = Get-Content -LiteralPath $log -Raw
    $compilerErrors = @([regex]::Matches($logText, '(?im)^.*\berror CS\d+\s*:.*$') | ForEach-Object Value)
    if ($compilerErrors.Count -gt 0) { throw "Unity log contains C# compiler errors:`n$($compilerErrors -join "`n")" }
    if ($logText -notmatch 'Build Finished, Result:\s*Success\.') { throw 'Unity did not report BuildPipeline success.' }
    $bootConfig = Get-Content -LiteralPath (Join-Path $outputDirectory 'Jiangnan_Data\boot.config') -Raw
    $windowsBuildGuid = [regex]::Match($bootConfig, '(?im)^build-guid=([0-9a-f]{32})\s*$').Groups[1].Value
    $reportedGuid = [regex]::Match($logText,'(?im)^JIANGNAN_WINDOWS_ROOM_BUILD ([0-9a-f]{32}) ').Groups[1].Value
    if (!$windowsBuildGuid -or ($reportedGuid -and $windowsBuildGuid -ne $reportedGuid)) { throw 'Windows build GUID verification failed.' }
    if ($ExcludePicoGeneratedSettings -and $logText -match '(?im)^.*Script attached to .*?(?:PICOProjectSetting|PXR_PlatformSetting|PXR_ProjectSetting).*?(?:missing|no valid script).*$') {
        throw 'Unity logged a missing script warning for an excluded PICO SDK Resources setting.'
    }
    if (-not (Test-Path -LiteralPath $output -PathType Leaf)) { throw 'Unity reported success but the expected Player is missing.' }
    $forbidden = @(
        'PICO.Platform.dll', 'Pico.Spatializer.dll', 'Pico.Spatializer.Example.dll', 'PICO.TobSupport.dll',
        'Unity.XR.PICO.dll', 'applogrs.dll', 'libpxrplatformloader.dll', 'PicoAmbisonicDecoder.dll',
        'PicoAudioRouter.dll', 'PicoSpatializer.dll', 'RTCFFmpeg.dll', 'VolcEngineRTC.dll'
    )
    $builtFiles = @(Get-ChildItem -LiteralPath $outputDirectory -File -Recurse -Force)
    $unexpectedVendorFiles = @($builtFiles | Where-Object {
        $forbidden -contains $_.Name -or
        $_.FullName -match '(?i)\\UnitySubsystems\\(?:PxrPlatform|PICO|PXR)\\' -or
        $_.Name -match '(?i)^(?:PICO|PXR|Pxr|Pico|applogrs|libpxrplatformloader|RTCFFmpeg|VolcEngineRTC)'
    })
    if ($unexpectedVendorFiles.Count -gt 0) {
        throw "The Player contains PICO SDK runtime content: $($unexpectedVendorFiles[0].FullName)"
    }
}
catch {
    $failure = $_.Exception.ToString()
}
finally {
    foreach ($name in $previousEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
    }
}

$artifactFiles = if (Test-Path -LiteralPath $outputDirectory -PathType Container) { @(Get-RelativeFileHashes $outputDirectory) } else { @() }
$totalArtifactBytes = [long]0
foreach ($artifactFile in $artifactFiles) { $totalArtifactBytes += [long]$artifactFile.bytes }
$report = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    status = if ($failure) { 'FAILED' } else { 'PICO_FREE_WINDOWS_BUILD_PASSED_PENDING_RUNTIME_SMOKE' }
    purpose = if ($ExcludePicoGeneratedSettings) {
        'Standalone Windows desktop candidate built without com.unity.xr.picoxr and with the three vendor-script-backed Resources settings plus their .meta files excluded; not final V1 release acceptance.'
    } else {
        'Standalone Windows desktop candidate built without com.unity.xr.picoxr; not final V1 release acceptance.'
    }
    unityVersion = '2022.3.34f1c1'
    buildGuid = $windowsBuildGuid
    sourceProject = (Get-RelativePathCompat $workspace $mainProject)
    sourceInventory = @($sourceInventory)
    project = (Get-RelativePathCompat $workspace $project)
    output = (Get-RelativePathCompat $workspace $output)
    excludedAssets = if ($ExcludePicoGeneratedSettings) { $excludedAssetPaths } else { @() }
    unityLog = (Get-RelativePathCompat $workspace $log)
    unityLogSha256 = if (Test-Path -LiteralPath $log -PathType Leaf) { (Get-FileHash -LiteralPath $log -Algorithm SHA256).Hash } else { $null }
    unityExitCode = $exitCode
    buildPipelineSuccess = [bool]($logText -and $logText -match 'Build Finished, Result:\s*Success\.')
    compilerErrorCount = if ($logText) { [regex]::Matches($logText, '(?im)^.*\berror CS\d+\s*:.*$').Count } else { $null }
    mainAndCloneProjectSettingsMatch = $mainSettingsHash -eq $cloneSettingsHash
    picoIntegrationPackageReferenced = $false
    picoRuntimeFileCount = @($artifactFiles | Where-Object {
        $_.path -match '(?i)(^|/)(PICO\.Platform|Pico\.Spatializer|Pico\.Spatializer\.Example|PICO\.TobSupport|Unity\.XR\.PICO|applogrs|libpxrplatformloader|PicoAmbisonicDecoder|PicoAudioRouter|PicoSpatializer|RTCFFmpeg|VolcEngineRTC)\.dll$' -or
        $_.path -match '(?i)(^|/)UnitySubsystems/(?:PxrPlatform|PICO|PXR)/' -or
        $_.path -match '(?i)(^|/)(?:PICO|PXR|Pxr|Pico|applogrs|libpxrplatformloader|RTCFFmpeg|VolcEngineRTC)[^/]*$'
    }).Count
    fileCount = $artifactFiles.Count
    totalBytes = $totalArtifactBytes
    executableSha256 = if (Test-Path -LiteralPath $output -PathType Leaf) { (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash } else { $null }
    files = $artifactFiles
    failure = $failure
}
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
if ($failure) { throw "PICO-free Windows candidate build failed; see $reportPath. $failure" }
Write-Output "PICO-free Windows candidate built: $output"
Write-Output "Build evidence: $reportPath"
