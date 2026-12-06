using System.Data;
using System.Data.Common;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using Dapper;
using TypeAccessorLib.Data;

/// <summary>Measures per-operation mapping setup plus materialization, with process-level caches already warmed.</summary>
[MemoryDiagnoser]
public class DataReaderSetupBenchmarks
{
    /// <summary>The deterministic input table owned by the benchmark instance.</summary>
    private DataTable _table = null!;

    /// <summary>Creates deterministic input and verifies every row from all measured implementations.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _table = new DataTable();
        _table.Columns.Add(nameof(BenchRow.Id), typeof(int));
        _table.Columns.Add(nameof(BenchRow.Name), typeof(string));
        _table.Columns.Add(nameof(BenchRow.Score), typeof(double));
        var expected = new BenchRow[1000];
        for (int i = 0; i < expected.Length; i++)
        {
            string name = $"row-{i}";
            double score = i * 0.5;
            _table.Rows.Add(i, name, score);
            expected[i] = new BenchRow { Id = i, Name = name, Score = score };
        }

        BenchRow[] mapped = SetupAndMapTypeAccessor();
        BenchRow[] dapper = SetupAndMapDapper();
        BenchRow[] reflection = SetupAndMapReflection();

        // Stop before timing if any implementation drops, changes, or reorders data.
        if (!expected.SequenceEqual(mapped) ||
            !expected.SequenceEqual(dapper) ||
            !expected.SequenceEqual(reflection))
        {
            throw new InvalidOperationException("Per-operation setup benchmark mapping results differ.");
        }
    }

    /// <summary>Creates a schema mapper each operation, reusing TypeAccessorLib's process-level member cache.</summary>
    /// <returns>All mapped rows after schema capture, validation and materialization.</returns>
    [Benchmark]
    public BenchRow[] SetupAndMapTypeAccessor()
    {
        using DbDataReader reader = _table.CreateDataReader();
        RowMapper<BenchRow> mapper = RowMapper<BenchRow>.Create(reader);
        var rows = new List<BenchRow>();
        foreach (BenchRow row in mapper.ReadAll(reader))
        {
            rows.Add(row);
        }

        BenchRow[] result = rows.ToArray();
        return result;
    }

    /// <summary>Requests a Dapper row parser each operation without clearing its process-level caches.</summary>
    /// <returns>All mapped rows after parser acquisition and materialization.</returns>
    [Benchmark]
    public BenchRow[] SetupAndMapDapper()
    {
        using DbDataReader reader = _table.CreateDataReader();
        Func<DbDataReader, BenchRow> parser = reader.GetRowParser<BenchRow>();
        var rows = new List<BenchRow>();
        while (reader.Read())
        {
            rows.Add(parser(reader));
        }

        BenchRow[] result = rows.ToArray();
        return result;
    }

    /// <summary>Resolves reflection properties from schema names each operation without clearing runtime metadata caches.</summary>
    /// <returns>All mapped rows after ordinal-to-property metadata resolution and materialization.</returns>
    [Benchmark(Baseline = true)]
    public BenchRow[] SetupAndMapReflection()
    {
        using DbDataReader reader = _table.CreateDataReader();
        var properties = new PropertyInfo[reader.FieldCount];
        for (int ordinal = 0; ordinal < properties.Length; ordinal++)
        {
            string name = reader.GetName(ordinal);
            PropertyInfo? property = typeof(BenchRow).GetProperty(
                name,
                BindingFlags.Instance | BindingFlags.Public);

            // This fixed workload requires a writable property for every source column.
            if (property is null || property.SetMethod?.IsPublic != true)
            {
                throw new InvalidOperationException($"Column '{name}' has no public writable benchmark property.");
            }

            properties[ordinal] = property;
        }

        var rows = new List<BenchRow>();
        while (reader.Read())
        {
            var row = new BenchRow();
            for (int ordinal = 0; ordinal < properties.Length; ordinal++)
            {
                properties[ordinal].SetValue(row, reader.GetValue(ordinal));
            }

            rows.Add(row);
        }

        BenchRow[] result = rows.ToArray();
        return result;
    }

    /// <summary>Releases the input table after measurement.</summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        _table.Dispose();
    }
}
