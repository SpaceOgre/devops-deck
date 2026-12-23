using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Drafts;

/// <summary>What a draft becomes when it is published.</summary>
public enum CommentDraftKind
{
    /// <summary>A new comment on the pull request itself.</summary>
    New,

    /// <summary>A reply to a thread.</summary>
    Reply,

    /// <summary>A new comment on lines of a file.</summary>
    Line,
}

/// <summary>What is known of a draft's sending. Only <see cref="Kept"/> may be sent.</summary>
public enum CommentDraftState
{
    /// <summary>Not sent, or refused by Azure DevOps.</summary>
    Kept,

    /// <summary>On disk before the request goes out; gone once it is answered. Read from disk it is <see cref="Unknown"/>.</summary>
    Sending,

    /// <summary>Sent without a clear answer: it may have arrived. The app never sends it again by itself.</summary>
    Unknown,
}

/// <summary>A person chosen in a draft's text, where their <c>@Name</c> starts.</summary>
public sealed record DraftMention(int Start, Guid Id, string Name);

/// <summary>
/// The lines a draft is on, as its thread is anchored when it is sent, with the lines' text: how the app tells later
/// whether a newer push changed them.
/// </summary>
/// <param name="Text">The anchored lines whole, joined by a line feed; null when it was not known.</param>
/// <param name="IsUnique">The file had that text once when it was written: only then is one match in a newer version the same lines.</param>
public sealed record DraftLines(
    string FilePath,
    bool IsLeft,
    int StartLine,
    int StartOffset,
    int EndLine,
    int EndOffset,
    int ChangeTrackingId,
    int FirstIteration,
    int SecondIteration,
    string? Text,
    bool IsUnique = false);

/// <summary>A comment on Azure DevOps, by its thread and its number there.</summary>
public sealed record SentComment(int ThreadId, int CommentId);

/// <summary>One sending of a draft that may have arrived: how to find it again among the threads.</summary>
/// <param name="Text">What was sent, which may be another text than the draft has now.</param>
/// <param name="At">When.</param>
/// <param name="Kind">What it was sent as.</param>
/// <param name="ThreadId">The thread a reply went to.</param>
/// <param name="Line">The first line it was sent with, which may be another than the one it was written on.</param>
/// <param name="OnFile">It was sent as a comment on the file, not on its lines.</param>
/// <param name="NotThis">Comments with the same text that are not this one: there before it was sent, or what another draft became.</param>
/// <param name="KnowsOthers">
/// <paramref name="NotThis"/> has all of them: the threads were read just before the sending, and nothing with the same text
/// was sent since without its number being known. Only then can a comment be told to be this one.
/// </param>
public sealed record DraftSend(
    string Text,
    DateTimeOffset At,
    CommentDraftKind Kind,
    int? ThreadId,
    int? Line,
    bool OnFile,
    IReadOnlyList<SentComment> NotThis,
    bool KnowsOthers);

/// <summary>A comment written and not published: kept on this computer only (<see cref="CommentDraftStore"/>).</summary>
public sealed record CommentDraft
{
    public required Guid Id { get; init; }

    /// <summary>Who wrote it (the identity id): only they see it. Null when it was not known who was signed in.</summary>
    public Guid? AuthorId { get; init; }

    /// <summary>The project's name; the repository and the pull request say which it is on (a project can be renamed).</summary>
    public required string Project { get; init; }

    public required Guid RepositoryId { get; init; }

    public required int PullRequestId { get; init; }

    public required CommentDraftKind Kind { get; init; }

    /// <summary>The thread a reply is to.</summary>
    public int? ThreadId { get; init; }

    /// <summary>The thread in words (<c>Noor Sample on ExportWorker.cs, line 88</c>), for when it is gone.</summary>
    public string? ThreadName { get; init; }

    /// <summary>The lines of a <see cref="CommentDraftKind.Line"/> draft.</summary>
    public DraftLines? Lines { get; init; }

    /// <summary>The text as typed: a chosen person stands as <c>@Name</c> (<see cref="Mentions"/>).</summary>
    public required string Text { get; init; }

    public IReadOnlyList<DraftMention> Mentions { get; init; } = [];

    public required DateTimeOffset SavedAt { get; init; }

    public CommentDraftState State { get; init; }

    /// <summary>Why it was not taken the last time it was sent, or null.</summary>
    public string? Refusal { get; init; }

    /// <summary>
    /// The sendings that may have arrived, oldest first: the one going on, and each that got no clear answer. Kept through
    /// edits, later refusals and later sendings, until the comment is found or the draft is discarded, since each may still
    /// turn up: publishing looks for all of them before it sends.
    /// </summary>
    public IReadOnlyList<DraftSend> Sends { get; init; } = [];

    /// <summary>
    /// Whether <paramref name="me"/> sees it: their own, or one kept while it was not known who was signed in, which has to
    /// be saved again before it can be published.
    /// </summary>
    public bool IsFor(Guid? me) => AuthorId is null || AuthorId == me;
}

/// <summary>A connection's drafts on disk. A change an older version cannot read raises <see cref="CurrentVersion"/>.</summary>
internal sealed record DraftsFile(int Version, IReadOnlyList<CommentDraft>? Drafts)
{
    public const int CurrentVersion = 1;
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    WriteIndented = true)]
[JsonSerializable(typeof(DraftsFile))]
internal sealed partial class DraftsJsonContext : JsonSerializerContext;
