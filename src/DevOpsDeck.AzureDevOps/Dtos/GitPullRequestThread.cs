using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A comment thread on a pull request (<c>pullRequests/{id}/threads</c>).</summary>
/// <param name="Id">The thread id.</param>
/// <param name="Status">Active, pending, fixed, …; <see cref="CommentThreadStatus.Unknown"/> for system threads, which have none.</param>
/// <param name="IsDeleted">Whether the thread was deleted.</param>
/// <param name="Comments">The comments, first one first.</param>
/// <param name="Properties">The property bag; system threads carry <c>CodeReviewThreadType</c>.</param>
/// <param name="PublishedDate">When the thread was opened.</param>
public sealed record GitPullRequestCommentThread(
    int Id,
    CommentThreadStatus Status,
    bool IsDeleted,
    IReadOnlyList<GitPullRequestComment>? Comments,
    GitPullRequestThreadProperties? Properties,
    DateTimeOffset? PublishedDate)
{
    /// <summary>The file and lines the thread is on; null for a thread on the pull request itself.</summary>
    public CommentThreadContext? ThreadContext { get; init; }

    /// <summary>
    /// Which diff the thread was written on (<c>iterationContext</c>), the file's <c>changeTrackingId</c>, and, when Azure
    /// DevOps tracked it from where it was written, the criteria it was tracked with (<c>trackingCriteria</c>); null for
    /// a thread on the pull request itself.
    /// </summary>
    public GitPullRequestCommentThreadContext? PullRequestThreadContext { get; init; }

    /// <summary>When the thread last changed (a reply, a status).</summary>
    public DateTimeOffset? LastUpdatedDate { get; init; }

    /// <summary>
    /// "Set of identities related to this thread" (documented as <c>&lt;string, IdentityRef&gt;</c>; what the keys mean
    /// is not documented, so only the values are read): the people a mention in it may name.
    /// </summary>
    public IReadOnlyDictionary<string, IdentityRef>? Identities { get; init; }
}

/// <summary>One comment of a thread.</summary>
/// <param name="Id">The comment id within the thread.</param>
/// <param name="CommentType">Text for people, system for Azure DevOps's own notes.</param>
/// <param name="IsDeleted">Whether the comment was deleted.</param>
/// <param name="Author">Who wrote it.</param>
public sealed record GitPullRequestComment(int Id, CommentType CommentType, bool IsDeleted, IdentityRef? Author)
{
    /// <summary>The comment's text, Markdown.</summary>
    public string? Content { get; init; }

    /// <summary>The comment it answers (0 or absent for the first).</summary>
    public int ParentCommentId { get; init; }

    /// <summary>When it was written.</summary>
    public DateTimeOffset? PublishedDate { get; init; }

    /// <summary>
    /// "A list of the users who have liked this comment" (<c>usersLiked</c>, sent with every comment of a thread read);
    /// null when it is missing or null, which the app reads as no likes.
    /// </summary>
    public IReadOnlyList<IdentityRef?>? UsersLiked { get; init; }
}

/// <summary>
/// Where a thread sits in the pull request's files (<c>threadContext</c>): read from a thread, and sent with a new thread
/// on a line (a null side is left out of what is sent).
/// </summary>
/// <param name="FilePath">The file's path in the repository (<c>/src/Retry.cs</c>).</param>
/// <param name="RightFileStart">Its first character in the changed file, or null when it is on the original side only.</param>
/// <param name="LeftFileStart">Its first character in the original file.</param>
/// <param name="RightFileEnd">Its last character in the changed file.</param>
/// <param name="LeftFileEnd">Its last character in the original file.</param>
public sealed record CommentThreadContext(
    string? FilePath,
    CommentPosition? RightFileStart,
    CommentPosition? LeftFileStart,
    CommentPosition? RightFileEnd = null,
    CommentPosition? LeftFileEnd = null);

/// <summary>
/// A thread's <c>pullRequestThreadContext</c>: "details about what diffs were being viewed at the time of thread creation
/// and whether or not the thread has been tracked from that original diff" (Pull Request Threads, REST 7.1).
/// </summary>
/// <param name="ChangeTrackingId">The file's id across iterations, from the iteration's changes.</param>
/// <param name="IterationContext">The diff viewed when the thread was written.</param>
/// <param name="TrackingCriteria">Set when the thread was tracked from where it was written; null otherwise (and when sending).</param>
public sealed record GitPullRequestCommentThreadContext(
    int ChangeTrackingId,
    CommentIterationContext? IterationContext,
    CommentTrackingCriteria? TrackingCriteria = null);

/// <summary>The diff a thread was written on: the iterations on its left and right side.</summary>
/// <param name="FirstComparingIteration">The left side's iteration.</param>
/// <param name="SecondComparingIteration">The right side's iteration.</param>
public sealed record CommentIterationContext(int FirstComparingIteration, int SecondComparingIteration);

/// <summary>
/// How Azure DevOps tracked a thread from where it was written (<c>trackingCriteria</c>): the iterations it was tracked
/// to (greater than 0 when tracked), and the original file and positions. The thread's <c>threadContext</c> then holds
/// the tracked position (read so; the documentation implies it without saying it).
/// </summary>
public sealed record CommentTrackingCriteria(int FirstComparingIteration, int SecondComparingIteration)
{
    /// <summary>The file the thread was written on, when it was renamed since.</summary>
    public string? OrigFilePath { get; init; }

    public CommentPosition? OrigLeftFileStart { get; init; }

    public CommentPosition? OrigLeftFileEnd { get; init; }

    public CommentPosition? OrigRightFileStart { get; init; }

    public CommentPosition? OrigRightFileEnd { get; init; }
}

/// <summary>
/// A place in a file: the line from 1 and the character. The documentation says the offset "starts at 0", but its own
/// sample sends 1 for a line's first character, and the web does the same; the app reads and sends it from 1.
/// </summary>
/// <param name="Line">The line.</param>
/// <param name="Offset">The character on the line.</param>
public sealed record CommentPosition(int Line, int Offset);

/// <summary>
/// The body of <c>POST …/threads/{threadId}/comments</c>: a reply in a thread. <c>commentType</c> 1 is text; numbers as in
/// the documented examples.
/// </summary>
/// <param name="ParentCommentId">The comment answered (the thread's first comment, 1, for a reply to the thread).</param>
/// <param name="Content">The text, Markdown.</param>
/// <param name="CommentType">1: text.</param>
public sealed record CommentCreate(int ParentCommentId, string Content, int CommentType);

/// <summary>The body of <c>PATCH …/threads/{threadId}/comments/{commentId}</c>: only the text changes.</summary>
/// <param name="Content">The whole new text, Markdown.</param>
public sealed record CommentUpdate(string Content);

/// <summary>
/// The body of <c>POST …/threads</c>: a new thread with one comment and a status (1: active), on the pull request itself
/// (no contexts) or on lines of a file (<see cref="ThreadContext"/> and <see cref="PullRequestThreadContext"/>).
/// </summary>
/// <param name="Comments">Its first comment.</param>
/// <param name="Status">1: active.</param>
public sealed record ThreadCreate(IReadOnlyList<CommentCreate> Comments, int Status)
{
    /// <summary>The file and the lines; null (left out) for a thread on the pull request.</summary>
    public CommentThreadContext? ThreadContext { get; init; }

    /// <summary>The file's tracking id and the iterations compared; null (left out) for a thread on the pull request.</summary>
    public GitPullRequestCommentThreadContext? PullRequestThreadContext { get; init; }
}

/// <summary>The body of <c>PATCH …/threads/{threadId}</c> that sets a thread's status (1 active, 2 fixed, …).</summary>
/// <param name="Status">The <see cref="CommentThreadStatus"/> number.</param>
public sealed record ThreadStatusUpdate(int Status);

/// <summary>The thread properties the app reads; the rest are ignored.</summary>
/// <param name="CodeReviewThreadType">Set on threads Azure DevOps writes itself (votes, pushes, auto-complete).</param>
public sealed record GitPullRequestThreadProperties(
    [property: JsonPropertyName("CodeReviewThreadType")] ConnectionIdentityProperty? CodeReviewThreadType)
{
    /// <summary>
    /// On an <c>AutoCompleteUpdate</c> system thread: 1 when the update set auto-complete (rather than cancelled it). Its
    /// <c>$value</c> may come as a number or a string.
    /// </summary>
    [JsonPropertyName("CodeReviewAutoCompleteNowSet")]
    public ThreadPropertyValue? CodeReviewAutoCompleteNowSet { get; init; }

    /// <summary>On a <c>VoteUpdate</c> system thread: the id of the person who voted.</summary>
    [JsonPropertyName("CodeReviewVotedByTfId")]
    public ThreadPropertyValue? CodeReviewVotedByTfId { get; init; }

    /// <summary>On a <c>VoteUpdate</c> system thread: the vote given (10, 5, -5, -10, or 0 for a reset).</summary>
    [JsonPropertyName("CodeReviewVoteResult")]
    public ThreadPropertyValue? CodeReviewVoteResult { get; init; }
}

/// <summary>A thread property whose <c>$value</c> is a number or a string; <see cref="Text"/> gives either as text.</summary>
/// <param name="Value">The value as it came.</param>
public sealed record ThreadPropertyValue([property: JsonPropertyName("$value")] System.Text.Json.JsonElement Value)
{
    /// <summary>The value as text: a string as is, a number or boolean as written; null for anything else.</summary>
    public string? Text => Value.ValueKind switch
    {
        System.Text.Json.JsonValueKind.String => Value.GetString(),
        System.Text.Json.JsonValueKind.Number or System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False => Value.GetRawText(),
        _ => null,
    };
}

/// <summary>A thread's status. Numbers as in Azure DevOps's <c>CommentThreadStatus</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<CommentThreadStatus>))]
public enum CommentThreadStatus
{
    /// <summary>No status (system threads) or a value this client does not know.</summary>
    Unknown = 0,

    /// <summary>Open.</summary>
    Active = 1,

    /// <summary>Resolved as fixed.</summary>
    Fixed = 2,

    /// <summary>Resolved as won't fix.</summary>
    WontFix = 3,

    /// <summary>Closed.</summary>
    Closed = 4,

    /// <summary>Resolved as by design.</summary>
    ByDesign = 5,

    /// <summary>Waiting for something; still open.</summary>
    Pending = 6,
}

/// <summary>A comment's type. Numbers as in Azure DevOps's <c>CommentType</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<CommentType>))]
public enum CommentType
{
    /// <summary>A value this client does not know.</summary>
    Unknown = 0,

    /// <summary>Written by a person.</summary>
    Text = 1,

    /// <summary>A code change.</summary>
    CodeChange = 2,

    /// <summary>Written by Azure DevOps.</summary>
    System = 3,
}
