using System.Diagnostics.CodeAnalysis;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// Git's full ref names (<c>refs/heads/main</c>, <c>refs/tags/v2.8.0</c>) and their short names: the one place a prefix is
/// cut.
/// </summary>
public static class GitRefs
{
    /// <summary>What a branch's full ref name starts with.</summary>
    public const string HeadsPrefix = "refs/heads/";

    /// <summary>What a tag's full ref name starts with.</summary>
    public const string TagsPrefix = "refs/tags/";

    /// <summary>Whether <paramref name="refName"/> is a branch's full ref name.</summary>
    public static bool IsBranch([NotNullWhen(true)] string? refName) => refName?.StartsWith(HeadsPrefix, StringComparison.Ordinal) == true;

    /// <summary>A branch by its short name (<c>main</c>); any other text, and null, as it is.</summary>
    /// <param name="refName">The ref name.</param>
    /// <param name="comparison">How the prefix is compared: exactly, as git does, unless the caller says otherwise.</param>
    [return: NotNullIfNotNull(nameof(refName))]
    public static string? Branch(string? refName, StringComparison comparison = StringComparison.Ordinal) =>
        Cut(refName, HeadsPrefix, comparison);

    /// <summary>A tag by its short name (<c>v2.8.0</c>); any other text, and null, as it is.</summary>
    [return: NotNullIfNotNull(nameof(refName))]
    public static string? Tag(string? refName) => Cut(refName, TagsPrefix, StringComparison.Ordinal);

    [return: NotNullIfNotNull(nameof(name))]
    private static string? Cut(string? name, string prefix, StringComparison comparison) =>
        name is not null && name.StartsWith(prefix, comparison) ? name[prefix.Length..] : name;
}
