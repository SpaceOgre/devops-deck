using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Edit of the signed-in person's own comments and of the description, for the pull request a pane shows
/// (<see cref="PullRequestComments.Editing"/>). Each reads the whole text by its own request before its dialog opens.
/// </summary>
public sealed partial class PullRequestEditing
{
    private readonly PullRequestDetailViewModel _pane;
    private readonly IPullRequestDetailHost _lists;
    private readonly ActionPipeline _actions;
    private readonly PullRequestMentions _mentions;
    private readonly BoundActions<PullRequestSnapshot> _bound;

    internal PullRequestEditing(PullRequestDetailViewModel pane, IPullRequestDetailHost lists, ActionPipeline actions, PullRequestMentions mentions)
    {
        _pane = pane;
        _lists = lists;
        _actions = actions;
        _mentions = mentions;
        _bound = new BoundActions<PullRequestSnapshot>(actions, () => _pane.Selected?.Snapshot, pane.Selection.Claim, () => _lists.Connection);
        DescriptionAction = _bound.Add(PullRequestActions.EditDescription, EditPullRequestDescription.Check, OpenDescriptionAsync);
    }

    /// <summary>Edits the description.</summary>
    public BoundAction DescriptionAction { get; }

    /// <summary>Whether <paramref name="comment"/> of the pull request shown has a pencil.</summary>
    public bool CanEdit(ThreadComment comment) =>
        _pane.Selected?.Snapshot is { } pr && PullRequestRules.Closed(pr) is null && EditPullRequestComment.IsMine(comment, _lists.Connection.UserId);

    /// <summary>What applies to the pull request changed.</summary>
    internal void Refresh() => _bound.Refresh();

    // The pencil of a comment.
    [RelayCommand]
    private void EditComment(ThreadCommentRow? row)
    {
        if (row is not null)
        {
            Start(row.ThreadId, row.Id);
        }
    }

    /// <summary>Opens the edit of a comment that is shown; false when it is not shown, or <see cref="DialogEdit.Start"/> says no.</summary>
    public bool Start(int thread, int comment)
    {
        if (_pane.Comments.CommentOf(thread, comment) is not { } subject || _pane.Selected is not { } row)
        {
            return false;
        }

        var connection = _lists.Connection;
        return _actions.Editing.Start(
            EditPullRequestComment.Check(subject, connection.UserId),
            new EditOpening(
                EditPullRequestComment.KeyOf(connection, subject.PullRequest.Id, thread, comment),
                "your comment",
                connection,
                ct => PullRequestTexts.CommentAsync(connection, subject.PullRequest, thread, comment, ct),
                began => EditPullRequestComment.Create(connection, subject, began, _pane.RefreshOf(row), _mentions.PeopleOnly, _pane.MentionLookup(), NamesFor(row, connection)),
                () => IsShown(row, connection)),
            _pane.Selection.Claim);
    }

    /// <summary>Starts by <c>--action</c> or the palette; null for a name that is none of these.</summary>
    internal bool? StartAction(string name)
    {
        if (PullRequestActions.EditDescription.Is(name))
        {
            return _bound.Start(name);
        }

        if (PullRequestActions.EditComment.Is(name))
        {
            // The newest own comment of the selected thread.
            return _pane.Comments.SelectedThread?.Thread is { } thread && thread.Comments.LastOrDefault(CanEdit) is { } own && Start(thread.Id, own.Id);
        }

        return name.StartsWith(PullRequestActions.EditComment.Name + ":", StringComparison.OrdinalIgnoreCase)
            ? name.Split(':') is [_, var t, var c]
                && int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var threadId)
                && int.TryParse(c, NumberStyles.None, CultureInfo.InvariantCulture, out var commentId)
                && Start(threadId, commentId)
            : null;
    }

    private Task<ActionRequest?> OpenDescriptionAsync(PullRequestSnapshot pr)
    {
        var (connection, row) = (_lists.Connection, _pane.Selected!);
        return _actions.Editing.OpenAsync(new EditOpening(
            EditPullRequestDescription.KeyOf(connection, pr.Id),
            "the description",
            connection,
            ct => PullRequestTexts.DescriptionAsync(connection, pr, ct),
            began => EditPullRequestDescription.Create(
                connection, pr, began, row.ShowSaved, _pane.RefreshOf(row), _mentions.PeopleOnly, _pane.MentionLookup(), NamesFor(row, connection)),
            () => IsShown(row, connection)));
    }

    // The names of people only a changed text mentions: one request for all of them, for this pane's texts too.
    private Func<IReadOnlyList<Guid>, Task> NamesFor(PullRequestRowViewModel row, ActiveConnection connection) => async people =>
    {
        if (await MentionedPeople.ReadAsync(connection, people, [], _actions.Log, CancellationToken.None))
        {
            _pane.ShowMentions(row);
        }
    };

    private bool IsShown(PullRequestRowViewModel row, ActiveConnection connection) =>
        ReferenceEquals(row, _pane.Selected) && _pane.Selection.IsShown && ReferenceEquals(connection, _lists.Connection);

    /// <summary>The threads (and the list's row) were read again: an open edit hears of its text there.</summary>
    internal void Read(PullRequestRowViewModel row)
    {
        if (_actions.Editing.OpenKey is not { } open || row.Snapshot is not { } pr)
        {
            return;
        }

        var connection = _lists.Connection;
        if (open == EditPullRequestDescription.KeyOf(connection, pr.Id))
        {
            // The list's may be cut: only its beginning says anything then.
            _actions.Editing.Listed(open, pr.MayBeTruncated ? new TextBeginning(pr.Description) : new TextFound(pr.Description));
        }
        else if (row.Threads is { } threads && open.StartsWith(FormattableString.Invariant($"{connection.ProjectUrl} {connection.UserId} !{pr.Id} "), StringComparison.Ordinal))
        {
            var shown = threads.SelectMany(t => t.Comments.Select(c => (Key: EditPullRequestComment.KeyOf(connection, pr.Id, t.Id, c.Id), c.Content)));
            _actions.Editing.Listed(open, shown.FirstOrDefault(c => c.Key == open) is { Key: not null } found ? new TextFound(found.Content) : new TextNotListed());
        }
    }
}
