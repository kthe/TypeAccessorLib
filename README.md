# TypeAccessorLib

TypeAccessorLib is an early-stage .NET library for accessing public instance
properties and fields by name. It caches type metadata and compiles access
delegates on first use.

[Latest performance results](#latest-benchmark-results)

```powershell
dotnet add package TypeAccessorLib --version 1.0.0
dotnet add package TypeAccessorLib.Data --version 1.0.0
```

For mapping `DbDataReader` rows to objects, see the optional
[TypeAccessorLib.Data package](https://github.com/kthe/TypeAccessorLib/tree/main/src/TypeAccessorLib.Data).

```csharp
using TypeAccessorLib;

var person = new Person();
var accessor = TypeAccessor.Create<Person>();

accessor.Set(person, nameof(Person.Name), "Ada");
string name = accessor.Get<string>(person, nameof(Person.Name));

var age = accessor.GetMember<int>(nameof(Person.Age));
age.Set(person, 37);
int value = age.Get(person);

public sealed class Person
{
    public string Name { get; set; } = "";
    public int Age { get; set; }
}
```

For a type discovered at runtime, use the object-based accessor:

```csharp
using System;
using TypeAccessorLib;

Type type = typeof(Person);
var accessor = TypeAccessor.Create(type);
object person = accessor.CreateInstance();
accessor.Set(person, "Name", "Ada");
object? name = accessor.Get(person, "Name");

public sealed class Person
{
    public string Name { get; set; } = "";
}
```

`CanCreate` indicates whether a non-abstract type has a public parameterless
constructor. `CreateInstance()` invokes it and propagates its exceptions; it
does not populate required members or enforce application invariants.
`CreateInstance(arguments)` also supports a public constructor when exactly
one overload accepts all positional arguments. It does not convert values,
expand `params` arrays or supply optional arguments; ambiguous matches fail.

For nested reference-type members, resolve a path once and reuse it:

```csharp
using TypeAccessorLib;

var order = new Order();
var path = TypeAccessor.Create<Order>().GetPath("Customer.Name");
path.Set(order, "Ada");
string name = path.Get<string>(order);

public sealed class Order
{
    public Customer Customer { get; set; } = new();
}

public sealed class Customer
{
    public string Name { get; set; } = "";
}
```

Path segments are case-sensitive;
intermediate members must be readable reference types and non-null. Missing
objects are not created. Paths are limited to 64 segments and 4096 characters.
Unlike pre-resolved typed single-member access, path access boxes value types.

Member names are case-sensitive. Typed access requires the member's exact
declared type and avoids boxing the member value. Object-based access boxes
value types and does not perform value conversion. Accessors are shared and
safe to use concurrently; the objects accessed remain the caller's
responsibility.

The current implementation supports reference types and their public instance
properties and fields, including inherited members. Indexers and types that
cannot be represented as object values are excluded. Read-only, init-only and
non-public setters are not writable. Duplicate member names are rejected.
## Generated access

The package includes a source generator. Declare an accessible, non-generic
class and a non-nested, non-generic partial context:

```csharp
using TypeAccessorLib;

var person = new Person();
var accessor = AppAccessors.Person;
accessor.Set(person, nameof(Person.Name), "Ada");
string name = accessor.Get<string>(person, nameof(Person.Name));

[TypeAccessible(typeof(Person))]
public partial class AppAccessors { }

public sealed class Person
{
    public string Name { get; set; } = "";
}
```

Generated contracts access public instance fields and properties, including
inherited members and overrides. Indexers and
static members are excluded; non-public and init-only setters are not writable.
Unsupported model and context shapes produce `TAL001` at build time rather
than falling back to reflection. Hidden or ambiguous members and generic models
are not yet supported. Generated named access boxes value types; the
pre-resolved `GetMember<TValue>()` accessor offers typed `GetValue` and
`SetValue` methods.

## Object data reader

`ObjectReader.Create` exposes an `IEnumerable<T>` as a forward-only
`DbDataReader`, without constructing a `DataTable` first:

```csharp
using System.Data;
using TypeAccessorLib;

var people = new[] { new Person { Name = "Ada" } };
using var reader = ObjectReader.Create(people, nameof(Person.Name));
var table = new DataTable();
table.Load(reader);

public sealed class Person
{
    public string Name { get; set; } = "";
}
```

Omit column names to expose all readable public instance members. Names are
case-sensitive; null values become `DBNull.Value`. The reader owns and disposes
the enumerator, not the source sequence.

For `IAsyncEnumerable<T>`, use `await ObjectReader.CreateAsync(source)` and
`ReadAsync`; dispose the reader with `await using`. The factory asynchronously
prefetches the first row so `HasRows` is available. Synchronous `Read` is not
supported for this reader. The factory's cancellation token applies throughout
enumeration; cancelling a `ReadAsync` token also cancels the reader's lifetime.
Cancellation relies on the source honoring its enumeration token. Readers are
not safe for concurrent reading or disposal.

Runtime access and the object reader use reflection and compiled expression
trees and are not supported for trimming or Native AOT. Generated access has
been smoke-tested with a published .NET 11 Windows x64 Native AOT application;
other generated shapes and platforms are not guaranteed. The library and tests
target .NET 10 and .NET 11.

## Development

The .NET 11 SDK is the default; running the full test suite also requires the
.NET 10 runtime. The Native AOT example below targets Windows x64 and requires
the platform's Native AOT prerequisites.

```powershell
dotnet test TypeAccessorLib.slnx -c Release
dotnet pack src\TypeAccessorLib\TypeAccessorLib.csproj -c Release
dotnet pack src\TypeAccessorLib.Data\TypeAccessorLib.Data.csproj -c Release
dotnet publish tests\TypeAccessorLib.AotSmoke\TypeAccessorLib.AotSmoke.csproj -c Release -r win-x64
.\tests\TypeAccessorLib.AotSmoke\bin\Release\net11.0\win-x64\publish\TypeAccessorLib.AotSmoke.exe
```

GitHub CI tests .NET 10 and 11 on Windows, Linux and macOS, checks formatting,
builds the benchmarks, verifies both packages with an isolated consumer, and
runs the Windows x64 Native AOT smoke test. Release candidates are built from
`main` by the manual **Prepare release packages** workflow. Publishing a GitHub
release with the validated package and symbol assets triggers the
`Publish NuGet packages` workflow, which uses NuGet trusted publishing with
GitHub OIDC and no long-lived NuGet API key.

## Reproduce the benchmarks

From the repository root, install the .NET 11 SDK and both .NET 10 and .NET 11
runtimes. The commands below use PowerShell. The first run
restores the pinned BenchmarkDotNet 0.16.0-preview.2 and FastMember 1.5.0
packages from NuGet. The benchmark uses a preview BenchmarkDotNet release for
.NET 11 support.

Run both runtimes with the shorter comparison (three warmup and three
measurement iterations):

```powershell
.\benchmarks\Run-Benchmarks.ps1 -Short
```

For a longer run using BenchmarkDotNet's default job, omit `-Short`:

```powershell
.\benchmarks\Run-Benchmarks.ps1
```

The suite measures repeated reads and writes of an `int` property after
discovery and delegate compilation. It compares direct C#, cached reflection,
FastMember's name-based object accessor, and TypeAccessorLib's runtime and
generated named and pre-resolved typed accessors. Each write is checked against
all read paths before timing. Results include managed allocations; FastMember
is the baseline within each read or write group.

Results and environment details appear in the console and in a new, uniquely
named directory under `BenchmarkDotNet.Artifacts/runs/`. The command prints
the directory when complete. For comparable runs, use the same revision,
hardware, power settings and job, minimize other
workloads, and repeat the measurements. Results vary; short runs can have wide
confidence intervals. Direct access may be optimized below the measurement
resolution. This is a steady-state microbenchmark, not a measure of startup,
other member types or whole-application performance.

Each run includes `TypeAccessorLib-comparison.html`, SVG charts, and raw
BenchmarkDotNet results. The latest runtime-name comparison and its chart are
included in the README snapshot.

```powershell
.\benchmarks\Run-Benchmarks.ps1 -Short -PublishSnapshot
```

### Latest benchmark results

<!-- BEGIN BENCHMARK SNAPSHOT -->
Measured **2026-12-06** with FastMember 1.5.0. Values are mean time per operation.
Warm-path results use BenchmarkDotNet ShortRun (1 launch, 3 warmups and 3 measured iterations).
First-use rows use 12 cold-start launches with one operation each. Treat small differences as directional.
BenchmarkDotNet v0.16.0-preview.2, Windows 11 (10.0.26300.9974)
AMD Ryzen 5 5600X 3.70GHz, 1 CPU, 12 logical and 6 physical cores

### Repeated access by name

Both libraries receive an object instance and a runtime name. Writes use
pre-boxed values. Read allocations include boxing where applicable.

| Runtime | Model | Operation | TypeAccessorLib | FastMember | TypeAccessorLib allocated | FastMember allocated |
|---|---|---|---:|---:|---:|---:|
| .NET 11 | Counter (1 member) | Read | 9.063 ns | 14.692 ns | 24 B | 24 B |
| .NET 11 | Counter (1 member) | Write | 4.430 ns | 9.572 ns | 0 B | 0 B |
| .NET 11 | Order (8 members) | Read | 10.324 ns | 17.258 ns | 16 B | 16 B |
| .NET 11 | Order (8 members) | Write | 6.242 ns | 11.629 ns | 0 B | 0 B |
| .NET 11 | Invoice export (34 members) | Read | 12.565 ns | 14.220 ns | 8 B | 8 B |
| .NET 11 | Invoice export (34 members) | Write | 6.409 ns | 11.945 ns | 0 B | 0 B |
| .NET 11 | Sensor frame (64 members) | Read | 10.606 ns | 26.626 ns | 24 B | 24 B |
| .NET 11 | Sensor frame (64 members) | Write | 8.396 ns | 14.537 ns | 0 B | 0 B |
| .NET 10 | Counter (1 member) | Read | 10.635 ns | 14.068 ns | 24 B | 24 B |
| .NET 10 | Counter (1 member) | Write | 4.410 ns | 10.841 ns | 0 B | 0 B |
| .NET 10 | Order (8 members) | Read | 11.269 ns | 14.180 ns | 16 B | 16 B |
| .NET 10 | Order (8 members) | Write | 7.295 ns | 15.436 ns | 0 B | 0 B |
| .NET 10 | Invoice export (34 members) | Read | 9.607 ns | 15.870 ns | 8 B | 8 B |
| .NET 10 | Invoice export (34 members) | Write | 6.240 ns | 11.605 ns | 0 B | 0 B |
| .NET 10 | Sensor frame (64 members) | Read | 12.995 ns | 27.070 ns | 24 B | 24 B |
| .NET 10 | Sensor frame (64 members) | Write | 6.047 ns | 18.936 ns | 0 B | 0 B |

### Access paths on an integer property

Reads and writes to one int property. The typed paths resolve the member before timing.

| Path | .NET 11 read | .NET 11 write | .NET 10 read | .NET 10 write |
|---|---:|---:|---:|---:|
| Direct C# | 1.0297 ns / 0 B | 0.9939 ns / 0 B | 1.0833 ns / 0 B | 0.9546 ns / 0 B |
| Cached reflection | 9.9429 ns / 24 B | 12.8452 ns / 24 B | 11.5196 ns / 24 B | 12.7082 ns / 24 B |
| FastMember (named) | 10.8739 ns / 24 B | 11.6067 ns / 24 B | 13.2353 ns / 24 B | 11.3926 ns / 24 B |
| TypeAccessorLib (named) | 4.7793 ns / 24 B | 5.4186 ns / 24 B | 4.9891 ns / 24 B | 5.6167 ns / 24 B |
| TypeAccessorLib (typed) | 2.2992 ns / 0 B | 2.2677 ns / 0 B | 2.3688 ns / 0 B | 2.2354 ns / 0 B |
| TypeAccessorLib generated (named) | 11.4020 ns / 0 B | 13.0181 ns / 24 B | 8.4717 ns / 0 B | 11.4658 ns / 24 B |
| TypeAccessorLib generated (typed) | 1.3765 ns / 0 B | 1.4821 ns / 0 B | 1.4845 ns / 0 B | 1.5640 ns / 0 B |

![Warm runtime name lookup latency for TypeAccessorLib and FastMember](docs/performance/runtime-name-latency.svg)

### First use on .NET 11

Each operation creates an accessor and reads one member. Allocations are per operation.

| Workload | TypeAccessorLib | FastMember | TypeAccessorLib allocated | FastMember allocated |
|---|---:|---:|---:|---:|
| First order read in a fresh process | 4.833 ms | 7.602 ms | n/a | n/a |
| First read of an unseen type in a warm process | 186.6 μs | 1,129.4 μs | 4.95 KB | 15.94 KB |
<!-- END BENCHMARK SNAPSHOT -->

The complete tables above are refreshed with
`.\benchmarks\Run-Benchmarks.ps1 -PublishSnapshot`. The original examples
below explain the individual access paths.

### What the scenarios mean

The examples use the same `int` property and assume a `person` instance:

```csharp
using TypeAccessorLib;

var person = new Person();

[TypeAccessible(typeof(Person))]
public partial class PersonAccessors { }

public sealed class Person
{
    public int Age { get; set; }
}
```

In a single C# file, place the example statements before the type declarations.
The FastMember example additionally requires the `FastMember` package.

**Direct C#** accesses a known property directly. It is the reference point
without a runtime name lookup or value boxing.

```csharp
person.Age = 42;
int age = person.Age;
```

**Cached reflection** discovers the property once, then uses its metadata to
read and write. The reflection API uses `object`, so `int` values are boxed.

```csharp
var property = typeof(Person).GetProperty(nameof(Person.Age))
    ?? throw new InvalidOperationException("Property not found.");
property.SetValue(person, 42);
int age = (int)property.GetValue(person)!;
```

**FastMember, named** caches FastMember's accessor but looks up the member by
name on each call. Its object-based API boxes `int` values.

```csharp
var accessor = FastMember.TypeAccessor.Create(typeof(Person));
accessor[person, nameof(Person.Age)] = 42;
int age = (int)accessor[person, nameof(Person.Age)];
```

**TypeAccessorLib, named** uses runtime-discovered, compiled accessors and a
name lookup per call. This object-based path also boxes `int` values.

```csharp
var accessor = TypeAccessor.Create<Person>();
accessor.Set(person, nameof(Person.Age), 42);
int age = (int)accessor.Get(person, nameof(Person.Age))!;
```

**TypeAccessorLib, pre-resolved typed** resolves the member once. Subsequent
calls avoid name lookup and do not box the value.

```csharp
var member = TypeAccessor.Create<Person>().GetMember<int>(nameof(Person.Age));
member.Set(person, 42);
int age = member.Get(person);
```

**TypeAccessorLib generated (named)** uses the library's source-generated
contract instead of runtime discovery and compiled expressions. It still looks
up the name and uses an object-based API; boxing can be affected by JIT
optimizations.

```csharp
var accessor = PersonAccessors.Person;
accessor.Set(person, nameof(Person.Age), 42);
int age = (int)accessor.Get(person, nameof(Person.Age))!;
```

**TypeAccessorLib generated (typed)** resolves a source-generated member once,
then uses typed calls without name lookup or value boxing.

```csharp
var member = PersonAccessors.Person.GetMember<int>(nameof(Person.Age));
member.SetValue(person, 42);
int age = member.GetValue(person);
```

The benchmarks exclude discovery, compilation and member resolution from
timed operations. Generated access has its own supported-shape limitations;
the runtime paths require dynamic code and reflection.

### Example results

<!-- BEGIN ACCESS PATH SNAPSHOT -->
These charts and the table use the same latest run as the results above. This
single-int-property view compares API paths; the multi-shape measurements are
listed in the latest results section. The original pre-optimization run is
archived in [historical single-property results](docs/performance/single-property-history.md).

![Elapsed time comparison for property reads and writes](docs/performance/elapsed-time.svg)

![Managed allocation comparison for property reads and writes](docs/performance/allocation.svg)

| Implementation | Runtime | Read | Read allocation | Write | Write allocation |
|---|---|---:|---:|---:|---:|
| Direct C# | .NET 11 | 1.0297 ns | 0 B | 0.9939 ns | 0 B |
| Direct C# | .NET 10 | 1.0833 ns | 0 B | 0.9546 ns | 0 B |
| Cached reflection | .NET 11 | 9.9429 ns | 24 B | 12.8452 ns | 24 B |
| Cached reflection | .NET 10 | 11.5196 ns | 24 B | 12.7082 ns | 24 B |
| FastMember (named) | .NET 11 | 10.8739 ns | 24 B | 11.6067 ns | 24 B |
| FastMember (named) | .NET 10 | 13.2353 ns | 24 B | 11.3926 ns | 24 B |
| TypeAccessorLib (named) | .NET 11 | 4.7793 ns | 24 B | 5.4186 ns | 24 B |
| TypeAccessorLib (named) | .NET 10 | 4.9891 ns | 24 B | 5.6167 ns | 24 B |
| TypeAccessorLib (typed) | .NET 11 | 2.2992 ns | 0 B | 2.2677 ns | 0 B |
| TypeAccessorLib (typed) | .NET 10 | 2.3688 ns | 0 B | 2.2354 ns | 0 B |
| TypeAccessorLib generated (named) | .NET 11 | 11.4020 ns | 0 B | 13.0181 ns | 24 B |
| TypeAccessorLib generated (named) | .NET 10 | 8.4717 ns | 0 B | 11.4658 ns | 24 B |
| TypeAccessorLib generated (typed) | .NET 11 | 1.3765 ns | 0 B | 1.4821 ns | 0 B |
| TypeAccessorLib generated (typed) | .NET 10 | 1.4845 ns | 0 B | 1.5640 ns | 0 B |
<!-- END ACCESS PATH SNAPSHOT -->
