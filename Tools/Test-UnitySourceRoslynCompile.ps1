[CmdletBinding()]
param(
    [string]$SourceRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$PriorReportPath = 'D:\VR_PICO\Documents\TestEvidence\XrMenuRoslynCompile-20261210T122603041Z.json',
    [string]$ReportPath = ('D:\VR_PICO\Documents\TestEvidence\UnitySourceRoslynAudit-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '.json')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$sourceRoot = [IO.Path]::GetFullPath($SourceRoot)
$priorReportPath = [IO.Path]::GetFullPath($PriorReportPath)
$reportPath = [IO.Path]::GetFullPath($ReportPath)
$compilerRoot = 'D:\unity\2022.3.34f1c1\Editor\Data\DotNetSdkRoslyn'
$roslynPath = Join-Path $compilerRoot 'Microsoft.CodeAnalysis.dll'
$roslynCSharpPath = Join-Path $compilerRoot 'Microsoft.CodeAnalysis.CSharp.dll'
$temporaryRoot = Join-Path $workspaceRoot '.agent_tmp'
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$report = [ordered]@{
    kind = 'Offline Roslyn C# compile only; no Unity Editor, Player, IL2CPP, ADB, emulator, or device execution'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    sourceRoot = $sourceRoot
    priorReferenceManifest = [IO.Path]::GetRelativePath($workspaceRoot, $priorReportPath)
    status = 'NOT_EXECUTED'
    compiler = @()
    targets = @()
    setupErrors = @()
    writes = 'This report only; emitted assemblies remain in memory.'
}

function Assert-WorkspacePath {
    param([Parameter(Mandatory = $true)][string]$Path)

    $fullPath = [IO.Path]::GetFullPath($Path)
    $rootPrefix = $workspaceRoot.TrimEnd('\') + '\'
    if ($fullPath -ne $workspaceRoot -and -not $fullPath.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing a path outside the workspace: $fullPath"
    }

    $currentPath = $fullPath
    while ($currentPath) {
        if (Test-Path -LiteralPath $currentPath) {
            $entry = Get-Item -LiteralPath $currentPath -Force
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing a reparse point: $currentPath"
            }
        }

        if ($currentPath -eq $workspaceRoot) { break }
        $currentPath = [IO.Path]::GetDirectoryName($currentPath)
    }
}

try {
    foreach ($path in @($sourceRoot, $priorReportPath, $reportPath, $temporaryRoot)) {
        Assert-WorkspacePath -Path $path
    }
    if (-not (Test-Path -LiteralPath $sourceRoot -PathType Container)) { throw "Source root is missing: $sourceRoot" }
    if (-not (Test-Path -LiteralPath $priorReportPath -PathType Leaf)) { throw "Prior report is missing: $priorReportPath" }
    if (-not (Test-Path -LiteralPath $roslynPath -PathType Leaf) -or -not (Test-Path -LiteralPath $roslynCSharpPath -PathType Leaf)) { throw 'Unity-bundled Roslyn assemblies are missing.' }
    if (-not (Test-Path -LiteralPath $temporaryRoot -PathType Container)) { throw "Workspace temporary root is missing: $temporaryRoot" }

    $env:TEMP = $temporaryRoot
    $env:TMP = $temporaryRoot
    $prior = Get-Content -LiteralPath $priorReportPath -Raw | ConvertFrom-Json
    $referenceRoot = [IO.Path]::GetFullPath((Join-Path $workspaceRoot $prior.referenceRoot))
    Assert-WorkspacePath -Path $referenceRoot
    if (-not (Test-Path -LiteralPath $referenceRoot -PathType Container)) { throw "Prior Player managed-reference directory is missing: $referenceRoot" }

    $sourceFiles = [Collections.Generic.List[string]]::new()
    $sourceRecords = [Collections.Generic.List[object]]::new()
    # The historical Player supplies references. Compile every runtime script in the selected Unity project.
    $runtimeRoot = Join-Path $sourceRoot 'Project\Assets\_Project\Runtime'
    Assert-WorkspacePath -Path $runtimeRoot
    $runtimePaths = Get-ChildItem -LiteralPath $runtimeRoot -Recurse -File -Filter '*.cs' | ForEach-Object {
        [IO.Path]::GetRelativePath($sourceRoot, $_.FullName).Replace('\', '/')
    }
    $extraPaths = $prior.sourceInputs.path | ForEach-Object { $_.Replace('\', '/') } | Where-Object {
        $_ -notlike 'Project/Assets/_Project/Runtime/*'
    }
    foreach ($relativePath in (@($runtimePaths) + @($extraPaths) | Sort-Object -Unique)) {
        $fullPath = [IO.Path]::GetFullPath((Join-Path $sourceRoot $relativePath))
        Assert-WorkspacePath -Path $fullPath
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { throw "Source input is missing: $relativePath" }
        $sourceFiles.Add($fullPath)
        $sourceRecords.Add([ordered]@{
            path = $relativePath
            bytes = (Get-Item -LiteralPath $fullPath).Length
            sha256 = (Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash
        })
    }

    $referenceFiles = [Collections.Generic.List[string]]::new()
    $referenceRecords = [Collections.Generic.List[object]]::new()
    foreach ($referenceInput in $prior.referenceInputs) {
        $referenceName = [string]$referenceInput.name
        $fullPath = Join-Path $referenceRoot $referenceName
        Assert-WorkspacePath -Path $fullPath
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { throw "Managed reference is missing: $referenceName" }
        $actualHash = (Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash
        $expectedHash = [string]$referenceInput.sha256
        if ($actualHash -ne $expectedHash) { throw "Managed reference changed since the prior manifest: $referenceName" }
        $referenceFiles.Add($fullPath)
        $referenceRecords.Add([ordered]@{ name = $referenceName; bytes = (Get-Item -LiteralPath $fullPath).Length; sha256 = $actualHash })
    }

    $roslynRecords = @(
        [ordered]@{ path = $roslynPath; sha256 = (Get-FileHash -LiteralPath $roslynPath -Algorithm SHA256).Hash },
        [ordered]@{ path = $roslynCSharpPath; sha256 = (Get-FileHash -LiteralPath $roslynCSharpPath -Algorithm SHA256).Hash }
    )
    foreach ($expectedRoslyn in $prior.roslyn) {
        $match = @($roslynRecords | Where-Object path -eq $expectedRoslyn.path)
        if ($match.Count -ne 1 -or $match[0].sha256 -ne $expectedRoslyn.sha256) { throw "Unity-bundled Roslyn assembly changed: $($expectedRoslyn.path)" }
    }

    [Runtime.Loader.AssemblyLoadContext]::Default.LoadFromAssemblyPath($roslynPath) | Out-Null
    [Runtime.Loader.AssemblyLoadContext]::Default.LoadFromAssemblyPath($roslynCSharpPath) | Out-Null
    $report.compiler = $roslynRecords
    $report.referenceRoot = [IO.Path]::GetRelativePath($workspaceRoot, $referenceRoot)
    $report.referenceBuildGuid = [string]$prior.referencePlayerBuildGuid
    $report.referenceCount = $referenceFiles.Count
    $report.referenceInputs = @($referenceRecords)
    $report.sourceCount = $sourceFiles.Count
    $report.sourceInputs = @($sourceRecords)
    $report.targets = [Collections.Generic.List[object]]::new()

    $targetDefinitions = @(
        [ordered]@{
            name = 'Windows Mono conditional branch'
            defines = @('UNITY_STANDALONE', 'UNITY_STANDALONE_WIN', 'UNITY_64', 'UNITY_2022_3_34', 'UNITY_2022_3', 'UNITY_2022', 'UNITY_2022_3_OR_NEWER', 'ENABLE_MONO', 'NET_STANDARD_2_1')
        },
        [ordered]@{
            name = 'Android IL2CPP conditional branch'
            defines = @('UNITY_ANDROID', 'UNITY_64', 'UNITY_2022_3_34', 'UNITY_2022_3', 'UNITY_2022', 'UNITY_2022_3_OR_NEWER', 'ENABLE_IL2CPP', 'NET_STANDARD_2_1')
        }
    )

    foreach ($target in $targetDefinitions) {
        $targetResult = [ordered]@{
            name = $target.name
            defines = @($target.defines)
            status = 'NOT_COMPILED'
            diagnostics = @()
            outputBytes = 0
            outputSha256 = $null
        }
        $trees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
        $parseOptions = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp9).WithPreprocessorSymbols([string[]]$target.defines)
        for ($index = 0; $index -lt $sourceFiles.Count; $index++) {
            $sourcePath = $sourceFiles[$index]
            $text = [IO.File]::ReadAllText($sourcePath)
            $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($text, $parseOptions, $sourcePath, [Text.Encoding]::UTF8, [Threading.CancellationToken]::None)
            $trees.Add($tree)
        }

        $metadataReferences = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
        foreach ($referencePath in $referenceFiles) {
            $metadataReferences.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($referencePath, [Microsoft.CodeAnalysis.MetadataReferenceProperties]::Assembly, $null))
        }
        $options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
        $options = $options.WithConcurrentBuild($false).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithPlatform([Microsoft.CodeAnalysis.Platform]::AnyCpu)
        $assemblyName = 'JiangnanSourceRoslyn_' + [Guid]::NewGuid().ToString('N')
        $compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($assemblyName, $trees.ToArray(), $metadataReferences.ToArray(), $options)
        $assemblyStream = [IO.MemoryStream]::new()
        try {
            $emitResult = $compilation.Emit($assemblyStream, $null, $null, $null, $null, $null, [Threading.CancellationToken]::None)
            $targetResult.diagnostics = @($emitResult.Diagnostics | ForEach-Object {
                [ordered]@{ severity = $_.Severity.ToString(); id = $_.Id; text = $_.ToString() }
            })
            $targetResult.status = if ($emitResult.Success) { 'COMPILED_IN_MEMORY' } else { 'COMPILATION_FAILED' }
            if ($emitResult.Success) {
                $bytes = $assemblyStream.ToArray()
                $targetResult.outputBytes = $bytes.Length
                $targetResult.outputSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
            }
        }
        finally {
            $assemblyStream.Dispose()
        }
        $report.targets.Add($targetResult)
    }

    $failedTargets = @($report.targets | Where-Object status -ne 'COMPILED_IN_MEMORY')
    $report.status = if ($failedTargets.Count -eq 0) { 'ALL_TARGETS_COMPILED_IN_MEMORY' } else { 'ONE_OR_MORE_TARGETS_FAILED' }
}
catch {
    $report.setupErrors = @($_.Exception.ToString())
    $report.status = 'SETUP_FAILED'
    throw
}
finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    $report.finishedUtc = [DateTime]::UtcNow.ToString('o')
    if (Test-Path -LiteralPath (Split-Path -Parent $reportPath)) {
        [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
    }
}

Write-Output ('Roslyn source audit: ' + $report.status)
Write-Output ('Report: ' + $reportPath)
