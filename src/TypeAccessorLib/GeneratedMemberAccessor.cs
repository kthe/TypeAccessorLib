namespace TypeAccessorLib;

/// <summary>Describes a generated member.</summary>
/// <typeparam name="T">The inspected reference type.</typeparam>
public abstract class GeneratedMemberAccessor<T>
    where T : class
{
    /// <summary>Initializes generated member metadata.</summary>
    /// <param name="name">The exact name.</param>
    /// <param name="type">The declared type.</param>
    /// <param name="canRead">Whether reading is supported.</param>
    /// <param name="canWrite">Whether writing is supported.</param>
    private protected GeneratedMemberAccessor(string name, Type type, bool canRead, bool canWrite)
    {
        Name = name;
        ValueType = type;
        CanRead = canRead;
        CanWrite = canWrite;
    }

    /// <summary>Gets the member name.</summary>
    public string Name { get; }
    /// <summary>Gets the declared member type.</summary>
    public Type ValueType { get; }
    /// <summary>Gets whether the member can be read.</summary>
    public bool CanRead { get; }
    /// <summary>Gets whether the member can be written.</summary>
    public bool CanWrite { get; }

    /// <summary>Reads the member, boxing value types.</summary>
    /// <param name="instance">The instance to read.</param>
    /// <returns>The value.</returns>
    public abstract object? Get(T instance);

    /// <summary>Writes a compatible value without conversion.</summary>
    /// <param name="instance">The instance to modify.</param>
    /// <param name="value">The value to assign.</param>
    public abstract void Set(T instance, object? value);
}

/// <summary>Provides generated, strongly typed member access without value boxing.</summary>
/// <typeparam name="T">The inspected reference type.</typeparam>
/// <typeparam name="TValue">The member's declared type.</typeparam>
public sealed class GeneratedMemberAccessor<T, TValue> : GeneratedMemberAccessor<T>
    where T : class
{
    private readonly Func<T, TValue>? _getter;
    private readonly Action<T, TValue>? _setter;

    /// <summary>Creates a generated member accessor.</summary>
    /// <param name="name">The exact member name.</param>
    /// <param name="getter">A getter, or null if inaccessible.</param>
    /// <param name="setter">A setter, or null if inaccessible or init-only.</param>
    public GeneratedMemberAccessor(string name, Func<T, TValue>? getter, Action<T, TValue>? setter)
        : base(name, typeof(TValue), getter is not null, setter is not null)
    {
        ArgumentNullException.ThrowIfNull(name);
        _getter = getter;
        _setter = setter;
    }

    /// <summary>Reads without boxing the member value.</summary>
    /// <param name="instance">The object to read.</param>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">The member is not readable.</exception>
    public TValue GetValue(T instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        // Do not access non-public getters.
        if (_getter is null)
        {
            throw new InvalidOperationException($"Member '{Name}' is not publicly readable.");
        }

        TValue value = _getter(instance);
        return value;
    }

    /// <summary>Writes without boxing the member value.</summary>
    /// <param name="instance">The object to modify.</param>
    /// <param name="value">The value to assign.</param>
    /// <exception cref="InvalidOperationException">The member is not writable.</exception>
    public void SetValue(T instance, TValue value)
    {
        ArgumentNullException.ThrowIfNull(instance);
        // Do not access non-public or init-only setters.
        if (_setter is null)
        {
            throw new InvalidOperationException($"Member '{Name}' is not publicly writable.");
        }

        _setter(instance, value);
    }

    /// <inheritdoc />
    public override object? Get(T instance)
    {
        TValue value = GetValue(instance);
        return value;
    }

    /// <inheritdoc />
    public override void Set(T instance, object? value)
    {
        ArgumentNullException.ThrowIfNull(instance);
        // Check writability before attempting to convert the incoming value.
        if (_setter is null)
        {
            throw new InvalidOperationException($"Member '{Name}' is not publicly writable.");
        }

        SetValue(instance, (TValue)value!);
    }
}
