using System.Diagnostics.CodeAnalysis;

namespace TypeAccessorLib;

/// <summary>Provides reusable access to a resolved chain of public members.</summary>
public sealed class MemberPath
{
    private readonly RuntimeMemberAccessor[] _members;

    /// <summary>Stores an already validated member chain.</summary>
    /// <param name="path">The original path.</param>
    /// <param name="members">The resolved members.</param>
    private MemberPath(string path, RuntimeMemberAccessor[] members)
    {
        Path = path;
        _members = members;
    }

    /// <summary>Gets the original case-sensitive path.</summary>
    public string Path { get; }

    /// <summary>Gets the declared type of the final member.</summary>
    public Type ValueType => _members[^1].ValueType;

    /// <summary>Gets whether the final member can be read.</summary>
    public bool CanRead => _members[^1].CanRead;

    /// <summary>Gets whether the final member can be written.</summary>
    public bool CanWrite => _members[^1].CanWrite;

    /// <summary>Resolves and validates a bounded path.</summary>
    /// <param name="root">The root type accessor.</param>
    /// <param name="path">The dot-separated path.</param>
    /// <returns>The resolved path.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees and construct generic types.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    internal static MemberPath Create(RuntimeTypeAccessor root, string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        // Bound path parsing and subsequent traversal for caller-supplied paths.
        if (path.Length == 0 || path.Length > 4096)
        {
            throw new ArgumentException("A path must contain between 1 and 4096 characters.", nameof(path));
        }

        string[] names = path.Split('.');

        // Empty segments have no meaningful interpretation, and depth is deliberately limited.
        if (names.Length > 64 || names.Any(string.IsNullOrEmpty))
        {
            throw new ArgumentException("A path must contain 1 to 64 non-empty segments.", nameof(path));
        }

        var members = new RuntimeMemberAccessor[names.Length];
        RuntimeTypeAccessor current = root;
        for (int index = 0; index < names.Length; index++)
        {
            RuntimeMemberAccessor member = current.GetMember(names[index]);
            members[index] = member;

            // Only intermediate members require traversal; the final member may be write-only.
            if (index < names.Length - 1)
            {
                // Reading an intermediate is necessary to reach the next object.
                if (!member.CanRead)
                {
                    throw new InvalidOperationException($"Intermediate member '{member.Name}' is not publicly readable.");
                }

                // Traversing structs would mutate a boxed copy instead of the original object.
                if (member.ValueType.IsValueType)
                {
                    throw new ArgumentException($"Intermediate member '{member.Name}' must be a reference type.", nameof(path));
                }

                current = TypeAccessor.Create(member.ValueType);
            }
        }

        var result = new MemberPath(path, members);
        return result;
    }

    /// <summary>Reads the final member by traversing the path.</summary>
    /// <param name="instance">An instance of the root type.</param>
    /// <returns>The final value, boxed when necessary.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
    /// <exception cref="InvalidCastException">The root instance has an incompatible type.</exception>
    /// <exception cref="InvalidOperationException">An intermediate value is null or the final member is not readable.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public object? Get(object instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        // Reject inaccessible leaves before evaluating any intermediate getters.
        if (!CanRead)
        {
            throw new InvalidOperationException($"Final member '{_members[^1].Name}' is not publicly readable.");
        }

        object parent = Traverse(instance);
        object? value = _members[^1].Get(parent);
        return value;
    }

    /// <summary>Reads a path whose final member has the exact specified type.</summary>
    /// <typeparam name="TValue">The final member's declared type.</typeparam>
    /// <param name="instance">An instance of the root type.</param>
    /// <returns>The final value.</returns>
    /// <exception cref="ArgumentException">The requested type is not the final member's declared type.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
    /// <exception cref="InvalidCastException">The root instance has an incompatible type.</exception>
    /// <exception cref="InvalidOperationException">An intermediate value is null or the final member is not readable.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public TValue Get<TValue>(object instance)
    {
        // Preserve the generic accessor's exact-type contract.
        if (ValueType != typeof(TValue))
        {
            throw new ArgumentException($"Path '{Path}' has type '{ValueType}', not '{typeof(TValue)}'.");
        }

        object? value = Get(instance);
        return (TValue)value!;
    }

    /// <summary>Writes the final member without value conversion.</summary>
    /// <param name="instance">An instance of the root type.</param>
    /// <param name="value">The value to assign.</param>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
    /// <exception cref="InvalidCastException">The root instance or value has an incompatible type.</exception>
    /// <exception cref="NullReferenceException">Null was assigned to a non-nullable value type.</exception>
    /// <exception cref="InvalidOperationException">An intermediate value is null or the final member is not writable.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public void Set(object instance, object? value)
    {
        ArgumentNullException.ThrowIfNull(instance);

        // Reject inaccessible leaves before evaluating any intermediate getters.
        if (!CanWrite)
        {
            throw new InvalidOperationException($"Final member '{_members[^1].Name}' is not publicly writable.");
        }

        object parent = Traverse(instance);
        _members[^1].Set(parent, value);
    }

    /// <summary>Evaluates each intermediate getter exactly once.</summary>
    /// <param name="instance">The root instance.</param>
    /// <returns>The object containing the final member.</returns>
    /// <exception cref="InvalidOperationException">An intermediate value is null.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    private object Traverse(object instance)
    {
        object current = instance;
        for (int index = 0; index < _members.Length - 1; index++)
        {
            object? next = _members[index].Get(current);

            // Do not construct missing objects or hide a missing path.
            if (next is null)
            {
                throw new InvalidOperationException($"Intermediate member '{_members[index].Name}' in path '{Path}' is null.");
            }

            current = next;
        }

        return current;
    }
}
