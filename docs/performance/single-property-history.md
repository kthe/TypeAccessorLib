# Historical single-property results

These measurements predate the runtime named-access changes. The short run on
December 6, 2026 used Windows 11, AMD Ryzen 5 5600X, .NET 11.0.0 and .NET 10.0.15,
SDK 11.0.100, and BenchmarkDotNet 0.16.0-preview.2. The .NET 11 run preceded
the .NET 10 run.
Times are mean nanoseconds per operation. Allocation is managed bytes per
operation.

![Historical elapsed time comparison for property reads and writes](elapsed-time-historical.svg)

![Historical managed allocation comparison for property reads and writes](allocation-historical.svg)

| Implementation | Runtime | Read | Read allocation | Write | Write allocation |
|---|---|---:|---:|---:|---:|
| Direct C# | .NET 11 | 0.97 ns | 0 B | 0.96 ns | 0 B |
| Direct C# | .NET 10 | 0.95 ns | 0 B | 0.92 ns | 0 B |
| Cached reflection | .NET 11 | 9.69 ns | 24 B | 11.81 ns | 24 B |
| Cached reflection | .NET 10 | 10.35 ns | 24 B | 15.72 ns | 24 B |
| FastMember, named | .NET 11 | 10.39 ns | 24 B | 10.35 ns | 24 B |
| FastMember, named | .NET 10 | 12.39 ns | 24 B | 13.51 ns | 24 B |
| TypeAccessorLib, named | .NET 11 | 16.47 ns | 24 B | 18.79 ns | 24 B |
| TypeAccessorLib, named | .NET 10 | 13.95 ns | 24 B | 13.61 ns | 24 B |
| TypeAccessorLib, pre-resolved typed | .NET 11 | 2.08 ns | 0 B | 2.23 ns | 0 B |
| TypeAccessorLib, pre-resolved typed | .NET 10 | 2.15 ns | 0 B | 2.71 ns | 0 B |
| TypeAccessorLib generated (named) | .NET 11 | 8.89 ns | 0 B | 10.29 ns | 24 B |
| TypeAccessorLib generated (named) | .NET 10 | 8.48 ns | 0 B | 10.79 ns | 24 B |
| TypeAccessorLib generated (typed) | .NET 11 | 1.36 ns | 0 B | 1.74 ns | 0 B |
| TypeAccessorLib generated (typed) | .NET 10 | 1.48 ns | 0 B | 1.56 ns | 0 B |

The named results vary and confidence intervals are wide in this short run.
Typed access uses a member resolved before timing. Allocation results can
depend on JIT optimizations in this workload.
