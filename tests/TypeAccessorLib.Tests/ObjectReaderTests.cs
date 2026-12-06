using System.Data;

namespace TypeAccessorLib.Tests;

public class ObjectReaderTests
{
    [Fact]
    public void ReadsSelectedColumnsAndDbNull()
    {
        Row[] rows = [new() { Name = "Ada", Count = 2 }, new() { Name = null, Count = null }];
        using ObjectDataReader<Row> reader = ObjectReader.Create(rows, nameof(Row.Name), nameof(Row.Count));

        Assert.Equal(2, reader.FieldCount);
        Assert.True(reader.HasRows);
        Assert.Throws<InvalidOperationException>(() => reader.GetValue(0));
        Assert.True(reader.Read());
        Assert.Equal("Ada", reader.GetString(0));
        Assert.Equal(2, reader.GetInt32(1));
        Assert.Equal(typeof(int), reader.GetFieldType(1));
        Assert.Equal(1, reader.GetOrdinal(nameof(Row.Count)));
        Assert.True(reader.Read());
        Assert.Equal(DBNull.Value, reader[0]);
        Assert.True(reader.IsDBNull(1));
        Assert.False(reader.Read());
        Assert.True(reader.HasRows);
        Assert.Throws<InvalidOperationException>(() => reader.GetValue(0));
        Assert.False(reader.NextResult());
    }

    [Fact]
    public void DefaultSchemaExcludesUnreadableMembersAndDataTableLoadsRows()
    {
        Row[] rows = [new() { Name = "Ada", Count = 7 }];
        using ObjectDataReader<Row> reader = ObjectReader.Create(rows);
        Assert.DoesNotContain(reader.GetSchemaTable().Rows.Cast<DataRow>(), row => (string)row["ColumnName"] == "WriteOnly");
        var table = new DataTable();
        table.Load(reader);

        Assert.Equal("Ada", table.Rows[0][nameof(Row.Name)]);
        Assert.Equal(7, table.Rows[0][nameof(Row.Count)]);
    }

    [Fact]
    public void EmptyAndDisposedReadersHaveExplicitState()
    {
        using ObjectDataReader<Row> empty = ObjectReader.Create(Array.Empty<Row>(), nameof(Row.Name));
        Assert.False(empty.HasRows);
        Assert.False(empty.Read());
        empty.Close();
        Assert.True(empty.IsClosed);
        Assert.Throws<InvalidOperationException>(() => empty.Read());
        Assert.Throws<InvalidOperationException>(() => empty.HasRows);
    }

    [Fact]
    public void RejectsUnknownUnreadableAndDuplicateColumns()
    {
        Row[] rows = [];
        Assert.Throws<KeyNotFoundException>(() => ObjectReader.Create(rows, "name"));
        Assert.Throws<ArgumentException>(() => ObjectReader.Create(rows, nameof(Row.WriteOnly)));
        Assert.Throws<ArgumentException>(() => ObjectReader.Create(rows, nameof(Row.Name), nameof(Row.Name)));
        Assert.Throws<ArgumentNullException>(() => ObjectReader.Create(rows, (string[])null!));
    }

    [Fact]
    public void CopiesBinaryAndTextRanges()
    {
        Row[] rows = [new() { Name = "Ada", Data = [1, 2, 3] }];
        using ObjectDataReader<Row> reader = ObjectReader.Create(rows, nameof(Row.Name), nameof(Row.Data));
        Assert.True(reader.Read());
        var chars = new char[2];
        var bytes = new byte[2];
        Assert.Equal(3, reader.GetChars(0, 0, null, 0, 0));
        Assert.Equal(2, reader.GetChars(0, 1, chars, 0, 2));
        Assert.Equal("da", new string(chars));
        Assert.Equal(2, reader.GetBytes(1, 1, bytes, 0, 2));
        Assert.Equal(new byte[] { 2, 3 }, bytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.GetBytes(1, -1, bytes, 0, 1));
    }

    [Fact]
    public void ClosingDisposesTheEnumeratorOnce()
    {
        bool disposed = false;
        IEnumerable<Row> Source()
        {
            try
            {
                yield return new Row();
            }
            finally
            {
                disposed = true;
            }
        }

        var reader = ObjectReader.Create(Source());
        Assert.True(reader.Read());
        reader.Close();
        reader.Dispose();
        Assert.True(disposed);
    }

    public sealed class Row
    {
        public string? Name { get; set; }
        public int? Count { get; set; }
        public byte[] Data { get; set; } = [];
        public int WriteOnly { set => Count = value; }
    }
}
