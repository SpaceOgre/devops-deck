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
/// changes when Azure DevOps has accepted it, and then the comments are read again, in one request. Likes of several comments go
/// one after the other. Without an answer nothing is sent again until the comments were read after it.
/// </summary>
public sealed class CommentLikes
{
    private readonly SendStep _send;
    private readonly ActiveConnection _connection;

    // Waiting for their turn, or on their way.
    private readonly HashSet<(int PullRequest, int Thread, int Comment)> _sending = [];

    // What Azure DevOps took, and since when: comments read before that do not have it, whichever page holds them.
    private readonly Dictionary<(int PullRequest, int Thread, int Comment), (bool IsLiked, Guid Me, long Since)> _accepted = [];

    // Those that may have arrived, and since when: a read begun after that says how it is.
    private readonly Dictionary<(int PullRequest, int Thread, int Comment), long> _unheard = [];

    // The pull requests whose comments are being read for a like.
    private readonly HashSet<int> _reading = [];
    private Task _turn = Task.CompletedTask;

    internal CommentLikes(SendStep send, ActiveConnection connection)
    {
        _send = send;
        _connection = connection;
    }

    /// <summary>A thumb may show something else now: Azure DevOps took one, which no page was read again for yet.</summary>
    public event Action? Changed;

    /// <summary>One has ended, or it is still not known how one did.</summary>
    internal event Action<LikeEnd, SendResult>? Ended;

    internal OnItsWay? OnItsWay { get; private set; }

    /// <summary>What <paramref name="comment"/> of <paramref name="threadId"/> shows of its likes, as the page holds it now.</summary>
    public LikeThumb Of(PullRequestPage page, int threadId, ThreadComment comment)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(comment);
        var me = _connection.UserId;
        var likes = _accepted.TryGetValue((page.Id, threadId, comment.Id), out var taken) && taken.Me == me && !(page.Details.Value?.Read > taken.Since)
            ? With(comment.Likes, taken.Me, taken.IsLiked)
            : comment.Likes;
        var isMine = PullRequestRules.IsLikedBy(likes, me);
        var canTap = page.Details.Value is { Snapshot: var pr } && CommentLikeRules.Check(pr, likes, me, removes: isMine).CanRun;
        return new LikeThumb(likes.Count, isMine, canTap);
    }

    /// <summary>
    /// The person tapped the thumb. It does nothing while one of this comment waits or is on its way. After one without an answer it
    /// first reads the comments, and sends nothing.
    /// </summary>
    public async Task TapAsync(PullRequestPage page, int threadId, int commentId)
    {
        ArgumentNullException.ThrowIfNull(page);
        var key = (page.Id, threadId, commentId);
        if (page.Details.Value is not { Snapshot: var pr } details
            || details.Threads.FirstOrDefault(t => t.Id == threadId)?.Comments.FirstOrDefault(c => c.Id == commentId) is not { } comment
            || Of(page, threadId, comment) is not { CanTap: true, IsMine: var removes }
            || _sending.Contains(key))
        {
            return;
        }

        if (_unheard.TryGetValue(key, out var since))
        {
            if (details.Read < since)
            {
                await LookAsync(page, since, removes);
                return;
            }

            _unheard.Remove(key);
        }

        var me = _connection.UserId!.Value;
        var what = removes ? "like removal" : "like";
        _sending.Add(key);
        OnItsWay ??= new(new object(), $"Your {what} on !{page.Id} is being sent.", $"It is not known whether your {what} on !{page.Id} was sent.");
        var before = _turn;
        var turn = new TaskCompletionSource();
        _turn = turn.Task;
        SendResult result;
        try
        {
            await before;

            // Null: another kind of write is on its way.
            result = await _send.LikeCommentAsync(pr.RepositoryId, page.Id, threadId, commentId, removes)
                ?? new SendResult(SendOutcome.NotSent, "Something else was being sent. Tap again.");
            if (result.Outcome == SendOutcome.Sent)
            {
                _accepted[key] = (!removes, me, ReadMarks.Take());
            }
            else if (result.Outcome == SendOutcome.MayHaveBeenSent)
            {
                _unheard[key] = ReadMarks.Take();
            }
        }
        finally
        {
            _sending.Remove(key);
            if (_sending.Count == 0)
            {
                OnItsWay = null;
            }

            turn.SetResult();
        }

        Changed?.Invoke();
        Ended?.Invoke(new LikeEnd(page.Id, removes), result);
        if (result.Outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile)
        {
            _reading.Add(page.Id);
            try
            {
                await page.ReadThreadsAsync();
            }
            finally
            {
                _reading.Remove(page.Id);
            }
        }
    }

    // One read at a time, and it is said when the answer is still not there.
    private async Task LookAsync(PullRequestPage page, long since, bool removes)
    {
        if (!_reading.Add(page.Id))
        {
            return;
        }

        try
        {
            await page.ReadThreadsAsync();
        }
        finally
        {
            _reading.Remove(page.Id);
        }

        if (!(page.Details.Value?.Read > since))
        {
            var what = removes ? "your like removal" : "your like";
            Ended?.Invoke(new LikeEnd(page.Id, removes), new SendResult(SendOutcome.MayHaveBeenSent, $"It is still not known whether {what} on !{page.Id} was sent: the comments could not be read."));
        }
    }

    private IReadOnlyList<PersonKey> With(IReadOnlyList<PersonKey> likes, Guid me, bool isLiked) =>
        PullRequestRules.IsLikedBy(likes, me) == isLiked ? likes
        : isLiked ? [.. likes, new(me.ToString(), _connection.UserName ?? "you", Descriptor: _connection.UserDescriptor)]
        : [.. likes.Where(p => !PersonKey.IsSame(p.Id, me))];
}
