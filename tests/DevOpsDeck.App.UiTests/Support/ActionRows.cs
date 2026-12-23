using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.UiTests.Support;

/// <summary>What a pane's one row of buttons must keep at every width.</summary>
internal static class ActionRows
{
    /// <summary>The texts and buttons drawn outside <paramref name="samples"/>'s width.</summary>
    public static IEnumerable<string> PastTheEdge(Control samples, double width) =>
        from control in samples.GetVisualDescendants().OfType<Control>()
            // A ghost button's own padding may stand outside: what it shows is a text, which is checked.
        where (control is TextBlock || (control is Button && !control.Classes.Contains("ghost"))) && control.IsEffectivelyVisible
            // What a row left out for want of room has no width.
            && !control.GetVisualAncestors().Any(a => a.Bounds.Width == 0)
        let box = Boxes.Of(control, samples)
        where box.X < -1.5 || box.Right > width + 1.5
        select $"{Keys.Describe(control)} '{(control as TextBlock)?.Text}' at {box}";

    /// <summary>What is wrong with a row: buttons over each other, on two lines or cut, an action in neither the row nor More.</summary>
    public static IEnumerable<string> WrongIn(ActionRow row)
    {
        var offered = row.Children.Where(ActionRow.GetIsOffered).ToList();
        var parts = row.Shown.Append(row.MoreButton).ToList();
        for (var i = 1; i < parts.Count; i++)
        {
            if (parts[i].Bounds.X < parts[i - 1].Bounds.Right)
            {
                yield return $"button {i} is over the one before it";
            }

            if (parts[i].Bounds.Y != parts[0].Bounds.Y)
            {
                yield return $"button {i} is on another line";
            }
        }

        if (parts[0] != (offered.Count > 0 ? offered[0] : row.MoreButton) || !row.MoreButton.IsVisible)
        {
            yield return "the first button or More went";
        }

        // Only the first button's text may be cut, and then nothing else is left in the row.
        foreach (var part in parts.Skip(row.Shown.Count > 1 ? 0 : 1))
        {
            foreach (var text in part.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
            {
                if (text.TextLayout.TextLines.Any(l => l.HasCollapsed))
                {
                    yield return $"'{text.Text}' is cut";
                }
            }
        }

        var given = offered.OfType<IActionRowItem>().SelectMany(i => i.Entries).Concat(row.More ?? []).Select(Line).ToList();
        var there = row.Shown.OfType<IActionRowItem>().SelectMany(i => i.Entries).Concat(row.MoreEntries).Select(Line).ToList();
        foreach (var line in given.Except(there))
        {
            yield return $"{line} is in neither";
        }

        if (there.Count != given.Count)
        {
            yield return $"{there.Count} lines, not {given.Count}";
        }
    }

    private static string Line(MenuEntry entry) => $"{entry.Text} [{entry.Keys}]";
}
