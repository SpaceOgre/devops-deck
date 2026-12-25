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

/// <summary>An own comment, or a text of a work item, that is not changed here, and there is nothing to say about it.</summary>
public sealed record OwnOnly;

/// <summary>One that only the browser can change.</summary>
/// <param name="Reason">Why, a whole sentence.</param>
public sealed record OwnInBrowser(string Reason);

/// <summary>One that can be changed, or whose change was begun.</summary>
/// <param name="Screen">Where.</param>
/// <param name="IsBegun">A text is kept that was not saved.</param>
public sealed record OwnEdit(CommentScreen Screen, bool IsBegun)
{
    public string Text => IsBegun ? "Go on editing" : "Edit";

    /// <summary>What a screen reader says.</summary>
    public string Name => $"{Text} {What}{(IsBegun ? ", it is not saved" : string.Empty)}";

    private string What => Screen switch
    {
        { Field: null } => "your comment",
        { On: CommentOn.PullRequest } => "the description",
        { Field: { } text } => $"the {WorkItemLongText.TitleOf(text)?.ToLowerInvariant() ?? "text"}",
    };
}

/// <summary>What the signed-in person can do with a comment, or a long text of a work item.</summary>
public union CommentOwner(NotOwn, OwnOnly, OwnInBrowser, OwnEdit);

/// <summary>
/// The signed-in person's comments, by their id and never by a name, and the way to change them. A change that was begun stays in
/// reach, also where nothing can be saved any more. The same for the long texts of a work item and the description of a pull request, which are nobody's own.
/// </summary>
public sealed class OwnComments
{
    private readonly ActiveConnection _connection;
    private readonly KeptTexts _texts;
    private readonly Func<CommentScreen, KeptFor> _keptFor;
    private readonly Func<bool> _mayChangePullRequests;

    internal OwnComments(ActiveConnection connection, KeptTexts texts, Func<CommentScreen, KeptFor> keptFor, Func<bool> mayChangePullRequests) =>
        (_connection, _texts, _keptFor, _mayChangePullRequests) = (connection, texts, keptFor, mayChangePullRequests);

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

    /// <summary>
    /// A long text of a work item. Only one that has words and that Azure DevOps marks as Markdown is changed here: the form of another
    /// would change for good.
    /// </summary>
    public CommentOwner Of(WorkItemPage page, string field, WorkItemText text)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(text);
        var screen = new CommentScreen(CommentOn.WorkItem, page.Id, Field: field);
        return IsBegun(screen) ? new OwnEdit(screen, IsBegun: true)
            : page.Read.Value is null || page.OtherProject is not null || text.IsEmpty ? new OwnOnly()
            : text is { Format: WorkItemTextFormat.Markdown, IsGuessed: false } ? new OwnEdit(screen, IsBegun: false)
            : new OwnInBrowser(WorkItemLongText.NotMarkdown);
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

    /// <summary>
    /// The description of a pull request, also an empty one: whoever made it, while it is open. Only with Change pull requests on: without it a
    /// change that was begun stays on the phone and shows again when it is on.
    /// </summary>
    public CommentOwner Of(PullRequestPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var screen = new CommentScreen(CommentOn.PullRequest, page.Id, Field: PullRequestDescription.Field);
        return !_mayChangePullRequests() ? new OwnOnly()
            : IsBegun(screen) ? new OwnEdit(screen, IsBegun: true)
            : page.Details.Value is { Snapshot: var pr } && PullRequestRules.Closed(pr) is null ? new OwnEdit(screen, IsBegun: false)
            : new OwnOnly();
    }

    /// <summary>The changes that were begun on an item, of comments that <paramref name="shown"/> does not have: they were deleted, or are not in sight.</summary>
    /// <param name="item">The item, as for a new comment on it.</param>
    /// <param name="shown">The comments in sight.</param>
    public IReadOnlyList<OwnEdit> NotInSight(CommentScreen item, IEnumerable<OwnComment> shown) =>
        [.. _texts.EditsOn(_keptFor(item)).Except(shown).Select(e => new OwnEdit(item with { Edit = e }, IsBegun: true))];

    /// <summary>The changes that were begun of long texts of a work item, or of a pull request's description, that <paramref name="shown"/> does not have.</summary>
    /// <param name="item">The item, as for a new comment on it.</param>
    /// <param name="shown">The fields in sight.</param>
    public IReadOnlyList<OwnEdit> TextsNotInSight(CommentScreen item, IEnumerable<string> shown) =>
        item.On == CommentOn.PullRequest && !_mayChangePullRequests() ? [] : [.. _texts.FieldsOn(_keptFor(item)).Except(shown).Select(f => new OwnEdit(item with { Field = f }, IsBegun: true))];

    /// <summary>The line for <see cref="NotInSight"/> and <see cref="TextsNotInSight"/>.</summary>
    public static string NotInSightText(IReadOnlyList<OwnEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        var one = edits.All(e => e.Screen.Field is null) ? "comment" : "text";
        return $"You began to change {(edits.Count == 1 ? $"a {one} that is" : $"{WordText.Count(edits.Count, one)} that are")} not shown here.";
    }

    private bool IsBegun(CommentScreen screen) => _texts.Find(_keptFor(screen)) is not null;
}
