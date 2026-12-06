using System.Collections.ObjectModel;

namespace TypeAccessorLib;

/// <summary>Provides reflection-free access to members supplied by generated code.</summary>
/// <typeparam name="T">The inspected reference type.</typeparam>
public sealed class GeneratedTypeAccessor<T>
    where T : class
{
    private readonly Dictionary<string, GeneratedMemberAccessor<T>> _members;

    /// <summary>Creates a contract from generated member accessors.</summary>
    /// <param name="members">The members to include.</param>
    /// <exception cref="ArgumentNullException"><paramref name="members"/> or a member is null.</exception>
    /// <exception cref="ArgumentException">A member name is duplicated.</exception>
    public GeneratedTypeAccessor(params GeneratedMemberAccessor<T>[] members)
    {
        ArgumentNullException.ThrowIfNull(members);
        _members = new Dictionary<string, GeneratedMemberAccessor<T>>(StringComparer.Ordinal);
        foreach (GeneratedMemberAccessor<T> member in members)
        {
            ArgumentNullException.ThrowIfNull(member);
            _members.Add(member.Name, member);
        }

        Members = Array.AsReadOnly(_members.Values.ToArray());
    }

    /// <summary>Gets the generated member metadata.</summary>
    public ReadOnlyCollection<GeneratedMemberAccessor<T>> Members { get; }

    /// <summary>Finds a generated member by its exact name.</summary>
    /// <param name="name">The case-sensitive member name.</param>
    /// <returns>The generated member accessor.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">No generated member has that name.</exception>
    public GeneratedMemberAccessor<T> GetMember(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        // Generated contracts never fall back to runtime reflection.
        if (!_members.TryGetValue(name, out GeneratedMemberAccessor<T>? member))
        {
            throw new KeyNotFoundException($"Generated member '{name}' was not found on '{typeof(T)}'.");
        }

        return member;
    }

    /// <summary>Reads a named member, boxing value types.</summary>
    /// <param name="instance">The object to read.</param>
    /// <param name="name">The exact member name.</param>
    /// <returns>The value.</returns>
    public object? Get(T instance, string name)
    {
        object? value = GetMember(name).Get(instance);
        return value;
    }

    /// <summary>Reads a member whose declared type exactly matches <typeparamref name="TValue"/>.</summary>
    /// <typeparam name="TValue">The member type.</typeparam>
    /// <param name="instance">The object to read.</param>
    /// <param name="name">The exact member name.</param>
    /// <returns>The value without value-type boxing.</returns>
    public TValue Get<TValue>(T instance, string name)
    {
        TValue value = GetMember<TValue>(name).GetValue(instance);
        return value;
    }

    /// <summary>Writes a named member without converting its value.</summary>
    /// <param name="instance">The object to modify.</param>
    /// <param name="name">The exact member name.</param>
    /// <param name="value">The value to assign.</param>
    public void Set(T instance, string name, object? value)
    {
        GetMember(name).Set(instance, value);
    }

    /// <summary>Gets a reusable accessor for the exact declared member type.</summary>
    /// <typeparam name="TValue">The member type.</typeparam>
    /// <param name="name">The exact member name.</param>
    /// <returns>The typed member accessor.</returns>
    /// <exception cref="ArgumentException">The requested type is not the member's declared type.</exception>
    public GeneratedMemberAccessor<T, TValue> GetMember<TValue>(string name)
    {
        GeneratedMemberAccessor<T> member = GetMember(name);
        // Exact types avoid hidden conversions and boxing in the typed path.
        if (member is not GeneratedMemberAccessor<T, TValue> typed)
        {
            throw new ArgumentException($"Member '{name}' has type '{member.ValueType}', not '{typeof(TValue)}'.");
        }

        return typed;
    }
}
