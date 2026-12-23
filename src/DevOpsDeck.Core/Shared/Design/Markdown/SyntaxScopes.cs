namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>What a piece of code is, as far as its colour goes: each kind is one <c>Syntax.*</c> token.</summary>
public enum SyntaxKind
{
    /// <summary>No colour of its own: the code block's text colour.</summary>
    Plain,
    Keyword,

    /// <summary>A string or character literal, escapes included.</summary>
    StringLiteral,
    Comment,
    Number,
    Type,

    /// <summary>A function or method, and a member or key (a JSON or YAML key, an XML attribute).</summary>
    Function,
    Punctuation,

    /// <summary>A diff's added line.</summary>
    Added,

    /// <summary>A diff's removed line.</summary>
    Removed,
}

/// <summary>
/// Maps TextMate scopes (<c>keyword.control.cs</c>, <c>string.quoted.double.json</c>) to our few
/// <see cref="SyntaxKind"/>s, instead of importing a TextMate theme: the colours stay the app's tokens.
/// </summary>
public static class SyntaxScopes
{
    // In order: the first prefix that a scope equals or starts (followed by a dot) wins. More specific prefixes come
    // before the general ones they would otherwise fall under.
    private static readonly (string Prefix, SyntaxKind Kind)[] _rules =
    [
        ("comment", SyntaxKind.Comment),
        ("punctuation.definition.comment", SyntaxKind.Comment),
        ("meta.diff.header", SyntaxKind.Keyword),
        ("meta.diff.range", SyntaxKind.Type),
        ("punctuation.definition.string", SyntaxKind.StringLiteral),
        ("constant.character.escape", SyntaxKind.StringLiteral),
        ("string", SyntaxKind.StringLiteral),
        ("constant.numeric", SyntaxKind.Number),
        ("constant.language", SyntaxKind.Keyword),
        ("keyword.operator.new", SyntaxKind.Keyword),
        ("keyword.operator.expression", SyntaxKind.Keyword),
        ("keyword.operator", SyntaxKind.Punctuation),
        ("keyword", SyntaxKind.Keyword),
        ("storage", SyntaxKind.Keyword),
        ("variable.language", SyntaxKind.Keyword),
        ("support.type.property-name", SyntaxKind.Function),
        ("entity.name.tag.yaml", SyntaxKind.Function),
        ("entity.name.tag", SyntaxKind.Keyword),
        ("entity.other.attribute-name", SyntaxKind.Function),
        ("entity.name.type", SyntaxKind.Type),
        ("entity.name.class", SyntaxKind.Type),
        ("entity.name.interface", SyntaxKind.Type),
        ("entity.name.struct", SyntaxKind.Type),
        ("entity.name.enum", SyntaxKind.Type),
        ("entity.other.inherited-class", SyntaxKind.Type),
        ("support.type", SyntaxKind.Type),
        ("support.class", SyntaxKind.Type),
        ("entity.name.function", SyntaxKind.Function),
        ("entity.name.command", SyntaxKind.Function),
        ("support.function", SyntaxKind.Function),
        // A variable's sigil ($name) takes the name's colour, which is plain.
        ("punctuation.definition.variable", SyntaxKind.Plain),
        ("punctuation", SyntaxKind.Punctuation),
        ("meta.brace", SyntaxKind.Punctuation),
    ];

    /// <summary>
    /// The kind of a token from its scopes, outermost first as TextMate gives them: a diff's added or removed line
    /// first, then the innermost scope that a rule names; with none, <see cref="SyntaxKind.Plain"/>.
    /// </summary>
    public static SyntaxKind KindOf(IReadOnlyList<string> scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);

        // A diff's added or removed line is one colour, its + or - sign included.
        foreach (var scope in scopes)
        {
            if (IsUnder(scope, "markup.inserted"))
            {
                return SyntaxKind.Added;
            }

            if (IsUnder(scope, "markup.deleted"))
            {
                return SyntaxKind.Removed;
            }
        }

        for (var i = scopes.Count - 1; i >= 0; i--)
        {
            if (RuleFor(scopes[i]) is { } kind)
            {
                return kind;
            }
        }

        return SyntaxKind.Plain;
    }

    private static SyntaxKind? RuleFor(string scope)
    {
        foreach (var (prefix, kind) in _rules)
        {
            if (IsUnder(scope, prefix))
            {
                return kind;
            }
        }

        return null;
    }

    // Whether the scope is the prefix or under it (keyword.control is under keyword, keywords is not).
    private static bool IsUnder(string scope, string prefix) =>
        scope.StartsWith(prefix, StringComparison.Ordinal) && (scope.Length == prefix.Length || scope[prefix.Length] == '.');
}
