using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace TypeAccessorLib.SourceGeneration;

/// <summary>Generates reflection-free contracts for explicitly requested model types.</summary>
[Generator]
public sealed class TypeAccessorGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor Unsupported = new(
        "TAL001",
        "Cannot generate type accessor",
        "{0}",
        "TypeAccessorLib",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <summary>Registers context discovery and source emission.</summary>
    /// <param name="context">The generator initialization context.</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<GeneratorAttributeSyntaxContext> contexts =
            context.SyntaxProvider.ForAttributeWithMetadataName(
                "TypeAccessorLib.TypeAccessibleAttribute",
                static (node, _) => node is TypeDeclarationSyntax,
                static (item, _) => item);
        context.RegisterSourceOutput(contexts, Emit);
    }

    /// <summary>Emits contracts or an actionable diagnostic for a context.</summary>
    /// <param name="context">The source production context.</param>
    /// <param name="item">The annotated declaration.</param>
    private static void Emit(SourceProductionContext context, GeneratorAttributeSyntaxContext item)
    {
        var symbol = (INamedTypeSymbol)item.TargetSymbol;
        var declaration = (TypeDeclarationSyntax)item.TargetNode;
        Location location = declaration.GetLocation();

        // A separate generated declaration can only extend a non-nested partial non-generic class.
        if (!declaration.Modifiers.Any(SyntaxKind.PartialKeyword) || symbol.ContainingType is not null ||
            symbol.TypeParameters.Length != 0 || symbol.IsRecord || symbol.IsFileLocal)
        {
            Report(context, location, "The accessor context must be a non-nested, non-generic partial class.");
            return;
        }

        var contracts = new List<(INamedTypeSymbol Type, List<ISymbol> Members)>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (AttributeData attribute in item.Attributes)
        {
            INamedTypeSymbol? type = attribute.ConstructorArguments[0].Value as INamedTypeSymbol;
            // Restrict unsupported shapes instead of producing an incomplete contract.
            if (type is null || type.TypeKind != TypeKind.Class || type.IsGenericType ||
                type.IsFileLocal ||
                !item.SemanticModel.Compilation.IsSymbolAccessibleWithin(type, symbol))
            {
                Report(context, location, "Generated models must be accessible non-generic classes.");
                return;
            }

            if (type.Name == symbol.Name || !names.Add(type.Name) || symbol.GetMembers(type.Name).Length != 0)
            {
                Report(context, location, $"Context property '{type.Name}' is duplicated or already declared.");
                return;
            }

            var members = new List<ISymbol>();
            var memberNames = new Dictionary<string, ISymbol>(StringComparer.Ordinal);
            for (INamedTypeSymbol? current = type;
                current is not null && current.SpecialType != SpecialType.System_Object;
                current = current.BaseType)
            {
                foreach (ISymbol member in current.GetMembers())
                {
                    // Static members and indexers are not instance scalar members.
                    if (member.IsStatic || member.DeclaredAccessibility != Accessibility.Public ||
                        member is not IPropertySymbol && member is not IFieldSymbol ||
                        member is IPropertySymbol { IsIndexer: true } || member.IsImplicitlyDeclared)
                    {
                        continue;
                    }

                    // Overrides represent one property; hidden members are rejected as ambiguous.
                    if (memberNames.TryGetValue(member.Name, out ISymbol? previous))
                    {
                        if (previous is IPropertySymbol overriding && member is IPropertySymbol inherited &&
                            Overrides(overriding, inherited))
                        {
                            continue;
                        }

                        Report(context, location, $"Member '{type.Name}.{member.Name}' is hidden or ambiguous.");
                        return;
                    }

                    ITypeSymbol memberType = member is IPropertySymbol property ? property.Type : ((IFieldSymbol)member).Type;
                    if (memberType.IsRefLikeType || memberType.TypeKind == TypeKind.Pointer ||
                        memberType.TypeKind == TypeKind.FunctionPointer ||
                        member is IPropertySymbol { ReturnsByRef: true } ||
                        member is IPropertySymbol { ReturnsByRefReadonly: true } ||
                        !item.SemanticModel.Compilation.IsSymbolAccessibleWithin(memberType, symbol))
                    {
                        Report(context, location, $"Member '{type.Name}.{member.Name}' has an unsupported type or shape.");
                        return;
                    }

                    memberNames.Add(member.Name, member);
                    members.Add(member);
                }
            }

            contracts.Add((type, members));
        }

        var source = new StringBuilder("#nullable enable\n");
        if (!symbol.ContainingNamespace.IsGlobalNamespace)
        {
            source.Append("namespace ").Append(symbol.ContainingNamespace.ToDisplayString()).Append(";\n");
        }

        source.Append("partial class ").Append(Escape(symbol.Name)).Append("\n{\n");
        foreach ((INamedTypeSymbol type, List<ISymbol> members) in contracts)
        {
            string model = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            source.Append("public static global::TypeAccessorLib.GeneratedTypeAccessor<").Append(model)
                .Append("> ").Append(Escape(type.Name)).Append(" { get; } = new(\n");
            for (int index = 0; index < members.Count; index++)
            {
                ISymbol member = members[index];
                ITypeSymbol valueType = member is IPropertySymbol property ? property.Type : ((IFieldSymbol)member).Type;
                bool canRead = member is IFieldSymbol || ((IPropertySymbol)member).GetMethod?.DeclaredAccessibility == Accessibility.Public;
                bool canWrite = member is IFieldSymbol field
                    ? !field.IsReadOnly && !field.IsConst
                    : ((IPropertySymbol)member).SetMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false };
                SymbolDisplayFormat valueFormat = SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
                    SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions |
                    SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);
                string value = valueType.ToDisplayString(valueFormat);
                string name = Escape(member.Name);
                source.Append("new global::TypeAccessorLib.GeneratedMemberAccessor<").Append(model).Append(", ").Append(value)
                    .Append(">(").Append(SymbolDisplay.FormatLiteral(member.Name, true)).Append(", ");
                source.Append(canRead ? "static instance => instance." + name : "null");
                source.Append(", ");
                source.Append(canWrite ? "static (instance, value) => instance." + name + " = value" : "null");
                source.Append(')');
                source.Append(index + 1 == members.Count ? "\n" : ",\n");
            }

            source.Append(");\n");
        }

        source.Append("}\n");
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(symbol.ToDisplayString()))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        string hint = encoded + ".TypeAccessors.g.cs";
        context.AddSource(hint, SourceText.From(source.ToString(), Encoding.UTF8));
    }

    /// <summary>Escapes an identifier for generated C#.</summary>
    /// <param name="name">The identifier.</param>
    /// <returns>The escaped identifier.</returns>
    private static string Escape(string name) => "@" + name;

    /// <summary>Checks whether a property overrides an inherited property.</summary>
    /// <param name="derived">The most-derived property.</param>
    /// <param name="inherited">The inherited property.</param>
    /// <returns>Whether the properties share an override chain.</returns>
    private static bool Overrides(IPropertySymbol derived, IPropertySymbol inherited)
    {
        for (IPropertySymbol? current = derived.OverriddenProperty; current is not null; current = current.OverriddenProperty)
        {
            if (SymbolEqualityComparer.Default.Equals(current, inherited))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reports a generation failure without falling back to reflection.</summary>
    /// <param name="context">The source production context.</param>
    /// <param name="location">The context declaration.</param>
    /// <param name="message">The actionable failure description.</param>
    private static void Report(SourceProductionContext context, Location location, string message)
    {
        context.ReportDiagnostic(Diagnostic.Create(Unsupported, location, message));
    }
}
