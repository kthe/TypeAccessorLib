[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$RunDirectory,
    [Parameter(Mandatory = $true)]
    [datetime]$MeasuredOn
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$readmePath = Join-Path $root 'README.md'
$chartPath = Join-Path $root 'docs/performance/runtime-name-latency.svg'
$invariant = [Globalization.CultureInfo]::InvariantCulture
$utf8 = [Text.UTF8Encoding]::new($false)
$benchmarkProject = [xml](Get-Content -Raw (Join-Path $PSScriptRoot 'TypeAccessorLib.Benchmarks/TypeAccessorLib.Benchmarks.csproj'))
$fastVersion = ($benchmarkProject.Project.ItemGroup.PackageReference | Where-Object Include -eq 'FastMember').Version

function Read-Pair($Rows, [string]$Suffix)
{
    $runtime = @($Rows | Where-Object Method -ceq "Runtime$Suffix")
    $fast = @($Rows | Where-Object Method -ceq "Fast$Suffix")
    if ($runtime.Count -ne 1 -or $fast.Count -ne 1 -or $runtime[0].Job -ne $fast[0].Job)
    {
        throw "Expected one comparable TypeAccessorLib and FastMember result for $Suffix."
    }

    foreach ($row in @($runtime[0], $fast[0]))
    {
        if ($row.Mean -notmatch '^\d[\d,.]*\s+(ns|(?:u|\u00b5|\u03bc)s|ms|s)$')
        {
            throw "Invalid benchmark result for $($row.Method)."
        }
    }

    return @{
        Runtime = $runtime[0]
        Fast = $fast[0]
    }
}

function Format-Allocation($Value)
{
    if ([string]::IsNullOrWhiteSpace($Value)) { return 'n/a' }
    if ($Value -eq '-') { return '0 B' }
    return $Value
}

function ConvertTo-Nanoseconds([string]$Text)
{
    $number, $unit = $Text -split '\s+'
    $unit = $unit -replace '^[\u00b5\u03bc]s$', 'us'
    $scale = switch ($unit)
    {
        'ns' { 1 }
        'us' { 1000 }
        'ms' { 1000000 }
        's' { 1000000000 }
        default { throw "Unsupported time unit '$unit'." }
    }
    return [double]::Parse($number, $invariant) * $scale
}

$warmRows = @(
    foreach ($framework in 'net11.0', 'net10.0')
    {
        $csv = Join-Path $RunDirectory "$framework/results/DenseNameBenchmarks-report.csv"
        $rows = Import-Csv -LiteralPath $csv
        foreach ($operation in 'Read', 'Write')
        {
            $pair = Read-Pair $rows $operation
            [pscustomobject]@{
                Framework = ".NET $($framework.Substring(3, 2))"
                Operation = $operation
                RuntimeMean = $pair.Runtime.Mean
                FastMean = $pair.Fast.Mean
                RuntimeAllocation = Format-Allocation $pair.Runtime.Allocated
                FastAllocation = Format-Allocation $pair.Fast.Allocated
                RuntimeTime = ConvertTo-Nanoseconds $pair.Runtime.Mean
                FastTime = ConvertTo-Nanoseconds $pair.Fast.Mean
            }
        }
    }
)
$lookupRows = @(
    foreach ($framework in 'net11.0', 'net10.0')
    {
        $runtime = ".NET $($framework.Substring(3, 2))"
        $results = Join-Path $RunDirectory "$framework/results"
        $named = Import-Csv -LiteralPath (Join-Path $results 'RuntimeNameBenchmarks-report.csv')
        foreach ($model in @(
            @{ Key = 'Single'; Label = 'Counter (1 member)' },
            @{ Key = 'Order'; Label = 'Order (8 members)' },
            @{ Key = 'Invoice'; Label = 'Invoice export (34 members)' }
        ))
        {
            foreach ($operation in 'Read', 'Write')
            {
                $selected = @($named | Where-Object { $_.Model -ceq $model.Key -and $_.Categories -ceq $operation })
                $pair = Read-Pair $selected $operation
                [pscustomobject]@{
                    Runtime = $runtime
                    Model = $model.Label
                    Operation = $operation
                    RuntimeMean = $pair.Runtime.Mean
                    FastMean = $pair.Fast.Mean
                    RuntimeAllocation = Format-Allocation $pair.Runtime.Allocated
                    FastAllocation = Format-Allocation $pair.Fast.Allocated
                }
            }
        }

        $dense = Import-Csv -LiteralPath (Join-Path $results 'DenseNameBenchmarks-report.csv')
        foreach ($operation in 'Read', 'Write')
        {
            $pair = Read-Pair $dense $operation
            [pscustomobject]@{
                Runtime = $runtime
                Model = 'Sensor frame (64 members)'
                Operation = $operation
                RuntimeMean = $pair.Runtime.Mean
                FastMean = $pair.Fast.Mean
                RuntimeAllocation = Format-Allocation $pair.Runtime.Allocated
                FastAllocation = Format-Allocation $pair.Fast.Allocated
            }
        }
    }
)
$pathLabels = @{
    Direct = 'Direct C#'
    Reflection = 'Cached reflection'
    FastMember = 'FastMember (named)'
    Named = 'TypeAccessorLib (named)'
    Typed = 'TypeAccessorLib (typed)'
    GeneratedNamed = 'TypeAccessorLib generated (named)'
    GeneratedTyped = 'TypeAccessorLib generated (typed)'
}
$pathRows = @(
    foreach ($implementation in @('Direct', 'Reflection', 'FastMember', 'Named', 'Typed', 'GeneratedNamed', 'GeneratedTyped'))
    {
        $byRuntime = @{}
        foreach ($framework in 'net11.0', 'net10.0')
        {
            $runtime = ".NET $($framework.Substring(3, 2))"
            $results = Join-Path $RunDirectory "$framework/results/AccessBenchmarks-report.csv"
            $rows = Import-Csv -LiteralPath $results
            foreach ($operation in 'Read', 'Write')
            {
                $method = "$implementation$operation"
                $match = @($rows | Where-Object { $_.Method -ceq $method -and $_.Categories -ceq $operation })
                if ($match.Count -ne 1)
                {
                    throw "Expected one $runtime result for '$method'."
                }
                $byRuntime["$runtime|$operation"] = "$($match[0].Mean) / $(Format-Allocation $match[0].Allocated)"
            }
        }
        [pscustomobject]@{ Name = $pathLabels[$implementation]; Values = $byRuntime }
    }
)
$startup = @(
    @{ Suite = 'FirstUseBenchmarks'; Label = 'First order read in a fresh process' },
    @{ Suite = 'NewTypeBenchmarks'; Label = 'First read of an unseen type in a warm process' }
)
$startupRows = @(
    foreach ($scenario in $startup)
    {
        $csv = Join-Path $RunDirectory "net11.0/results/$($scenario.Suite)-report.csv"
        $pair = Read-Pair (Import-Csv -LiteralPath $csv) 'FirstRead'
        "| $($scenario.Label) | $($pair.Runtime.Mean) | $($pair.Fast.Mean) | $(Format-Allocation $pair.Runtime.Allocated) | $(Format-Allocation $pair.Fast.Allocated) |"
    }
)
$rawHost = Get-Content -LiteralPath (Join-Path $RunDirectory 'net11.0/results/DenseNameBenchmarks-report-github.md')
$platform = @($rawHost | Where-Object { $_ -match '^BenchmarkDotNet v' })
$processor = @($rawHost | Where-Object { $_ -match 'logical and \d+ physical cores' })
if ($platform.Count -ne 1 -or !$fastVersion)
{
    throw 'Missing environment or FastMember version information.'
}

$begin = '<!-- BEGIN BENCHMARK SNAPSHOT -->'
$end = '<!-- END BENCHMARK SNAPSHOT -->'
$accessBegin = '<!-- BEGIN ACCESS PATH SNAPSHOT -->'
$accessEnd = '<!-- END ACCESS PATH SNAPSHOT -->'
$stamp = $MeasuredOn.ToString('yyyy-MM-dd', $invariant)
$markdown = @(
    $begin
    "Measured **$stamp** with FastMember $fastVersion. Values are mean time per operation."
    'Warm-path results use BenchmarkDotNet ShortRun (1 launch, 3 warmups and 3 measured iterations).'
    'First-use rows use 12 cold-start launches with one operation each. Treat small differences as directional.'
    $platform[0]
    $processor
    ''
    '### Repeated access by name'
    ''
    'Both libraries receive an object instance and a runtime name. Writes use'
    'pre-boxed values. Read allocations include boxing where applicable.'
    ''
    '| Runtime | Model | Operation | TypeAccessorLib | FastMember | TypeAccessorLib allocated | FastMember allocated |'
    '|---|---|---|---:|---:|---:|---:|'
    foreach ($row in $lookupRows)
    {
        "| $($row.Runtime) | $($row.Model) | $($row.Operation) | $($row.RuntimeMean) | $($row.FastMean) | $($row.RuntimeAllocation) | $($row.FastAllocation) |"
    }
    ''
    '### Access paths on an integer property'
    ''
    'Reads and writes to one int property. The typed paths resolve the member before timing.'
    ''
    '| Path | .NET 11 read | .NET 11 write | .NET 10 read | .NET 10 write |'
    '|---|---:|---:|---:|---:|'
    foreach ($row in $pathRows)
    {
        "| $($row.Name) | $($row.Values['.NET 11|Read']) | $($row.Values['.NET 11|Write']) | $($row.Values['.NET 10|Read']) | $($row.Values['.NET 10|Write']) |"
    }
    ''
    '![Warm runtime name lookup latency for TypeAccessorLib and FastMember](docs/performance/runtime-name-latency.svg)'
    ''
    '### First use on .NET 11'
    ''
    'Each operation creates an accessor and reads one member. Allocations are per operation.'
    ''
    '| Workload | TypeAccessorLib | FastMember | TypeAccessorLib allocated | FastMember allocated |'
    '|---|---:|---:|---:|---:|'
    $startupRows
    $end
) -join [Environment]::NewLine
$accessRows = @(
    foreach ($row in $pathRows)
    {
        foreach ($framework in 'net11.0', 'net10.0')
        {
            $runtime = ".NET $($framework.Substring(3, 2))"
            $read = $row.Values["$runtime|Read"] -split ' / ', 2
            $write = $row.Values["$runtime|Write"] -split ' / ', 2
            if ($read.Count -ne 2 -or $write.Count -ne 2)
            {
                throw "Invalid path snapshot values for $($row.Name) on $runtime."
            }
            "| $($row.Name) | $runtime | $($read[0]) | $($read[1]) | $($write[0]) | $($write[1]) |"
        }
    }
)
$accessMarkdown = @(
    $accessBegin
    'These charts and the table use the same latest run as the results above. This'
    'single-int-property view compares API paths; the multi-shape measurements are'
    'listed in the latest results section. The original pre-optimization run is'
    'archived in [historical single-property results](docs/performance/single-property-history.md).'
    ''
    '![Elapsed time comparison for property reads and writes](docs/performance/elapsed-time.svg)'
    ''
    '![Managed allocation comparison for property reads and writes](docs/performance/allocation.svg)'
    ''
    '| Implementation | Runtime | Read | Read allocation | Write | Write allocation |'
    '|---|---|---:|---:|---:|---:|'
    $accessRows
    $accessEnd
) -join [Environment]::NewLine
$readme = [IO.File]::ReadAllText($readmePath)
$marker = [regex]::new("(?s)$([regex]::Escape($begin)).*?$([regex]::Escape($end))")
if ($marker.Matches($readme).Count -ne 1)
{
    throw 'Expected a single benchmark snapshot in README.md.'
}
$accessMarker = [regex]::new("(?s)$([regex]::Escape($accessBegin)).*?$([regex]::Escape($accessEnd))")
if ($accessMarker.Matches($readme).Count -ne 1)
{
    throw 'Expected a single access path snapshot in README.md.'
}

$maximum = ($warmRows | ForEach-Object { $_.RuntimeTime; $_.FastTime } | Measure-Object -Maximum).Maximum
if ($maximum -le 0)
{
    throw 'Expected a positive latency for the comparison chart.'
}

$svg = [Text.StringBuilder]::new()
[void]$svg.AppendLine('<svg xmlns="http://www.w3.org/2000/svg" width="740" height="340" viewBox="0 0 740 340" role="img" aria-labelledby="title">')
[void]$svg.AppendLine('<title id="title">Warm runtime name lookup on a 64-member sensor model</title>')
[void]$svg.AppendLine('<rect width="740" height="340" rx="12" fill="#f3f6fa"/>')
[void]$svg.AppendLine('<g font-family="system-ui, sans-serif" fill="#20314a" font-size="13">')
[void]$svg.AppendLine('<text x="20" y="30" font-size="18" font-weight="700">Warm runtime name lookup</text>')
[void]$svg.AppendLine('<text x="20" y="53">64-member sensor model &#183; mean latency &#183; lower is better</text>')
[void]$svg.AppendLine('<rect x="20" y="68" width="12" height="12" fill="#2465b1"/><text x="39" y="79">TypeAccessorLib</text>')
[void]$svg.AppendLine('<rect x="172" y="68" width="12" height="12" fill="#a96115"/><text x="191" y="79">FastMember</text>')
for ($i = 0; $i -lt $warmRows.Count; $i++)
{
    $row = $warmRows[$i]
    $y = 100 + 55 * $i
    [void]$svg.AppendLine(('<text x="20" y="{0}">{1} &#183; {2}</text>' -f ($y + 17), $row.Framework, $row.Operation))
    foreach ($bar in @(
        @{ Offset = 0; Time = $row.RuntimeTime; Mean = $row.RuntimeMean; Color = '#2465b1' },
        @{ Offset = 20; Time = $row.FastTime; Mean = $row.FastMean; Color = '#a96115' }
    ))
    {
        $barY = $y + $bar.Offset
        $width = (440 * $bar.Time / $maximum).ToString('0.##', $invariant)
        $mean = [Security.SecurityElement]::Escape($bar.Mean)
        [void]$svg.AppendLine(('<rect x="158" y="{0}" width="{1}" height="12" rx="3" fill="{2}"/><text x="614" y="{3}">{4}</text>' -f $barY, $width, $bar.Color, ($barY + 10), $mean))
    }
}
[void]$svg.AppendLine('</g></svg>')

[IO.File]::WriteAllText($chartPath, $svg.ToString(), $utf8)
$readme = $marker.Replace($readme, { param($match) $markdown }, 1)
$readme = $accessMarker.Replace($readme, { param($match) $accessMarkdown }, 1)
[IO.File]::WriteAllText($readmePath, $readme, $utf8)
Write-Host 'Updated README.md and benchmark charts.'
