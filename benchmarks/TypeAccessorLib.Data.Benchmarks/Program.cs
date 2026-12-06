using System.Data;
using System.Data.Common;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Dapper;
using TypeAccessorLib.Data;

BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);

/// <summary>Compares warm, reusable row mapping over the same in-memory reader.</summary>
[MemoryDiagnoser]
public class DataReaderBenchmarks
{
    private DataTable _table = null!;
    private RowMapper<BenchRow> _mapper = null!;
    private Func<DbDataReader, BenchRow> _parser = null!;
    private PropertyInfo[] _properties = null!;

    /// <summary>Creates deterministic data, caches mapping metadata, and checks every output value.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _table = new DataTable();
        _table.Columns.Add(nameof(BenchRow.Id), typeof(int));
        _table.Columns.Add(nameof(BenchRow.Name), typeof(string));
        _table.Columns.Add(nameof(BenchRow.Score), typeof(double));
        for (int i = 0; i < 1000; i++)
        {
            _table.Rows.Add(i, $"row-{i}", i * 0.5);
        }

        using DbDataReader reader = _table.CreateDataReader();
        _mapper = RowMapper<BenchRow>.Create(reader);
        _parser = reader.GetRowParser<BenchRow>();
        _properties =
        [
            typeof(BenchRow).GetProperty(nameof(BenchRow.Id))!,
            typeof(BenchRow).GetProperty(nameof(BenchRow.Name))!,
            typeof(BenchRow).GetProperty(nameof(BenchRow.Score))!
        ];

        BenchRow[] expected = MapReflection();
        BenchRow[] actual = MapTypeAccessor();
        BenchRow[] dapper = MapDapper();
        // Abort measurement if any implementation produces a different row or value.
        if (!expected.SequenceEqual(actual) || !expected.SequenceEqual(dapper))
        {
            throw new InvalidOperationException("Benchmark mapping results differ.");
        }
    }

    /// <summary>Maps with the reusable TypeAccessorLib.Data schema.</summary>
    /// <returns>All mapped rows.</returns>
    [Benchmark]
    public BenchRow[] MapTypeAccessor()
    {
        using DbDataReader reader = _table.CreateDataReader();
        var rows = new List<BenchRow>();
        foreach (BenchRow row in _mapper.ReadAll(reader))
        {
            rows.Add(row);
        }

        return rows.ToArray();
    }

    /// <summary>Maps with Dapper's cached row parser.</summary>
    /// <returns>All mapped rows.</returns>
    [Benchmark]
    public BenchRow[] MapDapper()
    {
        using DbDataReader reader = _table.CreateDataReader();
        var rows = new List<BenchRow>();
        while (reader.Read())
        {
            rows.Add(_parser(reader));
        }

        return rows.ToArray();
    }

    /// <summary>Maps using pre-resolved reflection properties and column ordinals.</summary>
    /// <returns>All mapped rows.</returns>
    [Benchmark(Baseline = true)]
    public BenchRow[] MapReflection()
    {
        using DbDataReader reader = _table.CreateDataReader();
        var rows = new List<BenchRow>();
        while (reader.Read())
        {
            var row = new BenchRow();
            for (int ordinal = 0; ordinal < _properties.Length; ordinal++)
            {
                _properties[ordinal].SetValue(row, reader.GetValue(ordinal));
            }

            rows.Add(row);
        }

        return rows.ToArray();
    }

    /// <summary>Releases the in-memory data after measurement.</summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        _table.Dispose();
    }
}

/// <summary>Simple value-comparable benchmark row.</summary>
public sealed record BenchRow
{
    /// <summary>Gets or sets the identifier.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = "";

    /// <summary>Gets or sets the score.</summary>
    public double Score { get; set; }
}
