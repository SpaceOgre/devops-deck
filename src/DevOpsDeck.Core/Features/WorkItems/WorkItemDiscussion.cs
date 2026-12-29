using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>A comment of a work item's discussion as the slice keeps it (never the DTO).</summary>
/// <param name="Id">The comment's id.</param>
/// <param name="Version">Its version (changes with each edit).</param>
/// <param name="Author">Who wrote it.</param>
/// <param name="CreatedAt">When it was written.</param>
/// <param name="Text">Its text, in its marked format (else decided from the text).</param>
/// <param name="RawText">The text as Azure DevOps sent it (the mentions in it are read from this).</param>
public sealed record WorkItemCommentSnapshot(int Id, int Version, PersonKey Author, DateTimeOffset? CreatedAt, WorkItemText Text, string RawText)
{
    /// <summary>The reactions it has, known kinds only, in the order both apps show them.</summary>
    public IReadOnlyList<CommentReaction> Reactions { get; init; } = [];

    /// <summary>It without its reactions: equal for two reads that differ in those alone.</summary>
    public WorkItemCommentSnapshot WithoutReactions => this with { Reactions = [] };
}

/// <summary>The selected work item's discussion: its newest comments, newest first, and how many it has in all.</summary>
/// <param name="Comments">At most <see cref="LoadWorkItemDiscussion.MaxComments"/>, newest first, deleted ones left out.</param>
/// <param name="Total">How many comments it has (Azure DevOps's <c>totalCount</c>; the comments read when it gives none).</param>
public sealed record WorkItemDiscussion(IReadOnlyList<WorkItemCommentSnapshot> Comments, int Total)
{
    /// <summary>How many comments were not read: the "N more in the browser" line.</summary>
    public int NotShown => Math.Max(0, Total - Comments.Count);

    /// <summary>The number of the read, taken before it began (<see cref="ReadMarks.Take"/>).</summary>
    public long Read { get; init; }
}

/// <summary>
/// Reads the selected work item's discussion: one Comments - Get Comments call (api-version 7.2-preview.4, with the reactions), the newest
/// <see cref="MaxComments"/> newest first, as the work item form shows its discussion.
/// </summary>
public static class LoadWorkItemDiscussion
{
    /// <summary>The most comments read and shown; the rest are a "N more in the browser" line.</summary>
    public const int MaxComments = 50;

    public static async Task<WorkItemDiscussion> RunAsync(ActiveConnection connection, int id, CancellationToken cancellationToken, string? project = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var read = ReadMarks.Take();

        // Comments are read through the item's own project.
        var list = await connection.WorkItems.ListCommentsAsync(project ?? connection.Project, id, MaxComments, cancellationToken);
        return Map(list) with { Read = read };
    }

    public static WorkItemDiscussion Map(WorkItemCommentList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var read = (list.Comments ?? []).Where(c => c is not null).ToList();
        var comments = read
            .Where(c => !c.IsDeleted)
            .Select(Map)
            .DistinctBy(c => c.Id)
            .ToList();
        var deleted = read.Count - comments.Count;
        return new WorkItemDiscussion(comments, Math.Max(comments.Count, (list.TotalCount ?? read.Count) - deleted));
    }

    public static WorkItemCommentSnapshot Map(WorkItemComment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        var by = comment.CreatedBy;
        var name = string.IsNullOrWhiteSpace(by?.DisplayName) ? "Someone" : by!.DisplayName!;
        var author = new PersonKey(
            Guid.TryParse(by?.Id, out var id) && id != Guid.Empty ? id.ToString("D") : null,
            name,
            by?.IsContainer == true,
            string.IsNullOrWhiteSpace(by?.Descriptor) ? null : by!.Descriptor);
        return new WorkItemCommentSnapshot(
            comment.EffectiveId,
            comment.Version,
            author,
            comment.CreatedDate,
            WorkItemText.Of(comment.Text, comment.Format),
            comment.Text ?? string.Empty)
        {
            Reactions = CommentReactions.Map(comment.Reactions),
        };
    }
}
