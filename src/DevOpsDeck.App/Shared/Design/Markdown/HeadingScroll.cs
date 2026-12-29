using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using MarkView.Avalonia;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// Scrolls the pane a text is in to one of its headings. The Markdown control scrolls only itself, and here the pane around
/// it does the scrolling. It draws only what is near the visible part, so the way to a heading far off is taken in steps: to
/// where it may be, from what is drawn, until it is drawn itself and at the top. Pictures and diagrams above it that get
/// their height later push it away: it is brought back once they are there.
/// </summary>
internal static partial class HeadingScroll
{
    private const int MaxSteps = 60;

    /// <summary>Scrolls to the heading at <paramref name="index"/>, counted from the first of the text.</summary>
    public static void To(MarkdownViewer viewer, int index)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (viewer.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault() is { } pane)
        {
            Step(viewer, pane, index, null, MaxSteps);
        }
    }

    /// <summary>The words of the last heading at or above the top of <paramref name="pane"/>, or null.</summary>
    public static string? At(MarkdownViewer viewer, ScrollViewer pane)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(pane);
        if ((viewer.Content as Panel)?.Children.OfType<Panel>().MaxBy(p => p.Children.Count) is not { } text)
        {
            return null;
        }

        // The last block that is drawn and begins at the top or above it: those after it are below, drawn or not.
        var last = -1;
        for (var i = 0; i < text.Children.Count; i++)
        {
            if (IsDrawn(text.Children[i]) && text.Children[i].TranslatePoint(default, pane) is { Y: <= 1 })
            {
                last = i;
            }
        }

        for (var i = last; i >= 0; i--)
        {
            var heading = HeadingsIn(text.Children[i]).LastOrDefault(h => i < last || (IsDrawn(h) && h.TranslatePoint(default, pane) is { Y: <= 1 }));
            if (heading is not null)
            {
                return heading.Inlines is { Count: > 0 } inlines ? inlines.Text : heading.Text;
            }
        }

        return null;
    }

    /// <summary>
    /// Keeps what is at the top of the pane there through a change of the text's width: called before the change, it gives what
    /// is to be called after it. A pane at its top stays there.
    /// </summary>
    public static Action KeepPlace(MarkdownViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (viewer.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault() is not { Offset.Y: > 0 } pane
            || (viewer.Content as Panel)?.Children.OfType<Panel>().MaxBy(p => p.Children.Count) is not { } text)
        {
            return static () => { };
        }

        foreach (var block in text.Children)
        {
            if (IsDrawn(block) && block.TranslatePoint(default, pane) is { } top && top.Y + block.Bounds.Height > 0)
            {
                var part = top.Y < 0 ? -top.Y / block.Bounds.Height : 0;
                var gap = Math.Max(0, top.Y);
                return () => Dispatcher.UIThread.Post(() => Hold(pane, text, block, part, gap, null, MaxSteps), DispatcherPriority.Background);
            }
        }

        return static () => { };
    }

    // A block the control took away at the new width keeps the place it had: where it is now is guessed until it is drawn.
    // Those around it are measured only once they are near, so it is put back until it stays.
    private static void Hold(ScrollViewer pane, Panel text, Control block, double part, double gap, double? left, int steps)
    {
        if (steps == 0 || !text.IsAttachedToVisualTree() || (left is { } at && Math.Abs(pane.Offset.Y - at) > 1))
        {
            return;
        }

        var isDrawn = IsDrawn(block);
        if ((isDrawn ? block.TranslatePoint(default, pane)?.Y : Guess(block, text, pane)) is not { } place)
        {
            return;
        }

        var last = Math.Max(0, pane.Extent.Height - pane.Viewport.Height);
        var wanted = Math.Clamp(pane.Offset.Y + place - (part > 0 ? -part * block.Bounds.Height : gap), 0, last);
        if (left is not null && isDrawn && Math.Abs(wanted - pane.Offset.Y) <= 1)
        {
            return;
        }

        pane.Offset = pane.Offset.WithY(wanted);
        Dispatcher.UIThread.Post(() => Hold(pane, text, block, part, gap, pane.Offset.Y, steps - 1), DispatcherPriority.Background);
    }

    // A pane the user scrolls meanwhile stays where they put it.
    private static void Step(MarkdownViewer viewer, ScrollViewer pane, int index, double? left, int steps)
    {
        if (steps == 0 || !viewer.IsAttachedToVisualTree() || (left is { } at && Math.Abs(pane.Offset.Y - at) > 1))
        {
            return;
        }

        // The control's content is a grid with the panel of the text's blocks in it, every block a child of it.
        var text = (viewer.Content as Panel)?.Children.OfType<Panel>().MaxBy(p => p.Children.Count);
        var found = text?.Children.SelectMany(block => HeadingsIn(block).Select(heading => (Block: block, Heading: heading))).ElementAtOrDefault(index) ?? default;
        if (found.Heading is { } wantedHeading)
        {
            OpenAround(wantedHeading);
        }

        var isDrawn = found.Heading is not null && IsDrawn(found.Heading);
        var last = Math.Max(0, pane.Extent.Height - pane.Viewport.Height);
        var place = isDrawn ? found.Heading!.TranslatePoint(default, pane)?.Y : found.Block is null ? null : Guess(found.Block, text!, pane);

        // A heading that is not there yet comes with the rest of the text, below.
        var wanted = place is { } y ? Math.Clamp(pane.Offset.Y + y, 0, last) : last;
        if (left is not null && isDrawn && Math.Abs(wanted - pane.Offset.Y) <= 1)
        {
            if (MarkdownImageLoads.Pending > 0)
            {
                _ = StepLaterAsync(viewer, pane, index, pane.Offset.Y, steps - 1);
            }

            return;
        }

        pane.Offset = pane.Offset.WithY(wanted);
        Dispatcher.UIThread.Post(() => Step(viewer, pane, index, pane.Offset.Y, steps - 1), DispatcherPriority.Background);
    }

    private static async Task StepLaterAsync(MarkdownViewer viewer, ScrollViewer pane, int index, double left, int steps)
    {
        await MarkdownImageLoads.WhenIdleAsync();
        Dispatcher.UIThread.Post(() => Step(viewer, pane, index, left, steps), DispatcherPriority.Background);
    }

    // A heading in a closed <details> section shows once the section is open, and those around it.
    private static void OpenAround(TextBlock heading)
    {
        foreach (var body in heading.GetLogicalAncestors().OfType<StackPanel>())
        {
            if ((body.Parent as Panel)?.Children.OfType<MarkdownDetails>().FirstOrDefault(d => d.Body == body) is { IsExpanded: false } section)
            {
                section.IsExpanded = true;
            }
        }
    }

    private static IEnumerable<TextBlock> HeadingsIn(Control block) =>
        block.GetSelfAndLogicalDescendants().OfType<TextBlock>().Where(t => t.Classes.Any(c => HeadingClass().IsMatch(c)));

    private static bool IsDrawn(Control control) => control.IsAttachedToVisualTree() && control.Bounds.Height > 0;

    // Where a block that is not drawn may be: from the nearest drawn one, by the height the blocks have on average.
    private static double? Guess(Control block, Panel text, ScrollViewer pane)
    {
        var at = text.Children.IndexOf(block);
        var near = text.Children.Select((b, i) => (Block: b, Index: i)).Where(b => IsDrawn(b.Block)).OrderBy(b => Math.Abs(b.Index - at)).FirstOrDefault();
        return near.Block?.TranslatePoint(default, pane) is { } place ? place.Y + ((at - near.Index) * text.Bounds.Height / text.Children.Count) : null;
    }

    [GeneratedRegex("^markdown-h[1-6]$", RegexOptions.CultureInvariant)]
    private static partial Regex HeadingClass();
}
