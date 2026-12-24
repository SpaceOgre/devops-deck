using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.WorkItems;

/// <summary>
/// The work item pane's Pull requests section in a real (headless) <see cref="WorkItemDetailView"/>, task 4137 of the
/// default fixtures (five pull requests: two in older repositories, named; one completed, one a draft, three abandoned),
/// from 1600 px down to the side pane's minimum (<see cref="LayoutWidths.Sweep"/>): every row inside the pane and its
/// parts never overlapping; the icon, the id with the repository's name, and the state badge always whole (the same on
/// every row: only the title gives way, with an ellipsis); an abandoned row's title greyed. Then the section comes before
/// Environments.
/// </summary>
public class PullRequestSectionLayoutTests
{
    [Test]
    public async Task The_rows_give_way_without_overlapping_down_to_the_side_pane() =>
        await Assert.That(await SweepAsync()).IsEmpty();

    private static Task<List<string>> SweepAsync() =>
        HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var tab = new WorkItemItemTab(4137, fixtures.Connection, test.Services, new NoOpener());
            tab.OnShown();
            await tab.WhenIdleAsync();
            var view = new WorkItemDetailView { DataContext = tab.Detail };
            var window = new Window { Width = 1600, Height = 3000, Content = view };
            window.Show();
            var found = new List<string>();
            foreach (var width in LayoutWidths.Sweep(1600, (int)LayoutWidths.Token("Size.SidePane.Min")))
            {
                window.Width = width;
                Layouts.Settle(window, rounds: 2);
                found.AddRange(Check(window, view, width));
            }

            window.Close();
            return found;
        });

    private static IEnumerable<string> Check(Window window, WorkItemDetailView view, int width)
    {
        var rows = view.GetVisualDescendants().OfType<TitleFirstRowPanel>()
            .Where(p => p.IsEffectivelyVisible && p.DataContext is WorkItemPullRequestRow)
            .ToList();
        if (rows.Count != 5)
        {
            yield return $"{width}: {rows.Count} pull request rows, expected 5";
            yield break;
        }

        var paneRight = Boxes.Of(view, window).Right;
        foreach (var panel in rows)
        {
            var row = (WorkItemPullRequestRow)panel.DataContext!;
            var at = $"{width}, {row.Label}";
            var parts = panel.Children.Where(c => c.IsVisible && c.Bounds.Width > 0).Select(c => (Part: c, Box: Boxes.Of(c, window))).ToList();
            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i].Box.Right > paneRight + 0.5 || parts[i].Box.Right > Boxes.Of(panel, window).Right + 0.5)
                {
                    yield return $"{at}: {Describe(parts[i].Part)} ends at {parts[i].Box.Right:0}, past its row or the pane ({paneRight:0})";
                }

                for (var j = i + 1; j < parts.Count; j++)
                {
                    if (parts[i].Box.Intersect(parts[j].Box) is { Width: > 0.5, Height: > 0.5 })
                    {
                        yield return $"{at}: {Describe(parts[i].Part)} overlaps {Describe(parts[j].Part)}";
                    }
                }
            }

            // The icon, the id and the state stay whole.
            foreach (var part in panel.Children.Where(c => TitleFirstRowPanel.GetRole(c) is RowRole.Leading or RowRole.Id or RowRole.Badges))
            {
                part.Measure(Size.Infinity);
                if (!part.IsVisible || part.Bounds.Width < part.DesiredSize.Width - 0.5)
                {
                    yield return $"{at}: {Describe(part)} is not whole ({part.Bounds.Width:0} of {part.DesiredSize.Width:0} px)";
                }
            }

            // The repository's name, where the row has one, is shown whole.
            if (row.HasRepository && panel.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == row.Repository) is null)
            {
                yield return $"{at}: no repository name";
            }
            else if (row.HasRepository && panel.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == row.Repository) is var repository
                && (!repository.IsEffectivelyVisible || Boxes.Of(repository, window).Right > Boxes.Of(panel, window).Right + 0.5 || repository.Bounds.Width < Natural(repository) - 0.5))
            {
                yield return $"{at}: the repository name '{row.Repository}' is not whole";
            }

            var title = panel.Children.OfType<TextBlock>().First(t => TitleFirstRowPanel.GetRole(t) == RowRole.Title);
            if (title.TextTrimming != TextTrimming.CharacterEllipsis)
            {
                yield return $"{at}: the title does not trim with an ellipsis";
            }

            if (title.Classes.Contains("muted") != row.IsMuted)
            {
                yield return $"{at}: the title is {(row.IsMuted ? "not " : string.Empty)}greyed";
            }
        }

        // Where it runs comes first, then the children and the pull requests.
        var headers = view.GetVisualDescendants().OfType<SectionHeader>().Where(h => h.IsEffectivelyVisible).Select(h => h.Title).ToList();
        var pullRequests = headers.IndexOf("Pull requests");
        var environments = headers.IndexOf("Where it runs");
        if (pullRequests < 0 || environments < 0 || pullRequests < environments)
        {
            yield return $"{width}: the sections are [{string.Join(", ", headers)}]";
        }
    }

    private static double Natural(TextBlock text)
    {
        var natural = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily };
        natural.Measure(Size.Infinity);
        return natural.DesiredSize.Width;
    }

    private static string Describe(Control control) => control switch
    {
        TextBlock text => $"'{text.Text}'",
        Badge badge => $"the {badge.Text} badge",
        _ => control.GetType().Name,
    };

    private sealed class NoOpener : DevOpsDeck.App.Shared.Items.IItemOpener
    {
        public DevOpsDeck.App.Shared.Items.IItemTab? OpenBeside(DevOpsDeck.App.Shared.Items.ItemRef item) => null;
    }
}
