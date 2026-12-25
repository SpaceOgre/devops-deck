using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A wiki of the project, as it is stored.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name, as Azure DevOps shows it.</param>
/// <param name="IsCode">Whether it is a folder of a repository published as a wiki, not the project's own.</param>
/// <param name="RepositoryId">The repository that holds its files.</param>
/// <param name="MappedPath">The folder in the repository its pages are in: <c>/docs</c>, or <c>/</c>.</param>
/// <param name="Branches">The branches it shows, the first one first.</param>
public sealed record WikiSource(Guid Id, string Name, bool IsCode, Guid RepositoryId, string MappedPath, IReadOnlyList<string> Branches);

/// <summary>The project's wikis: its own first, then the published ones by name.</summary>
public sealed record WikiList(IReadOnlyList<WikiSource> Wikis);

/// <summary>A wiki on one of its branches: what a page is read from.</summary>
/// <param name="Wiki">The wiki.</param>
/// <param name="Branch">The branch, or null when Azure DevOps names none: then its own choice.</param>
public sealed record WikiPlace(WikiSource Wiki, string? Branch)
{
    /// <summary>What tells it from every other place of the project.</summary>
    public string Id => $"{Wiki.Id:D}/{Branch}";

    /// <summary>The wiki's name, with its branch when it is published from several.</summary>
    public string Name => Wiki.Branches.Count > 1 && Branch is not null ? $"{Wiki.Name} · {Branch}" : Wiki.Name;

    public bool Equals(WikiPlace? other) => other is not null && Id == other.Id;

    public override int GetHashCode() => Id.GetHashCode(StringComparison.Ordinal);

    /// <summary>Every place of <paramref name="wikis"/>, in their order.</summary>
    public static IReadOnlyList<WikiPlace> All(WikiList wikis)
    {
        ArgumentNullException.ThrowIfNull(wikis);
        return [.. wikis.Wikis.SelectMany(w => w.Branches.Count == 0 ? [new WikiPlace(w, null)] : w.Branches.Select(b => new WikiPlace(w, b)))];
    }
}

/// <summary>A page as the tree shows it, without its text.</summary>
/// <param name="Path">Its path from the wiki's root: <c>/How we work/On call</c>.</param>
/// <param name="File">Its file in the repository, or null when Azure DevOps did not say.</param>
/// <param name="HasSubPages">Whether there are pages below it.</param>
public sealed record WikiPageRef(string Path, string? File, bool HasSubPages)
{
    /// <summary>Its title: the last part of its path.</summary>
    public string Title => Path[(Path.LastIndexOf('/') + 1)..];

    /// <summary>The path of the page above it; <see cref="WikiClient.Root"/> for one of the first level.</summary>
    public string Parent => ParentOf(Path);

    /// <summary>The titles of the pages above it, the first level first.</summary>
    public IReadOnlyList<string> Above => [.. Path.Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1)];

    /// <summary>The path above <paramref name="path"/>.</summary>
    public static string ParentOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.LastIndexOf('/') is var slash and > 0 ? path[..slash] : WikiClient.Root;
    }
}

/// <summary>A page read with its text.</summary>
/// <param name="Page">The page.</param>
/// <param name="Id">Its number, or null.</param>
/// <param name="Content">Its Markdown as written.</param>
/// <param name="SubPages">The pages directly below it, in the wiki's order.</param>
/// <param name="ReadAt">When it was read.</param>
public sealed record WikiPageRead(WikiPageRef Page, int? Id, string Content, IReadOnlyList<WikiPageRef> SubPages, DateTimeOffset ReadAt);

/// <summary>A page that is another now than it was read.</summary>
/// <param name="Place">Its wiki.</param>
/// <param name="Path">Its path.</param>
public sealed record WikiPageChanged(WikiPlace Place, string Path);

/// <summary>Who changed a page last.</summary>
/// <param name="Author">Their name.</param>
/// <param name="At">When.</param>
public sealed record WikiChange(string Author, DateTimeOffset At);
