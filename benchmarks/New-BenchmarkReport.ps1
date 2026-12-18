[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$RunDirectory,
    [switch]$PublishSnapshot,
    [datetime]$MeasuredOn = (Get-Date)
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path -LiteralPath $RunDirectory -PathType Container))
{
    throw "Benchmark run not found in '$RunDirectory'. Run both benchmark suites first."
}

$RunDirectory = (Resolve-Path -LiteralPath $RunDirectory).Path
$htmlPath = Join-Path $RunDirectory "TypeAccessorLib-comparison.html"
$runtimes = @("net11.0", "net10.0")
$names = @("Direct", "Reflection", "FastMember", "Named", "Typed", "GeneratedNamed", "GeneratedTyped")
$labels = @{
    Direct = "Direct C#"
    Reflection = "Cached reflection"
    FastMember = "FastMember, named"
    Named = "TypeAccessorLib, named"
    Typed = "TypeAccessorLib, pre-resolved typed"
    GeneratedNamed = "TypeAccessorLib generated (named)"
    GeneratedTyped = "TypeAccessorLib generated (typed)"
}
$colors = @{
    Direct = "#6b7788"
    Reflection = "#8799ad"
    FastMember = "#ba7e2c"
    Named = "#2465b1"
    Typed = "#6541a5"
    GeneratedNamed = "#27805e"
    GeneratedTyped = "#114e3a"
}
$invariant = [Globalization.CultureInfo]::InvariantCulture
$micro = [char]0x00B5
$greekMicro = [char]0x03BC

function Convert-Measurement([string]$Text, [string]$Kind)
{
    $match = [regex]::Match($Text, "^\s*([\d,.]+)\s*(ns|us|${micro}s|${greekMicro}s|ms|s|B|KB|MB|GB)\s*$")
    if (-not $match.Success)
    {
        throw "Unsupported $Kind measurement '$Text'."
    }

    $number = [double]::Parse($match.Groups[1].Value, [Globalization.NumberStyles]::AllowDecimalPoint -bor [Globalization.NumberStyles]::AllowThousands, $invariant)
    $unit = $match.Groups[2].Value -replace '^[\u00b5\u03bc]s$', 'us'
    $factors = if ($Kind -eq "time")
    {
        @{ ns = 1; us = 1000; ms = 1000000; s = 1000000000 }
    }
    else
    {
        @{ B = 1; KB = 1024; MB = 1048576; GB = 1073741824 }
    }

    if (-not $factors.ContainsKey($unit))
    {
        throw "Unexpected unit '$unit' in $Kind measurement '$Text'."
    }

    return $number * $factors[$unit]
}

$measurements = @{}
$headers = @{}
$job = $null
$fingerprint = $null
foreach ($runtime in $runtimes)
{
    $results = Join-Path (Join-Path $RunDirectory $runtime) "results"
    $csvPath = Join-Path $results "AccessBenchmarks-report.csv"
    $markdownPath = Join-Path $results "AccessBenchmarks-report-github.md"
    if (-not (Test-Path -LiteralPath $csvPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $markdownPath -PathType Leaf))
    {
        throw "Missing $runtime benchmark results in '$results'."
    }

    $rows = @(Import-Csv -LiteralPath $csvPath)
    if ($rows.Count -ne 14)
    {
        throw "Expected 14 $runtime benchmark results, found $($rows.Count)."
    }

    $metadata = Get-Content -LiteralPath $markdownPath -Raw
    $header = [regex]::Match($metadata, '(?s)^```\s*(.*?)\s*```')
    $major = if ($runtime -eq "net11.0") { "11" } else { "10" }
    if ([string]::IsNullOrWhiteSpace($rows[0].Job))
    {
        throw "Missing benchmark job in '$csvPath'."
    }

    $jobPattern = [regex]::Escape($rows[0].Job)
    if (-not $header.Success -or $header.Groups[1].Value -notmatch "\[Host\]\s*:\s*\.NET $major\." -or
        $header.Groups[1].Value -notmatch "(?m)^[ \t]*$jobPattern[ \t]*:[ \t]*\.NET $major\.")
    {
        throw "Missing or unexpected host or benchmark runtime in '$markdownPath'."
    }

    $headers[$runtime] = $header.Groups[1].Value
    $lines = @($header.Groups[1].Value -split "`r?`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $sdk = @($lines | Where-Object { $_ -match '^\.NET SDK ' })
    if ($lines.Count -lt 3 -or $sdk.Count -ne 1)
    {
        throw "Missing benchmark host details in '$markdownPath'."
    }

    $currentFingerprint = "$($lines[0])`n$($lines[1])`n$($sdk[0])"
    if ($null -eq $fingerprint)
    {
        $fingerprint = $currentFingerprint
    }
    elseif ($currentFingerprint -cne $fingerprint)
    {
        throw "Benchmark host, SDK or BenchmarkDotNet versions differ between runtimes."
    }

    foreach ($operation in @("Read", "Write"))
    {
        foreach ($name in $names)
        {
            $method = "$name$operation"
            $matches = @($rows | Where-Object { $_.Method -ceq $method -and $_.Categories -ceq $operation })
            if ($matches.Count -ne 1)
            {
                throw "Expected one $runtime result for '$method'; found $($matches.Count)."
            }

            if ($null -eq $job)
            {
                $job = $matches[0].Job
            }
            elseif ($matches[0].Job -ne $job)
            {
                throw "Benchmark jobs differ; run the same job for both runtimes."
            }

            $measurements["$runtime|$method"] = @{
                Time = Convert-Measurement $matches[0].Mean "time"
                Allocation = Convert-Measurement $matches[0].Allocated "allocation"
            }
        }
    }
}

$html = [Text.StringBuilder]::new()
[void]$html.AppendLine(@"
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>TypeAccessorLib benchmark comparison</title>
<style>
body { background:#f3f6fa; color:#20314a; font:15px system-ui,sans-serif; margin:0; padding:24px; }
main { max-width:1100px; margin:auto; }
h1 { margin-bottom:8px; }
p { line-height:1.5; }
.grid { display:grid; grid-template-columns:repeat(auto-fit,minmax(430px,1fr)); gap:16px; }
.card { background:white; border:1px solid #dce4ef; border-radius:12px; padding:18px; }
.row { display:grid; grid-template-columns:190px 1fr 85px; gap:10px; align-items:center; min-height:36px; }
.track { background:#edf2f7; border-radius:4px; height:15px; }
.bar { height:15px; border-radius:4px; }
.value { text-align:right; font-variant-numeric:tabular-nums; }
pre { overflow:auto; background:#fff; border:1px solid #dce4ef; padding:16px; border-radius:12px; }
@media(max-width:520px) { body { padding:12px; } .grid { grid-template-columns:1fr; } .row { grid-template-columns:140px 1fr 65px; font-size:12px; } }
</style>
</head>
<body><main>
<h1>TypeAccessorLib benchmark comparison</h1>
<p>Repeated access to an integer property after discovery. Shorter bars are better.
The typed accessor is pre-resolved; named access performs a lookup each time.
Both runtimes use the same scale within each chart. Direct access may be below
measurement resolution. Short runs can have wide confidence intervals.</p>
<div class="grid">
"@)

foreach ($metric in @("Time", "Allocation"))
{
    foreach ($operation in @("Read", "Write"))
    {
        $unit = if ($metric -eq "Time") { "ns/op" } else { "B/op" }
        $title = if ($metric -eq "Time") { "Elapsed time" } else { "Managed allocation" }
        $maximum = ($runtimes | ForEach-Object { $runtime = $_; $names | ForEach-Object { $measurements["$runtime|$_$operation"][$metric] } } | Measure-Object -Maximum).Maximum
        [void]$html.AppendLine("<section class=`"card`"><h2>$operation - $title</h2><p>$unit, lower is better</p>")

        foreach ($name in $names)
        {
            foreach ($runtime in $runtimes)
            {
                $value = $measurements["$runtime|$name$operation"][$metric]
                $width = if ($maximum -gt 0) { 100 * $value / $maximum } else { 0 }
                $widthText = $width.ToString("0.##", $invariant)
                $valueText = $value.ToString("0.##", $invariant)
                $label = [Net.WebUtility]::HtmlEncode("$($labels[$name]) .NET $($runtime.Substring(3, 2))")
                $color = $colors[$name]
                [void]$html.AppendLine("<div class=`"row`"><span>$label</span><div class=`"track`"><div class=`"bar`" style=`"width:$widthText%;background:$color`"></div></div><span class=`"value`">$valueText $unit</span></div>")
            }
        }

        [void]$html.AppendLine("</section>")
    }
}

[void]$html.AppendLine("</div><h2>Run details</h2>")
foreach ($runtime in $runtimes)
{
    $environment = [Net.WebUtility]::HtmlEncode($headers[$runtime])
    [void]$html.AppendLine("<h3>$runtime</h3><pre>$environment</pre>")
    [void]$html.AppendLine("<p><a href=`"$runtime/results/AccessBenchmarks-report-github.md`">Full benchmark statistics</a> | <a href=`"$runtime/results/AccessBenchmarks-report.csv`">CSV results</a></p>")
}
[void]$html.AppendLine("</main></body></html>")
[IO.File]::WriteAllText($htmlPath, $html.ToString(), [Text.UTF8Encoding]::new($false))
Write-Host "Created $htmlPath"

foreach ($metric in @("Time", "Allocation"))
{
    $unit = if ($metric -eq "Time") { "ns/op" } else { "B/op" }
    $title = if ($metric -eq "Time") { "Elapsed time" } else { "Managed allocation" }
    $svg = [Text.StringBuilder]::new()
    [void]$svg.AppendLine("<svg xmlns=`"http://www.w3.org/2000/svg`" width=`"1160`" height=`"656`" viewBox=`"0 0 1160 656`" role=`"img`" aria-label=`"$title comparison for .NET 10 and 11; lower is better`">")
    [void]$svg.AppendLine("<title>$title comparison for .NET 10 and 11 - lower is better</title><rect width=`"1160`" height=`"656`" fill=`"#f3f6fa`"/>")
    [void]$svg.AppendLine("<g font-family=`"Arial, sans-serif`" fill=`"#20314a`" font-size=`"13`"><text x=`"16`" y=`"28`" font-size=`"20`" font-weight=`"bold`">$title comparison</text><text x=`"16`" y=`"50`">Integer property; $unit; lower is better</text>")

    $index = 0
    foreach ($operation in @("Read", "Write"))
    {
        $x = 16 + $index * 572
        $maximum = ($runtimes | ForEach-Object { $runtime = $_; $names | ForEach-Object { $measurements["$runtime|$_$operation"][$metric] } } | Measure-Object -Maximum).Maximum
        [void]$svg.AppendLine("<rect x=`"$x`" y=`"66`" width=`"556`" height=`"574`" rx=`"12`" fill=`"white`" stroke=`"#dce4ef`"/>")
        $headingX = $x + 14
        [void]$svg.AppendLine("<text x=`"$headingX`" y=`"91`" font-size=`"16`" font-weight=`"bold`">$operation</text>")

        $row = 0
        foreach ($name in $names)
        {
            foreach ($runtime in $runtimes)
            {
                $y = 120 + $row * 36
                $value = $measurements["$runtime|$name$operation"][$metric]
                $width = if ($maximum -gt 0) { 145 * $value / $maximum } else { 0 }
                $widthText = $width.ToString("0.##", $invariant)
                $valueText = $value.ToString("0.##", $invariant)
                $label = [Security.SecurityElement]::Escape("$($labels[$name]) .NET $($runtime.Substring(3, 2))")
                $barX = $x + 300
                $barY = $y - 11
                $valueX = $x + 540
                $color = $colors[$name]
                [void]$svg.AppendLine("<text x=`"$headingX`" y=`"$y`">$label</text><rect x=`"$barX`" y=`"$barY`" width=`"$widthText`" height=`"14`" rx=`"3`" fill=`"$color`"/><text x=`"$valueX`" y=`"$y`" text-anchor=`"end`">$valueText $unit</text>")
                $row++
            }
        }

        $index++
    }

    [void]$svg.AppendLine("</g></svg>")
    $fileName = if ($metric -eq "Time") { "elapsed-time.svg" } else { "allocation.svg" }
    $svgPath = Join-Path $RunDirectory $fileName
    [IO.File]::WriteAllText($svgPath, $svg.ToString(), [Text.UTF8Encoding]::new($false))
    Write-Host "Created $svgPath"

    if ($PublishSnapshot)
    {
        $snapshotDirectory = Join-Path $PSScriptRoot "..\docs\performance"
        [void](New-Item -ItemType Directory -Path $snapshotDirectory -Force)
        Copy-Item -LiteralPath $svgPath -Destination (Join-Path $snapshotDirectory $fileName) -Force
        Write-Host "Updated snapshot $snapshotDirectory\$fileName"
    }
}

if ($PublishSnapshot)
{
    & (Join-Path $PSScriptRoot 'Update-BenchmarkSnapshot.ps1') -RunDirectory $RunDirectory -MeasuredOn $MeasuredOn
}
