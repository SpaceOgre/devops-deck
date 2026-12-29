using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Sync;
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
/// Liking a comment of a pull request, and taking it back: a tap sends, with no question (<see cref="TapAsync"/>). What is shown
/// changes when Azure DevOps has accepted it, and then the comments are read again, in one request. Without an answer nothing is
/// sent again until the comments were read after it.
/// </summary>
public sealed class CommentLikes
{
    private readonly SendStep _send;
    private readonly ActiveConnection _connection;
    private readonly HashSet<(int PullRequest, int Thread, int Comment)> _sending = [];

    // Those that may have arrived, and since when: a read begun after that says how it is.
    private readonly Dictionary<(int PullRequest, int Thread, int Comment), long> _unheard = [];

    internal CommentLikes(SendStep send, ActiveConnection connection)
    {
        _send = send;
        _connection = connection;
    }

    /// <summary>One has ended.</summary>
    internal event Action<LikeEnd, SendResult>? Ended;

    /// <summary>False when what the app knows of the token says that it may not: then there is no thumb.</summary>
    internal Func<bool> MayWriteThreads { get; set; } = static () => true;

    internal OnItsWay? OnItsWay { get; private set; }

    /// <summary>What <paramref name="comment"/> shows of its likes.</summary>
    public LikeThumb Of(PullRequestPage page, ThreadComment comment)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(comment);
        var me = _connection.UserId;
        var isMine = PullRequestRules.IsLikedBy(comment.Likes, me);
        var canTap = page.Details.Value is { Snapshot: var pr } && MayWriteThreads() && CommentLikeRules.Check(pr, comment.Likes, me, removes: isMine).CanRun;
        return new LikeThumb(comment.Likes.Count, isMine, canTap);
    }

    /// <summary>
    /// The person tapped the thumb. It does nothing while another write is on its way. After one without an answer it first reads the
    /// comments, and sends nothing.
    /// </summary>
    public async Task TapAsync(PullRequestPage page, int threadId, int commentId)
    {
        ArgumentNullException.ThrowIfNull(page);
        var key = (page.Id, threadId, commentId);
        if (page.Details.Value is not { Snapshot: var pr } details
            || details.Threads.FirstOrDefault(t => t.Id == threadId)?.Comments.FirstOrDefault(c => c.Id == commentId) is not { } comment
            || Of(page, comment) is not { CanTap: true, IsMine: var removes }
            || _sending.Contains(key) || _send.IsBusy)
        {
            return;
        }

        if (_unheard.TryGetValue(key, out var since))
        {
            if (details.Read < since)
            {
                await page.ReadThreadsAsync();
                return;
            }

            _unheard.Remove(key);
        }

        var me = _connection.UserId!.Value;
        var what = removes ? "like removal" : "like";
        _sending.Add(key);
        OnItsWay = new(new object(), $"Your {what} on !{page.Id} is being sent.", $"It is not known whether your {what} on !{page.Id} was sent.");
        SendResult? result;
        try
        {
            result = await _send.LikeCommentAsync(pr.RepositoryId, page.Id, threadId, commentId, removes);
        }
        finally
        {
            _sending.Remove(key);
            OnItsWay = null;
        }

        if (result is null)
        {
            return;
        }

        if (result.Outcome == SendOutcome.Sent)
        {
            page.ChangeComment(threadId, commentId, c => c with { Likes = With(c.Likes, me, isLiked: !removes) });
        }
        else if (result.Outcome == SendOutcome.MayHaveBeenSent)
        {
            _unheard[key] = ReadMarks.Take();
        }

        Ended?.Invoke(new LikeEnd(page.Id, removes), result);
        if (result.Outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile)
        {
            await page.ReadThreadsAsync();
        }
    }

    private IReadOnlyList<PersonKey> With(IReadOnlyList<PersonKey> likes, Guid me, bool isLiked) =>
        PullRequestRules.IsLikedBy(likes, me) == isLiked ? likes
        : isLiked ? [.. likes, new(me.ToString(), _connection.UserName ?? "you", Descriptor: _connection.UserDescriptor)]
        : [.. likes.Where(p => !PersonKey.IsSame(p.Id, me))];
}
