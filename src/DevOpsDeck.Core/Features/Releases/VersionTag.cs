using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.Sprints;

using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>A version tag on the versioned repository, as the slice keeps it. Part of the public contract.</summary>
/// <param name="Name">The tag's name without <c>refs/tags/</c> (<c>v2.8.0</c>).</param>
/// <param name="Version">The version it names under the profile's pattern.</param>
/// <param name="ObjectId">The ref's object id: the commit of a lightweight tag, the tag object of an annotated one (lower case).</param>
/// <param name="CommitId">The commit it tags: the peeled id of an annotated tag, else <paramref name="ObjectId"/> (lower case).</param>
/// <param name="IsAnnotated">Whether it is an annotated tag (the refs list gave a peeled id).</param>
/// <param name="Date">
/// When it was tagged: an annotated tag's own date, else its commit's committer date; null while not read (only the
/// newest <see cref="LoadVersionTags.MaxDatedTags"/> are dated) or when Azure DevOps gave none.
/// </param>
public sealed record VersionTag(string Name, VersionNumber Version, string ObjectId, string CommitId, bool IsAnnotated, DateTimeOffset? Date)
{
    /// <summary>The calendar day it was tagged (UTC, as sprint days are read), or null without a date.</summary>
    [JsonIgnore]
    public DateOnly? Day => Date is { } date ? SprintPhaseRules.Day(date) : null;
}

/// <summary>
/// What the Releases page's source holds for a connection: the team's sprints and the versioned repository's version
/// tags with their dates. Cached as JSON (<see cref="ReleasesJsonContext"/>); dates are kept by tag object id across
/// refreshes (a tag that moves gets a new id), so a later refresh reads only the tag list and the iterations.
/// </summary>
/// <param name="Sprints">The team's iterations, all of them.</param>
/// <param name="Tags">The version tags, newest first; tags that do not match the pattern are left out.</param>
/// <param name="RepositoryId">The versioned repository's id (artifact URIs name it), or null when it was not found.</param>
/// <param name="MayHaveMoreTags">Whether the tag list was cut at <see cref="AzureDevOps.GitClient.MaxTags"/>.</param>
/// <param name="Version">What the entries hold (<see cref="CurrentVersion"/>); 0 in a payload written before it existed.</param>
public sealed record ReleaseData(
    IReadOnlyList<Sprint> Sprints,
    IReadOnlyList<VersionTag> Tags,
    Guid? RepositoryId,
    bool MayHaveMoreTags,
    int Version = 0)
{
    /// <summary>
    /// What an entry holds: 1 is "sprints, version tags with their dates by object id, and the repository's id". A cached
    /// value of another number keeps no tag dates and reads the repository again.
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>Nothing: a connection without <c>versioning</c>, or before the first read.</summary>
    public static ReleaseData None { get; } = new([], [], null, false, CurrentVersion);

    /// <summary>Whether it was written the way this version of the app reads it.</summary>
    [JsonIgnore]
    public bool IsCurrent => Version == CurrentVersion;
}
