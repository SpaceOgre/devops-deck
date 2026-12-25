using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;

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

    /// <summary>Opens the edit of a comment that is shown; false when it is not shown, not the person's own, or another action is open.</summary>
    public bool Start(int thread, int comment)
    {
        if (_pane.Comments.CommentOf(thread, comment) is not { } subject || _pane.Selected is not { } row)
        {
            return false;
        }

        if (_actions.IsBusy)
        {
            _actions.ReportBusy();
            return false;
        }

        if (EditPullRequestComment.Check(subject, _lists.Connection.UserId) is { CanRun: false } refused)
        {
            _actions.ReportFailure(refused.Reason ?? "This comment cannot be edited here.");
            return false;
        }

        _pane.Selection.Claim();
        _ = OpenCommentAsync(row, subject);
        return true;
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

    private async Task OpenCommentAsync(PullRequestRowViewModel row, CommentSubject subject)
    {
        var connection = _lists.Connection;
        var (pr, thread, comment) = (subject.PullRequest, subject.Thread.Id, subject.Comment.Id);
        var request = await _actions.Editing.OpenAsync(
            "your comment",
            ct => PullRequestTexts.CommentAsync(connection, pr, thread, comment, ct),
            began => EditPullRequestComment.Create(connection, subject, began, _pane.RefreshOf(row), _mentions.PeopleOnly, _pane.MentionLookup()),
            () => IsShown(row, connection));
        if (request is not null)
        {
            await _actions.RunAsync(request.On(connection));
        }
    }

    private Task<ActionRequest?> OpenDescriptionAsync(PullRequestSnapshot pr)
    {
        var (connection, row) = (_lists.Connection, _pane.Selected!);
        return _actions.Editing.OpenAsync(
            "the description",
            ct => PullRequestTexts.DescriptionAsync(connection, pr, ct),
            began => EditPullRequestDescription.Create(
                connection, pr, began, saved => row.FullDescription = saved, _pane.RefreshOf(row), _mentions.PeopleOnly, _pane.MentionLookup()),
            () => IsShown(row, connection));
    }

    private bool IsShown(PullRequestRowViewModel row, Shared.Connection.ActiveConnection connection) =>
        ReferenceEquals(row, _pane.Selected) && ReferenceEquals(connection, _lists.Connection);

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
            _actions.Editing.Listed(open, pr.Description, isCut: pr.MayBeTruncated);
        }
        else if (row.Threads is { } threads && open.StartsWith(FormattableString.Invariant($"{connection.ProjectUrl} {connection.UserId} !{pr.Id} "), StringComparison.Ordinal))
        {
            var shown = threads.SelectMany(t => t.Comments.Select(c => (Key: EditPullRequestComment.KeyOf(connection, pr.Id, t.Id, c.Id), c.Content)));
            _actions.Editing.Listed(open, shown.FirstOrDefault(c => c.Key == open).Content);
        }
    }
}
