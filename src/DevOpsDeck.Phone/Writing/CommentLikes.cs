using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>What a comment shows of its likes.</summary>
/// <param name="Count">How many like it.</param>
/// <param name="IsMine">The signed-in person is one of them.</param>
/// <param name="CanTap">There is a thumb to tap; else the count alone.</param>
public sealed record LikeThumb(int Count, bool IsMine, bool CanTap)
{
    /// <summary>What a screen reader says.</summary>
    public string Name
    {
        get
        {
            var count = Count == 0 ? string.Empty : WordText.Count(Count, "like");
            return !CanTap ? count : Count == 0 ? "Like" : $"{(IsMine ? "Remove your like" : "Like")}, {count}";
        }
    }
}

/// <summary>Which pull request a like that has ended was on, and whether it took one back.</summary>
public sealed record LikeEnd(int PullRequest, bool Removes);

/// <summary>
/// Liking a comment of a pull request, and taking it back: a tap sends, with no question (<see cref="TapAsync"/>), as
/// <see cref="Taps{TKey}"/> does it.
/// </summary>
public sealed class CommentLikes
{
    private readonly SendStep _send;
    private readonly ActiveConnection _connection;
    private readonly Taps<(int PullRequest, int Thread, int Comment)> _taps;

    internal CommentLikes(SendStep send, ActiveConnection connection, TapQueue queue)
    {
        _send = send;
        _connection = connection;
        _taps = new(queue);
        _taps.Accepted += () => Changed?.Invoke();
        _taps.Ended += (tap, result) => Ended?.Invoke(new LikeEnd(tap.Page, !tap.Gives), result);
    }

    /// <summary>A thumb may show something else now: Azure DevOps took one, which no page was read again for yet.</summary>
    public event Action? Changed;

    /// <summary>One has ended, or it is still not known how one did.</summary>
    internal event Action<LikeEnd, SendResult>? Ended;

    /// <summary>What <paramref name="comment"/> of <paramref name="threadId"/> shows of its likes, as the page holds it now.</summary>
    public LikeThumb Of(PullRequestPage page, int threadId, ThreadComment comment)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(comment);
        var me = _connection.UserId;
        var likes = me is { } id && _taps.Taken((page.Id, threadId, comment.Id), page.Details.Value?.Read) is { } isLiked
            ? With(comment.Likes, id, isLiked)
            : comment.Likes;
        var isMine = PullRequestRules.IsLikedBy(likes, me);
        var canTap = page.Details.Value is { Snapshot: var pr } && CommentLikeRules.Check(pr, likes, me, removes: isMine).CanRun;
        return new LikeThumb(likes.Count, isMine, canTap);
    }

    /// <summary>The person tapped the thumb.</summary>
    public async Task TapAsync(PullRequestPage page, int threadId, int commentId)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.Details.Value is not { Snapshot: var pr } details
            || details.Threads.FirstOrDefault(t => t.Id == threadId)?.Comments.FirstOrDefault(c => c.Id == commentId) is not { } comment
            || Of(page, threadId, comment) is not { CanTap: true, IsMine: var removes })
        {
            return;
        }

        var what = removes ? "like removal" : "like";
        await _taps.RunAsync(new(
            (page.Id, threadId, commentId),
            page.Id,
            !removes,
            new(new object(), $"Your {what} on !{page.Id} is being sent.", $"It is not known whether your {what} on !{page.Id} was sent."),
            $"It is still not known whether your {what} on !{page.Id} was sent: the comments could not be read.",
            () => page.Details.Value?.Read,
            page.ReadThreadsAsync,
            () => _send.LikeCommentAsync(pr.RepositoryId, page.Id, threadId, commentId, removes)));
    }

    private IReadOnlyList<PersonKey> With(IReadOnlyList<PersonKey> likes, Guid me, bool isLiked) =>
        PullRequestRules.IsLikedBy(likes, me) == isLiked ? likes
        : isLiked ? [.. likes, new(me.ToString(), _connection.UserName ?? "you", Descriptor: _connection.UserDescriptor)]
        : [.. likes.Where(p => !PersonKey.IsSame(p.Id, me))];
}
