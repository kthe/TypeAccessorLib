using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace TypeAccessorLib;

/// <summary>Provides access to a reference type discovered at runtime.</summary>
public abstract class RuntimeTypeAccessor
{
    private readonly Lazy<ParameterlessConstructor> _defaultConstructor;
    private readonly Lazy<ConcurrentDictionary<ConstructorInfo, Lazy<Func<object?[], object>>>> _constructors = new();

    /// <summary>Initializes the runtime type metadata.</summary>
    /// <param name="type">The inspected reference type.</param>
    private protected RuntimeTypeAccessor(Type type)
    {
        Type = type;
        _defaultConstructor = new(() => new ParameterlessConstructor(
            type.IsAbstract ? null : type.GetConstructor(Type.EmptyTypes)));
    }

    /// <summary>Gets the inspected type.</summary>
    public Type Type { get; }

    /// <summary>Gets whether a public parameterless constructor is available on a non-abstract type.</summary>
    public bool CanCreate => _defaultConstructor.Value.IsAvailable;

    /// <summary>Gets the discovered public instance members.</summary>
    public abstract ReadOnlyCollection<RuntimeMemberAccessor> Members { get; }

    /// <summary>Finds a member by its case-sensitive name.</summary>
    /// <param name="name">The exact member name.</param>
    /// <returns>The shared member accessor.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">The member does not exist or is unsupported.</exception>
    public abstract RuntimeMemberAccessor GetMember(string name);

    /// <summary>Reads a named member, boxing value types.</summary>
    /// <param name="instance">An instance assignable to the inspected type.</param>
    /// <param name="name">The exact member name.</param>
    /// <returns>The member value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> or <paramref name="name"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">The member does not exist or is unsupported.</exception>
    /// <exception cref="InvalidOperationException">The member is not readable.</exception>
    /// <exception cref="InvalidCastException">The instance has an incompatible type.</exception>
    [RequiresDynamicCode("Runtime accessors generate code for member access.")]
    public object? Get(object instance, string name) => ReadNamed(instance, name);

    [RequiresDynamicCode("Runtime accessors generate code for member access.")]
    private protected virtual object? ReadNamed(object instance, string name)
    {
        object? value = GetMember(name).Get(instance);
        return value;
    }

    /// <summary>Reads a named member whose declared type exactly matches <typeparamref name="TValue"/>.</summary>
    /// <typeparam name="TValue">The member's declared type.</typeparam>
    /// <param name="instance">An instance assignable to the inspected type.</param>
    /// <param name="name">The exact member name.</param>
    /// <returns>The member value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> or <paramref name="name"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">The member does not exist or is unsupported.</exception>
    /// <exception cref="ArgumentException">The member's declared type differs from <typeparamref name="TValue"/>.</exception>
    /// <exception cref="InvalidOperationException">The member is not readable.</exception>
    /// <exception cref="InvalidCastException">The instance has an incompatible type.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public TValue Get<TValue>(object instance, string name)
    {
        RuntimeMemberAccessor member = GetMember(name);

        // Match the exact-type contract of the generic accessor.
        if (member.ValueType != typeof(TValue))
        {
            throw new ArgumentException($"Member '{name}' has type '{member.ValueType}', not '{typeof(TValue)}'.");
        }

        object? value = member.Get(instance);
        return (TValue)value!;
    }

    /// <summary>Writes a named member without converting the value.</summary>
    /// <param name="instance">An instance assignable to the inspected type.</param>
    /// <param name="name">The exact member name.</param>
    /// <param name="value">The value to assign.</param>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> or <paramref name="name"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">The member does not exist or is unsupported.</exception>
    /// <exception cref="InvalidOperationException">The member is not writable.</exception>
    /// <exception cref="InvalidCastException">The instance or value has an incompatible type.</exception>
    /// <exception cref="NullReferenceException">Null was assigned to a non-nullable value type.</exception>
    [RequiresDynamicCode("Runtime accessors generate code for member access.")]
    public void Set(object instance, string name, object? value) => WriteNamed(instance, name, value);

    [RequiresDynamicCode("Runtime accessors generate code for member access.")]
    private protected virtual void WriteNamed(object instance, string name, object? value)
    {
        GetMember(name).Set(instance, value);
    }

    /// <summary>Resolves a dot-separated path for repeated use.</summary>
    /// <param name="path">Case-sensitive member names separated by dots, at most 64 segments and 4096 characters.</param>
    /// <returns>The resolved path.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException">The path is empty, malformed, too long, or traverses a value type.</exception>
    /// <exception cref="KeyNotFoundException">A path member does not exist or is unsupported.</exception>
    /// <exception cref="InvalidOperationException">An intermediate member is not readable or has ambiguous members.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees and construct generic types.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    public MemberPath GetPath(string path)
    {
        MemberPath resolved = MemberPath.Create(this, path);
        return resolved;
    }

    /// <summary>Creates an instance using its public parameterless constructor.</summary>
    /// <returns>The constructed instance.</returns>
    /// <exception cref="InvalidOperationException">The type cannot be constructed this way.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public object CreateInstance()
    {
        // Abstract types and types without a public parameterless constructor cannot be instantiated here.
        if (!CanCreate)
        {
            throw new InvalidOperationException($"Type '{Type}' has no usable public parameterless constructor.");
        }

        object instance = _defaultConstructor.Value.Factory.Value();
        return instance;
    }

    /// <summary>Creates an instance using one unambiguously matching public constructor.</summary>
    /// <param name="arguments">Positional arguments; no conversions or optional argument binding are performed.</param>
    /// <returns>The constructed instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="arguments"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The type is abstract or no unique matching constructor exists.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    [RequiresUnreferencedCode("Public constructors are discovered through reflection.")]
    public object CreateInstance(params object?[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        // Abstract types and interfaces cannot be constructed, regardless of available constructors.
        if (Type.IsAbstract)
        {
            throw new InvalidOperationException($"Type '{Type}' cannot be constructed.");
        }

        ConstructorInfo? selected = null;
        foreach (ConstructorInfo constructor in Type.GetConstructors())
        {
            ParameterInfo[] parameters = constructor.GetParameters();

            // Only exact arity is supported; optional and params expansion are not applied.
            if (parameters.Length != arguments.Length)
            {
                continue;
            }

            bool matches = true;
            for (int index = 0; index < parameters.Length; index++)
            {
                Type parameterType = parameters[index].ParameterType;
                object? argument = arguments[index];

                // Ref-like and by-reference parameters cannot be supplied through object values.
                if (parameterType.IsByRef || parameterType.IsPointer || parameterType.IsFunctionPointer ||
                    parameterType.IsByRefLike ||
                    (argument is null && parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) is null) ||
                    (argument is not null && !parameterType.IsInstanceOfType(argument)))
                {
                    matches = false;
                    break;
                }
            }

            // Resolve overloads only when there is exactly one compatible constructor.
            if (matches)
            {
                if (selected is not null)
                {
                    throw new InvalidOperationException($"Multiple public constructors of '{Type}' match the supplied arguments.");
                }

                selected = constructor;
            }
        }

        // Avoid silently substituting another constructor or converting arguments.
        if (selected is null)
        {
            throw new InvalidOperationException($"No public constructor of '{Type}' matches the supplied arguments.");
        }

        Lazy<Func<object?[], object>> factory = _constructors.Value.GetOrAdd(
            selected,
            static constructor => new Lazy<Func<object?[], object>>(() => CompileParameterizedConstructor(constructor)));
        object instance = factory.Value(arguments);
        return instance;
    }

    /// <summary>Compiles a positional constructor delegate.</summary>
    /// <param name="constructor">The selected constructor.</param>
    /// <returns>A delegate that invokes the constructor.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    private static Func<object?[], object> CompileParameterizedConstructor(ConstructorInfo constructor)
    {
        ParameterExpression arguments = Expression.Parameter(typeof(object[]), "arguments");
        ParameterInfo[] parameters = constructor.GetParameters();
        var values = new Expression[parameters.Length];
        for (int index = 0; index < parameters.Length; index++)
        {
            BinaryExpression item = Expression.ArrayIndex(arguments, Expression.Constant(index));
            values[index] = Expression.Convert(item, parameters[index].ParameterType);
        }

        NewExpression expression = Expression.New(constructor, values);
        UnaryExpression result = Expression.Convert(expression, typeof(object));
        Func<object?[], object> factory = Expression.Lambda<Func<object?[], object>>(result, arguments).Compile();
        return factory;
    }

    private sealed class ParameterlessConstructor(ConstructorInfo? constructor)
    {
        internal bool IsAvailable { get; } = constructor is not null;
        internal Lazy<Func<object>> Factory { get; } = new(() => CompileConstructor(constructor));
    }

    /// <summary>Compiles a constructor delegate on first use.</summary>
    /// <param name="constructor">The discovered public constructor.</param>
    /// <returns>A constructor delegate.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    private static Func<object> CompileConstructor(ConstructorInfo? constructor)
    {
        // CreateInstance checks availability before evaluating the lazy delegate.
        if (constructor is null)
        {
            throw new InvalidOperationException("No public parameterless constructor is available.");
        }

        NewExpression expression = Expression.New(constructor);
        UnaryExpression boxed = Expression.Convert(expression, typeof(object));
        Func<object> factory = Expression.Lambda<Func<object>>(boxed).Compile();
        return factory;
    }
}

/// <summary>Bridges runtime calls to the existing generic accessor.</summary>
/// <typeparam name="T">The inspected reference type.</typeparam>
internal sealed class RuntimeTypeAccessor<T> : RuntimeTypeAccessor
    where T : class
{
    private readonly TypeAccessor<T> _accessor;
    private readonly Lazy<MemberIndex> _index;

    /// <summary>Creates runtime wrappers around shared generic members.</summary>
    /// <param name="accessor">The generic accessor.</param>
    internal RuntimeTypeAccessor(TypeAccessor<T> accessor)
        : base(typeof(T))
    {
        _accessor = accessor;
        _index = new(() => new MemberIndex(accessor.Members));
    }

    /// <inheritdoc />
    [RequiresDynamicCode("Runtime accessors generate code for member access.")]
    private protected override object? ReadNamed(object instance, string name) =>
        instance is T target ? _accessor.Get(target, name) : base.ReadNamed(instance, name);

    /// <inheritdoc />
    [RequiresDynamicCode("Runtime accessors generate code for member access.")]
    private protected override void WriteNamed(object instance, string name, object? value)
    {
        if (instance is T target)
        {
            _accessor.Set(target, name, value);
            return;
        }
        base.WriteNamed(instance, name, value);
    }

    /// <inheritdoc />
    public override ReadOnlyCollection<RuntimeMemberAccessor> Members => _index.Value.Members;

    /// <inheritdoc />
    public override RuntimeMemberAccessor GetMember(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        // Match the generic API's explicit failure for unsupported or unknown names.
        if (!_index.Value.ByName.TryGetValue(name, out RuntimeMemberAccessor? member))
        {
            throw new KeyNotFoundException($"Member '{name}' was not found on '{typeof(T)}'.");
        }

        return member;
    }

    private sealed class MemberIndex
    {
        internal readonly Dictionary<string, RuntimeMemberAccessor> ByName;
        internal readonly ReadOnlyCollection<RuntimeMemberAccessor> Members;

        internal MemberIndex(ReadOnlyCollection<MemberAccessor<T>> source)
        {
            ByName = new(source.Count, StringComparer.Ordinal);
            var members = new RuntimeMemberAccessor[source.Count];
            for (int i = 0; i < members.Length; i++)
            {
                var member = new RuntimeMemberAccessor<T>(source[i]);
                members[i] = member;
                ByName.Add(member.Name, member);
            }
            Members = Array.AsReadOnly(members);
        }
    }
}
