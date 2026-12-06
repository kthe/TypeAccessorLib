# Runtime access follow-up

This round builds on the [first runtime-access comparison](runtime-names.md).
The prior implementation compiled a named getter on its first call and used
a dictionary with per-member delegates in crowded groups. This round measures
first use and a model that hits that dictionary path.

## Dense member names

The sensor frame has 64 `long` properties named `Sensor00` through `Sensor63`.
The benchmark shuffles 128 lookups with a fixed seed and uses all 64 names.
Write inputs are pre-boxed. Each read is captured in an object array.

| Runtime | Operation | Prior TypeAccessorLib | Revised TypeAccessorLib | FastMember 1.5.0 |
|---|---|---:|---:|---:|
| .NET 11 | Read | 31.11 ns | 10.582 ns | 26.395 ns |
| .NET 11 | Write | 23.09 ns | 5.922 ns | 12.487 ns |
| .NET 10 | Read | — | 12.450 ns | 27.379 ns |
| .NET 10 | Write | — | 6.193 ns | 17.488 ns |

The dispatcher checks length first and can then switch on one or two character
positions chosen from the model's names. A full ordinal string comparison
verifies the hit. The switch is bounded by the size of the bucket and the
character range. Dense groups that do not split well can use the dictionary.

## First use

| Workload (.NET 11) | Prior TypeAccessorLib | Metadata and dispatch changes only | With first-read promotion | FastMember in final run |
|---|---:|---:|---:|---:|
| Fresh process, first order read | 11.888 ms | 18.271 ms | 4.888 ms | 8.885 ms |
| Warm process, first read per unseen type | 1.460 ms | 1.252 ms | 196.2 μs | 1,178.0 μs |

A named read uses reflection on the first attempt for a type with a readable
property or ordinary field. The next read publishes the emitted delegate.
The steady-state call loads that delegate directly. The first-read path
preserves the original getter exception and uses emitted access for volatile
fields. Named reads also defer runtime member wrappers, constructor discovery,
and the per-member delegates that a caller can request through the metadata
API. Named writes continue to use emitted dispatch.

The fresh-process test measures `Create(Type)` plus one order read per
process, with 12 launches per method and no warmup. The warm-process discovery
test measures the same API sequence on batches of 48 previously unseen
types emitted during setup. It uses two launches, six warmups and 18
measurement iterations. The model construction happens outside timing.
TypeAccessorLib allocated 16.35 KB
per unseen type in the prior version, 13.32 KB
after deferring metadata, and 4.95 KB
with first-read promotion. FastMember allocated 15.94 KB
in the final run.

## Warm checks on the original models

| Model | Prior read | Revised read | Revised FastMember read | Prior write | Revised write | Revised FastMember write |
|---|---:|---:|---:|---:|---:|---:|
| Single | 8.620 ns | 8.777 ns | 13.154 ns | 3.466 ns | 4.510 ns | 8.265 ns |
| Order | 9.481 ns | 10.364 ns | 13.085 ns | 6.065 ns | 6.058 ns | 10.381 ns |
| Invoice | 7.103 ns | 7.723 ns | 12.341 ns | 5.989 ns | 7.018 ns | 16.894 ns |

The getter initially promoted correctly but slowed some warm reads compared
with the prior round. Moving validation and promotion off the inline path
reduced the order read from 12.33 ns to 10.36 ns and the invoice read from
9.53 ns to 7.72 ns. The original-model .NET 11 writes use the preceding
variant, which has the same setter code. Each comparison pairs FastMember
with TypeAccessorLib from the same benchmark run.

A trial routed the runtime-discovered `Get<int>` through the typed member
delegate. Allocations dropped from 24 B to
0 B, and latency rose from 15.32 ns
to 21.17 ns. The final implementation keeps the existing typed
read path. It measured 17.44 ns and 24 B
per call in the same suite.

## Reproduce

Measurements use the same Windows 11 Ryzen 5 5600X host as the first round,
.NET 11.0.0, .NET 10.0.15, and BenchmarkDotNet 0.16.0-preview.2. The warm runs
use two processes per case, five warmups, and ten target iterations of 150 ms.
The prior version is the optimized implementation reported in the first
round. It was copied before these changes and used the same new benchmark
harness.

```powershell
dotnet run -c Release -f net11.0 --project benchmarks/TypeAccessorLib.Benchmarks -- --filter '*DenseNameBenchmarks*' '*TypedLookupBenchmarks*' '*RuntimeNameBenchmarks*' --launchCount 2 --warmupCount 5 --iterationCount 10 --iterationTime 150
dotnet run -c Release -f net11.0 --project benchmarks/TypeAccessorLib.Benchmarks -- --filter '*FirstUseBenchmarks*' '*NewTypeBenchmarks*'
```

The latency figures describe this hardware and these name and receiver
distributions. The next comparison would mix receiver types within each
iteration and vary how many times a new type is accessed.
