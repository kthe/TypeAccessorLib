using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace TypeAccessorLib;

/// <summary>Provides named access to the public instance members of a reference type.</summary>
/// <typeparam name="T">The type whose members are accessed.</typeparam>
public sealed class TypeAccessor<T>
    where T : class
{
    private static readonly Lazy<TypeAccessor<T>> Shared = new(Create);
    private readonly Dictionary<string, MemberAccessor<T>> _members;

    private Func<T, string, object?>? _namedGetter;
    private Lazy<Func<T, string, object?>>? _compileGetter;
    private int _startedNamedReads;
    private readonly Lazy<Action<T, string, object?>>? _namedSetter;

    /// <summary>Discovers the members available for runtime access.</summary>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    private TypeAccessor()
    {
        _members = new Dictionary<string, MemberAccessor<T>>(StringComparer.Ordinal);

        AddMembers(typeof(T));

        // Reflection does not include inherited interface members in GetProperties.
        if (typeof(T).IsInterface)
        {
            foreach (Type inherited in typeof(T).GetInterfaces())
            {
                AddMembers(inherited);
            }
        }

        Members = Array.AsReadOnly(_members.Values.ToArray());
        if (Members.Count != 0)
        {
            _namedSetter = new(() => NamedDispatch<T>.Setter(this));
        }
    }

    /// <summary>Adds supported public instance members declared or inherited by a type.</summary>
    /// <param name="type">The type to inspect.</param>
    private void AddMembers(Type type)
    {
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            // Indexers and types that cannot be represented as object values are not named scalar members.
            if (property.GetIndexParameters().Length != 0 || !IsSupported(property.PropertyType))
            {
                continue;
            }

            Add(new MemberAccessor<T>(property));
        }

        foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            // Unsupported field types cannot be used with the object-based API.
            if (!IsSupported(field.FieldType))
            {
                continue;
            }

            Add(new MemberAccessor<T>(field));
        }
    }

    /// <summary>Gets the discovered members in their reflection enumeration order.</summary>
    public ReadOnlyCollection<MemberAccessor<T>> Members { get; }

    /// <summary>Gets the shared accessor.</summary>
    internal static TypeAccessor<T> Instance => Shared.Value;

    /// <summary>Finds a member by its case-sensitive name.</summary>
    /// <param name="name">The exact member name.</param>
    /// <returns>The cached member accessor.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">The member does not exist or is unsupported.</exception>
    public MemberAccessor<T> GetMember(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        // A missing name is an error rather than a default-valued lookup.
        if (!_members.TryGetValue(name, out MemberAccessor<T>? member))
        {
            throw new KeyNotFoundException($"Member '{name}' was not found on '{typeof(T)}'.");
        }

        return member;
    }

    /// <summary>Finds a member with the specified exact value type.</summary>
    /// <typeparam name="TValue">The member's declared type.</typeparam>
    /// <param name="name">The exact member name.</param>
    /// <returns>A reusable typed member accessor.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">The member does not exist or is unsupported.</exception>
    /// <exception cref="ArgumentException">The declared member type differs from <typeparamref name="TValue"/>.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public MemberAccessor<T, TValue> GetMember<TValue>(string name)
    {
        MemberAccessor<T, TValue> member = GetMember(name).As<TValue>();
        return member;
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
        RuntimeTypeAccessor accessor = TypeAccessor.Create(typeof(T));
        MemberPath resolved = accessor.GetPath(path);
        return resolved;
    }

    /// <summary>Reads a named member using its object representation.</summary>
    /// <param name="instance">The object to read.</param>
    /// <param name="name">The exact member name.</param>
    /// <returns>The member value, boxed when necessary.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> or <paramref name="name"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">The member does not exist or is unsupported.</exception>
    /// <exception cref="InvalidOperationException">The member is not readable.</exception>
    [RequiresDynamicCode("Runtime accessors generate code for member access.")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public object? Get(T instance, string name)
    {
        if (Volatile.Read(ref _namedGetter) is { } getter && name is not null && instance is not null)
        {
            return getter(instance, name);
        }
        return ReadFirstOrCompile(instance, name);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    [RequiresDynamicCode("Runtime accessors generate code for member access.")]
    private object? ReadFirstOrCompile(T? instance, string? name)
    {
        if (name is null || instance is null || Members.Count == 0)
        {
            return GetMember(name!).Get(instance!);
        }

        // Types that are read once skip emission. Publish the fast delegate on the second read.
        if (Interlocked.CompareExchange(ref _startedNamedReads, 1, 0) == 0)
        {
            var member = GetMember(name);
            member.EnsureReadable();
            if (member.ReflectionMember is PropertyInfo property)
            {
                return property.GetValue(instance, BindingFlags.DoNotWrapExceptions, binder: null, index: null, culture: null);
            }

            var field = (FieldInfo)member.ReflectionMember;
            // Keep the emitted volatile prefix when a field requires it.
            if (!field.GetRequiredCustomModifiers().Contains(typeof(IsVolatile)))
            {
                return field.GetValue(instance);
            }
        }

        var compile = LazyInitializer.EnsureInitialized(ref _compileGetter,
            () => new Lazy<Func<T, string, object?>>(() => NamedDispatch<T>.Getter(this)));
        var getter = compile.Value;
        Volatile.Write(ref _namedGetter, getter);
        return getter(instance, name);
    }

    /// <summary>Reads a member whose declared type exactly matches <typeparamref name="TValue"/>.</summary>
    /// <typeparam name="TValue">The member's declared type.</typeparam>
    /// <param name="instance">The object to read.</param>
    /// <param name="name">The exact member name.</param>
    /// <returns>The member value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> or <paramref name="name"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">The member does not exist or is unsupported.</exception>
    /// <exception cref="ArgumentException">The declared member type differs from <typeparamref name="TValue"/>.</exception>
    /// <exception cref="InvalidOperationException">The member is not readable.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    public TValue Get<TValue>(T instance, string name)
    {
        TValue value = GetMember<TValue>(name).Get(instance);
        return value;
    }

    /// <summary>Writes a named member using its object representation.</summary>
    /// <param name="instance">The object to modify.</param>
    /// <param name="name">The exact member name.</param>
    /// <param name="value">The value to assign without conversion.</param>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> or <paramref name="name"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">The member does not exist or is unsupported.</exception>
    /// <exception cref="InvalidOperationException">The member is not writable.</exception>
    /// <exception cref="InvalidCastException">The value is incompatible with the member type.</exception>
    /// <exception cref="NullReferenceException">A null value is assigned to a non-nullable value type.</exception>
    [RequiresDynamicCode("Runtime accessors generate code for member access.")]
    public void Set(T instance, string name, object? value)
    {
        if (_namedSetter is { } setter && name is not null && instance is not null)
        {
            setter.Value(instance, name, value);
            return;
        }
        GetMember(name!).Set(instance!, value);
    }

    /// <summary>Creates the shared accessor on first use.</summary>
    /// <returns>The accessor for <typeparamref name="T"/>.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    private static TypeAccessor<T> Create()
    {
        var accessor = new TypeAccessor<T>();
        return accessor;
    }

    /// <summary>Checks whether a member type can be represented by this API.</summary>
    /// <param name="type">The declared member type.</param>
    /// <returns>Whether the type is supported.</returns>
    private static bool IsSupported(Type type)
    {
        bool supported = !type.IsByRef && !type.IsPointer && !type.IsFunctionPointer &&
            !type.IsByRefLike && !type.ContainsGenericParameters;
        return supported;
    }

    /// <summary>Adds a member, rejecting ambiguous names.</summary>
    /// <param name="member">The member to add.</param>
    /// <exception cref="InvalidOperationException">The name is already present.</exception>
    private void Add(MemberAccessor<T> member)
    {
        // Silent selection would make hidden members dependent on reflection enumeration order.
        if (!_members.TryAdd(member.Name, member))
        {
            throw new InvalidOperationException($"Multiple public members named '{member.Name}' exist on '{typeof(T)}'.");
        }
    }
}
