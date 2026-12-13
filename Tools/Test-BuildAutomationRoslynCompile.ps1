[CmdletBinding()]
param(
    [string]$ProjectRoot = 'D:\VR_PICO\Project',
    [string]$ResponseFilePath = 'D:\VR_PICO\Project\Library\Bee\artifacts\1300b0aE.dag\Assembly-CSharp-Editor.rsp',
    [string]$ReportPath = ('D:\VR_PICO\Documents\TestEvidence\BuildAutomationRoslyn-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '.json')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$projectRoot = [IO.Path]::GetFullPath($ProjectRoot)
$responseFilePath = [IO.Path]::GetFullPath($ResponseFilePath)
$reportPath = [IO.Path]::GetFullPath($ReportPath)
$compilerRoot = 'D:\unity\2022.3.34f1c1\Editor\Data\DotNetSdkRoslyn'
$compilerPaths = @((Join-Path $compilerRoot 'Microsoft.CodeAnalysis.dll'), (Join-Path $compilerRoot 'Microsoft.CodeAnalysis.CSharp.dll'))
$previousTemp = $env:TEMP
$previousTmp = $env:TMP
$report = [ordered]@{
    kind = 'Offline in-memory Unity Editor BuildAutomation and current Runtime source compilation; no Unity process or API execution'
    startedUtc = [DateTime]::UtcNow.ToString('o')
    projectRoot = $projectRoot
    responseFilePath = $responseFilePath
    responseFileSha256 = $null
    status = 'NOT_EXECUTED'
    sourceInputs = @()
    compilerInputs = @()
    baseReferenceInputs = @()
    targets = @()
    errors = @()
    emittedAssembliesPersisted = $false
    unityEditorStarted = $false
    adbOrDeviceCalled = $false
    compilerOrUnityApiExecuted = 'Roslyn compilation only; Unity managed DLLs are metadata references, not loaded or invoked'
}

function Assert-WorkspacePath {
    param([string]$Path)
    $fullPath = [IO.Path]::GetFullPath($Path)
    if ($fullPath -ne $workspaceRoot -and -not $fullPath.StartsWith($workspaceRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Refusing outside-workspace source/report path: $fullPath" }
    $currentPath = $fullPath
    while ($currentPath) {
        if (Test-Path -LiteralPath $currentPath) {
            $entry = Get-Item -LiteralPath $currentPath -Force
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Refusing reparse point: $currentPath" }
        }
        if ($currentPath -eq $workspaceRoot) { break }
        $currentPath = [IO.Path]::GetDirectoryName($currentPath)
    }
}

try {
    foreach ($path in @($projectRoot, $responseFilePath, $reportPath)) { Assert-WorkspacePath $path }
    $env:TEMP = Join-Path $workspaceRoot '.agent_tmp'
    $env:TMP = Join-Path $workspaceRoot '.agent_tmp'
    $report.responseFileSha256 = (Get-FileHash -LiteralPath $responseFilePath -Algorithm SHA256).Hash
    $sourceFiles = @((Get-ChildItem -LiteralPath (Join-Path $projectRoot 'Assets\_Project\Runtime') -Filter '*.cs' -Recurse -File).FullName) + @(Join-Path $projectRoot 'Assets\_Project\Editor\BuildAutomation.cs')
    $sourceFiles = @($sourceFiles | Sort-Object -Unique)
    foreach ($path in $sourceFiles) {
        Assert-WorkspacePath $path
        $report.sourceInputs += [ordered]@{ path = [IO.Path]::GetRelativePath($workspaceRoot, $path); bytes = (Get-Item -LiteralPath $path).Length; sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
    }
    $baseDefines = [Collections.Generic.List[string]]::new()
    $baseReferences = [Collections.Generic.List[string]]::new()
    foreach ($line in [IO.File]::ReadAllLines($responseFilePath)) {
        $defineMatch = [regex]::Match($line, '^-define:(?<value>.+)$')
        if ($defineMatch.Success) { $baseDefines.Add($defineMatch.Groups['value'].Value) }
        $referenceMatch = [regex]::Match($line, '^-r:"(?<path>.+)"$')
        if ($referenceMatch.Success) {
            $referencePath = $referenceMatch.Groups['path'].Value
            if (-not [IO.Path]::IsPathRooted($referencePath)) { $referencePath = Join-Path $projectRoot $referencePath }
            $referencePath = [IO.Path]::GetFullPath($referencePath)
            if (-not (Test-Path -LiteralPath $referencePath -PathType Leaf)) { throw "Reference missing: $referencePath" }
            if ([IO.Path]::GetFileName($referencePath) -ne 'Assembly-CSharp.ref.dll') { $baseReferences.Add($referencePath) }
        }
    }
    foreach ($path in $baseReferences) { $report.baseReferenceInputs += [ordered]@{ path = $path; bytes = (Get-Item -LiteralPath $path).Length; sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash } }
    foreach ($path in $compilerPaths) { $report.compilerInputs += [ordered]@{ path = $path; sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }; [Runtime.Loader.AssemblyLoadContext]::Default.LoadFromAssemblyPath($path) | Out-Null }

    $targets = @(
        [ordered]@{ name = 'Android Editor metadata with current installed package references'; excludeVendor = $false; useWindowsSymbols = $false },
        [ordered]@{ name = 'Windows Editor metadata excluding all PICO vendor references'; excludeVendor = $true; useWindowsSymbols = $true }
    )
    foreach ($target in $targets) {
        $defines = @($baseDefines)
        $references = @($baseReferences)
        $excludedReferences = @()
        if ($target.excludeVendor) {
            $excludedReferences = @($references | Where-Object { [IO.Path]::GetFileName($_) -match '^(?:PICO\.|Pico\.|Unity\.XR\.PICO)' })
            $references = @($references | Where-Object { $excludedReferences -cnotcontains $_ })
            $defines = @($defines | Where-Object { $_ -ne 'PICO_OPENXR_SDK' })
        }
        if ($target.useWindowsSymbols) {
            $defines = @($defines | Where-Object { $_ -notmatch '^UNITY_ANDROID|^PLATFORM_ANDROID$|^ENABLE_EGL$' }) + @('UNITY_STANDALONE', 'UNITY_STANDALONE_WIN', 'PLATFORM_STANDALONE_WIN')
        }
        $targetResult = [ordered]@{ name = $target.name; defines = $defines; referenceCount = $references.Count; excludedReferences = $excludedReferences; status = 'NOT_COMPILED'; diagnostics = @(); outputBytes = 0; outputSha256 = $null }
        $parseOptions = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp9).WithPreprocessorSymbols([string[]]$defines)
        $trees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
        foreach ($path in $sourceFiles) { $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($path), $parseOptions, $path, [Text.Encoding]::UTF8, [Threading.CancellationToken]::None)) }
        $metadataReferences = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
        foreach ($path in $references) { $metadataReferences.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path, [Microsoft.CodeAnalysis.MetadataReferenceProperties]::Assembly, $null)) }
        $options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
        $options = $options.WithConcurrentBuild($false).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release)
        $compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('JiangnanEditorOffline_' + [Guid]::NewGuid().ToString('N'), $trees.ToArray(), $metadataReferences.ToArray(), $options)
        $assemblyStream = [IO.MemoryStream]::new()
        try {
            $emit = $compilation.Emit($assemblyStream, $null, $null, $null, $null, $null, [Threading.CancellationToken]::None)
            $targetResult.diagnostics = @($emit.Diagnostics | ForEach-Object { [ordered]@{ severity = $_.Severity.ToString(); id = $_.Id; text = $_.ToString() } })
            $targetResult.status = if ($emit.Success) { 'COMPILED_IN_MEMORY' } else { 'COMPILATION_FAILED' }
            if ($emit.Success) { $bytes = $assemblyStream.ToArray(); $targetResult.outputBytes = $bytes.Length; $targetResult.outputSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) }
        }
        finally { $assemblyStream.Dispose() }
        $report.targets += $targetResult
    }
    $report.sourceCount = $sourceFiles.Count
    $report.baseReferenceCount = $baseReferences.Count
    $report.status = if (@($report.targets | Where-Object status -ne 'COMPILED_IN_MEMORY').Count -eq 0) { 'ALL_EDITOR_TARGETS_COMPILED_IN_MEMORY' } else { 'EDITOR_COMPILATION_FAILED' }
}
catch { $report.status = 'SETUP_FAILED'; $report.errors += $_.Exception.ToString() }
finally {
    $env:TEMP = $previousTemp
    $env:TMP = $previousTmp
    $report.endedUtc = [DateTime]::UtcNow.ToString('o')
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
}
Write-Output ('Editor source Roslyn audit: ' + $report.status)
Write-Output ('Report: ' + $reportPath)
