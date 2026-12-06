using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using FastAccessor = FastMember.TypeAccessor;
using RuntimeAccessor = TypeAccessorLib.RuntimeTypeAccessor;

[MemoryDiagnoser]
[CategoriesColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class DenseNameBenchmarks
{
    private const int Count = 128;
    private readonly SensorFrame _frame = new();
    private readonly string[] _names = new string[Count];
    private readonly object[] _values = new object[Count];
    private readonly object?[] _results = new object?[Count];
    private FastAccessor _fast = null!;
    private RuntimeAccessor _ours = null!;

    [GlobalSetup]
    public void Setup()
    {
        _fast = FastAccessor.Create(typeof(SensorFrame));
        _ours = TypeAccessorLib.TypeAccessor.Create(typeof(SensorFrame));
        var names = Enumerable.Range(0, Count).Select(i => i % 64).ToArray();
        new Random(1729).Shuffle(names);
        for (int i = 0; i < Count; i++)
        {
            _names[i] = $"Sensor{names[i]:D2}";
            _values[i] = 100L + names[i];
            _fast[_frame, _names[i]] = -1L;
            _ours.Set(_frame, _names[i], _values[i]);
            if (!Equals(_fast[_frame, _names[i]], _values[i]))
            {
                throw new InvalidOperationException($"Unexpected value for {_names[i]}.");
            }
        }
        FastRead();
        RuntimeRead();
        for (int i = 0; i < Count; i++)
        {
            if (!Equals(_results[i], _values[i]))
            {
                throw new InvalidOperationException($"Unexpected value for {_names[i]}.");
            }
        }
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Count), BenchmarkCategory("Read")]
    public void FastRead()
    {
        for (int i = 0; i < Count; i++) _results[i] = _fast[_frame, _names[i]];
    }

    [Benchmark(OperationsPerInvoke = Count), BenchmarkCategory("Read")]
    public void RuntimeRead()
    {
        for (int i = 0; i < Count; i++) _results[i] = _ours.Get(_frame, _names[i]);
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Count), BenchmarkCategory("Write")]
    public void FastWrite()
    {
        for (int i = 0; i < Count; i++) _fast[_frame, _names[i]] = _values[i];
    }

    [Benchmark(OperationsPerInvoke = Count), BenchmarkCategory("Write")]
    public void RuntimeWrite()
    {
        for (int i = 0; i < Count; i++) _ours.Set(_frame, _names[i], _values[i]);
    }

    public sealed class SensorFrame
    {
        public long Sensor00 { get; set; }
        public long Sensor01 { get; set; }
        public long Sensor02 { get; set; }
        public long Sensor03 { get; set; }
        public long Sensor04 { get; set; }
        public long Sensor05 { get; set; }
        public long Sensor06 { get; set; }
        public long Sensor07 { get; set; }
        public long Sensor08 { get; set; }
        public long Sensor09 { get; set; }
        public long Sensor10 { get; set; }
        public long Sensor11 { get; set; }
        public long Sensor12 { get; set; }
        public long Sensor13 { get; set; }
        public long Sensor14 { get; set; }
        public long Sensor15 { get; set; }
        public long Sensor16 { get; set; }
        public long Sensor17 { get; set; }
        public long Sensor18 { get; set; }
        public long Sensor19 { get; set; }
        public long Sensor20 { get; set; }
        public long Sensor21 { get; set; }
        public long Sensor22 { get; set; }
        public long Sensor23 { get; set; }
        public long Sensor24 { get; set; }
        public long Sensor25 { get; set; }
        public long Sensor26 { get; set; }
        public long Sensor27 { get; set; }
        public long Sensor28 { get; set; }
        public long Sensor29 { get; set; }
        public long Sensor30 { get; set; }
        public long Sensor31 { get; set; }
        public long Sensor32 { get; set; }
        public long Sensor33 { get; set; }
        public long Sensor34 { get; set; }
        public long Sensor35 { get; set; }
        public long Sensor36 { get; set; }
        public long Sensor37 { get; set; }
        public long Sensor38 { get; set; }
        public long Sensor39 { get; set; }
        public long Sensor40 { get; set; }
        public long Sensor41 { get; set; }
        public long Sensor42 { get; set; }
        public long Sensor43 { get; set; }
        public long Sensor44 { get; set; }
        public long Sensor45 { get; set; }
        public long Sensor46 { get; set; }
        public long Sensor47 { get; set; }
        public long Sensor48 { get; set; }
        public long Sensor49 { get; set; }
        public long Sensor50 { get; set; }
        public long Sensor51 { get; set; }
        public long Sensor52 { get; set; }
        public long Sensor53 { get; set; }
        public long Sensor54 { get; set; }
        public long Sensor55 { get; set; }
        public long Sensor56 { get; set; }
        public long Sensor57 { get; set; }
        public long Sensor58 { get; set; }
        public long Sensor59 { get; set; }
        public long Sensor60 { get; set; }
        public long Sensor61 { get; set; }
        public long Sensor62 { get; set; }
        public long Sensor63 { get; set; }
    }
}
