using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>One comment row in the Discussion tab, kept by comment id so a reload updates it in place.</summary>
public sealed partial class WorkItemCommentRow(int id) : ObservableObject
{
    public int Id { get; } = id;

    [ObservableProperty]
    public partial WorkItemCommentSnapshot? Snapshot { get; private set; }

    [ObservableProperty]
    public partial PersonKey? Author { get; private set; }

    [ObservableProperty]
    public partial string AuthorName { get; private set; } = string.Empty;

    /// <summary>How long ago it was written: <c>2h</c>; its tooltip is the time.</summary>
    [ObservableProperty]
    public partial string Age { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? AgeToolTip { get; private set; }

    [ObservableProperty]
    public partial WorkItemText Text { get; private set; } = WorkItemText.Empty;

    /// <summary>Edits it (the parameter is this row); null when it is not the signed-in person's.</summary>
    [ObservableProperty]
    public partial ICommand? Edit { get; private set; }

    /// <summary>What the pencil does, or why it is off.</summary>
    [ObservableProperty]
    public partial string? EditToolTip { get; private set; }

    /// <summary>It cannot be edited (it is not Markdown): the pencil looks off, and pressing it says why.</summary>
    [ObservableProperty]
    public partial bool IsEditOff { get; private set; }

    internal void ShowEdit(ICommand? edit, ActionAvailability check) =>
        (IsEditOff, EditToolTip, Edit) = (!check.CanRun, check.CanRun ? "Edit your comment" : check.Reason, edit);

    public void Update(WorkItemCommentSnapshot comment, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(comment);
        if (Snapshot != comment)
        {
            Snapshot = comment;
            Author = comment.Author;
            AuthorName = comment.Author.Name;
            if (Text != comment.Text)
            {
                Text = comment.Text;
            }
        }

        Age = TimeText.Age(comment.CreatedAt, now);
        AgeToolTip = comment.CreatedAt?.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.CurrentCulture);
    }
}
