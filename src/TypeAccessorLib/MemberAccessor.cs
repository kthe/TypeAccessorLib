using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace TypeAccessorLib;

/// <summary>Describes and accesses one public instance member.</summary>
/// <typeparam name="T">The declaring object type.</typeparam>
public sealed class MemberAccessor<T>
    where T : class
{
    private readonly MemberInfo _member;
    private Lazy<Func<T, object?>>? _getter;
    private Lazy<Action<T, object?>>? _setter;
    private object? _typed;

    /// <summary>Creates metadata and lazily compiled delegates for a member.</summary>
    /// <param name="member">The reflected member.</param>
    internal MemberAccessor(MemberInfo member)
    {
        _member = member;
        Name = member.Name;

        // Only public accessors are exposed, and init-only members remain construction-only.
        if (member is PropertyInfo property)
        {
            ValueType = property.PropertyType;
            CanRead = property.GetMethod?.IsPublic == true;
            CanWrite = property.SetMethod?.IsPublic == true &&
                !property.SetMethod.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));
        }
        else
        {
            var field = (FieldInfo)member;
            ValueType = field.FieldType;
            CanRead = true;
            CanWrite = !field.IsInitOnly && !field.IsLiteral;
        }
    }

    internal MemberInfo ReflectionMember => _member;

    /// <summary>Gets the exact member name.</summary>
    public string Name { get; }

    /// <summary>Gets the declared member type.</summary>
    public Type ValueType { get; }

    /// <summary>Gets whether a public read operation is available.</summary>
    public bool CanRead { get; }

    /// <summary>Gets whether a public post-construction write operation is available.</summary>
    public bool CanWrite { get; }

    /// <summary>Reads the value, boxing value types.</summary>
    /// <param name="instance">The object to read.</param>
    /// <returns>The member value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The member is not readable.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public object? Get(T instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        EnsureReadable();
        // Named access emits its own dispatch. Allocate per-member state only when used.
        var getter = Volatile.Read(ref _getter) ??
            LazyInitializer.EnsureInitialized(ref _getter, () => new Lazy<Func<T, object?>>(CreateGetter));
        return getter.Value(instance);
    }

    /// <summary>Writes a value without conversion.</summary>
    /// <param name="instance">The object to modify.</param>
    /// <param name="value">A value compatible with the declared member type.</param>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The member is not writable.</exception>
    /// <exception cref="InvalidCastException">The value is incompatible with the member type.</exception>
    /// <exception cref="NullReferenceException">A null value is assigned to a non-nullable value type.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public void Set(T instance, object? value)
    {
        ArgumentNullException.ThrowIfNull(instance);
        EnsureWritable();
        var setter = Volatile.Read(ref _setter) ??
            LazyInitializer.EnsureInitialized(ref _setter, () => new Lazy<Action<T, object?>>(CreateSetter));
        setter.Value(instance, value);
    }

    /// <summary>Gets a reusable accessor for the exact declared member type.</summary>
    /// <typeparam name="TValue">The member's declared type.</typeparam>
    /// <returns>The typed accessor.</returns>
    /// <exception cref="ArgumentException">The requested type is not the declared member type.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public MemberAccessor<T, TValue> As<TValue>()
    {
        // There is only one possible closed accessor type per member.
        if (Volatile.Read(ref _typed) is MemberAccessor<T, TValue> cached)
        {
            return cached;
        }

        // Exact types avoid hidden conversions and ensure the typed path does not box value types.
        if (ValueType != typeof(TValue))
        {
            throw new ArgumentException($"Member '{Name}' has type '{ValueType}', not '{typeof(TValue)}'.");
        }

        var created = new MemberAccessor<T, TValue>(this, _member);
        object? previous = Interlocked.CompareExchange(ref _typed, created, null);
        return (MemberAccessor<T, TValue>?)previous ?? created;
    }

    /// <summary>Checks that reading is supported.</summary>
    /// <exception cref="InvalidOperationException">The member is not readable.</exception>
    internal void EnsureReadable()
    {
        // Prevent non-public getters from being invoked through expression compilation.
        if (!CanRead)
        {
            throw new InvalidOperationException($"Member '{Name}' is not publicly readable.");
        }
    }

    /// <summary>Checks that writing is supported.</summary>
    /// <exception cref="InvalidOperationException">The member is not writable.</exception>
    internal void EnsureWritable()
    {
        // Do not bypass read-only, init-only, or non-public setters.
        if (!CanWrite)
        {
            throw new InvalidOperationException($"Member '{Name}' is not publicly writable.");
        }
    }

    /// <summary>Compiles the boxed getter.</summary>
    /// <returns>The getter delegate.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    private Func<T, object?> CreateGetter()
    {
        ParameterExpression instance = Expression.Parameter(typeof(T), "instance");
        MemberExpression member = Expression.MakeMemberAccess(instance, _member);
        UnaryExpression value = Expression.Convert(member, typeof(object));
        Func<T, object?> getter = Expression.Lambda<Func<T, object?>>(value, instance).Compile();
        return getter;
    }

    /// <summary>Compiles the boxed setter.</summary>
    /// <returns>The setter delegate.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    private Action<T, object?> CreateSetter()
    {
        ParameterExpression instance = Expression.Parameter(typeof(T), "instance");
        ParameterExpression value = Expression.Parameter(typeof(object), "value");
        MemberExpression member = Expression.MakeMemberAccess(instance, _member);
        UnaryExpression converted = Expression.Convert(value, ValueType);
        BinaryExpression assignment = Expression.Assign(member, converted);
        Action<T, object?> setter = Expression.Lambda<Action<T, object?>>(assignment, instance, value).Compile();
        return setter;
    }
}
