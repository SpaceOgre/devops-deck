using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Gallery;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// The pieces of a detail pane (the gallery's sample panes) from a side pane's narrowest to a detail pane's widest content,
/// with usual and with large text: nothing goes past the edge, a row of buttons keeps to one line, and every action is in
/// the row or in More with the same key.
/// </summary>
public class DetailPiecesLayoutTests
{
    [Test]
    public async Task Every_action_stays_in_the_row_or_in_more_and_nothing_passes_the_edge()
    {
        var (wrong, looked) = await HeadlessApp.RunAsync(() =>
        {
            var found = new List<string>();
            var count = 0;
            for (var large = false; ; large = true)
            {
                var (window, samples) = Show(large);
                var insets = LayoutWidths.PaneBodyInsets();
                foreach (var pane in LayoutWidths.Sweep(1000, (int)LayoutWidths.Limits().SideMin, LayoutWidths.PaneContentFull()))
                {
                    var width = pane - insets;
                    Layouts.ToWidth(window, width);
                    var where = string.Create(CultureInfo.InvariantCulture, $"{width}{(large ? " large" : string.Empty)}");
                    found.AddRange(ActionRows.PastTheEdge(samples, width).Select(w => $"{where}: {w}"));
                    foreach (var row in samples.GetVisualDescendants().OfType<ActionRow>())
                    {
                        count++;
                        found.AddRange(ActionRows.WrongIn(row).Select(w => $"{where} {row.Name}: {w}"));
                    }
                }

                window.Close();
                if (large)
                {
                    return Task.FromResult((found, count));
                }
            }
        });

        await Assert.That(wrong).IsEmpty();
        await Assert.That(looked).IsGreaterThan(500);
    }

    [Test]
    public async Task What_went_to_more_comes_back_and_a_button_that_does_not_apply_is_in_neither()
    {
        var (narrow, wide, without) = await HeadlessApp.RunAsync(() =>
        {
            var (window, samples) = Show(large: false);
            var row = samples.FindControl<ActionRow>("ReviewRow")!;
            Layouts.ToWidth(window, 260);
            var small = Text(row);
            Layouts.ToWidth(window, 900);
            var big = Text(row);
            ActionRow.SetIsOffered(row.Children[1], false);
            Layouts.Settle(window);
            var less = Text(row);
            window.Close();
            return Task.FromResult((small, big, less));
        });

        await Assert.That(narrow).IsEqualTo("Approve | Set auto-complete, Comment, Flag for my attention, Mark as draft, Copy id, Copy link, Open in browser");
        await Assert.That(wide).IsEqualTo("Approve, Set auto-complete, Comment | Flag for my attention, Mark as draft, Copy id, Copy link, Open in browser");
        await Assert.That(without).IsEqualTo("Approve, Comment | Flag for my attention, Mark as draft, Copy id, Copy link, Open in browser");
    }

    [Test]
    public async Task Facts_stand_in_two_to_four_columns_and_sections_beside_each_other_where_they_fit()
    {
        var seen = await HeadlessApp.RunAsync(() =>
        {
            var (window, samples) = Show(large: false);
            var facts = samples.GetVisualDescendants().OfType<FactsGrid>().Single();
            var pair = samples.GetVisualDescendants().OfType<SectionPair>().Single();
            var beside = LayoutWidths.PairFrom();
            var texts = new List<string>();
            foreach (var width in new[] { 352, LayoutWidths.FactColumnsFrom(3) - 1, LayoutWidths.FactColumnsFrom(3), beside - 1, beside, LayoutWidths.FactColumnsFrom(4) - 1, LayoutWidths.FactColumnsFrom(4) })
            {
                Layouts.ToWidth(window, width);
                var columns = facts.Children.Where(c => c.IsVisible).Select(c => c.Bounds.X).Distinct().Count();
                var isBeside = pair.Children[0].Bounds.Y == pair.Children[1].Bounds.Y;
                texts.Add($"{columns}{(isBeside ? " beside" : string.Empty)}");
            }

            // A fact without a value leaves no hole: the one after it takes its place.
            var shown = facts.Children.OfType<Fact>().Where(f => f.IsVisible).ToList();
            texts.Add($"{shown.Count} of {facts.Children.Count}, {shown[4].Label} at {shown[4].Bounds.X}");
            window.Close();
            return Task.FromResult(string.Join("; ", texts));
        });

        await Assert.That(seen).IsEqualTo("2; 2; 3; 3; 3 beside; 3 beside; 4 beside; 7 of 8, Area at 0");
    }

    private static (Window Window, DetailPaneSamples Samples) Show(bool large)
    {
        var samples = new DetailPaneSamples { DataContext = new DetailPaneSamplesViewModel() };
        samples.Classes.Set("large-text", large);
        var window = new Window { Width = 900, Height = 3000, Content = samples };
        window.Show();
        Layouts.Settle(window);
        return (window, samples);
    }

    private static string Text(ActionRow row) =>
        $"{string.Join(", ", row.Shown.Select(Name))} | {string.Join(", ", row.MoreEntries.Select(e => e.Text))}";

    private static string? Name(Control control) => control is ActionMenuButton menu ? menu.FullText : (control as ActionButton)?.Text;
}
