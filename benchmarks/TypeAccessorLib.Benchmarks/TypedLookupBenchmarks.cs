using BenchmarkDotNet.Attributes;

// The declared receiver and value type are known here. Keep this workload
// separate from the object-in/object-out comparison with FastMember.
[MemoryDiagnoser]
public class TypedLookupBenchmarks
{
    private readonly RuntimeNameBenchmarks.Counter _row = new() { Number = 42 };
    private readonly string _name = new(nameof(RuntimeNameBenchmarks.Counter.Number).AsSpan());
    private readonly TypeAccessorLib.TypeAccessor<RuntimeNameBenchmarks.Counter> _accessor =
        TypeAccessorLib.TypeAccessor.Create<RuntimeNameBenchmarks.Counter>();

    private readonly TypeAccessorLib.RuntimeTypeAccessor _runtime =
        TypeAccessorLib.TypeAccessor.Create(typeof(RuntimeNameBenchmarks.Counter));

    [GlobalSetup]
    public void Setup()
    {
        if (NamedIntRead() != 42 || RuntimeTypedRead() != 42) throw new InvalidOperationException();
    }

    [Benchmark]
    public int NamedIntRead() => _accessor.Get<int>(_row, _name);

    [Benchmark]
    public int RuntimeTypedRead() => _runtime.Get<int>(_row, _name);
}
