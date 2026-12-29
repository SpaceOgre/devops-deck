using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.WorkItems;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The parts of a work item comment's reactions.</summary>
internal static class ReactionParts
{
    private const double Pill = 32;

    /// <summary>A reaction with its count, or without one among the six; in the accent colours when it is the person's own.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="count">How many gave it; 0 shows no number.</param>
    /// <param name="isMine">The signed-in person gave it.</param>
    /// <param name="isLarge">One of the six: round, with a larger sign.</param>
    internal static Border Chip(ReactionKind kind, int count, bool isMine, bool isLarge = false)
    {
        var sign = Ui.Text(CommentReactions.Emoji(kind), isLarge ? TextSize.Heading : TextSize.Small, wrap: false);
        var row = Ui.Row(Sizes.SmallGap, sign);
        if (count > 0)
        {
            row.Children.Add(Ui.Small(Ui.Count(count), isMine ? "Text.Accent" : "Text.Secondary"));
        }

        row.HorizontalAlignment = HorizontalAlignment.Center;
        row.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Child = row,
            MinHeight = isLarge ? Sizes.Lit : Pill,
            MinWidth = isLarge ? Sizes.Lit : 0,
            Padding = new Thickness(isLarge ? Sizes.SmallGap : Sizes.IconGap, 2),
            CornerRadius = new CornerRadius(Sizes.Touch / 2),
            BorderThickness = new Thickness(1),
        }
        .Token(Border.BackgroundProperty, isMine ? "Surface.Selected" : "Surface.Raised")
        .Token(Border.BorderBrushProperty, isMine ? "Accent" : "Border.Default");
    }

    /// <summary>A chip to tap: as large as a finger needs, and the line no higher for it.</summary>
    internal static Button Tappable(Control chip, Action run, string name)
    {
        var button = Ui.Flat(chip, run, name);
        button.Padding = default;
        button.Margin = new Thickness(0, (Pill - Sizes.Touch) / 2);
        return button;
    }

    /// <summary>The face at the end of the author's line, which opens the six.</summary>
    internal static Control Face(Shell shell, int item, WorkItemCommentSnapshot comment)
    {
        var face = Ui.Flat(Ui.Icon("Icon.React"), () => shell.Navigation.Push(new ReactionSheet(item, comment.Id)), $"React to {comment.Author.Name}'s comment");
        face.Padding = default;
        face.Margin = new Thickness(0, (Sizes.Avatar - Sizes.Touch) / 2);
        face.VerticalAlignment = VerticalAlignment.Top;
        return face;
    }
}

/// <summary>
/// The reactions a comment has, under its text. It follows them by itself, so that nothing else of the card is drawn again for
/// them.
/// </summary>
internal sealed class ReactionSlot : Decorator
{
    private readonly PhoneSession _session;
    private readonly WorkItemPage _page;
    private readonly WorkItemCommentSnapshot _comment;
    private readonly Dictionary<ReactionKind, Button> _buttons = [];
    private ShownReactions? _shown;

    internal ReactionSlot(PhoneSession session, WorkItemPage page, WorkItemCommentSnapshot comment)
    {
        _session = session;
        _page = page;
        _comment = comment;
        Draw();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _page.Changed += Draw;
        _session.Reactions.Changed += Draw;
        Draw();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _page.Changed -= Draw;
        _session.Reactions.Changed -= Draw;
        base.OnDetachedFromVisualTree(e);
    }

    private void Draw()
    {
        // The card was drawn from the comment as it was then: the reactions are of now.
        var comment = _page.Discussion.Value?.Comments.FirstOrDefault(c => c.Id == _comment.Id) ?? _comment;
        var shown = _session.Reactions.Of(_page, comment);
        if (_shown is { } last && last.CanTap == shown.CanTap && last.Reactions.SequenceEqual(shown.Reactions))
        {
            return;
        }

        _shown = shown;
        IsVisible = shown.Reactions.Count > 0;
        var row = new WrapPanel { ItemSpacing = Sizes.Gap, LineSpacing = Sizes.IconGap };
        (Child as Panel)?.Children.Clear();
        foreach (var reaction in shown.Reactions)
        {
            var chip = ReactionParts.Chip(reaction.Kind, reaction.Count, reaction.IsMine);
            var spoken = CommentReactions.Spoken(reaction);
            if (!shown.CanTap)
            {
                row.Children.Add(chip.Named(spoken));
                continue;
            }

            // The same button for as long as there is one: a screen reader stays on it.
            if (_buttons.TryGetValue(reaction.Kind, out var button))
            {
                button.Content = chip;
                button.Named(spoken);
            }
            else
            {
                var kind = reaction.Kind;
                _buttons[kind] = button = ReactionParts.Tappable(chip, () => _ = _session.Reactions.TapAsync(_page, _comment.Id, kind), spoken);
            }

            row.Children.Add(button);
        }

        Child = row;
    }
}

/// <summary>The six, large enough for a thumb. A tap gives one or takes it back, and closes the sheet.</summary>
internal sealed class ReactionSheetView : SheetView
{
    private readonly PhoneSession _session;
    private readonly WorkItemPage _page;
    private readonly int _comment;

    internal ReactionSheetView(Shell shell, PhoneSession session, ReactionSheet sheet)
        : base(shell, Title(session.WorkItem(sheet.Id), sheet.Comment))
    {
        (_session, _page, _comment) = (session, session.WorkItem(sheet.Id), sheet.Comment);
        _page.Changed += Draw;
        _session.Reactions.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is ReactionSheet { Id: var id, Comment: var comment } && id == _page.Id && comment == _comment;

    internal override void Closed()
    {
        _page.Changed -= Draw;
        _session.Reactions.Changed -= Draw;
    }

    private static string Title(WorkItemPage page, int comment) =>
        page.Discussion.Value?.Comments.FirstOrDefault(c => c.Id == comment) is { } said ? $"React to {said.Author.Name}'s comment" : "React";

    private void Draw()
    {
        if (_page.Discussion.Value?.Comments.FirstOrDefault(c => c.Id == _comment) is not { } comment
            || _session.Reactions.Of(_page, comment) is not { CanTap: true, Reactions: var reactions })
        {
            Fill(Rows, [Line("The comment is not here any more.")]);
            return;
        }

        var row = new WrapPanel { ItemSpacing = 0, LineSpacing = Sizes.Gap, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var kind in CommentReactions.Kinds)
        {
            var isMine = CommentReactions.IsMine(reactions, kind);
            var button = Ui.Flat(
                ReactionParts.Chip(kind, 0, isMine, isLarge: true),
                () =>
                {
                    Close();
                    _ = _session.Reactions.TapAsync(_page, _comment, kind);
                },
                isMine ? $"{CommentReactions.Name(kind)}, one is yours" : CommentReactions.Name(kind));
            // The circle is smaller than what a finger hits, so that the six do not touch.
            button.Padding = default;
            row.Children.Add(button);
        }

        Fill(Rows, Ui.Padded(row, Sizes.Gap));
    }
}
