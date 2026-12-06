using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;
using System.Reflection;
using FastTypeAccessor = FastMember.TypeAccessor;

BenchmarkSwitcher.FromAssembly(typeof(AccessBenchmarks).Assembly).Run(args);

/// <summary>Compares repeated access to an integer property after discovery.</summary>
[MemoryDiagnoser]
[CategoriesColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class AccessBenchmarks
{
    private readonly Model _model = new();
    private readonly PropertyInfo _reflection = typeof(Model).GetProperty(nameof(Model.Value))!;
    private readonly FastTypeAccessor _fast = FastTypeAccessor.Create(typeof(Model));
    private readonly TypeAccessorLib.TypeAccessor<Model> _accessor = TypeAccessorLib.TypeAccessor.Create<Model>();
    private TypeAccessorLib.MemberAccessor<Model, int> _typed = null!;
    private TypeAccessorLib.GeneratedMemberAccessor<Model, int> _generatedTyped = null!;

    /// <summary>Verifies read and write parity before any timing starts.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _typed = _accessor.GetMember<int>(nameof(Model.Value));
        _generatedTyped = BenchContext.Model.GetMember<int>(nameof(Model.Value));
        DirectWrite();
        Verify();
        ReflectionWrite();
        Verify();
        FastMemberWrite();
        Verify();
        NamedWrite();
        Verify();
        TypedWrite();
        Verify();
        GeneratedNamedWrite();
        Verify();
        GeneratedTypedWrite();
        Verify();
    }

    /// <summary>Reads the property directly.</summary>
    /// <returns>The current value.</returns>
    [Benchmark]
    [BenchmarkCategory("Read")]
    public int DirectRead() => _model.Value;

    /// <summary>Reads through cached reflection.</summary>
    /// <returns>The current value.</returns>
    [Benchmark]
    [BenchmarkCategory("Read")]
    public int ReflectionRead() => (int)_reflection.GetValue(_model)!;

    /// <summary>Reads through FastMember.</summary>
    /// <returns>The current value.</returns>
    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Read")]
    public int FastMemberRead() => (int)_fast[_model, nameof(Model.Value)];

    /// <summary>Reads through a named object accessor.</summary>
    /// <returns>The current value.</returns>
    [Benchmark]
    [BenchmarkCategory("Read")]
    public int NamedRead() => (int)_accessor.Get(_model, nameof(Model.Value))!;

    /// <summary>Reads through a pre-resolved typed accessor.</summary>
    /// <returns>The current value.</returns>
    [Benchmark]
    [BenchmarkCategory("Read")]
    public int TypedRead() => _typed.Get(_model);

    /// <summary>Reads through the generated named accessor.</summary>
    /// <returns>The current value.</returns>
    [Benchmark]
    [BenchmarkCategory("Read")]
    public int GeneratedNamedRead() => (int)BenchContext.Model.Get(_model, nameof(Model.Value))!;

    /// <summary>Reads through a generated pre-resolved typed accessor.</summary>
    /// <returns>The current value.</returns>
    [Benchmark]
    [BenchmarkCategory("Read")]
    public int GeneratedTypedRead() => _generatedTyped.GetValue(_model);

    /// <summary>Writes the property directly.</summary>
    [Benchmark]
    [BenchmarkCategory("Write")]
    public void DirectWrite() => _model.Value = 42;

    /// <summary>Writes through cached reflection.</summary>
    [Benchmark]
    [BenchmarkCategory("Write")]
    public void ReflectionWrite() => _reflection.SetValue(_model, 42);

    /// <summary>Writes through FastMember.</summary>
    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Write")]
    public void FastMemberWrite() => _fast[_model, nameof(Model.Value)] = 42;

    /// <summary>Writes through a named object accessor.</summary>
    [Benchmark]
    [BenchmarkCategory("Write")]
    public void NamedWrite() => _accessor.Set(_model, nameof(Model.Value), 42);

    /// <summary>Writes through a pre-resolved typed accessor.</summary>
    [Benchmark]
    [BenchmarkCategory("Write")]
    public void TypedWrite() => _typed.Set(_model, 42);

    /// <summary>Writes through the generated named accessor.</summary>
    [Benchmark]
    [BenchmarkCategory("Write")]
    public void GeneratedNamedWrite() => BenchContext.Model.Set(_model, nameof(Model.Value), 42);

    /// <summary>Writes through a generated pre-resolved typed accessor.</summary>
    [Benchmark]
    [BenchmarkCategory("Write")]
    public void GeneratedTypedWrite() => _generatedTyped.SetValue(_model, 42);

    /// <summary>Checks that all read paths observe the expected value.</summary>
    /// <exception cref="InvalidOperationException">A read path returned an incorrect value.</exception>
    private void Verify()
    {
        // Never time an implementation that does not return the same value.
        if (DirectRead() != 42 || ReflectionRead() != 42 || FastMemberRead() != 42 ||
            NamedRead() != 42 || TypedRead() != 42 || GeneratedNamedRead() != 42 || GeneratedTypedRead() != 42)
        {
            throw new InvalidOperationException("Accessor results differ.");
        }

        _model.Value = 0;
    }

    /// <summary>A representative mutable property holder.</summary>
    public sealed class Model
    {
        /// <summary>Gets or sets the benchmark value.</summary>
        public int Value { get; set; }
    }
}

/// <summary>Contains the generated benchmark model contract.</summary>
[TypeAccessorLib.TypeAccessible(typeof(AccessBenchmarks.Model))]
public partial class BenchContext
{
}
