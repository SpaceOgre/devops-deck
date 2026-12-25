using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>Edit of the signed-in person's own comments in the discussion a work item's pane shows.</summary>
public sealed partial class WorkItemCommentEditing(WorkItemDetailViewModel pane, IWorkItemDetailHost lists, ActionPipeline actions, WorkItemMentions mentions)
{
    /// <summary><c>--action edit-comment:&lt;id&gt;</c>.</summary>
    public const string ActionPrefix = "edit-comment:";

    /// <summary>Whether <paramref name="comment"/> has a pencil: an own one, of an item of this project.</summary>
    public bool Offers(WorkItemCommentSnapshot comment) =>
        pane.HasSelection && pane.OtherProjectNote is null && EditWorkItemComment.IsMine(comment, lists.Connection.UserId);

    /// <summary>The pane's rows for <paramref name="comments"/>, each with its pencil or without one.</summary>
    internal void ShowRows(IReadOnlyList<WorkItemCommentSnapshot> comments, DateTimeOffset now) => KeyedListDiffer.ApplyRows(
        pane.Comments,
        comments,
        c => c.Id,
        c => c.Id,
        id => new WorkItemCommentRow(id),
        (row, comment) =>
        {
            row.Update(comment, now);
            var check = EditWorkItemComment.Check(comment);
            row.ShowEdit(Offers(comment) ? EditCommand : null, check);
        });

    // Also pressed when it is off: the reason is then said, for the keyboard too.
    [RelayCommand]
    private void Edit(WorkItemCommentRow? row)
    {
        if (row is not null)
        {
            Start(row.Id);
        }
    }

    /// <summary>Starts by <c>--action</c> or the palette; null for another name.</summary>
    internal bool? StartAction(string name) =>
        !name.StartsWith(ActionPrefix, StringComparison.OrdinalIgnoreCase) ? null
        : int.TryParse(name.AsSpan(ActionPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Start(id);

    /// <summary>Opens the edit of a comment that is shown; false when it is not shown, or <see cref="DialogEdit.Start"/> says no.</summary>
    public bool Start(int comment)
    {
        if (pane.Selected is not { Snapshot: { } item } row || pane.Comments.FirstOrDefault(c => c.Id == comment) is not { Snapshot: { } shown })
        {
            return false;
        }

        var connection = lists.Connection;
        return actions.Editing.Start(
            Offers(shown) ? EditWorkItemComment.Check(shown) : ActionAvailability.Unavailable(EditRules.NotYours),
            new EditOpening(
                EditWorkItemComment.KeyOf(connection, item.Id, comment),
                "your comment",
                connection,
                ct => WorkItemCommentText.ReadAsync(connection, item.Id, comment, ct),
                began => EditWorkItemComment.Create(
                    connection, item, comment, began, pane.ReloadDiscussionOf(row), mentions.PeopleOnly, WorkItemSuggestions.For(row, connection, pane.Services, actions.Log), NamesAsync),
                () => ReferenceEquals(row, pane.Selected) && pane.Selection.IsShown && ReferenceEquals(connection, lists.Connection)),
            () =>
            {
                pane.Selection.Claim();
                pane.SelectedTab = WorkItemTab.Discussion;
            });

        // The names of people only a changed text mentions: one request for all of them, for this pane's texts too.
        async Task NamesAsync(IReadOnlyList<Guid> people)
        {
            if (await MentionedPeople.ReadAsync(connection, people, [], actions.Log, CancellationToken.None))
            {
                pane.ShowMentions(row);
            }
        }
    }

    /// <summary>The discussion of <paramref name="workItem"/> was read again: an open edit hears of its text there.</summary>
    internal void Read(int workItem, WorkItemDiscussion discussion)
    {
        if (actions.Editing.OpenKey is not { } open)
        {
            return;
        }

        var connection = lists.Connection;
        if (discussion.Comments.FirstOrDefault(c => EditWorkItemComment.KeyOf(connection, workItem, c.Id) == open) is { } comment)
        {
            actions.Editing.Listed(open, new TextFound(comment.RawText));
        }
        else if (discussion.NotShown == 0 && open.StartsWith(FormattableString.Invariant($"{connection.ProjectUrl} {connection.UserId} #{workItem} "), StringComparison.Ordinal))
        {
            actions.Editing.Listed(open, new TextNotListed()); // with older ones not read, it may only be further down
        }
    }
}
