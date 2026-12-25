using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.Phone.Writing;

/// <summary>Somebody else wrote it.</summary>
public sealed record NotOwn;

/// <summary>An own comment that is not changed here, and there is nothing to say about it.</summary>
public sealed record OwnOnly;

/// <summary>An own comment that only the browser can change.</summary>
/// <param name="Reason">Why, a whole sentence.</param>
public sealed record OwnInBrowser(string Reason);

/// <summary>An own comment that can be changed, or whose change was begun.</summary>
/// <param name="Screen">Where.</param>
/// <param name="IsBegun">A text is kept that was not saved.</param>
public sealed record OwnEdit(CommentScreen Screen, bool IsBegun)
{
    public string Text => IsBegun ? "Go on editing" : "Edit";

    /// <summary>What a screen reader says.</summary>
    public string Name => IsBegun ? "Go on editing your comment, it is not saved" : "Edit your comment";
}

/// <summary>What the signed-in person can do with a comment.</summary>
public union CommentOwner(NotOwn, OwnOnly, OwnInBrowser, OwnEdit);

/// <summary>
/// The signed-in person's comments, by their id and never by a name, and the way to change them. A change that was begun stays in
/// reach, also where nothing can be saved any more.
/// </summary>
public sealed class OwnComments
{
    private readonly ActiveConnection _connection;
    private readonly KeptTexts _texts;
    private readonly Func<CommentScreen, KeptFor> _keptFor;

    internal OwnComments(ActiveConnection connection, KeptTexts texts, Func<CommentScreen, KeptFor> keptFor) =>
        (_connection, _texts, _keptFor) = (connection, texts, keptFor);

    /// <summary>A comment on a work item.</summary>
    public CommentOwner Of(WorkItemPage page, WorkItemCommentSnapshot comment)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(comment);
        var screen = new CommentScreen(CommentOn.WorkItem, page.Id, new OwnComment(comment.Id));
        return !WorkItemCommentText.IsMine(comment, _connection.UserId) ? new NotOwn()
            : IsBegun(screen) ? new OwnEdit(screen, IsBegun: true)
            : page.Read.Value is null || page.OtherProject is not null ? new OwnOnly()
            : WorkItemCommentText.Check(comment) is { CanRun: false, Reason: var reason } ? new OwnInBrowser(reason!)
            : new OwnEdit(screen, IsBegun: false);
    }

    /// <summary>A comment on a pull request. Only one on the pull request itself is changed here, as only those are written here.</summary>
    public CommentOwner Of(PullRequestPage page, PullRequestThread thread, ThreadComment comment)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(thread);
        ArgumentNullException.ThrowIfNull(comment);
        var screen = new CommentScreen(CommentOn.PullRequest, page.Id, new OwnComment(comment.Id, thread.Id));
        return !PullRequestTexts.IsMine(comment, _connection.UserId) ? new NotOwn()
            : IsBegun(screen) ? new OwnEdit(screen, IsBegun: true)
            : thread.Location is null && page.Details.Value is { Snapshot: var pr } && PullRequestTexts.Check(pr, comment, _connection.UserId).CanRun ? new OwnEdit(screen, IsBegun: false)
            : new OwnOnly();
    }

    /// <summary>The changes that were begun on an item, of comments that <paramref name="shown"/> does not have: they were deleted, or are not in sight.</summary>
    /// <param name="item">The item, as for a new comment on it.</param>
    /// <param name="shown">The comments in sight.</param>
    public IReadOnlyList<OwnEdit> NotInSight(CommentScreen item, IEnumerable<OwnComment> shown) =>
        [.. _texts.EditsOn(_keptFor(item)).Except(shown).Select(e => new OwnEdit(item with { Edit = e }, IsBegun: true))];

    /// <summary>The line for <see cref="NotInSight"/>.</summary>
    public static string NotInSightText(int count) =>
        $"You began to change {(count == 1 ? "a comment that is" : $"{WordText.Count(count, "comment")} that are")} not shown here.";

    private bool IsBegun(CommentScreen screen) => _texts.Find(_keptFor(screen)) is not null;
}
