using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace TypeAccessorLib;

/// <summary>A forward-only data reader over a sequence of reference objects.</summary>
/// <typeparam name="T">The row type.</typeparam>
public class ObjectDataReader<T> : DbDataReader
    where T : class
{
    private readonly IEnumerable<T> _source;
    private readonly MemberAccessor<T>[] _members;
    private IEnumerator<T>? _enumerator;
    private T? _current;
    private bool _prefetched;
    private bool _hasRows;
    private bool _finished;
    private bool _closed;

    /// <summary>Initializes a reader without starting enumeration.</summary>
    /// <param name="source">The source sequence.</param>
    /// <param name="members">The ordered readable columns.</param>
    internal ObjectDataReader(IEnumerable<T> source, MemberAccessor<T>[] members)
    {
        _source = source;
        _members = members;
    }

    /// <inheritdoc />
    public override int FieldCount => _members.Length;

    /// <inheritdoc />
    public override int Depth => 0;

    /// <inheritdoc />
    public override bool IsClosed => _closed;

    /// <inheritdoc />
    public override int RecordsAffected => -1;

    /// <inheritdoc />
    public override bool HasRows
    {
        get
        {
            EnsureOpen();

            // Prefetch only once so an initial HasRows does not consume the first row.
            if (!_hasRows && !_finished && !_prefetched)
            {
                _prefetched = Advance();
            }

            return _hasRows;
        }
    }

    /// <inheritdoc />
    public override object this[int ordinal] => GetValue(ordinal);

    /// <inheritdoc />
    public override object this[string name] => GetValue(GetOrdinal(name));

    /// <inheritdoc />
    public override bool Read()
    {
        EnsureOpen();

        // A row prefetched by HasRows must be returned without moving the enumerator again.
        if (_prefetched)
        {
            _prefetched = false;
            return true;
        }

        bool result = Advance();
        return result;
    }

    /// <inheritdoc />
    public override bool NextResult()
    {
        EnsureOpen();
        return false;
    }

    /// <inheritdoc />
    public override string GetName(int ordinal)
    {
        MemberAccessor<T> member = GetColumn(ordinal);
        return member.Name;
    }

    /// <inheritdoc />
    public override int GetOrdinal(string name)
    {
        EnsureOpen();
        ArgumentNullException.ThrowIfNull(name);
        for (int index = 0; index < _members.Length; index++)
        {
            // Column names use the same ordinal, case-sensitive contract as accessors.
            if (string.Equals(name, _members[index].Name, StringComparison.Ordinal))
            {
                return index;
            }
        }

        throw new IndexOutOfRangeException($"Column '{name}' was not found.");
    }

    /// <inheritdoc />
    public override Type GetFieldType(int ordinal)
    {
        Type declared = GetColumn(ordinal).ValueType;
        Type type = Nullable.GetUnderlyingType(declared) ?? declared;
        return type;
    }

    /// <inheritdoc />
    public override string GetDataTypeName(int ordinal)
    {
        string name = GetFieldType(ordinal).Name;
        return name;
    }

    /// <inheritdoc />
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public override object GetValue(int ordinal)
    {
        MemberAccessor<T> member = GetColumn(ordinal);
        T row = CurrentRow();
        object value = member.Get(row) ?? DBNull.Value;
        return value;
    }

    /// <inheritdoc />
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public override int GetValues(object[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        int count = Math.Min(values.Length, FieldCount);

        // Validate row state even when the destination or schema is empty.
        CurrentRow();
        for (int index = 0; index < count; index++)
        {
            values[index] = GetValue(index);
        }

        return count;
    }

    /// <inheritdoc />
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public override bool IsDBNull(int ordinal)
    {
        bool isNull = GetValue(ordinal) == DBNull.Value;
        return isNull;
    }

    /// <inheritdoc />
    public override bool GetBoolean(int ordinal) => GetFieldValue<bool>(ordinal);
    /// <inheritdoc />
    public override byte GetByte(int ordinal) => GetFieldValue<byte>(ordinal);
    /// <inheritdoc />
    public override char GetChar(int ordinal) => GetFieldValue<char>(ordinal);
    /// <inheritdoc />
    public override DateTime GetDateTime(int ordinal) => GetFieldValue<DateTime>(ordinal);
    /// <inheritdoc />
    public override decimal GetDecimal(int ordinal) => GetFieldValue<decimal>(ordinal);
    /// <inheritdoc />
    public override double GetDouble(int ordinal) => GetFieldValue<double>(ordinal);
    /// <inheritdoc />
    public override float GetFloat(int ordinal) => GetFieldValue<float>(ordinal);
    /// <inheritdoc />
    public override Guid GetGuid(int ordinal) => GetFieldValue<Guid>(ordinal);
    /// <inheritdoc />
    public override short GetInt16(int ordinal) => GetFieldValue<short>(ordinal);
    /// <inheritdoc />
    public override int GetInt32(int ordinal) => GetFieldValue<int>(ordinal);
    /// <inheritdoc />
    public override long GetInt64(int ordinal) => GetFieldValue<long>(ordinal);
    /// <inheritdoc />
    public override string GetString(int ordinal) => GetFieldValue<string>(ordinal);

    /// <inheritdoc />
    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
    {
        byte[] source = GetFieldValue<byte[]>(ordinal);
        long count = Copy(source, dataOffset, buffer, bufferOffset, length);
        return count;
    }

    /// <inheritdoc />
    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
    {
        string source = GetString(ordinal);
        // Avoid allocating an intermediate char array when copying text.
        ValidateCopy(dataOffset, buffer, bufferOffset, length);
        if (buffer is null)
        {
            return source.Length;
        }

        int count = (int)Math.Min(length, Math.Max(0, source.Length - dataOffset));
        source.CopyTo((int)Math.Min(dataOffset, source.Length), buffer, bufferOffset, count);
        return count;
    }

    /// <inheritdoc />
    public override DataTable GetSchemaTable()
    {
        EnsureOpen();
        var schema = new DataTable("SchemaTable");
        schema.Columns.Add(SchemaTableColumn.ColumnName, typeof(string));
        schema.Columns.Add(SchemaTableColumn.ColumnOrdinal, typeof(int));
        schema.Columns.Add(SchemaTableColumn.ColumnSize, typeof(int));
        schema.Columns.Add(SchemaTableColumn.NumericPrecision, typeof(short));
        schema.Columns.Add(SchemaTableColumn.NumericScale, typeof(short));
        schema.Columns.Add(SchemaTableColumn.DataType, typeof(Type));
        schema.Columns.Add(SchemaTableColumn.ProviderType, typeof(int));
        schema.Columns.Add(SchemaTableColumn.IsLong, typeof(bool));
        schema.Columns.Add(SchemaTableColumn.AllowDBNull, typeof(bool));
        schema.Columns.Add(SchemaTableOptionalColumn.IsReadOnly, typeof(bool));
        schema.Columns.Add(SchemaTableOptionalColumn.IsRowVersion, typeof(bool));
        schema.Columns.Add(SchemaTableColumn.IsUnique, typeof(bool));
        schema.Columns.Add(SchemaTableColumn.IsKey, typeof(bool));
        schema.Columns.Add(SchemaTableOptionalColumn.IsAutoIncrement, typeof(bool));
        schema.Columns.Add(SchemaTableOptionalColumn.BaseCatalogName, typeof(string));
        schema.Columns.Add(SchemaTableColumn.BaseSchemaName, typeof(string));
        schema.Columns.Add(SchemaTableColumn.BaseTableName, typeof(string));
        schema.Columns.Add(SchemaTableColumn.BaseColumnName, typeof(string));

        for (int index = 0; index < _members.Length; index++)
        {
            Type type = _members[index].ValueType;
            bool nullable = !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;
            DataRow row = schema.NewRow();
            row[SchemaTableColumn.ColumnName] = _members[index].Name;
            row[SchemaTableColumn.ColumnOrdinal] = index;
            row[SchemaTableColumn.ColumnSize] = -1;
            row[SchemaTableColumn.DataType] = GetFieldType(index);
            row[SchemaTableColumn.AllowDBNull] = nullable;
            row[SchemaTableColumn.IsLong] = false;
            row[SchemaTableOptionalColumn.IsReadOnly] = false;
            row[SchemaTableOptionalColumn.IsRowVersion] = false;
            row[SchemaTableColumn.IsUnique] = false;
            row[SchemaTableColumn.IsKey] = false;
            row[SchemaTableOptionalColumn.IsAutoIncrement] = false;
            row[SchemaTableColumn.BaseColumnName] = _members[index].Name;
            schema.Rows.Add(row);
        }

        return schema;
    }

    /// <inheritdoc />
    public override IEnumerator GetEnumerator()
    {
        EnsureOpen();
        var enumerator = new DbEnumerator(this, closeReader: false);
        return enumerator;
    }

    /// <inheritdoc />
    public override void Close()
    {
        // Closing repeatedly must not dispose the source enumerator more than once.
        if (_closed)
        {
            return;
        }

        _closed = true;
        _current = null;
        _enumerator?.Dispose();
    }

    /// <summary>Moves the source enumerator, recording row availability.</summary>
    /// <returns>Whether a row is available.</returns>
    /// <exception cref="InvalidOperationException">The sequence yielded a null row.</exception>
    private bool Advance()
    {
        // Once exhausted, no further calls should reach the source.
        if (_finished)
        {
            return false;
        }

        _enumerator ??= _source.GetEnumerator();
        _current = null;
        bool moved = _enumerator.MoveNext();

        // A null row cannot supply the advertised object schema.
        if (moved)
        {
            _current = _enumerator.Current ?? throw new InvalidOperationException("The source yielded a null row.");
            _hasRows = true;
        }
        else
        {
            _finished = true;
        }

        return moved;
    }

    /// <summary>Validates an ordinal and returns its metadata.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The column accessor.</returns>
    /// <exception cref="IndexOutOfRangeException">The ordinal is outside the schema.</exception>
    private MemberAccessor<T> GetColumn(int ordinal)
    {
        EnsureOpen();
        // Use the reader-standard exception for an invalid column ordinal.
        if ((uint)ordinal >= (uint)_members.Length)
        {
            throw new IndexOutOfRangeException($"Column ordinal '{ordinal}' is outside the schema.");
        }

        return _members[ordinal];
    }

    /// <summary>Returns the active row.</summary>
    /// <returns>The current row.</returns>
    /// <exception cref="InvalidOperationException">The reader is not positioned on a row.</exception>
    private T CurrentRow()
    {
        EnsureOpen();
        // A row prefetched by HasRows is not publicly available until Read succeeds.
        if (_current is null || _prefetched)
        {
            throw new InvalidOperationException("The reader is not positioned on a row.");
        }

        return _current;
    }

    /// <summary>Sets the current row for an asynchronous reader.</summary>
    /// <param name="row">The active row, or null when no row is active.</param>
    private protected void SetCurrentRow(T? row)
    {
        _current = row;
    }

    /// <summary>Rejects operations on a closed reader.</summary>
    /// <exception cref="InvalidOperationException">The reader is closed.</exception>
    private void EnsureOpen()
    {
        // Closed readers cannot inspect or advance their underlying sequence.
        if (_closed)
        {
            throw new InvalidOperationException("The reader is closed.");
        }
    }

    /// <summary>Copies a range of a binary field.</summary>
    /// <param name="source">The source bytes.</param>
    /// <param name="offset">The source offset.</param>
    /// <param name="buffer">The destination, or null to query length.</param>
    /// <param name="bufferOffset">The destination offset.</param>
    /// <param name="length">The maximum count to copy.</param>
    /// <returns>The length or count copied.</returns>
    private static long Copy(byte[] source, long offset, byte[]? buffer, int bufferOffset, int length)
    {
        ValidateCopy(offset, buffer, bufferOffset, length);
        // A null destination requests the full field length.
        if (buffer is null)
        {
            return source.Length;
        }

        int count = (int)Math.Min(length, Math.Max(0, source.Length - offset));
        Array.Copy(source, (int)Math.Min(offset, source.Length), buffer, bufferOffset, count);
        return count;
    }

    /// <summary>Validates range arguments for chunked field access.</summary>
    /// <typeparam name="TElement">The destination element type.</typeparam>
    /// <param name="offset">The source offset.</param>
    /// <param name="buffer">The optional destination.</param>
    /// <param name="bufferOffset">The destination offset.</param>
    /// <param name="length">The requested count.</param>
    /// <exception cref="ArgumentOutOfRangeException">An offset or length is negative or outside the destination.</exception>
    private static void ValidateCopy<TElement>(long offset, TElement[]? buffer, int bufferOffset, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(bufferOffset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        // A null destination only queries the source length.
        if (buffer is not null && (bufferOffset > buffer.Length || length > buffer.Length - bufferOffset))
        {
            throw new ArgumentOutOfRangeException(nameof(length), "The requested destination range is outside the buffer.");
        }
    }
}
