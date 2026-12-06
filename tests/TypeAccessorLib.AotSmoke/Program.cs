using TypeAccessorLib;

var model = new Model();
GeneratedTypeAccessor<Model> accessor = AppContext.Model;
accessor.Set(model, nameof(Model.Name), "Ada");
accessor.GetMember<int>(nameof(Model.Count)).SetValue(model, 42);

// Verify generated reads and writes in the published native executable.
if ((string?)accessor.Get(model, nameof(Model.Name)) != "Ada" ||
    accessor.GetMember<int>(nameof(Model.Count)).GetValue(model) != 42)
{
    throw new InvalidOperationException("Generated accessor values differ.");
}

Console.WriteLine("Generated accessor Native AOT smoke test passed.");

/// <summary>Contains generated contracts for the smoke model.</summary>
[TypeAccessible(typeof(Model))]
public partial class AppContext
{
}

/// <summary>A model used by the Native AOT smoke test.</summary>
public sealed class Model
{
    /// <summary>Gets or sets the model name.</summary>
    public string Name { get; set; } = "";

    /// <summary>Gets or sets the model count.</summary>
    public int Count { get; set; }
}
