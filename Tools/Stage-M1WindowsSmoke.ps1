$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$buildRoot = Join-Path $workspaceRoot 'Builds\Windows\M1'
$zipPath = Join-Path $workspaceRoot 'Builds\Windows\M1-SmokeTestPackage.zip'
$freshRoot = Join-Path $workspaceRoot '.agent_tmp\M1-WindowsFresh'
$manifestPath = Join-Path $workspaceRoot 'Documents\TestEvidence\M1-BuildManifest-2.json'
$reportPath = Join-Path $workspaceRoot 'Documents\TestEvidence\M1-PackageStaging.json'
$rootPrefix = $workspaceRoot.TrimEnd('\') + '\'

function Assert-WorkspacePath {
    param([string]$Path)

    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspaceRoot -and -not $resolved.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the workspace: $resolved"
    }

    $current = $resolved
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            if ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing a reparse point: $current"
            }
        }

        if ($current -eq $workspaceRoot) {
            break
        }

        $current = [IO.Path]::GetDirectoryName($current)
    }
}

foreach ($path in @($buildRoot, $zipPath, $freshRoot, $manifestPath, $reportPath)) {
    Assert-WorkspacePath $path
}

if ((Test-Path -LiteralPath $zipPath) -or (Test-Path -LiteralPath $freshRoot)) {
    throw 'M1 staging output already exists. Preserve it; do not overwrite a prior smoke-test directory.'
}

$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$expectedPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($entry in $manifest.files) {
    $sourcePath = [IO.Path]::GetFullPath((Join-Path $buildRoot $entry.path))
    Assert-WorkspacePath $sourcePath
    if (-not $sourcePath.StartsWith($buildRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or
        -not $expectedPaths.Add($entry.path)) {
        throw 'Build manifest contains an escaping or duplicate path.'
    }

    $source = Get-Item -LiteralPath $sourcePath -ErrorAction Stop
    if ($source.PSIsContainer -or $source.Length -ne $entry.bytes -or
        (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash -ne $entry.sha256) {
        throw "Build file differs from the tested build manifest: $sourcePath"
    }
}

$sourceFiles = @(Get-ChildItem -LiteralPath $buildRoot -Recurse -File -Force -ErrorAction Stop)
if ($sourceFiles.Count -ne $expectedPaths.Count) {
    throw 'Build directory has missing or additional files compared with its manifest.'
}

foreach ($entry in Get-ChildItem -LiteralPath $buildRoot -Recurse -Force -ErrorAction Stop) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Refusing a build-tree link: $($entry.FullName)"
    }
}

[IO.Compression.ZipFile]::CreateFromDirectory($buildRoot, $zipPath, [IO.Compression.CompressionLevel]::Optimal, $false)
[IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $freshRoot)

foreach ($entry in $manifest.files) {
    $copiedPath = [IO.Path]::GetFullPath((Join-Path $freshRoot $entry.path))
    Assert-WorkspacePath $copiedPath
    if (-not $copiedPath.StartsWith($freshRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or
        (Get-FileHash -LiteralPath $copiedPath -Algorithm SHA256).Hash -ne $entry.sha256) {
        throw "Fresh extraction does not match the build: $copiedPath"
    }
}

$freshFiles = @(Get-ChildItem -LiteralPath $freshRoot -Recurse -File -Force -ErrorAction Stop)
if ($freshFiles.Count -ne $expectedPaths.Count) {
    throw 'Fresh extraction has an unexpected file count.'
}

$report = [ordered]@{
    capturedUtc = [DateTime]::UtcNow.ToString('o')
    kind = 'M1 package staging only; no Player process started'
    status = 'PACKAGE_AND_EXTRACTION_HASHES_PASSED'
    zipPath = [IO.Path]::GetRelativePath($workspaceRoot, $zipPath)
    zipSha256 = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    zipBytes = (Get-Item -LiteralPath $zipPath).Length
    freshDirectory = [IO.Path]::GetRelativePath($workspaceRoot, $freshRoot)
    fileCount = $freshFiles.Count
    manifest = [IO.Path]::GetRelativePath($workspaceRoot, $manifestPath)
    runtime = 'NOT_EXECUTED'
    note = 'Staging does not satisfy T01 runtime acceptance and is not a final V1 release.'
}
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
Write-Output ('M1 ZIP staged and all ' + $freshFiles.Count + ' extracted files match the second-build SHA-256 manifest. Player not started.')
