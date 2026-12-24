using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.WorkItems;

/// <summary>
/// The work item pane from a side pane's narrowest to a wide one, with usual and large text: one row of buttons with nothing
/// lost, nothing past the edge, the item's own type the clearest thing above its title, and the narrow forms of what a list
/// and a text show of an item.
/// </summary>
public class WorkItemPaneTopViewTests
{
    private static readonly bool[] _textSizes = [false, true];

    private static readonly int[] _widths = [400, 480, 560, 640, 760, 900, 1100];

    // A story with its children; one whose field disagrees; nobody's bug; a closed task with a parent; another project's.
    private static readonly int[] _items = [4101, 4131, 4133, 4102, 4190];

    [Test]
    public async Task The_pane_keeps_every_action_and_stays_inside_at_every_width()
    {
        var (wrong, looked) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var window = new Window { Width = 900, Height = 1400 };
            window.Show();
            var found = new List<string>();
            var count = 0;
            foreach (var id in _items)
            {
                using var tab = new WorkItemItemTab(id, fixtures.Connection, test.Services);
                tab.OnShown();
                await tab.WhenIdleAsync();
                var view = new WorkItemDetailView { DataContext = tab.Detail };
                window.Content = view;
                foreach (var large in _textSizes)
                {
                    view.Classes.Set("large-text", large);
                    foreach (var width in _widths)
                    {
                        Layouts.ToWidth(window, width);
                        var where = string.Create(CultureInfo.InvariantCulture, $"{id} {width}{(large ? " large" : string.Empty)}");
                        var buttons = view.GetVisualDescendants().OfType<ActionRow>().Single();
                        count++;
                        found.AddRange(ActionRows.WrongIn(buttons).Select(w => $"{where}: {w}"));
                        found.AddRange(ActionRows.PastTheEdge(view, width).Select(w => $"{where}: {w}"));
                        var kind = view.GetVisualDescendants().OfType<PaneHeader>().Single().GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Kind");
                        var parent = view.GetVisualDescendants().OfType<Fact>().Where(f => f.Label == "Parent" && f.IsEffectivelyVisible)
                            .SelectMany(f => f.GetVisualDescendants().OfType<TextBlock>()).Where(t => t.IsEffectivelyVisible);
                        if (kind.FontWeight != FontWeight.SemiBold || parent.Any(t => t.FontSize >= kind.FontSize || t.FontWeight >= kind.FontWeight))
                        {
                            found.Add($"{where}: the item's type is not clearer than its parent");
                        }
                    }
                }
            }

            window.Close();
            return (found, count);
        });

        await Assert.That(wrong).IsEmpty();
        await Assert.That(looked).IsEqualTo(70);
    }

    [Test]
    public async Task The_facts_do_not_jump_while_the_rest_is_read()
    {
        var heights = await HeadlessApp.RunAsync(() =>
        {
            var late = new Fact { Label = "Priority" };
            var grid = new FactsGrid { Subject = "1", IsFilling = true, Children = { new Fact { Label = "Sprint", Text = "Sprint 22" }, new Fact { Label = "Parent", Text = "None" }, late } };
            var window = new Window { Width = 400, Height = 400, Content = new StackPanel { Children = { grid } } };
            window.Show();
            var found = new List<double> { Height() };
            late.Text = "2";
            grid.IsFilling = false;
            found.Add(Height());
            late.Text = null;
            found.Add(Height());
            grid.Subject = "2";
            found.Add(Height());
            window.Close();
            return Task.FromResult(found);

            double Height()
            {
                Layouts.Settle(window);
                return grid.Bounds.Height;
            }
        });

        await Assert.That(heights[1]).IsEqualTo(heights[0]).Within(1);
        await Assert.That(heights[2]).IsEqualTo(heights[1]).Within(1);
        await Assert.That(heights[3]).IsLessThan(heights[0]);
    }

    [Test]
    public async Task A_narrow_heading_ends_in_an_ellipsis_a_long_id_goes_whole_and_a_chip_keeps_its_state()
    {
        var wrong = await HeadlessApp.RunAsync(() =>
        {
            var found = new List<string>();
            var header = new SectionHeader { Title = "Sprint 24 · development · 14 Dec to 27 Dec · 13 days left", Count = "12" };
            var id = new TextBlock { Text = "release-2026.12.14-hotfix.3" };
            var name = new TextBlock { Text = "orders-api Deploy", TextTrimming = TextTrimming.CharacterEllipsis };
            var badge = new Badge { Text = "Deploy to Test: approval timed out" };
            var row = new TitleFirstRowPanel { Spacing = 8, Children = { name, id, badge } };
            TitleFirstRowPanel.SetRole(name, RowRole.Title);
            TitleFirstRowPanel.SetRole(id, RowRole.Id);
            TitleFirstRowPanel.SetRole(badge, RowRole.Badges);
            var chip = new MentionChip
            {
                Mention = new MarkdownMention(MentionKind.WorkItem, 4102, "Write the CSV writer for the monthly export of every customer", "Icon.Task", null, "Ready to verify", null, StatusKind.Waiting),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            };
            var window = new Window { Width = 300, Height = 400, Content = new StackPanel { Children = { header, row, chip } } };
            window.Show();
            Layouts.Settle(window);
            var title = header.GetVisualDescendants().OfType<TextBlock>().First();
            if (!title.TextLayout.TextLines[0].HasCollapsed)
            {
                found.Add("the heading is cut without an ellipsis");
            }

            if (id.Bounds.Width > 0 || name.Bounds.Width < 40)
            {
                found.Add($"the id has {id.Bounds.Width}, the title {name.Bounds.Width}");
            }

            var state = chip.GetVisualDescendants().OfType<StateLabel>().Single();
            if (Boxes.Of(state, chip).Right > chip.Bounds.Width || chip.Bounds.Width > 300 || state.GetVisualDescendants().OfType<TextBlock>().Any(t => t.TextLayout.TextLines[0].HasCollapsed))
            {
                found.Add($"the chip's state is cut: {Boxes.Of(state, chip)} of {chip.Bounds.Width}");
            }

            // No age in this row: the badge stands at its end.
            if (Math.Abs(badge.Bounds.Right - row.Bounds.Width) > 0.5)
            {
                found.Add($"the badge ends at {badge.Bounds.Right} of {row.Bounds.Width}");
            }

            window.Width = 900;
            Layouts.Settle(window);
            if (id.Bounds.Width <= 0)
            {
                found.Add("the id does not come back");
            }

            window.Close();
            return Task.FromResult(found);
        });

        await Assert.That(wrong).IsEmpty();
    }
}
