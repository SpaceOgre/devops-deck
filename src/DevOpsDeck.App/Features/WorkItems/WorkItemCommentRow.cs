using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Sync;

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

    /// <summary>The chips under it: the kinds it has, in order.</summary>
    public ObservableCollection<ReactionChip> Chips { get; } = [];

    /// <summary>The six in the face's box.</summary>
    public ObservableCollection<ReactionChoice> Choices { get; } = [];

    [ObservableProperty]
    public partial bool HasReactions { get; private set; }

    /// <summary>Whether it has a face and pressable chips.</summary>
    [ObservableProperty]
    public partial bool CanReact { get; private set; }

    /// <summary>The face's box is open.</summary>
    [ObservableProperty]
    public partial bool IsPickerOpen { get; set; }

    /// <summary>The face's name for a screen reader.</summary>
    public string ReactName => $"React to {AuthorName}'s comment";

    internal void ShowReactions(
        IReadOnlyList<CommentReaction> reactions,
        bool canReact,
        Func<ReactionKind, ICommand> toggle,
        Func<ReactionKind, ICommand> choose)
    {
        CanReact = canReact;
        if (!canReact)
        {
            IsPickerOpen = false;
        }

        if (Choices.Count == 0)
        {
            foreach (var kind in CommentReactions.Kinds)
            {
                Choices.Add(new ReactionChoice(kind, choose(kind)));
            }
        }

        foreach (var choice in Choices)
        {
            choice.Update(CommentReactions.IsMine(reactions, choice.Kind));
        }

        KeyedListDiffer.ApplyRows(
            Chips,
            reactions,
            r => r.Kind,
            chip => chip.Kind,
            kind => new ReactionChip(kind, toggle(kind)),
            (chip, reaction) => chip.Update(reaction, canReact));
        HasReactions = Chips.Count > 0;
    }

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
            OnPropertyChanged(nameof(ReactName));
            if (Text != comment.Text)
            {
                Text = comment.Text;
            }
        }

        Age = TimeText.Age(comment.CreatedAt, now);
        AgeToolTip = comment.CreatedAt?.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.CurrentCulture);
    }
}
