using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;

// One measured invocation per fresh process so static accessor caches start empty.
[SimpleJob(RunStrategy.ColdStart, launchCount: 12, warmupCount: 0, iterationCount: 1, invocationCount: 1)]
public class FirstUseBenchmarks
{
    private readonly RuntimeNameBenchmarks.OrderRow _order = new();

    [Benchmark(Baseline = true)]
    public object FastFirstRead() =>
        FastMember.TypeAccessor.Create(_order.GetType())[_order, nameof(_order.OrderId)];

    [Benchmark]
    public object? RuntimeFirstRead() =>
        TypeAccessorLib.TypeAccessor.Create(_order.GetType()).Get(_order, nameof(_order.OrderId));
}
