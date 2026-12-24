using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>A commit a tag can be put on.</summary>
/// <param name="Id">Its id, 40 hex digits in lower case.</param>
/// <param name="Title">Its message's first line; empty when it has none.</param>
/// <param name="Author">Who wrote it.</param>
/// <param name="At">When it was committed.</param>
public sealed record TagCommit(string Id, string Title, string? Author, DateTimeOffset? At)
{
    /// <summary>How much of a commit's id is shown.</summary>
    public const int ShortLength = 8;

    public string ShortId => Shorten(Id);

    public static string Shorten(string id) => id is { Length: > ShortLength } ? id[..ShortLength] : id;

    /// <summary>The commit as read, or null when the answer has no id.</summary>
    public static TagCommit? Of(GitCommitRef? commit) => commit is { CommitId: { } id } && GitClient.IsObjectId(id)
        ? new(id.ToLowerInvariant(), WordText.FirstLine(commit.Comment), commit.Author?.Name, commit.Committer?.Date ?? commit.Author?.Date)
        : null;
}

/// <summary>A tag of the repository: its name and the commit it is on.</summary>
/// <param name="Name">Without <c>refs/tags/</c>.</param>
/// <param name="ObjectId">What the ref points to: the commit, or the tag object of an annotated tag.</param>
/// <param name="CommitId">The commit.</param>
/// <param name="IsAnnotated">Whether it has a message.</param>
public sealed record RepositoryTag(string Name, string ObjectId, string CommitId, bool IsAnnotated)
{
    /// <summary>The tag a ref is, or null for a ref that names no commit.</summary>
    public static RepositoryTag? Of(GitRef gitRef)
    {
        ArgumentNullException.ThrowIfNull(gitRef);
        return gitRef.Name is { } name && name.StartsWith(GitRefs.TagsPrefix, StringComparison.Ordinal)
            && GitClient.IsObjectId(gitRef.ObjectId) && GitClient.IsObjectId(gitRef.CommitId)
                ? new(GitRefs.Tag(name), gitRef.ObjectId!.ToLowerInvariant(), gitRef.CommitId!.ToLowerInvariant(), !string.IsNullOrEmpty(gitRef.PeeledObjectId))
                : null;
    }
}
