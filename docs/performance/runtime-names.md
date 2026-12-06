# Runtime member access performance

The warm comparison uses TypeAccessorLib and FastMember 1.5.0 with the same
inputs. Both get a receiver typed as `object` and an ordinal member name that
is constructed at runtime. Both return boxed values for value-type reads.
Writes get the same prebuilt objects. The pinned competitor is
[FastMember 1.5.0 on NuGet](https://www.nuget.org/packages/FastMember/1.5.0).

## Warm reads and writes

| Runtime | Model and member count | Operation | Original TypeAccessorLib | Optimized TypeAccessorLib | FastMember | Lower latency than FastMember | Bytes/op for either library |
|---|---|---|---:|---:|---:|---:|---:|
| .NET 11 | Counter (1) | Read | 13.931 ns | 8.620 ns | 12.489 ns | 31% | 24 B |
| .NET 11 | Counter (1) | Write | 10.046 ns | 3.466 ns | 8.122 ns | 57% | 0 B |
| .NET 11 | Order (8) | Read | 19.118 ns | 9.481 ns | 12.058 ns | 21% | 16 B |
| .NET 11 | Order (8) | Write | 17.805 ns | 6.065 ns | 10.544 ns | 42% | 0 B |
| .NET 11 | Invoice export (34) | Read | 20.06 ns | 7.103 ns | 12.344 ns | 42% | 8 B |
| .NET 11 | Invoice export (34) | Write | 11.97 ns | 5.989 ns | 11.357 ns | 47% | 0 B |
| .NET 10 | Counter (1) | Read | — | 9.819 ns | 15.153 ns | 35% | 24 B |
| .NET 10 | Counter (1) | Write | — | 3.763 ns | 9.605 ns | 61% | 0 B |
| .NET 10 | Order (8) | Read | — | 11.647 ns | 16.482 ns | 29% | 16 B |
| .NET 10 | Order (8) | Write | — | 7.573 ns | 10.336 ns | 27% | 0 B |
| .NET 10 | Invoice export (34) | Read | — | 9.371 ns | 14.453 ns | 35% | 8 B |
| .NET 10 | Invoice export (34) | Write | — | 6.635 ns | 11.905 ns | 44% | 0 B |

- The counter has one integer property. The order has eight members, including
  an inherited ID, a virtual override, a field, nullable decimal, DateTime, and
  reference values. The invoice export adds 26 billing and shipping properties
  with similar names. Its workload samples 16 of the 34 members.
- Each invocation makes 32 accesses using the same fixed shuffled sequence.
  Setup checks each library's writes with the other library's reads. Reads
  are stored in an object array so the benchmark includes the cost of boxing
  when it is required. Write input creation is outside the measurement.
- Windows 11 x64, Ryzen 5 5600X, SDK 11.0.100, BenchmarkDotNet
  0.16.0-preview.2, .NET 11.0.0 and .NET 10.0.15. Two processes per case,
  five warmups and ten target iterations of 150 ms. The original implementation
  is commit `176cbd5` with the same benchmark harness on .NET 11. Each FastMember
  result in the table comes from the same run as its optimized counterpart.
- These results describe repeated lookup on one model per case. Larger name
  sets, receiver types that vary from call to call, and applications that use
  just a few members once can have different costs.

## First read in a fresh process

The order benchmark measures `Create(Type)` plus one read of the inherited ID.
It uses one measured invocation per process, 12 process launches per method,
and zero warmups. The interval includes initial JIT, member discovery and
delegate generation triggered by the call. Table entries are mean milliseconds.
The timings are sensitive to host state because every process measures one call.

| Implementation under test | TypeAccessorLib | FastMember in the same run |
|---|---:|---:|
| Original | 13.974 ms | 8.560 ms |
| Expression-tree dispatch | 19.008 ms | 9.709 ms |
| Direct IL dispatch | 11.537 ms | 7.635 ms |
| Direct IL with a different grouping loop | 15.014 ms | 7.797 ms |

Replacing the LINQ grouping in the IL emitter with an explicit sorted map
was slower in this run, so the existing grouping stays.

A different first-use experiment can warm up the library with one type and
then measure the first access to another. That distinction matters for
applications which discover many types during a single process lifetime.

## Typed lookup

On .NET 11, `TypeAccessor<T>.Get<int>(row, runtimeName)` went from
23.11 ns and 56 B per operation to
13.33 ns and 0 B per operation. Each member can
have only one valid typed accessor, so it now holds one thread-safe cache entry.
The optimized timings showed more than one cluster across process launches.
Pre-resolved typed access remains useful when the caller can hold the member
handle across a loop.

## Implementation and trade-offs

FastMember looks up a name in a dictionary and dispatches to emitted member
access using the resulting integer. TypeAccessorLib emits name checks and
member operations in the same delegate. It uses name length to narrow the
candidates and checks the full string with ordinal equality. Wide types
compile groups on demand. A group with more than 32 members uses the cached
dictionary path to limit compilation and the number of comparisons.
[FastMember source](https://github.com/mgravell/fast-member/blob/master/FastMember/TypeAccessor.cs)

The initial expression-tree implementation improved warm access on narrow
types and raised first-use latency. Direct IL emission reduced that cost and
keeps virtual calls, access restrictions, and exception behavior covered by
tests. Cold latency remains a priority for workloads that inspect many types.
The next performance checks are variable receiver types and many similarly
named members in one group, followed by a first-access test in a warm process.

## Reproduce

From the repository root, run the same warm workload and fresh-process job.

```powershell
dotnet run -c Release -f net11.0 --project benchmarks/TypeAccessorLib.Benchmarks -- --filter '*RuntimeNameBenchmarks*' '*TypedLookupBenchmarks*' --launchCount 2 --warmupCount 5 --iterationCount 10 --iterationTime 150
dotnet run -c Release -f net11.0 --project benchmarks/TypeAccessorLib.Benchmarks -- --filter '*FirstUseBenchmarks*'
```

Use `-f net10.0` for the .NET 10 run. To reproduce the original implementation
measurements, copy `RuntimeNameBenchmarks.cs`, `TypedLookupBenchmarks.cs`, and
`FirstUseBenchmarks.cs` into the benchmark project in a separate checkout of
`176cbd5` and run the same jobs. BenchmarkDotNet writes the confidence
intervals and runtime details to `BenchmarkDotNet.Artifacts/results/`.
