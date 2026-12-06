using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using TypeAccessorLib.SourceGeneration;

namespace TypeAccessorLib.Generator.Tests;

public class GeneratorTests
{
    [Theory]
    [InlineData("[TypeAccessible(typeof(Model))] public class Context {} public class Model {}")]
    [InlineData("[TypeAccessible(typeof(Model))] public partial record class Context {} public class Model {}")]
    [InlineData("[TypeAccessible(typeof(Model))] public partial class Context {} public class Model : Base { public new int Value; } public class Base { public int Value; }")]
    [InlineData("[TypeAccessible(typeof(Model))] public partial class Context {} public class Model { public System.Span<int> Value => default; }")]
    [InlineData("[TypeAccessible(typeof(Model))] [TypeAccessible(typeof(Model))] public partial class Context {} public class Model {}")]
    public void UnsupportedShapesProduceDiagnosticInsteadOfPartialContract(string source)
    {
        GeneratorDriverRunResult result = Run(source, out _);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TAL001" && diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Empty(result.Results[0].GeneratedSources);
    }

    [Fact]
    public void NullableFieldsAndKeywordNamesGenerateCompilableCode()
    {
        const string source = """
            [TypeAccessible(typeof(Model))] public partial class Context {}
            public class Model { public string? @class { get; set; } public int Count; }
            """;
        GeneratorDriverRunResult result = Run(source, out Compilation output);
        Assert.Empty(result.Diagnostics);
        Assert.Single(result.Results[0].GeneratedSources);
        Assert.DoesNotContain(output.GetDiagnostics(), diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning);
    }

    private static GeneratorDriverRunResult Run(string source, out Compilation output)
    {
        var options = new CSharpParseOptions(LanguageVersion.Latest);
        SyntaxTree tree = CSharpSyntaxTree.ParseText("using TypeAccessorLib;\n#nullable enable\n" + source, options);
        string paths = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        IEnumerable<MetadataReference> references = paths.Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(TypeAccessibleAttribute).Assembly.Location));
        CSharpCompilation compilation = CSharpCompilation.Create(
            "GeneratorTest",
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new TypeAccessorGenerator().AsSourceGenerator()],
            parseOptions: options);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out output, out _);
        return driver.GetRunResult();
    }
}
