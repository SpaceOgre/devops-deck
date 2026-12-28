namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// The user's local clones and editor (<c>localCheckouts</c> in <c>settings.json</c>). Personal: never part of a team
/// profile or its export, and never sent anywhere.
/// </summary>
/// <param name="Links">The repositories linked to folders.</param>
/// <param name="SearchFolders">The folders "Search your folders" looks under, named by the user.</param>
/// <param name="Editor">How files open; null: Visual Studio Code.</param>
public sealed record LocalCheckoutSettings(
    IReadOnlyList<RepositoryLink>? Links = null,
    IReadOnlyList<string>? SearchFolders = null,
    EditorChoice? Editor = null)
{
    public static LocalCheckoutSettings Default { get; } = new();

    /// <summary>The link of a repository of an organisation, or null.</summary>
    public RepositoryLink? LinkOf(string organisation, Guid repositoryId) =>
        Links?.FirstOrDefault(l => l.RepositoryId == repositoryId
            && string.Equals(l.Organisation, organisation, StringComparison.OrdinalIgnoreCase)
            && l.Folders is { Count: > 0 });

    /// <summary>These settings with <paramref name="link"/> in place of the repository's one.</summary>
    public LocalCheckoutSettings With(RepositoryLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return Without(link.Organisation, link.RepositoryId) is var rest && link.Folders.Count == 0
            ? rest
            : rest with { Links = [.. rest.Links ?? [], link] };
    }

    /// <summary>These settings without the repository's link.</summary>
    public LocalCheckoutSettings Without(string organisation, Guid repositoryId) => this with
    {
        Links = [.. (Links ?? []).Where(l => l.RepositoryId != repositoryId
            || !string.Equals(l.Organisation, organisation, StringComparison.OrdinalIgnoreCase))],
    };
}

/// <summary>One repository's folders, keyed by the organisation and the repository id (a rename keeps the link).</summary>
/// <param name="Organisation">The organisation's base URL (<c>ActiveConnection.CacheKey</c>).</param>
/// <param name="RepositoryId">The repository id.</param>
/// <param name="Folders">The linked folders, the first the one used when none is on the pull request's branch.</param>
/// <param name="ManualFolders">
/// The folders of <paramref name="Folders"/> linked by hand although their remote does not name the repository: only their
/// existence is checked.
/// </param>
public sealed record RepositoryLink(string Organisation, Guid RepositoryId, IReadOnlyList<string> Folders, IReadOnlyList<string>? ManualFolders = null)
{
    public bool IsManual(string folder) => ManualFolders?.Contains(folder, LocalPaths.SameFolder) == true;
}

/// <summary>What opens a file.</summary>
public enum EditorKind
{
    /// <summary>Visual Studio Code, through its <c>vscode://file</c> links.</summary>
    VsCode,

    /// <summary>A program the user picked, with arguments.</summary>
    Program,
}

/// <summary>The "Open files with" choice.</summary>
/// <param name="Kind">VS Code or a program.</param>
/// <param name="Program">The program's absolute path, picked with a file picker; only for <see cref="EditorKind.Program"/>.</param>
/// <param name="Arguments">
/// One argument per item, holding <c>{file}</c>, <c>{line}</c>, <c>{column}</c> and <c>{folder}</c>; never split or
/// quoted by the app.
/// </param>
public sealed record EditorChoice(EditorKind Kind = EditorKind.VsCode, string? Program = null, IReadOnlyList<string>? Arguments = null)
{
    public static EditorChoice Default { get; } = new();
}
