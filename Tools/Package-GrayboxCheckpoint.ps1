[CmdletBinding()]
param(
    [ValidateSet('M1','M2')][string]$Stage = 'M2',
    [ValidatePattern('^[A-Za-z0-9-]+$')][string]$CheckpointId = 'M2-20261207'
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO')
$build = Join-Path $workspace ("Builds\Windows\$Stage")
$destination = Join-Path $workspace ("Builds\Checkpoints\$CheckpointId")
$prefix = $workspace.TrimEnd('\') + '\'

function Assert-SafePath {
    param([string]$Path)
    $resolved = [IO.Path]::GetFullPath($Path)
    if ($resolved -ne $workspace -and -not $resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path is not in the workspace: $resolved"
    }
    $ancestor = $resolved
    while ($ancestor) {
        if (Test-Path -LiteralPath $ancestor) {
            if ((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing a reparse point: $ancestor"
            }
        }
        if ($ancestor -eq $workspace) { break }
        $ancestor = [IO.Path]::GetDirectoryName($ancestor)
    }
}

Assert-SafePath $build
Assert-SafePath $destination
if (Test-Path -LiteralPath $destination) { throw 'Checkpoint already exists; preserve it instead of overwriting.' }
if (-not (Test-Path -LiteralPath (Join-Path $build 'Jiangnan.exe'))) { throw 'Built player is missing.' }
foreach ($entry in Get-ChildItem -LiteralPath $build -Recurse -Force) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Build contains a link.' }
}

$sourceRoots = @('Project\Assets','Project\Packages','Project\ProjectSettings','Tools','Validation')
$sourceFiles = [Collections.Generic.List[IO.FileInfo]]::new()
foreach ($relativeRoot in $sourceRoots) {
    $root = Join-Path $workspace $relativeRoot
    Assert-SafePath $root
    foreach ($entry in Get-ChildItem -LiteralPath $root -Recurse -Force) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Source contains a link: $($entry.FullName)" }
        if (-not $entry.PSIsContainer) { $sourceFiles.Add($entry) }
    }
}
foreach ($relative in @('ACTION_GUIDE.md','GOAL_PROMPT.md','Project\README.md','Project\.gitignore',
    'Documents\Progress.md','Documents\Decisions.md','Documents\Environment.md','Documents\AI_Use.md',
    'Documents\ThirdPartyAssets.csv','Documents\M1-Runtime-Check.md','Documents\M2-Room-Contract.md')) {
    $path = Join-Path $workspace $relative
    Assert-SafePath $path
    if (Test-Path -LiteralPath $path -PathType Leaf) { $sourceFiles.Add((Get-Item -LiteralPath $path)) }
}

[IO.Directory]::CreateDirectory($destination) | Out-Null
$windowsZip = Join-Path $destination 'Windows-Graybox.zip'
$sourceZip = Join-Path $destination 'Source-Graybox.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($build, $windowsZip, [IO.Compression.CompressionLevel]::Optimal, $false)
$archive = [IO.Compression.ZipFile]::Open($sourceZip, [IO.Compression.ZipArchiveMode]::Create)
$sourceHashes = @()
try {
    foreach ($file in ($sourceFiles | Sort-Object FullName -Unique)) {
        $relative = [IO.Path]::GetRelativePath($workspace, $file.FullName).Replace('\','/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $relative, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        $sourceHashes += [ordered]@{path=$relative;bytes=$file.Length;sha256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash}
    }
}
finally { $archive.Dispose() }

$buildHashes = foreach ($file in Get-ChildItem -LiteralPath $build -Recurse -File -Force) {
    [ordered]@{path=[IO.Path]::GetRelativePath($build,$file.FullName).Replace('\','/');bytes=$file.Length;sha256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash}
}
$info = [ordered]@{
    kind = 'Intermediate graybox checkpoint; NOT V1 release and NOT device acceptance'
    checkpoint = $CheckpointId
    stage = $Stage
    createdUtc = [DateTime]::UtcNow.ToString('o')
    unity = '2022.3.34f1c1'
    unityRevision = '1e17368ca73f'
    platform = 'StandaloneWindows64'
    scriptingBackend = 'Mono'
    graphicsApi = 'Direct3D11 runtime tested; graphics input/visible-window checks incomplete'
    xr = 'not selected; PICO OS unknown and ADB enumeration found no device'
    protocol = 1
    schema = 1
    packages = (Get-Content -LiteralPath (Join-Path $workspace 'Project\Packages\packages-lock.json') -Raw | ConvertFrom-Json).dependencies
    sourceFiles = $sourceHashes
    buildFiles = @($buildHashes)
    excluded = @('Project/Library','Project/Temp','Project/Logs','.private','private keys','personal runtime logs','cache')
    knownRemaining = @('PICO OS and compatibility','APK','real headset tracking and input','Windows visible UI/input','M3 editor and persistence','WIM','garden assets and challenge','final performance and release acceptance')
}
[IO.File]::WriteAllText((Join-Path $destination 'BUILD_INFO.json'),($info|ConvertTo-Json -Depth 10),[Text.UTF8Encoding]::new($false))
$readme = @"
# $CheckpointId — 中间灰盒检查点，不是 V1 发布版

Windows-Graybox.zip 包含 Unity EXE、Data、UnityPlayer 和 Mono 配套文件，不是仅一个 EXE。
Source-Graybox.zip 包含 Project/Assets、Packages、ProjectSettings、工具和测试源码，排除 Library/Temp/私钥/个人日志。

恢复源码时在 D:\VR_PICO 内新目录解压，用 Unity 2022.3.34f1c1 打开 Project；构建工具当前显式使用 D:\VR_PICO 根，可在授权工作区内按说明调整。
现有构建入口：Tools/Invoke-M1WindowsBuild.ps1 -Stage $Stage。
离线与回环测试：Tools/Invoke-OfflineCoreTests.ps1；仅证明其报告所列纯逻辑和本机 TCP 情况。

当前软件只验证灰盒方块。最终园林编辑、保存、撤销、PICO/WIM 和文化任务尚未完成。
双 Windows Player 测试不能替代 PC/PICO 真机验收；不可把此检查点称为最终交付。
资产目前为 Unity 内置占位原语；AI 辅助代码和主要模型尚未完成的事实见源码中的 Documents/AI_Use.md。
"@
[IO.File]::WriteAllText((Join-Path $destination 'README.md'),$readme,[Text.UTF8Encoding]::new($false))
$checksums = foreach ($file in Get-ChildItem -LiteralPath $destination -File) {
    (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $file.Name
}
[IO.File]::WriteAllLines((Join-Path $destination 'SHA256SUMS.txt'),$checksums,[Text.UTF8Encoding]::new($false))
Write-Output ('Created non-release checkpoint: ' + $destination)
