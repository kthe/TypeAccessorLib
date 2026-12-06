using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace TypeAccessorLib;

/// <summary>Creates cached accessors for reference types.</summary>
public static class TypeAccessor
{
    private static readonly ConditionalWeakTable<Type, Lazy<RuntimeTypeAccessor>> RuntimeAccessors = new();

    /// <summary>Gets the shared accessor for a type.</summary>
    /// <typeparam name="T">The reference type whose public instance members are accessed.</typeparam>
    /// <returns>The shared accessor.</returns>
    /// <exception cref="InvalidOperationException">Two supported members have the same name.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    public static TypeAccessor<T> Create<T>()
        where T : class
    {
        return TypeAccessor<T>.Instance;
    }

    /// <summary>Gets an accessor for a reference type known only at runtime.</summary>
    /// <param name="type">A closed reference type to inspect.</param>
    /// <returns>The shared runtime accessor.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is null.</exception>
    /// <exception cref="ArgumentException">The type is not a closed reference type.</exception>
    /// <exception cref="InvalidOperationException">Two supported members have the same name.</exception>
    [RequiresDynamicCode("Runtime accessors compile expression trees and construct generic types.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    public static RuntimeTypeAccessor Create(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        // The generic accessor operates on reference instances, not boxed copies of structs.
        if (type.IsValueType || type.IsPointer || type.IsByRef || type.IsFunctionPointer ||
            type.ContainsGenericParameters || type == typeof(void))
        {
            throw new ArgumentException("A closed reference type is required.", nameof(type));
        }

        Lazy<RuntimeTypeAccessor> lazy = RuntimeAccessors.GetValue(
            type,
            static key => new Lazy<RuntimeTypeAccessor>(() => CreateRuntime(key)));
        RuntimeTypeAccessor accessor = lazy.Value;
        return accessor;
    }

    /// <summary>Constructs the typed adapter for a runtime type.</summary>
    /// <param name="type">The reference type to inspect.</param>
    /// <returns>The runtime accessor.</returns>
    [RequiresDynamicCode("Runtime accessors construct generic types.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    private static RuntimeTypeAccessor CreateRuntime(Type type)
    {
        MethodInfo? method = typeof(TypeAccessor).GetMethod(
            nameof(CreateRuntimeGeneric),
            BindingFlags.Static | BindingFlags.NonPublic);
        // The adapter factory must exist for all supported runtime types.
        if (method is null)
        {
            throw new InvalidOperationException("The runtime accessor factory could not be found.");
        }

        MethodInfo closed = method.MakeGenericMethod(type);
        var factory = closed.CreateDelegate<Func<RuntimeTypeAccessor>>();
        RuntimeTypeAccessor accessor = factory();
        return accessor;
    }

    /// <summary>Constructs a runtime adapter over the shared generic accessor.</summary>
    /// <typeparam name="T">The type being accessed.</typeparam>
    /// <returns>The runtime accessor.</returns>
    [RequiresDynamicCode("Runtime accessors compile expression trees.")]
    [RequiresUnreferencedCode("Public members are discovered through reflection.")]
    private static RuntimeTypeAccessor CreateRuntimeGeneric<T>()
        where T : class
    {
        var accessor = new RuntimeTypeAccessor<T>(Create<T>());
        return accessor;
    }
}
