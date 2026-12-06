using System.Reflection;
using System.Reflection.Emit;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using FastAccessor = FastMember.TypeAccessor;

[MemoryDiagnoser]
[SimpleJob(RunStrategy.Monitoring, launchCount: 2, warmupCount: 6, iterationCount: 18, invocationCount: 1)]
public class NewTypeBenchmarks
{
    private const int Count = 48;
    private readonly object[] _rows = new object[Count];
    private readonly object?[] _results = new object?[Count];
    private int _batch;

    [IterationSetup]
    public void CreateRows()
    {
        // Each batch must contain previously unseen types. Build and populate instances outside timing.
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName($"Models{_batch++}"),
            AssemblyBuilderAccess.Run).DefineDynamicModule("TestModels");
        for (int i = 0; i < Count; i++)
        {
            var builder = module.DefineType($"Row{i}", TypeAttributes.Public | TypeAttributes.Sealed);
            builder.DefineField("OrderId", typeof(long), FieldAttributes.Public);
            builder.DefineField("Revision", typeof(int), FieldAttributes.Public);
            builder.DefineField("Buyer", typeof(string), FieldAttributes.Public);
            builder.DefineField("Tax", typeof(decimal?), FieldAttributes.Public);
            builder.DefineField("Gross", typeof(decimal), FieldAttributes.Public);
            builder.DefineField("Complete", typeof(bool), FieldAttributes.Public);
            var type = builder.CreateType()!;
            var row = Activator.CreateInstance(type)!;
            type.GetField("OrderId")!.SetValue(row, 42L);
            _rows[i] = row;
        }
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Count)]
    public void FastFirstRead()
    {
        for (int i = 0; i < Count; i++)
        {
            object row = _rows[i];
            _results[i] = FastAccessor.Create(row.GetType())[row, "OrderId"];
        }
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public void RuntimeFirstRead()
    {
        for (int i = 0; i < Count; i++)
        {
            object row = _rows[i];
            _results[i] = TypeAccessorLib.TypeAccessor.Create(row.GetType()).Get(row, "OrderId");
        }
    }

    [IterationCleanup]
    public void Verify()
    {
        if (_results.Any(value => value is not 42L))
        {
            throw new InvalidOperationException("An accessor returned an unexpected order ID.");
        }
    }
}
