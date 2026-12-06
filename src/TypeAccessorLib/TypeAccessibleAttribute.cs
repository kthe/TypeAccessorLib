namespace TypeAccessorLib;

/// <summary>Requests a generated accessor for a reference type on a partial context.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class TypeAccessibleAttribute : Attribute
{
    /// <summary>Requests an accessor for the specified type.</summary>
    /// <param name="type">The reference type to generate.</param>
    public TypeAccessibleAttribute(Type type)
    {
        Type = type;
    }

    /// <summary>Gets the requested type.</summary>
    public Type Type { get; }
}
