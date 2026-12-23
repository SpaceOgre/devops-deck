using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A ref (Refs - List, <c>GitRef</c>); only what the version rules read.</summary>
/// <param name="Name">The full name: <c>refs/tags/v2.8.0</c>.</param>
/// <param name="ObjectId">What it points to: the commit of a lightweight tag, the tag object of an annotated one.</param>
/// <param name="PeeledObjectId">
/// With <c>peelTags=true</c>, the commit an annotated tag points to; null for a lightweight tag ("Annotated tags will
/// populate the PeeledObjectId property").
/// </param>
public sealed record GitRef(string? Name, string? ObjectId, string? PeeledObjectId)
{
    /// <summary>The commit the ref names: the peeled id for an annotated tag, else the ref's own object id.</summary>
    [JsonIgnore]
    public string? CommitId => string.IsNullOrEmpty(PeeledObjectId) ? ObjectId : PeeledObjectId;
}

/// <summary>An annotated tag (Annotated Tags - Get, <c>GitAnnotatedTag</c>); only what the version rules read.</summary>
/// <param name="Name">Its name: <c>v2.8.0</c> (Learn's sample writes <c>refs/tags/…</c>).</param>
/// <param name="ObjectId">The tag object's id.</param>
/// <param name="TaggedObject">What it tags: usually a commit.</param>
/// <param name="TaggedBy">Who tagged it, and when: the tag's own date.</param>
public sealed record GitAnnotatedTag(string? Name, string? ObjectId, GitObject? TaggedObject, GitUserDate? TaggedBy);

/// <summary>A git object's id and type.</summary>
/// <param name="ObjectId">Its SHA-1.</param>
/// <param name="ObjectType">Commit, tree, blob or tag.</param>
public sealed record GitObject(string? ObjectId, GitObjectType ObjectType);

/// <summary>A git object's type. Numbers as in Azure DevOps's <c>GitObjectType</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<GitObjectType>))]
public enum GitObjectType
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>Not a valid object.</summary>
    Bad = 0,

    /// <summary>A commit.</summary>
    Commit = 1,

    /// <summary>A tree (a folder).</summary>
    Tree = 2,

    /// <summary>A blob (a file).</summary>
    Blob = 3,

    /// <summary>A tag object (a tag of a tag).</summary>
    Tag = 4,
}

/// <summary>
/// The body of Commits - Get Commits Batch (<c>GitQueryCommitsCriteria</c>), with only the two ways it is used here: by
/// <see cref="Ids"/> ("may not be combined with other parameters"), or by <see cref="ItemVersion"/> and
/// <see cref="CompareVersion"/> for a range.
/// </summary>
/// <param name="Ids">The commits to read.</param>
/// <param name="ItemVersion">"Identifies the commit or branch to search": the older end of a range, whose history is left out.</param>
/// <param name="CompareVersion">"Start walking history starting at this commit": the newer end of a range.</param>
public sealed record GitQueryCommitsCriteria(
    IReadOnlyList<string>? Ids,
    GitVersionDescriptor? ItemVersion,
    GitVersionDescriptor? CompareVersion);

/// <summary>A version of a repository: a branch, a tag or a commit by name.</summary>
/// <param name="Version">The branch name (<c>main</c>), tag name (<c>v2.8.0</c>) or SHA-1.</param>
/// <param name="VersionType">What <paramref name="Version"/> names.</param>
public sealed record GitVersionDescriptor(string Version, GitVersionType VersionType)
{
    /// <summary>A branch by its short name (<c>main</c>, <c>release/2.8</c>).</summary>
    public static GitVersionDescriptor Branch(string name) => new(GitRefs.Branch(Named(name)), GitVersionType.Branch);

    /// <summary>A tag by its short name (<c>v2.8.0</c>).</summary>
    public static GitVersionDescriptor Tag(string name) => new(GitRefs.Tag(Named(name)), GitVersionType.Tag);

    /// <summary>A commit by its 40 hex digit SHA-1.</summary>
    public static GitVersionDescriptor Commit(string commitId)
    {
        if (!GitClient.IsObjectId(commitId))
        {
            throw new ArgumentException("A commit is named by its 40 hex digit SHA-1.", nameof(commitId));
        }

        return new(commitId.ToLowerInvariant(), GitVersionType.Commit);
    }

    private static string Named(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name;
    }
}

/// <summary>What a <see cref="GitVersionDescriptor"/> names. Numbers as in Azure DevOps's <c>GitVersionType</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<GitVersionType>))]
public enum GitVersionType
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>A branch.</summary>
    Branch = 0,

    /// <summary>A tag.</summary>
    Tag = 1,

    /// <summary>A commit.</summary>
    Commit = 2,
}

/// <summary>
/// The part of Diffs - Get's answer (<c>GitCommitDiffs</c>) the ancestry test reads: the merge base of two commits. The
/// changes are not read (the call asks for one with <c>$top=1</c>, and the DTO has no member for them).
/// </summary>
/// <param name="CommonCommit">The closest common commit of base and target ("the merge base").</param>
/// <param name="BaseCommit">The base commit, as resolved.</param>
/// <param name="TargetCommit">The target commit, as resolved.</param>
public sealed record GitCommitDiffs(string? CommonCommit, string? BaseCommit, string? TargetCommit);

/// <summary>The commits of a range, at most the cap asked for.</summary>
/// <param name="Commits">The commits, newest first (the endpoint's order, not documented).</param>
/// <param name="MayHaveMore">Whether the range holds more than were read (one more than the cap came back).</param>
public sealed record GitCommitRange(IReadOnlyList<GitCommitRef> Commits, bool MayHaveMore);
