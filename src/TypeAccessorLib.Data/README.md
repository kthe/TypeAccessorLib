# TypeAccessorLib.Data

The optional `TypeAccessorLib.Data` package maps `DbDataReader` rows to new
objects using cached TypeAccessorLib member accessors. It does not depend on
Dapper or Entity Framework. It targets .NET 10 and .NET 11.

```powershell
dotnet add package TypeAccessorLib.Data --version 1.0.0
```

```csharp
using System.Data;
using TypeAccessorLib.Data;

using var table = new DataTable();
table.Columns.Add("Name", typeof(string));
table.Columns.Add("Age", typeof(int));
table.Rows.Add("Ada", 37);
using var reader = table.CreateDataReader();
var mapper = RowMapper<Person>.Create(reader);
foreach (Person person in mapper.ReadAll(reader))
{
    Console.WriteLine($"{person.Name}: {person.Age}");
}

public sealed class Person
{
    public string? Name { get; set; }
    public int Age { get; set; }
}
```

`RowMapper<T>.Create(reader)` captures the current result-set schema without
reading rows. Reuse the mapper with another reader only if every column's
case-sensitive name, provider-reported type and ordinal match. `MapCurrent`
checks the schema and maps a reader already positioned on a row. `ReadAll`
and `ReadAllAsync` check the schema when enumeration begins and read the
remaining rows of the current result set. Create a new mapper for a different
schema or result set. Do not change the result set during enumeration.

The target must be a reference type with a public parameterless constructor.
Public writable instance properties and fields are matched by exact,
case-sensitive name; indexers, readonly fields, init-only and non-public
setters are not writable. By default, every source column must have an exact
public writable destination. Unknown names, casing mismatches, and columns
matching non-writable members fail during `Create` with `InvalidOperationException`
identifying the column, ordinal, destination type and corrective options.

For intentional projections, explicitly use
`RowMapper<T>.Create(reader, ignoreUnmatchedColumns: true)`. This discards columns
without writable destinations, including readonly members and casing mismatches.
It does not relax duplicate-column, schema, null or assignment checks. Duplicate
column names are always rejected, including ignored columns. Ambiguous public
member names are rejected by the underlying accessor.

This is distinct from a **destination member without a source column**:
such members are never assigned and retain their constructor/initializer
defaults in both modes. A source null still follows the null rules below;
it does not preserve an initializer value.

`DBNull` and provider-returned `null` map to null for reference and nullable
value types; null for a non-nullable value type throws `InvalidOperationException`.
Nullable reference annotations are not enforced. Non-null values must be
assignable to the destination type (or nullable underlying type); no numeric,
string, enum or other conversions are performed. Mismatches throw
`InvalidCastException`. Constructor, setter, provider and I/O exceptions
propagate.

```csharp
// reader is a caller-owned DbDataReader, for example from a database command.
var mapper = RowMapper<Person>.Create(reader);
await foreach (Person person in mapper.ReadAllAsync(reader, cancellationToken))
{
    Console.WriteLine(person.Name);
}
```

The mapper never closes or disposes a reader, including on failure, cancellation
or early termination. The caller owns it. Async reading passes the token to
each `ReadAsync` and also checks it before and after each read; interruption of
an in-progress operation depends on the provider. The mapper is reusable across
threads with separate readers, but individual readers are not safe for
concurrent use. Runtime reflection and compiled accessors are used; this package
does not claim trimming or Native AOT safety.

## Benchmark

From the repository root, run the independent data-reader benchmark:

```powershell
dotnet run -c Release -f net11.0 --project benchmarks\TypeAccessorLib.Data.Benchmarks -- --filter '*'
dotnet run -c Release -f net10.0 --project benchmarks\TypeAccessorLib.Data.Benchmarks -- --filter '*'
```

Add `--job short` for a quicker, less precise run. BenchmarkDotNet compares
1,000 `DataTableReader` rows per operation with three columns (`int`, `string`,
`double`). There are two separate benchmark classes:

- `DataReaderBenchmarks` (reusable/warm): the schema mapper, Dapper parser and
  reflection properties are resolved once in global setup, outside measurement.
- `DataReaderSetupBenchmarks` (per-operation setup plus mapping):
  TypeAccessorLib creates a new `RowMapper`, captures names/types/ordinals,
  checks duplicate and unmatched columns, and constructs bindings with cached
  assignment/nullability metadata. It still reuses process-level TypeAccessorLib
  member metadata and compiled setters. Dapper calls `GetRowParser<BenchRow>`
  on each newly created reader; no Dapper cache is purged, so this measures
  parser acquisition, not a verified cache miss or parser compilation.
  Reflection allocates a new property array and resolves each reader column's
  name using `GetProperty` with public instance flags, checking writable setters.
  Runtime reflection metadata remains cached.

Every measured operation in both classes creates/disposes a reader, maps all
rows into a growing `List<BenchRow>`, and converts that list to an array. Table
creation is outside measurement. TypeAccessorLib additionally validates the
schema when enumeration starts and checks null/assignment compatibility during
mapping; the reflection baseline does not reproduce every production safety
check. Global setup checks every row and value before timing, warming all paths.
The setup class also compares against independently constructed expected rows.
These are in-memory, already-warmed process measurements, not database,
first-use, genuinely cold-process, or verified Dapper-cache-miss benchmarks.

To measure only the new setup comparison on both supported runtimes:

```powershell
dotnet run -c Release -f net11.0 --project benchmarks\TypeAccessorLib.Data.Benchmarks -- --filter '*DataReaderSetupBenchmarks*' --job short --artifacts benchmarks\TypeAccessorLib.Data.Benchmarks\artifacts\setup-net11
dotnet run -c Release -f net10.0 --project benchmarks\TypeAccessorLib.Data.Benchmarks -- --filter '*DataReaderSetupBenchmarks*' --job short --artifacts benchmarks\TypeAccessorLib.Data.Benchmarks\artifacts\setup-net10
```

Run sequentially without other benchmarks. Short-run uncertainty can be large;
results vary by host and provider. Reports include timing errors and managed
allocations per complete 1,000-row operation, not per row.

### Example results

Sequential runs on December 6, 2026: Windows 11 (10.0.26300.9974), AMD Ryzen 5
5600X 3.70 GHz (6 physical/12 logical cores), 31.91 GB RAM (13.47-13.89 GB
available), .NET SDK 11.0.100, BenchmarkDotNet 0.16.0-preview.2, Dapper 2.1.66.
Both host and benchmark used .NET 11.0.0 (11.0.26.53018) or .NET 10.0.15
(10.0.1526.53008), respectively, X64 RyuJIT x86-64-v3, concurrent workstation GC,
256-bit vectors with AVX2/BMI1/BMI2/F16C/FMA/LZCNT/MOVBE support. `ShortRun`:
one launch, three warmups and three measurement iterations, high-performance
power plan. Each entry is **mean +/- error in microseconds / allocated KiB**
per complete operation; error is half the 99.9% confidence interval.

| Runtime | Case | TypeAccessorLib.Data | Dapper | Cached reflection |
| --- | --- | --- | --- | --- |
| .NET 11.0.0 | Reusable/warm | 104.26 +/- 18.897 / 110.70 | 82.46 +/- 4.119 / 110.65 | 116.87 +/- 8.128 / 110.65 |
| .NET 11.0.0 | Per-operation setup + mapping | 108.30 +/- 70.148 / 111.52 | 91.56 +/- 144.324 / 110.67 | 137.96 +/- 7.653 / 110.70 |
| .NET 10.0.15 | Reusable/warm | 109.64 +/- 70.57 / 110.78 | 86.10 +/- 25.79 / 110.73 | 124.69 +/- 17.03 / 110.73 |
| .NET 10.0.15 | Per-operation setup + mapping | 103.78 +/- 29.50 / 111.60 | 85.29 +/- 14.39 / 110.75 | 123.65 +/- 26.13 / 110.77 |

These short runs have overlapping and sometimes very wide intervals. Do not
infer setup overhead by subtracting means from separate runs, or generalize
rankings to database workloads. Both cases use warmed process caches; neither
establishes a Dapper cold-cache measurement. Raw reports for this example are
local ignored artifacts, not package or repository assets. Re-run the commands
above to create reports on your machine.
