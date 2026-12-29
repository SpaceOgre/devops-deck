using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.Phone.Writing;

/// <summary>What a comment on a work item shows of its reactions.</summary>
/// <param name="Reactions">Those it has, in the order both apps show them.</param>
/// <param name="CanTap">They can be given and taken back; else the counts alone.</param>
public sealed record ShownReactions(IReadOnlyList<CommentReaction> Reactions, bool CanTap);

/// <summary>Which work item a reaction that has ended was on, which one, and whether it took it back.</summary>
public sealed record ReactionEnd(int WorkItem, ReactionKind Kind, bool Removes);

/// <summary>
/// Reacting to a comment on a work item, and taking it back: a tap sends, with no question (<see cref="TapAsync"/>), as
/// <see cref="Taps{TKey}"/> does it.
/// </summary>
public sealed class ReactionTaps
{
    private readonly SendStep _send;
    private readonly Taps<(int WorkItem, int Comment, ReactionKind Kind)> _taps;

    internal ReactionTaps(SendStep send, TapQueue queue)
    {
        _send = send;
        _taps = new(queue);
        _taps.Accepted += () => Changed?.Invoke();
        _taps.Ended += (tap, result) => Ended?.Invoke(new ReactionEnd(tap.Page, tap.Key.Kind, !tap.Gives), result);
    }

    /// <summary>A comment may show something else now: Azure DevOps took one, which was not read again yet.</summary>
    public event Action? Changed;

    /// <summary>One has ended, or it is still not known how one did.</summary>
    internal event Action<ReactionEnd, SendResult>? Ended;

    /// <summary>A reaction's name as it stands inside a sentence.</summary>
    internal static string Said(ReactionKind kind) => CommentReactions.Name(kind) is var name ? $"{char.ToLowerInvariant(name[0])}{name[1..]}" : string.Empty;

    /// <summary>What <paramref name="comment"/> shows of its reactions, as <paramref name="page"/> holds it now.</summary>
    public ShownReactions Of(WorkItemPage page, WorkItemCommentSnapshot comment)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(comment);
        var reactions = comment.Reactions;
        foreach (var kind in CommentReactions.Kinds)
        {
            if (_taps.Taken((page.Id, comment.Id, kind), page.Discussion.Value?.Read) is { } given)
            {
                reactions = CommentReactions.With(reactions, kind, given);
            }
        }

        // Deleted comments are not read at all.
        var canTap = page.Read.Value is not null && CommentReactions.Check(isDeleted: false, page.OtherProject).CanRun;
        return new ShownReactions(reactions, canTap);
    }

    /// <summary>The person tapped a reaction of a comment, on its chip or among the six.</summary>
    public async Task TapAsync(WorkItemPage page, int commentId, ReactionKind kind)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.Discussion.Value?.Comments.FirstOrDefault(c => c.Id == commentId) is not { } comment
            || Of(page, comment) is not { CanTap: true, Reactions: var reactions })
        {
            return;
        }

        var removes = CommentReactions.IsMine(reactions, kind);
        var what = $"your {Said(kind)}{(removes ? " removal" : string.Empty)} on work item {page.Id}";
        await _taps.RunAsync(new(
            (page.Id, commentId, kind),
            page.Id,
            !removes,
            new(new object(), $"{char.ToUpperInvariant(what[0])}{what[1..]} is being sent.", $"It is not known whether {what} was sent."),
            $"It is still not known whether {what} was sent: the comments could not be read.",
            () => page.Discussion.Value?.Read,
            page.ReadCommentsAsync,
            () => _send.ReactAsync(page.Id, commentId, kind, !removes)));
    }
}
