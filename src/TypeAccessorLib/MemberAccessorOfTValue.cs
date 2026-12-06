using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace TypeAccessorLib;

/// <summary>Provides reusable strongly typed access to a member.</summary>
/// <typeparam name="T">The declaring object type.</typeparam>
/// <typeparam name="TValue">The member's exact declared type.</typeparam>
public sealed class MemberAccessor<T, TValue>
    where T : class
{
    private readonly MemberAccessor<T> _metadata;
    private readonly MemberInfo _member;
    private readonly Lazy<Func<T, TValue>> _getter;
    private readonly Lazy<Action<T, TValue>> _setter;

    /// <summary>Creates lazily compiled typed delegates.</summary>
    /// <param name="metadata">The member's public metadata.</param>
    /// <param name="member">The reflected member.</param>
    internal MemberAccessor(MemberAccessor<T> metadata, MemberInfo member)
    {
        _metadata = metadata;
        _member = member;
        _getter = new Lazy<Func<T, TValue>>(CreateGetter);
        _setter = new Lazy<Action<T, TValue>>(CreateSetter);
    }

    /// <summary>Gets the member metadata.</summary>
    public MemberAccessor<T> Metadata => _metadata;

    /// <summary>Reads the member without boxing its value.</summary>
    /// <param name="instance">The object to read.</param>
    /// <returns>The member value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The member is not readable.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public TValue Get(T instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        _metadata.EnsureReadable();
        TValue value = _getter.Value(instance);
        return value;
    }

    /// <summary>Writes the member without boxing its value.</summary>
    /// <param name="instance">The object to modify.</param>
    /// <param name="value">The value to assign.</param>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The member is not writable.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public void Set(T instance, TValue value)
    {
        ArgumentNullException.ThrowIfNull(instance);
        _metadata.EnsureWritable();
        _setter.Value(instance, value);
    }

    /// <summary>Compiles the typed getter.</summary>
    /// <returns>The getter delegate.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    private Func<T, TValue> CreateGetter()
    {
        ParameterExpression instance = Expression.Parameter(typeof(T), "instance");
        MemberExpression member = Expression.MakeMemberAccess(instance, _member);
        Func<T, TValue> getter = Expression.Lambda<Func<T, TValue>>(member, instance).Compile();
        return getter;
    }

    /// <summary>Compiles the typed setter.</summary>
    /// <returns>The setter delegate.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    private Action<T, TValue> CreateSetter()
    {
        ParameterExpression instance = Expression.Parameter(typeof(T), "instance");
        ParameterExpression value = Expression.Parameter(typeof(TValue), "value");
        MemberExpression member = Expression.MakeMemberAccess(instance, _member);
        BinaryExpression assignment = Expression.Assign(member, value);
        Action<T, TValue> setter = Expression.Lambda<Action<T, TValue>>(assignment, instance, value).Compile();
        return setter;
    }
}
