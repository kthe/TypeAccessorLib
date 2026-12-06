using System.Diagnostics.CodeAnalysis;

namespace TypeAccessorLib;

/// <summary>Describes a member of a runtime-discovered type.</summary>
public abstract class RuntimeMemberAccessor
{
    /// <summary>Initializes runtime member metadata.</summary>
    /// <param name="name">The member name.</param>
    /// <param name="valueType">The declared member type.</param>
    /// <param name="canRead">Whether the member is publicly readable.</param>
    /// <param name="canWrite">Whether the member is publicly writable after construction.</param>
    private protected RuntimeMemberAccessor(string name, Type valueType, bool canRead, bool canWrite)
    {
        Name = name;
        ValueType = valueType;
        CanRead = canRead;
        CanWrite = canWrite;
    }

    /// <summary>Gets the exact member name.</summary>
    public string Name { get; }

    /// <summary>Gets the declared member type.</summary>
    public Type ValueType { get; }

    /// <summary>Gets whether the member is publicly readable.</summary>
    public bool CanRead { get; }

    /// <summary>Gets whether the member is publicly writable after construction.</summary>
    public bool CanWrite { get; }

    /// <summary>Reads the member, boxing value types.</summary>
    /// <param name="instance">An instance of the inspected type.</param>
    /// <returns>The member value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
    /// <exception cref="InvalidCastException">The instance is incompatible with the inspected type.</exception>
    /// <exception cref="InvalidOperationException">The member is not readable.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public abstract object? Get(object instance);

    /// <summary>Writes the member without value conversion.</summary>
    /// <param name="instance">An instance of the inspected type.</param>
    /// <param name="value">The value to assign.</param>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
    /// <exception cref="InvalidCastException">The instance or value is incompatible.</exception>
    /// <exception cref="NullReferenceException">Null was assigned to a non-nullable value type.</exception>
    /// <exception cref="InvalidOperationException">The member is not writable.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public abstract void Set(object instance, object? value);
}

/// <summary>Adapts the generic member accessor to object instances.</summary>
/// <typeparam name="T">The inspected reference type.</typeparam>
internal sealed class RuntimeMemberAccessor<T> : RuntimeMemberAccessor
    where T : class
{
    private readonly MemberAccessor<T> _member;

    /// <summary>Creates a runtime adapter.</summary>
    /// <param name="member">The generic member accessor.</param>
    internal RuntimeMemberAccessor(MemberAccessor<T> member)
        : base(member.Name, member.ValueType, member.CanRead, member.CanWrite)
    {
        _member = member;
    }

    /// <inheritdoc />
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public override object? Get(object instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        object? value = _member.Get((T)instance);
        return value;
    }

    /// <inheritdoc />
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public override void Set(object instance, object? value)
    {
        ArgumentNullException.ThrowIfNull(instance);
        _member.Set((T)instance, value);
    }
}
