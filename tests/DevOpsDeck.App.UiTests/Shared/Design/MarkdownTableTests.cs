using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.UiTests.Support;
using MarkView.Avalonia;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>A table's words stay whole: a column is as wide as its longest word, and a table that then does not fit moves sideways.</summary>
public class MarkdownTableTests
{
    private const string Table = """
        Before.

        | From | To | What changes in the release | `dependency name` | Version |
        |---|---|---|---|---|
        | 4.2 | 4.3 | The retry budget is counted for each request | `retryBudgetPerRequest` | 2026-12-30 |
        | `HttpRetryStrategyOptions` | Monday | [Release notes](https://example.com/notes) | services/orders/src/Orders.Api/RetryBudget.cs | pneumonoultramicroscopicsilicovolcanoconiosis |
        """;

    private const string Unbreakable = "pneumonoultramicroscopicsilicovolcanoconiosis";

    [Test]
    public async Task No_word_breaks_at_any_width_and_a_table_that_does_not_fit_moves_sideways()
    {
        var (broken, bars, selected) = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view) = await ShowAsync();
            var broken = new List<string>();
            var bars = new Dictionary<int, bool>();
            for (var width = 240; width <= 1000; width += 10)
            {
                Layouts.ToWidth(window, width);
                await Layouts.SettleAsync(window);
                var table = view.GetVisualDescendants().OfType<ScrollingTable>().Single();
                bars[width] = table.Children.OfType<Avalonia.Controls.Primitives.ScrollBar>().Single().IsVisible;
                broken.AddRange(table.GetVisualDescendants().OfType<TextBlock>().SelectMany(Broken).Select(word => $"{width}: {word}"));
            }

            var viewer = view.GetVisualDescendants().OfType<MarkdownViewer>().Single();
            viewer.SelectAll();
            var selected = viewer.SelectedText;
            window.Close();
            return (broken, bars, selected);
        });

        await Assert.That(broken).IsEmpty();
        await Assert.That(bars[240]).IsTrue();
        await Assert.That(bars[1000]).IsFalse();
        await Assert.That(selected).Contains("pneumono").And.Contains("Monday");
    }

    [Test]
    public async Task Shift_and_the_wheel_move_a_wide_table_and_the_wheel_alone_leaves_it()
    {
        var (afterWheel, afterShift, atLink) = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view) = await ShowAsync();
            Layouts.ToWidth(window, 320);
            await Layouts.SettleAsync(window);
            var table = view.GetVisualDescendants().OfType<ScrollingTable>().Single();
            var at = table.TranslatePoint(new Point(20, 20), window)!.Value;

            window.MouseWheel(at, new Vector(0, -1));
            var afterWheel = table.Offset;
            window.MouseWheel(at, new Vector(0, -1), RawInputModifiers.Shift);
            var afterShift = table.Offset;

            // What gets the focus is brought into sight.
            var last = table.GetVisualDescendants().OfType<TextBlock>().Last();
            last.BringIntoView();
            await Layouts.SettleAsync(window);
            var atLink = table.Offset;
            window.Close();
            return (afterWheel, afterShift, atLink);
        });

        await Assert.That(afterWheel).IsEqualTo(0);
        await Assert.That(afterShift).IsGreaterThan(0);
        await Assert.That(atLink).IsGreaterThan(afterShift);
    }

    // The words that a line's end cuts in two. A very long word may be cut; a line may end at a space, at a path's mark or after a hyphen.
    private static IEnumerable<string> Broken(TextBlock text)
    {
        var all = text.Inlines is { Count: > 0 } inlines ? string.Concat(inlines.Select(TextOf)) : text.Text ?? string.Empty;
        foreach (var line in text.TextLayout.TextLines.Skip(1))
        {
            var start = line.FirstTextSourceIndex;
            if (start <= 0 || start >= all.Length || all[start - 1] is ' ' or '-' or PathBreaksExtension.Break || all.Contains(Unbreakable, StringComparison.Ordinal))
            {
                continue;
            }

            yield return $"{all[..start]}|{all[start..]}";
        }
    }

    private static string TextOf(Inline inline) => inline switch
    {
        Run run => run.Text ?? string.Empty,
        Span span => string.Concat(span.Inlines.Select(TextOf)),
        _ => " ",
    };

    private static async Task<(Window Window, MarkdownView View)> ShowAsync()
    {
        var view = new MarkdownView { Markdown = Table };
        var window = new Window { Width = 800, Height = 600, Content = view };
        window.Show();
        await Layouts.SettleAsync(window);
        return (window, view);
    }
}
