using System.Diagnostics.CodeAnalysis;

namespace TypeAccessorLib;

/// <summary>Creates forward-only data readers over object sequences.</summary>
public static class ObjectReader
{
    /// <summary>Creates a reader over the public readable members of a reference type.</summary>
    /// <typeparam name="T">The type of objects in the sequence.</typeparam>
    /// <param name="source">The sequence to enumerate; the reader owns its enumerator, not the sequence.</param>
    /// <param name="memberNames">The ordered, case-sensitive columns; omit to include all readable members.</param>
    /// <returns>A reader that disposes its enumerator when closed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="memberNames"/> is null.</exception>
    /// <exception cref="ArgumentException">A column is repeated or cannot be read.</exception>
    /// <exception cref="KeyNotFoundException">A selected member does not exist.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    public static ObjectDataReader<T> Create<T>(IEnumerable<T> source, params string[] memberNames)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(memberNames);

        MemberAccessor<T>[] members = GetMembers<T>(memberNames);
        var reader = new ObjectDataReader<T>(source, members);
        return reader;
    }

    /// <summary>Creates a reader over an asynchronous sequence and prefetches its first row.</summary>
    /// <typeparam name="T">The type of objects in the sequence.</typeparam>
    /// <param name="source">The sequence; the reader owns its asynchronous enumerator.</param>
    /// <param name="cancellationToken">A lifetime cancellation token for enumeration.</param>
    /// <param name="memberNames">The ordered columns; omit to include all readable members.</param>
    /// <returns>A reader that must be asynchronously disposed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="memberNames"/> is null.</exception>
    /// <exception cref="ArgumentException">A column is repeated or cannot be read.</exception>
    /// <exception cref="KeyNotFoundException">A selected member does not exist.</exception>
    /// <exception cref="OperationCanceledException">Enumeration was cancelled.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    public static async ValueTask<AsyncObjectDataReader<T>> CreateAsync<T>(
        IAsyncEnumerable<T> source,
        CancellationToken cancellationToken = default,
        params string[] memberNames)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(memberNames);
        cancellationToken.ThrowIfCancellationRequested();
        MemberAccessor<T>[] members = GetMembers<T>(memberNames);
        AsyncObjectDataReader<T> reader = await AsyncObjectDataReader<T>.CreateAsync(
            source,
            members,
            cancellationToken).ConfigureAwait(false);
        return reader;
    }

    /// <summary>Resolves and validates the requested reader columns.</summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="memberNames">The selected column names.</param>
    /// <returns>The ordered column accessors.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    private static MemberAccessor<T>[] GetMembers<T>(string[] memberNames)
        where T : class
    {
        TypeAccessor<T> accessor = TypeAccessor.Create<T>();
        MemberAccessor<T>[] members;

        // An omitted selection exposes only readable members, preserving discovery order.
        if (memberNames.Length == 0)
        {
            members = accessor.Members.Where(member => member.CanRead).ToArray();
        }
        else
        {
            var selected = new List<MemberAccessor<T>>(memberNames.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in memberNames)
            {
                ArgumentNullException.ThrowIfNull(name);
                MemberAccessor<T> member = accessor.GetMember(name);

                // Duplicate or unreadable columns cannot provide an unambiguous readable schema.
                if (!member.CanRead || !seen.Add(name))
                {
                    throw new ArgumentException($"Column '{name}' is not readable or is repeated.", nameof(memberNames));
                }

                selected.Add(member);
            }

            members = selected.ToArray();
        }

        return members;
    }
}
