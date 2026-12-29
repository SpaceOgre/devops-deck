using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Settings;

/// <summary>Which pull requests the Pull requests page lists before its filters apply.</summary>
public enum PullRequestScope
{
    /// <summary>The ones that involve me: needs my review, created by me, other (the page as it always was).</summary>
    Mine,

    /// <summary>Every active pull request in the connection's project.</summary>
    AllActive,
}

/// <summary>The draft filter.</summary>
public enum DraftFilter
{
    /// <summary>Drafts and published pull requests alike.</summary>
    Any,

    /// <summary>Only drafts.</summary>
    OnlyDrafts,

    /// <summary>No drafts.</summary>
    NoDrafts,
}

/// <summary>
/// The Pull requests page's filters, applied in memory to the rows loaded (combined: a row must match each one set). The
/// rules are the Pull requests slice's (<c>PullRequestFilterRules</c>); this is the data, kept in a saved view.
/// </summary>
/// <param name="Repository">The repository's name, or null for any.</param>
/// <param name="Author">The author's name, or null for any.</param>
/// <param name="Reviewer">A person (or group) among the reviewers, by name, or null for any.</param>
/// <param name="Draft">Drafts, no drafts, or either.</param>
/// <param name="TargetBranch">The target branch without <c>refs/heads/</c>, or null for any.</param>
/// <param name="Tag">A tag the pull request carries, or null for any.</param>
/// <param name="Text">Words that must appear in the title or the id, or null.</param>
/// <param name="FlaggedByMe">Only the pull requests I flagged (my reviewer entry's flag); false: any. Read false from an older file.</param>
/// <param name="Abandoned">
/// Also list the pull requests abandoned in the last 30 days, as a group of their own; it adds rows and hides none, so it is
/// not a narrowing filter (<see cref="Narrows"/>). Read false from an older file.
/// </param>
public sealed record PullRequestFilter(
    string? Repository = null,
    string? Author = null,
    string? Reviewer = null,
    DraftFilter Draft = DraftFilter.Any,
    string? TargetBranch = null,
    string? Tag = null,
    string? Text = null,
    bool FlaggedByMe = false,
    bool Abandoned = false)
{
    public static PullRequestFilter None { get; } = new();

    /// <summary>Whether no filter is set (<see cref="Abandoned"/> included: it has a chip and Clear turns it off).</summary>
    [JsonIgnore]
    public bool IsEmpty => !Narrows && !Abandoned;

    /// <summary>Whether a filter that hides rows is set: any but <see cref="Abandoned"/>.</summary>
    [JsonIgnore]
    public bool Narrows => Repository is not null || Author is not null || Reviewer is not null || Draft != DraftFilter.Any
        || TargetBranch is not null || Tag is not null || !string.IsNullOrWhiteSpace(Text) || FlaggedByMe;
}
