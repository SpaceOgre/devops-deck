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

/// <summary>A comment written and not published: kept on this computer only (<see cref="CommentDraftStore"/>).</summary>
public sealed record CommentDraft
{
    public required Guid Id { get; init; }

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
    /// What was sent, to find it again among the threads while <see cref="CommentDraftState.Unknown"/>. Kept with
    /// <see cref="SentAt"/> when the user makes it a draft again: publishing looks for it once more before it sends.
    /// </summary>
    public string? SentText { get; init; }

    public DateTimeOffset? SentAt { get; init; }

    /// <summary>The first line it was sent with, which may be another than the one it was written on.</summary>
    public int? SentLine { get; init; }

    /// <summary>It was sent as a comment on the file, not on its lines.</summary>
    public bool SentOnFile { get; init; }

    /// <summary>Comments with the same text that are not this one: there before it was sent, or what another draft became.</summary>
    public IReadOnlyList<SentComment>? NotThis { get; init; }

    /// <summary>
    /// <see cref="NotThis"/> has all of them: the threads were read just before the sending, and nothing with the same text
    /// was sent since without its number being known. Only then can a comment be told to be this one.
    /// </summary>
    public bool KnowsOthers { get; init; }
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
