using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace TypeAccessorLib.Data;

/// <summary>Maps a fixed reader schema to public writable members of new objects.</summary>
/// <typeparam name="T">A reference type with a public parameterless constructor.</typeparam>
/// <remarks>The mapper is immutable and reusable. Readers and destination objects must not be used concurrently.</remarks>
public sealed class RowMapper<T>
    where T : class, new()
{
    private readonly string[] _names;
    private readonly Type[] _types;
    private readonly Binding[] _bindings;

    /// <summary>Stores an owned schema snapshot and its validated member bindings.</summary>
    /// <param name="names">The column names in ordinal order.</param>
    /// <param name="types">The provider-reported column types in ordinal order.</param>
    /// <param name="bindings">The mapped columns and precomputed assignment metadata.</param>
    private RowMapper(
        string[] names,
        Type[] types,
        Binding[] bindings)
    {
        _names = names;
        _types = types;
        _bindings = bindings;
    }

    /// <summary>Captures the current result-set schema without advancing or owning the reader.</summary>
    /// <param name="reader">The reader whose schema will be mapped.</param>
    /// <returns>A mapper reusable with readers having the same column names, types and order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A column has no writable destination, or column or member names are duplicated.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    public static RowMapper<T> Create(DbDataReader reader)
    {
        RowMapper<T> mapper = Create(reader, ignoreUnmatchedColumns: false);
        return mapper;
    }

    /// <summary>Captures a schema with an explicit policy for columns without writable destinations.</summary>
    /// <param name="reader">The borrowed reader whose schema will be mapped.</param>
    /// <param name="ignoreUnmatchedColumns">Whether to discard columns without an exact public writable destination, including non-writable members.</param>
    /// <returns>A reusable mapper; absent destination columns retain constructor defaults.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A column has no writable destination in strict mode, or column or member names are duplicated.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    public static RowMapper<T> Create(
        DbDataReader reader,
        bool ignoreUnmatchedColumns)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TypeAccessor<T> accessor = TypeAccessor.Create<T>();
        var members = accessor.Members.ToDictionary(member => member.Name, StringComparer.Ordinal);
        var names = new string[reader.FieldCount];
        var types = new Type[names.Length];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var bindings = new List<Binding>();

        for (int ordinal = 0; ordinal < names.Length; ordinal++)
        {
            string name = reader.GetName(ordinal);
            // Ambiguous schemas are rejected even when a column is not mapped.
            if (!seen.Add(name))
            {
                throw new InvalidOperationException($"Duplicate column '{name}' at ordinal {ordinal}.");
            }

            names[ordinal] = name;
            types[ordinal] = reader.GetFieldType(ordinal);

            bool hasMember = members.TryGetValue(name, out MemberAccessor<T>? member);
            // Strict mapping must not silently discard unmatched or construction-only data.
            if (member is null || !member.CanWrite)
            {
                // Projection callers may explicitly allow data with no writable destination.
                if (ignoreUnmatchedColumns)
                {
                    continue;
                }

                string reason = hasMember
                    ? "the matching member is not publicly writable"
                    : "no exact case-sensitive public member exists";
                throw new InvalidOperationException(
                    $"Column '{name}' at ordinal {ordinal} cannot map to '{typeof(T)}': {reason}. " +
                    "Alias or remove the column, provide a public writable member, or explicitly set ignoreUnmatchedColumns: true.");
            }

            Type memberType = member.ValueType;
            Type? underlying = Nullable.GetUnderlyingType(memberType);
            Type assignmentType = underlying ?? memberType;
            bool acceptsNull = !memberType.IsValueType || underlying is not null;
            bindings.Add(new Binding(ordinal, member, memberType, assignmentType, acceptsNull));
        }

        var mapper = new RowMapper<T>(names, types, bindings.ToArray());
        return mapper;
    }

    /// <summary>Maps the current row after checking that the reader schema matches.</summary>
    /// <param name="reader">A reader already positioned on a row; it remains open.</param>
    /// <returns>A new mapped object.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The schema differs or a null value targets a non-nullable value type.</exception>
    /// <exception cref="InvalidCastException">A value is not assignable to its member.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public T MapCurrent(DbDataReader reader)
    {
        ValidateSchema(reader);
        T result = MapRow(reader);
        return result;
    }

    /// <summary>Reads and maps remaining rows lazily without closing the reader.</summary>
    /// <param name="reader">A reader at the start of, or within, the matching result set.</param>
    /// <returns>An enumerable that advances the supplied reader during enumeration.</returns>
    /// <remarks>Enumeration stops at the current result set and does not dispose the reader.</remarks>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public IEnumerable<T> ReadAll(DbDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return ReadRows(reader);
    }

    /// <summary>Reads and maps remaining rows asynchronously without closing the reader.</summary>
    /// <param name="reader">A reader at the start of, or within, the matching result set.</param>
    /// <param name="cancellationToken">The cancellation token passed to every asynchronous read.</param>
    /// <returns>An asynchronous enumerable that advances the supplied reader during enumeration.</returns>
    /// <remarks>Cancellation and I/O failures propagate; the reader remains the caller's responsibility.</remarks>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public IAsyncEnumerable<T> ReadAllAsync(DbDataReader reader, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return ReadRowsAsync(reader, cancellationToken);
    }

    /// <summary>Checks all schema columns so ordinals cannot silently address a different result set.</summary>
    /// <param name="reader">The reader to validate.</param>
    private void ValidateSchema(DbDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        // A changed schema invalidates every cached ordinal.
        if (reader.FieldCount != _names.Length)
        {
            throw new InvalidOperationException("The reader schema does not match the mapper.");
        }

        for (int ordinal = 0; ordinal < _names.Length; ordinal++)
        {
            // Compare both identity and provider-reported type, including ignored columns.
            if (!StringComparer.Ordinal.Equals(reader.GetName(ordinal), _names[ordinal]) ||
                reader.GetFieldType(ordinal) != _types[ordinal])
            {
                throw new InvalidOperationException($"The reader schema differs at ordinal {ordinal}.");
            }
        }
    }

    /// <summary>Maps a row after the caller has validated its schema.</summary>
    /// <param name="reader">The reader positioned on a row.</param>
    /// <returns>The new instance.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    private T MapRow(DbDataReader reader)
    {
        var instance = new T();
        foreach (Binding binding in _bindings)
        {
            object? value = reader.GetValue(binding.Ordinal);

            // DBNull and provider nulls have identical assignment semantics.
            if (value is null || value == DBNull.Value)
            {
                // Null cannot be represented by a non-nullable value type.
                if (!binding.AcceptsNull)
                {
                    throw new InvalidOperationException($"Column '{binding.Member.Name}' is null but '{binding.MemberType}' does not accept null.");
                }

                value = null;
            }
            else if (!binding.AssignmentType.IsInstanceOfType(value))
            {
                // Never convert numerics, strings, enums, or other provider values implicitly.
                throw new InvalidCastException($"Column '{binding.Member.Name}' contains '{value.GetType()}', not assignable to '{binding.MemberType}'.");
            }

            binding.Member.Set(instance, value);
        }

        return instance;
    }

    /// <summary>Enumerates the current result set after schema validation.</summary>
    /// <param name="reader">The borrowed reader.</param>
    /// <returns>Mapped rows.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    private IEnumerable<T> ReadRows(DbDataReader reader)
    {
        ValidateSchema(reader);
        while (reader.Read())
        {
            yield return MapRow(reader);
        }
    }

    /// <summary>Asynchronously enumerates the current result set after schema validation.</summary>
    /// <param name="reader">The borrowed reader.</param>
    /// <param name="cancellationToken">The cancellation token for each read.</param>
    /// <returns>Mapped rows.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    private async IAsyncEnumerable<T> ReadRowsAsync(
        DbDataReader reader,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ValidateSchema(reader);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // Stop at the end of this result set, without moving to the next one.
            if (!hasRow)
            {
                yield break;
            }

            yield return MapRow(reader);
        }
    }

    /// <summary>Pairs a column ordinal with its reusable member accessor.</summary>
    /// <param name="Ordinal">The column ordinal.</param>
    /// <param name="Member">The destination member.</param>
    /// <param name="MemberType">The declared destination type for diagnostics.</param>
    /// <param name="AssignmentType">The type accepted for non-null values.</param>
    /// <param name="AcceptsNull">Whether null is assignable to the destination.</param>
    private sealed record Binding(
        int Ordinal,
        MemberAccessor<T> Member,
        Type MemberType,
        Type AssignmentType,
        bool AcceptsNull);
}
