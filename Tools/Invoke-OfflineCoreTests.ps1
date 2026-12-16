[CmdletBinding()]
param(
    [string]$SourceDirectory = (Split-Path -Parent $PSScriptRoot),
    [string]$OutputReportPath = 'D:\VR_PICO\Documents\TestEvidence\M2-OfflineCoreTests.json'
)

$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath('D:\VR_PICO')
$sourceDirectoryRoot = [IO.Path]::GetFullPath($SourceDirectory)
$reportPath = [IO.Path]::GetFullPath($OutputReportPath)
$compilerRoot = 'D:\unity\2022.3.34f1c1\Editor\Data\DotNetSdkRoslyn'
$referencePath = 'D:\unity\2022.3.34f1c1\Editor\Data\NetStandard\ref\2.1.0\netstandard.dll'
$sourcePaths = @(
    'Project\Assets\_Project\Runtime\Domain\SpaceDocument.cs',
    'Project\Assets\_Project\Runtime\Domain\WorldMap.cs',
    'Project\Assets\_Project\Runtime\Domain\StreetKit.cs',
    'Project\Assets\_Project\Runtime\Domain\StreetPlan.cs',
    'Project\Assets\_Project\Runtime\Domain\Workshop.cs',
    'Project\Assets\_Project\Runtime\Domain\SpaceAuthority.Workshop.cs',
    'Project\Assets\_Project\Runtime\Domain\SpaceAuthority.Plan.cs',
    'Project\Assets\_Project\Runtime\Domain\GardenSpaceMapper.cs',
    'Project\Assets\_Project\Runtime\Domain\ThroughWindowChallenge.cs',
    'Project\Assets\_Project\Runtime\Domain\JiangnanCourtyardTemplate.cs',
    'Project\Assets\_Project\Runtime\Domain\EditorAssetLibrary.cs',
    'Project\Assets\_Project\Runtime\Domain\EditorAssetLibraryFilter.cs',
    'Project\Assets\_Project\Runtime\Domain\EditorMenu.cs',
    'Project\Assets\_Project\Runtime\Domain\StaticModel.cs',
    'Project\Assets\_Project\Runtime\Domain\AssetCatalog.cs',
    'Project\Assets\_Project\Runtime\Domain\VisitorSafety.cs',
    'Project\Assets\_Project\Runtime\Domain\GardenTraversal.cs',
    'Project\Assets\_Project\Runtime\Domain\GrayboxAssetSet.cs',
    'Project\Assets\_Project\Runtime\Domain\EditCommand.cs',
    'Project\Assets\_Project\Runtime\Domain\SpaceAuthority.cs',
    'Project\Assets\_Project\Runtime\Networking\MessageFrameCodec.cs',
    'Project\Assets\_Project\Runtime\Networking\RoomWireMessage.cs',
    'Project\Assets\_Project\Runtime\Networking\RoomModelSync.cs',
    'Project\Assets\_Project\Runtime\Networking\RoomWorldSync.cs',
    'Project\Assets\_Project\Runtime\Networking\RoomUndoLedger.cs',
    'Project\Assets\_Project\Runtime\Networking\RoomProtocolCoordinator.cs',
    'Project\Assets\_Project\Runtime\Persistence\WorkStore.cs',
    'Project\Assets\_Project\Runtime\Persistence\WorkRootResolver.cs',
    'Project\Assets\_Project\Runtime\Networking\FramedTcpPeer.cs',
    'Project\Assets\_Project\Runtime\Networking\FramedTcpHost.cs',
    'Validation\FrameCodecTests.cs',
    'Validation\AuthorityTests.cs',
    'Validation\VisitorSafetyTests.cs',
    'Validation\RejectedEditLeaseTests.cs',
    'Validation\RoomCoordinatorTests.cs',
    'Validation\WorkStoreTests.cs',
    'Validation\WorldMapTests.cs',
    'Validation\StreetPlanTests.cs',
    'Validation\WorkshopTests.cs',
    'Validation\WorkRootResolverTests.cs',
    'Validation\TcpTransportTests.cs',
    'Validation\RoomUndoLedgerTests.cs',
    'Validation\OfflineTests.cs',
    'Validation\GardenSpaceMapperTests.cs',
    'Validation\ThroughWindowChallengeTests.cs',
    'Validation\JiangnanCourtyardTemplateTests.cs',
    'Validation\EditorAssetLibraryTests.cs',
    'Validation\EditorMenuTests.cs',
    'Validation\StaticModelTests.cs'
)

$rootWithSeparator = $workspaceRoot.TrimEnd('\') + '\'
$inputPaths = @($sourcePaths | ForEach-Object { Join-Path $sourceDirectoryRoot $_ }) + @($reportPath)
foreach ($inputPath in $inputPaths) {
    $candidatePath = [IO.Path]::GetFullPath($inputPath)
    if (-not $candidatePath.StartsWith($rootWithSeparator, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing an input or report path outside the workspace: $candidatePath"
    }

    $currentPath = $candidatePath
    while ($currentPath) {
        if (Test-Path -LiteralPath $currentPath) {
            $entry = Get-Item -LiteralPath $currentPath -Force
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing an input or report path containing a reparse point: $currentPath"
            }
        }

        if ($currentPath -eq $workspaceRoot) {
            break
        }

        $currentPath = [IO.Path]::GetDirectoryName($currentPath)
    }
}

$report = [ordered]@{
    timestampUtc = [DateTime]::UtcNow.ToString('o')
    kind = 'In-memory C# compile; pure logic and real loopback TCP transport checks; not Unity import/build, LAN collaboration, or Player/PICO verification'
    compiler = (Join-Path $compilerRoot 'Microsoft.CodeAnalysis.CSharp.dll')
    reference = $referencePath
    runtime = [Runtime.InteropServices.RuntimeInformation]::FrameworkDescription
    sourceDirectory = $sourceDirectoryRoot
    status = 'NOT_EXECUTED'
    diagnostics = @()
    passedChecks = @()
    sourceHashes = @()
}
$assemblyStream = [IO.MemoryStream]::new()

try {
    [Runtime.Loader.AssemblyLoadContext]::Default.LoadFromAssemblyPath((Join-Path $compilerRoot 'Microsoft.CodeAnalysis.dll')) | Out-Null
    [Runtime.Loader.AssemblyLoadContext]::Default.LoadFromAssemblyPath((Join-Path $compilerRoot 'Microsoft.CodeAnalysis.CSharp.dll')) | Out-Null
    $syntaxTrees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
    $parseOptions = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp9)
    foreach ($relativePath in $sourcePaths) {
        $sourcePath = Join-Path $sourceDirectoryRoot $relativePath
        $sourceText = [IO.File]::ReadAllText($sourcePath)
        $syntaxTree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($sourceText, $parseOptions, $sourcePath, [Text.Encoding]::UTF8, [Threading.CancellationToken]::None)
        $syntaxTrees.Add($syntaxTree)
        $report.sourceHashes += [ordered]@{ path = $relativePath; sha256 = (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash }
    }

    $reference = [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($referencePath, [Microsoft.CodeAnalysis.MetadataReferenceProperties]::Assembly, $null)
    $references = [Microsoft.CodeAnalysis.MetadataReference[]]@($reference)
    $compilationOptions = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
    $compilationOptions = $compilationOptions.WithConcurrentBuild($false)
    $assemblyName = 'JiangnanOfflineValidation_' + [Guid]::NewGuid().ToString('N')
    $compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($assemblyName, $syntaxTrees.ToArray(), $references, $compilationOptions)
    $emitResult = $compilation.Emit($assemblyStream, $null, $null, $null, $null, $null, [Threading.CancellationToken]::None)
    $report.diagnostics = @($emitResult.Diagnostics | ForEach-Object { $_.ToString() })
    if (-not $emitResult.Success) {
        $report.status = 'COMPILATION_FAILED'
        throw ($report.diagnostics -join [Environment]::NewLine)
    }

    $compiledAssembly = [Reflection.Assembly]::Load($assemblyStream.ToArray())
    $testType = $compiledAssembly.GetType('Jiangnan.Validation.OfflineTests', $true)
    $testMethod = $testType.GetMethod('RunAll', [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::Static)
    $passed = $testMethod.Invoke($null, $null)
    $report.passedChecks = @($passed)
    $report.status = 'PASSED'
    Write-Output ('Pure C# offline checks passed: ' + $report.passedChecks.Count)
}
catch {
    if ($report.status -eq 'NOT_EXECUTED') {
        $report.status = 'FAILED'
    }

    $report.error = $_.Exception.ToString()
    throw
}
finally {
    $assemblyStream.Dispose()
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
}
