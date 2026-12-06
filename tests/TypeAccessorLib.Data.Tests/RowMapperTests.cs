using System.Data;
using System.Data.Common;
using TypeAccessorLib.Data;

namespace TypeAccessorLib.Data.Tests;

public class RowMapperTests
{
    [Fact]
    public void MapsWritableMembersAndRetainsDefaultsForMissingColumns()
    {
        using DataTable table = CreateTable();
        table.Rows.Add("Ada", 7, DBNull.Value);
        using DbDataReader reader = table.CreateDataReader();
        RowMapper<Row> mapper = RowMapper<Row>.Create(reader);

        Row row = Assert.Single(mapper.ReadAll(reader));
        Assert.Equal("Ada", row.Name);
        Assert.Equal(7, row.Count);
        Assert.Null(row.Optional);
        Assert.Equal(42, row.Missing);
        Assert.Equal("unchanged", row.ReadOnly);
        Assert.False(reader.IsClosed);
    }

    [Fact]
    public void ReusesMatchingSchemaAndRejectsChangedSchemaBeforeReading()
    {
        using DataTable first = CreateTable();
        first.Rows.Add("Ada", 1, 2);
        using DbDataReader firstReader = first.CreateDataReader();
        RowMapper<Row> mapper = RowMapper<Row>.Create(firstReader);
        Assert.True(firstReader.Read());
        Assert.Equal("Ada", mapper.MapCurrent(firstReader).Name);

        using DataTable second = CreateTable();
        second.Rows.Add("Grace", 3, 4);
        using DbDataReader secondReader = second.CreateDataReader();
        Assert.Equal("Grace", Assert.Single(mapper.ReadAll(secondReader)).Name);

        second.Columns["Name"]!.ColumnName = "name";
        using DbDataReader changed = second.CreateDataReader();
        Assert.Throws<InvalidOperationException>(() => mapper.ReadAll(changed).ToArray());
        Assert.True(changed.Read());
    }

    [Fact]
    public void RejectsDuplicateColumnsEvenWhenTheyDoNotMatchMembers()
    {
        using DataTable table = CreateTable();
        table.Columns.Add("Ignored", typeof(string));
        table.Columns.Add("OtherIgnored", typeof(string));
        using var reader = new ReaderWrapper(table.CreateDataReader()) { DuplicateNames = true };
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => RowMapper<Row>.Create(reader, ignoreUnmatchedColumns: true));
        Assert.Contains("Duplicate column 'Ignored' at ordinal 4", error.Message);
    }

    [Fact]
    public void NullAndTypeMismatchAreExplicitAndDoNotCloseReader()
    {
        using DataTable table = CreateTable();
        table.Rows.Add("Ada", DBNull.Value, 1);
        using DbDataReader reader = table.CreateDataReader();
        RowMapper<Row> mapper = RowMapper<Row>.Create(reader);
        Assert.Throws<InvalidOperationException>(() => mapper.ReadAll(reader).ToArray());
        Assert.False(reader.IsClosed);

        using var mismatch = new DataTable();
        mismatch.Columns.Add("Count", typeof(long));
        mismatch.Rows.Add(3L);
        using DbDataReader other = mismatch.CreateDataReader();
        RowMapper<Row> otherMapper = RowMapper<Row>.Create(other);
        Assert.Throws<InvalidCastException>(() => otherMapper.ReadAll(other).ToArray());
        Assert.False(other.IsClosed);
    }

    [Fact]
    public void MapsNullableValueAndNullReferences()
    {
        using DataTable table = CreateTable();
        table.Rows.Add(DBNull.Value, 2, 8);
        using DbDataReader reader = table.CreateDataReader();
        Row row = Assert.Single(RowMapper<Row>.Create(reader).ReadAll(reader));
        Assert.Null(row.Name);
        Assert.Equal(8, row.Optional);
    }

    [Fact]
    public void WritesPublicSettersButDoesNotOverwriteConstructionOnlyMembers()
    {
        using var table = new DataTable();
        table.Columns.Add("WriteOnly", typeof(int));
        table.Columns.Add("InitOnly", typeof(int));
        table.Columns.Add("PrivateSetter", typeof(int));
        table.Columns.Add("ReadOnlyField", typeof(int));
        table.Rows.Add(9, 10, 11, 12);
        using DbDataReader reader = table.CreateDataReader();
        WritableRow row = Assert.Single(
            RowMapper<WritableRow>.Create(reader, ignoreUnmatchedColumns: true).ReadAll(reader));
        Assert.Equal(9, row.Value);
        Assert.Equal(2, row.InitOnly);
        Assert.Equal(3, row.PrivateSetter);
        Assert.Equal(4, row.ReadOnlyField);
    }

    [Fact]
    public void RejectsDifferentResultSetWithoutAdvancingIt()
    {
        using DataTable first = CreateTable();
        using var second = new DataTable();
        second.Columns.Add("Count", typeof(int));
        second.Rows.Add(6);
        using var reader = new DataTableReader([first, second]);
        RowMapper<Row> mapper = RowMapper<Row>.Create(reader);
        Assert.Empty(mapper.ReadAll(reader));
        Assert.True(reader.NextResult());
        Assert.Throws<InvalidOperationException>(() => mapper.ReadAll(reader).ToArray());
        Assert.True(reader.Read());
        Assert.Equal(6, reader.GetInt32(0));
    }

    [Fact]
    public async Task AsyncReadingPassesCancellationAndLeavesReaderOpenOnEarlyExit()
    {
        using DataTable table = CreateTable();
        table.Rows.Add("Ada", 1, 2);
        table.Rows.Add("Grace", 2, 3);
        using var reader = new ReaderWrapper(table.CreateDataReader());
        using var cancellation = new CancellationTokenSource();
        RowMapper<Row> mapper = RowMapper<Row>.Create(reader);

        await foreach (Row row in mapper.ReadAllAsync(reader, cancellation.Token))
        {
            Assert.Equal("Ada", row.Name);
            break;
        }

        Assert.Equal(cancellation.Token, reader.LastToken);
        Assert.False(reader.IsClosed);
        Assert.True(reader.Read());
        Assert.Equal("Grace", reader.GetString(0));
    }

    [Fact]
    public async Task AsyncCancellationAndProviderErrorsPropagate()
    {
        using DataTable table = CreateTable();
        using var reader = new ReaderWrapper(table.CreateDataReader()) { FailAsync = true };
        RowMapper<Row> mapper = RowMapper<Row>.Create(reader);
        await Assert.ThrowsAsync<IOException>(async () =>
        {
            await foreach (Row _ in mapper.ReadAllAsync(reader))
            {
            }
        });
        Assert.False(reader.IsClosed);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (Row _ in mapper.ReadAllAsync(reader, cancellation.Token))
            {
            }
        });
        Assert.False(reader.IsClosed);
    }

    [Fact]
    public async Task AsyncReadPassesEnumeratorCancellationToAnInProgressProviderRead()
    {
        using DataTable table = CreateTable();
        using var reader = new ReaderWrapper(table.CreateDataReader()) { WaitForCancellation = true };
        using var cancellation = new CancellationTokenSource();
        RowMapper<Row> mapper = RowMapper<Row>.Create(reader);
        await using IAsyncEnumerator<Row> enumerator = mapper.ReadAllAsync(reader).GetAsyncEnumerator(cancellation.Token);
        Task<bool> pending = enumerator.MoveNextAsync().AsTask();
        Assert.False(pending.IsCompleted);
        Assert.Equal(cancellation.Token, reader.LastToken);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(reader.IsClosed);
    }

    [Fact]
    public void ReusingMapperRejectsColumnTypeChanges()
    {
        using DataTable table = CreateTable();
        using DbDataReader reader = table.CreateDataReader();
        RowMapper<Row> mapper = RowMapper<Row>.Create(reader);
        using var changed = new DataTable();
        changed.Columns.Add("Name", typeof(string));
        changed.Columns.Add("Count", typeof(long));
        changed.Columns.Add("Optional", typeof(int));
        using DbDataReader other = changed.CreateDataReader();
        Assert.Throws<InvalidOperationException>(() => mapper.ReadAll(other).ToArray());
    }

    [Fact]
    public void SchemaIsValidatedWhenLazyEnumerationStarts()
    {
        using DataTable table = CreateTable();
        using DbDataReader reader = table.CreateDataReader();
        RowMapper<Row> mapper = RowMapper<Row>.Create(reader);
        IEnumerable<Row> rows = mapper.ReadAll(reader);
        table.Columns["Name"]!.ColumnName = "Changed";
        Assert.Throws<InvalidOperationException>(() => rows.ToArray());
    }

    private static DataTable CreateTable()
    {
        var table = new DataTable();
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Count", typeof(int));
        table.Columns.Add("Optional", typeof(int));
        return table;
    }

    [Theory]
    [InlineData("name", "no exact case-sensitive public member exists")]
    [InlineData("Unknown", "no exact case-sensitive public member exists")]
    [InlineData("ReadOnly", "the matching member is not publicly writable")]
    public void DefaultRejectsUnmatchedColumnsWithActionableDiagnostics(
        string columnName,
        string reason)
    {
        using var table = new DataTable();
        table.Columns.Add("Count", typeof(int));
        table.Columns.Add(columnName, typeof(string));
        table.Rows.Add(1, "discarded");
        using DbDataReader reader = table.CreateDataReader();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => RowMapper<Row>.Create(reader));
        Assert.Contains($"Column '{columnName}' at ordinal 1", error.Message);
        Assert.Contains(typeof(Row).ToString(), error.Message);
        Assert.Contains(reason, error.Message);
        Assert.Contains("ignoreUnmatchedColumns: true", error.Message);
        Assert.False(reader.IsClosed);
        Assert.True(reader.Read());
    }

    [Theory]
    [InlineData("InitOnly")]
    [InlineData("PrivateSetter")]
    [InlineData("ReadOnlyField")]
    public void DefaultRejectsConstructionOnlyColumns(string columnName)
    {
        using var table = new DataTable();
        table.Columns.Add(columnName, typeof(int));
        using DbDataReader reader = table.CreateDataReader();
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => RowMapper<WritableRow>.Create(reader));
        Assert.Contains($"Column '{columnName}' at ordinal 0", error.Message);
        Assert.Contains("not publicly writable", error.Message);
    }

    [Fact]
    public void ExplicitIgnoreDropsOnlyUnmatchedColumnsAndRetainsMissingDefaults()
    {
        using DataTable table = CreateTable();
        table.Columns.Add("name", typeof(string));
        table.Columns.Add("ReadOnly", typeof(string));
        table.Columns.Add("Unknown", typeof(string));
        table.Rows.Add("Ada", 7, 8, "wrong case", "overwrite", "extra");
        using DbDataReader reader = table.CreateDataReader();
        Row row = Assert.Single(
            RowMapper<Row>.Create(reader, ignoreUnmatchedColumns: true).ReadAll(reader));
        Assert.Equal("Ada", row.Name);
        Assert.Equal(7, row.Count);
        Assert.Equal(8, row.Optional);
        Assert.Equal(42, row.Missing);
        Assert.Equal("unchanged", row.ReadOnly);
    }

    public sealed class Row
    {
        public string? Name { get; set; }
        public int Count;
        public int? Optional { get; set; }
        public int Missing { get; set; } = 42;
        public string ReadOnly => "unchanged";
    }

    public sealed class WritableRow
    {
        public int Value { get; private set; }
        public int WriteOnly { set => Value = value; }
        public int InitOnly { get; init; } = 2;
        public int PrivateSetter { get; private set; } = 3;
        public readonly int ReadOnlyField = 4;
    }
}
