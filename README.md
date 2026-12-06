# TypeAccessorLib

TypeAccessorLib is an early-stage .NET library for accessing public instance
properties and fields by name. It caches type metadata and compiles access
delegates on first use.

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
runs the Windows x64 Native AOT smoke test. Packages are uploaded as CI
artifacts; CI does not publish to NuGet.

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

Each run includes `TypeAccessorLib-comparison.html` and SVG charts with
read/write elapsed time and managed allocation for both runtimes. Open the
HTML file in a browser; its links lead to the per-runtime CSV and detailed
statistics. Both runtimes use the same scale within each chart. To replace the
checked-in chart snapshot, run the following command and update the environment
and results below to describe the same run:

```powershell
.\benchmarks\Run-Benchmarks.ps1 -Short -PublishSnapshot
```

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

**Generated, named** uses the source-generated contract instead of runtime
discovery and compiled expressions. It still looks up the name and uses an
object-based API; boxing can be affected by JIT optimizations.

```csharp
var accessor = PersonAccessors.Person;
accessor.Set(person, nameof(Person.Age), 42);
int age = (int)accessor.Get(person, nameof(Person.Age))!;
```

**Generated, pre-resolved typed** resolves a generated member once, then uses
typed calls without name lookup or value boxing.

```csharp
var member = PersonAccessors.Person.GetMember<int>(nameof(Person.Age));
member.SetValue(person, 42);
int age = member.GetValue(person);
```

The benchmarks exclude discovery, compilation and member resolution from
timed operations. Generated access has its own supported-shape limitations;
the runtime paths require dynamic code and reflection.

### Example results

Short run on December 6, 2026: Windows 11, AMD Ryzen 5 5600X, .NET 11.0.0
and .NET 10.0.15, SDK 11.0.100, BenchmarkDotNet 0.16.0-preview.2, uncommitted
implementation. The .NET 11 run preceded the .NET 10 run.
Times are mean nanoseconds per operation; allocation is managed bytes per
operation.

![Elapsed time comparison for property reads and writes](docs/performance/elapsed-time.svg)

![Managed allocation comparison for property reads and writes](docs/performance/allocation.svg)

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
| Generated, named | .NET 11 | 8.89 ns | 0 B | 10.29 ns | 24 B |
| Generated, named | .NET 10 | 8.48 ns | 0 B | 10.79 ns | 24 B |
| Generated, pre-resolved typed | .NET 11 | 1.36 ns | 0 B | 1.74 ns | 0 B |
| Generated, pre-resolved typed | .NET 10 | 1.48 ns | 0 B | 1.56 ns | 0 B |

This short run is illustrative, not a general performance claim: the named
results vary and confidence intervals are wide. Typed access does not perform
a name lookup per operation; allocation results can also depend on JIT
optimizations in this particular workload.
