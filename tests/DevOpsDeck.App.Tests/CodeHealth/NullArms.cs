using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DevOpsDeck.App.Tests.CodeHealth;

/// <summary>
/// Finds switch expressions that pick by a nullable enum and have no arm for null. The compiler says nothing about one
/// that names every member: it reports the number without a name instead (CS8524), which is off, and null throws. So the
/// sources are compiled here, with the SDK's own compiler, to know what each switch picks by.
/// </summary>
internal static class NullArms
{
    // The usings the SDK adds to every project.
    private const string ImplicitUsings =
        "global using System; global using System.IO; global using System.Collections.Generic; global using System.Linq; " +
        "global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;";

    private static readonly CSharpParseOptions _parse = new(LanguageVersion.Preview, preprocessorSymbols: ["FIXTURES", "ANDROID"]);

    // What the tests run with, without the app's own assemblies: those are compiled from their sources.
    private static readonly Lazy<IReadOnlyList<MetadataReference>> _libraries = new(() =>
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => !Path.GetFileName(path).StartsWith("DevOpsDeck", StringComparison.Ordinal))
            .Select(path => MetadataReference.CreateFromFile(path))]);

    // What the phone apps need of the shared screens, and these of Core, as the project files say it: without it a type
    // that is internal there cannot be told here.
    private const string Internals = """
        [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DevOpsDeck.PhoneUi")]
        [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DevOpsDeck.Android")]
        [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DevOpsDeck.iOS")]
        """;

    /// <summary>One project's sources as a compilation that sees <paramref name="earlier"/> ones.</summary>
    public static CSharpCompilation Compile(string name, IEnumerable<(string Path, string Text)> files, IEnumerable<CSharpCompilation> earlier) =>
        CSharpCompilation.Create(
            name,
            files.Prepend((Path: "Usings.cs", Text: ImplicitUsings)).Prepend((Path: "Internals.cs", Text: Internals)).Select(f => CSharpSyntaxTree.ParseText(f.Text, _parse, f.Path)),
            _libraries.Value.Concat(earlier.Select(c => c.ToMetadataReference())),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    /// <summary>
    /// The switch expressions of <paramref name="compilation"/> that miss a null arm, or whose value's type cannot be told,
    /// as <c>path:line: why</c>; and how many pick by an enum, so that a check that sees nothing is noticed.
    /// </summary>
    public static (IReadOnlyList<string> Wrong, int Enums) Check(CSharpCompilation compilation)
    {
        var wrong = new List<string>();
        var enums = 0;
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<SwitchExpressionSyntax>())
            {
                var type = model.GetTypeInfo(node.GoverningExpression).Type;
                IReadOnlyList<ITypeSymbol?> parts = type is INamedTypeSymbol { IsTupleType: true } tuple
                    ? [.. tuple.TupleElements.Select(e => e.Type)]
                    : [type];
                enums += parts.Any(p => p?.TypeKind == TypeKind.Enum || IsNullableEnum(p)) ? 1 : 0;

                // A type that is not found (an Android one, or one of generated code) could hide a nullable enum, where an arm
                // is itself a member's name.
                var isUnknown = (parts.Any(p => p is null or IErrorTypeSymbol) || type is null)
                    && node.Arms.Any(a => NamesAMember(a.Pattern));
                var at = $"{tree.FilePath}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
                if (isUnknown)
                {
                    wrong.Add($"{at}: the type of {node.GoverningExpression} cannot be told here");
                }

                for (var i = 0; i < parts.Count; i++)
                {
                    if (IsNullableEnum(parts[i]) && !node.Arms.Any(a => a.WhenClause is null && TakesNull(a.Pattern, i, parts.Count)))
                    {
                        wrong.Add($"{at}: no arm for a null {((INamedTypeSymbol)parts[i]!).TypeArguments[0].Name}");
                    }
                }
            }
        }

        return (wrong, enums);
    }

    // Whether the value, or a place of a tuple, is compared with something written as Type.Member: not a property of it.
    private static bool NamesAMember(PatternSyntax pattern) => pattern.DescendantNodesAndSelf().OfType<ConstantPatternSyntax>()
        .Any(c => c.Expression is MemberAccessExpressionSyntax && !c.Ancestors().Any(a => a is PropertyPatternClauseSyntax));

    private static bool IsNullableEnum(ITypeSymbol? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [{ TypeKind: TypeKind.Enum }] };

    // Whether a null at place i of a tuple of so many (or the value itself) can be taken by the pattern.
    private static bool TakesNull(PatternSyntax pattern, int i, int places) => pattern switch
    {
        RecursivePatternSyntax { PositionalPatternClause.Subpatterns: var at } when places > 1 && at.Count == places => TakesNull(at[i].Pattern, 0, 1),
        ParenthesizedPatternSyntax p => TakesNull(p.Pattern, i, places),
        BinaryPatternSyntax b when b.IsKind(SyntaxKind.OrPattern) => TakesNull(b.Left, i, places) || TakesNull(b.Right, i, places),
        BinaryPatternSyntax b => TakesNull(b.Left, i, places) && TakesNull(b.Right, i, places),
        UnaryPatternSyntax not => !TakesNull(not.Pattern, i, places),
        DiscardPatternSyntax or VarPatternSyntax => true,
        ConstantPatternSyntax c => c.Expression.IsKind(SyntaxKind.NullLiteralExpression),
        _ => false,
    };
}
