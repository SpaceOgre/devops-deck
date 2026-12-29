namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// One comment of a work item's discussion (Comments - Get Comments, <c>Comment</c>, api-version 7.2-preview.4).
/// </summary>
/// <param name="Id">
/// The comment's id as the schema names it (<c>id</c>); the documented samples send <c>commentId</c> instead
/// (<see cref="CommentId"/>), so <see cref="EffectiveId"/> reads either.
/// </param>
/// <param name="Text">The text as written: Markdown or HTML, as <paramref name="Format"/> says.</param>
/// <param name="Format">The text's format, <c>markdown</c> or <c>html</c> (documented enum <c>CommentFormat</c>); null when not sent.</param>
/// <param name="CreatedBy">Who wrote it.</param>
/// <param name="CreatedDate">When it was written.</param>
/// <param name="ModifiedDate">When it was last changed.</param>
/// <param name="IsDeleted">Whether it was deleted.</param>
public sealed record WorkItemComment(
    int Id,
    string? Text,
    string? Format,
    IdentityRef? CreatedBy,
    DateTimeOffset? CreatedDate,
    DateTimeOffset? ModifiedDate,
    bool IsDeleted)
{
    /// <summary>The comment's version: it changes with every edit.</summary>
    public int Version { get; init; }

    /// <summary>The comment's id as the documented samples send it (<c>commentId</c>).</summary>
    public int? CommentId { get; init; }

    /// <summary>The comment's reactions, one per kind (only with <c>$expand=reactions</c>); null when not sent.</summary>
    public IReadOnlyList<WorkItemCommentReaction>? Reactions { get; init; }

    /// <summary>The comment's id: <c>commentId</c> when sent, else <c>id</c>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int EffectiveId => CommentId is > 0 and var id ? id : Id;
}

/// <summary>One kind of reaction on a comment (<c>CommentReaction</c>): how many gave it and whether the signed-in user did. No names.</summary>
/// <param name="Type">The kind as sent: <c>like</c>, <c>dislike</c>, <c>heart</c>, <c>hooray</c>, <c>smile</c> or <c>confused</c>.</param>
/// <param name="Count">How many gave it.</param>
/// <param name="IsCurrentUserEngaged">The signed-in user is one of them.</param>
public sealed record WorkItemCommentReaction(string? Type, int Count, bool IsCurrentUserEngaged);

/// <summary>One page of a work item's comments (<c>CommentList</c>).</summary>
/// <param name="TotalCount">How many comments the work item has in all.</param>
/// <param name="Count">How many came in this page.</param>
/// <param name="Comments">The comments of this page, in the order asked for.</param>
/// <param name="ContinuationToken">The token of the next page; null on the last.</param>
public sealed record WorkItemCommentList(int? TotalCount, int? Count, IReadOnlyList<WorkItemComment>? Comments, string? ContinuationToken);

/// <summary>The body of a new comment (<c>CommentCreate</c>): <c>{ "text": "…" }</c>.</summary>
/// <param name="Text">The comment's text, in the format the request's <c>format</c> names.</param>
public sealed record WorkItemCommentCreate(string Text);
