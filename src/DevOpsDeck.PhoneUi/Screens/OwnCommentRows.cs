using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>What a list of comments shows of the signed-in person's own: "You", and the way to change one.</summary>
internal static class OwnCommentRows
{
    /// <summary>Who wrote it.</summary>
    internal static Control Author(PhoneSession session, PersonKey person, CommentOwner owner) =>
        owner is NotOwn ? Ui.Person(session.Pictures, person) : Ui.Person(session.Pictures, person, Ui.Small("You", "Text.Secondary"));

    /// <summary>The way to change it, at the end of the line that says who wrote it.</summary>
    internal static void AddEdit(Panel top, Shell shell, CommentOwner owner)
    {
        if (owner is OwnEdit edit)
        {
            top.Children.Add(Way(shell, edit));
        }
    }

    /// <summary>The heading of a long text of a work item, or of a description, with the way to change it at its end.</summary>
    internal static Control Heading(Shell shell, string title, CommentOwner owner) => Ui.Section(title, way: owner is OwnEdit edit ? Way(shell, edit) : null);

    /// <summary>The comment's text, and under an own one that only the browser can change, why.</summary>
    internal static Control WithReason(Control text, Shell shell, CommentOwner owner, Uri? address)
    {
        if (owner is not OwnInBrowser { Reason: var reason })
        {
            return text;
        }

        var under = Ui.Column(0, Ui.Small(reason));
        if (address is not null)
        {
            var open = Ui.Flat(Ui.Small("Open in the browser", "Text.Accent"), () => shell.OpenInBrowser(address));
            open.Padding = new Thickness(0, Sizes.SmallGap);
            under.Children.Add(open);
        }

        return Ui.Column(Sizes.Gap, text, under);
    }

    /// <summary>Over the field for a new comment: a change that was begun of a comment that is not in the list, or of a text that is not shown.</summary>
    internal static Control? NotInSight(Shell shell, IReadOnlyList<OwnEdit> edits)
    {
        if (edits is not [var first, ..])
        {
            return null;
        }

        // One at a time: the next is there when this one was saved or removed.
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.IconGap, MaxWidth = Sizes.Reading };
        var words = Ui.Small(OwnComments.NotInSightText(edits), "Text.Secondary");
        words.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        grid.Children.Add(words);
        grid.Children.Add(Ui.Flat(Ui.Small(first.Text, "Text.Accent", bold: true), () => shell.Navigation.Push(first.Screen), first.Name).At(column: 1));
        return new Border { Child = grid, Padding = new Thickness(Sizes.IconGap, 0), BorderThickness = new Thickness(0, 1, 0, 0) }.Token(Border.BorderBrushProperty, "Border.Subtle");
    }

    // As large as a finger needs, and the line no higher for it.
    private static Button Way(Shell shell, OwnEdit edit)
    {
        var way = Ui.Flat(Ui.Small(edit.Text, "Text.Accent", bold: true), () => shell.Navigation.Push(edit.Screen), edit.Name);
        way.Padding = new Thickness(Sizes.Gap, 0);
        way.Margin = new Thickness(0, (Sizes.Avatar - Sizes.Touch) / 2);
        return way;
    }
}
