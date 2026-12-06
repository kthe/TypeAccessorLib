using System.Data;
using TypeAccessorLib;
using TypeAccessorLib.Data;

var model = new Model();
GeneratedTypeAccessor<Model> accessor = PackageContext.Model;
accessor.Set(model, nameof(Model.Name), "Ada");

// Verify the analyzer and library were both loaded from the package.
if (accessor.Get<string>(model, nameof(Model.Name)) != "Ada")
{
    throw new InvalidOperationException("The generated package accessor returned the wrong value.");
}

Console.WriteLine("Package-generated accessor smoke test passed.");

using var table = new DataTable();
table.Columns.Add(nameof(Model.Name), typeof(string));
table.Rows.Add("Grace");
using var reader = table.CreateDataReader();
RowMapper<Model> mapper = RowMapper<Model>.Create(reader);
Model mapped = mapper.ReadAll(reader).Single();

// Verify the optional package and its dependency work together.
if (mapped.Name != "Grace")
{
    throw new InvalidOperationException("The packaged data mapper returned the wrong value.");
}

Console.WriteLine("Data package smoke test passed.");

/// <summary>Requests a generated package contract.</summary>
[TypeAccessible(typeof(Model))]
public partial class PackageContext
{
}

/// <summary>The package smoke-test model.</summary>
public sealed class Model
{
    /// <summary>Gets or sets the model name.</summary>
    public string Name { get; set; } = "";
}
