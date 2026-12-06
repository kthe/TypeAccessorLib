[CmdletBinding()]
param(
    [switch]$Short,
    [switch]$PublishSnapshot
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$project = Join-Path $PSScriptRoot "TypeAccessorLib.Benchmarks\TypeAccessorLib.Benchmarks.csproj"
$measuredOn = Get-Date
$runId = [DateTime]::UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + [Guid]::NewGuid().ToString("N")
$runDirectory = Join-Path $root "BenchmarkDotNet.Artifacts\runs\$runId"

foreach ($framework in @("net11.0", "net10.0"))
{
    $artifacts = Join-Path $runDirectory $framework
    $arguments = @("run", "--project", $project, "-c", "Release", "--framework", $framework, "--",
        "--filter", "*AccessBenchmarks*", "*RuntimeNameBenchmarks*", "*DenseNameBenchmarks*", "*TypedLookupBenchmarks*",
        "--artifacts", $artifacts)
    if ($Short)
    {
        $arguments += @("--job", "short")
    }

    Write-Host "Running $framework benchmarks..."
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0)
    {
        throw "Benchmark execution failed for $framework (exit code $LASTEXITCODE)."
    }
}

if ($PublishSnapshot)
{
    $artifacts = Join-Path $runDirectory 'net11.0'
    $arguments = @('run', '--project', $project, '-c', 'Release', '--framework', 'net11.0', '--',
        '--filter', '*FirstUseBenchmarks*', '*NewTypeBenchmarks*', '--artifacts', $artifacts)
    Write-Host 'Running .NET 11 first-use benchmarks...'
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0)
    {
        throw "First-use benchmark execution failed (exit code $LASTEXITCODE)."
    }
}

$reportArguments = @{ RunDirectory = $runDirectory }
if ($PublishSnapshot)
{
    $reportArguments.PublishSnapshot = $true
    $reportArguments.MeasuredOn = $measuredOn
}

& (Join-Path $PSScriptRoot "New-BenchmarkReport.ps1") @reportArguments
Write-Host "Combined results: $runDirectory"
