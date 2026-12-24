using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.WorkItems;

/// <summary>
/// The work item pane's table of changes under "Where it runs" is a table that keeps its columns together (before: on a
/// 1500 px pane the cells sat at the far right, a thousand pixels from their change). Fixture task 4132 (a hotfix into
/// release/2.7 and its port to main, both with cells, the port with the longest metadata; Test, Prod and Demo) in a real (headless) <see cref="WorkItemDetailView"/>,
/// from 1600 px down to the side pane's minimum (400): each cell under its column header, the cells right after the
/// change column, the table never wider than <c>Size.EnvironmentTable.Max</c>, nothing overlapping or leaving the pane.
/// With an environment whose name is longer than a cell (a long name was clipped mid-word),
/// its column is as wide as its header badge, every badge whole and never clipped; only once the change column has
/// given way to its minimum does a badge trim, with an ellipsis (its column's tooltip names it). Also with task 4134,
/// whose one change is not merged: the header alone, no cells.
/// </summary>
public class EnvironmentTableLayoutTests
{
    // Invented, longer than Size.ReleaseCell holds at the badge's size.
    private const string LongName = "Integration-East";

    [Test]
    public async Task The_cells_stay_beside_their_change_and_under_their_header_at_every_width() =>
        await Assert.That(await SweepAsync(4132, 2, rename: false)).IsEmpty();

    [Test]
    [Arguments(4132, 2)]
    [Arguments(4134, 0)]
    public async Task A_long_environment_name_widens_its_column_and_is_never_clipped(int id, int rowsWithCells) =>
        await Assert.That(await SweepAsync(id, rowsWithCells, rename: true)).IsEmpty();

    // A review finding: with four or more environments in the side pane, the change column held its 120 px minimum and
    // the last environment columns were cut off at the pane's right edge. Four and five environments, with and without
    // the long name, down to the side pane's minimum: every column inside the pane, the change column giving way again.
    [Test]
    [Arguments(4132, 2, false, 1)]
    [Arguments(4132, 2, true, 1)]
    [Arguments(4132, 2, false, 2)]
    [Arguments(4132, 2, true, 2)]
    [Arguments(4134, 0, true, 2)]
    [Arguments(4136, 1, true, 2)]
    public async Task Four_or_five_environments_fit_the_side_pane(int id, int rowsWithCells, bool rename, int extra) =>
        await Assert.That(await SweepAsync(id, rowsWithCells, rename, extra)).IsEmpty();

    // At 1000 px the pane is about 460 px wide, and the change
    // rows showed a cut status ("mer...") with a shorter title. The full status shows while the title fits whole beside
    // it; otherwise the one-word form shows whole, and the title trims beside it. Here the real window at 1000 px, with the
    // selected item 4137 (two changes open or merged, Test/Prod/Demo), and every change row's short status whole.
    [Test]
    [Arguments(4137)]
    public async Task At_1000_px_in_the_window_every_change_shows_its_short_status_whole(int id)
    {
        var found = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test, 1000, avatars: true);
            window.Show();
            try
            {
                shell.Start(SprintsFeature.PageKey);
                await shell.WhenIdleAsync();
                shell.StartAction($"select-work-item:{id}");
                await shell.WhenIdleAsync();
                ((WorkItemDetailViewModel)window.GetVisualDescendants().OfType<WorkItemDetailView>().First(v => v.IsEffectivelyVisible).DataContext!).Top.AreChangesOpen = true;
                Layouts.Settle(window, rounds: 2);

                var problems = new List<string>();
                var rows = window.GetVisualDescendants().OfType<EnvironmentTableRow>().Where(r => r.DataContext is EnvironmentChangeRow).ToList();
                if (rows.Count == 0)
                {
                    problems.Add($"no change rows at 1000 px for {id}");
                }

                foreach (var row in rows)
                {
                    var change = (EnvironmentChangeRow)row.DataContext!;
                    var title = row.GetVisualDescendants().OfType<TitleFirstRowPanel>().Single();
                    if (string.IsNullOrEmpty(change.Metadata))
                    {
                        continue;
                    }

                    var shortText = title.Children.Where(c => TitleFirstRowPanel.GetRole(c) == RowRole.CompactBadges).OfType<TextBlock>().SingleOrDefault();
                    if (shortText is null || !shortText.IsVisible || shortText.Bounds.Width <= 0)
                    {
                        problems.Add($"{change.Label}: its short status is not shown at 1000 px");
                    }
                    else if (shortText.Bounds.Width < NaturalWidth(shortText) - 0.5)
                    {
                        problems.Add($"{change.Label}: its short status \"{shortText.Text}\" is trimmed at 1000 px");
                    }
                }

                return problems;
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(found).IsEmpty();
    }

    // A text block's width with no limit, as its text lays out in its own font.
    private static double NaturalWidth(TextBlock text)
    {
        var natural = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily };
        natural.Measure(Size.Infinity);
        return natural.DesiredSize.Width;
    }

    // Invented environments added after the fixtures' three, for the four- and five-environment sweeps.
    private static readonly string[] _extraEnvironments = ["Staging", "Training"];

    // The fixtures' profile file with its first environment (Test) renamed wherever it names it (when rename), and
    // extra environments after Demo, read as an import would.
    private static Func<ConnectionProfile, ConnectionProfile>? Profile(bool rename, int extra)
    {
        if (!rename && extra == 0)
        {
            return null;
        }

        return profile =>
        {
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "default", "team.profile.json"));
            if (rename)
            {
                text = text
                    .Replace("{ \"name\": \"Test\",", $"{{ \"name\": \"{LongName}\",", StringComparison.Ordinal)
                    .Replace("\"environment\": \"Test\"", $"\"environment\": \"{LongName}\"", StringComparison.Ordinal)
                    .Replace("[\"Test\", ", $"[\"{LongName}\", ", StringComparison.Ordinal);
            }

            var added = string.Concat(_extraEnvironments.Take(extra).Select(name =>
                $",\n    {{ \"name\": \"{name}\", \"colour\": \"#6B7280\", \"workItemField\": \"Custom.On{name}\" }}"));
            text = text.Replace("\"workItemField\": \"Custom.OnDemo\" }", "\"workItemField\": \"Custom.OnDemo\" }" + added, StringComparison.Ordinal);

            // Each with an orders-api target (no run deploys its stage, so its cells say "–"), so it has a column.
            var targets = string.Concat(_extraEnvironments.Take(extra).Select(name =>
                $"\n      {{ \"app\": \"orders-api\", \"environment\": \"{name}\", \"pipelines\": [51, 53], \"stage\": \"deploy_{name.ToLowerInvariant()}\" }},"));
            text = text.Replace("\"targets\": [", "\"targets\": [" + targets, StringComparison.Ordinal);
            return ProfileReader.Check(text, "team.profile.json").Profile!.ConnectionProfile with { MergeQueue = profile.MergeQueue };
        };
    }

    private static Task<List<string>> SweepAsync(int id, int rowsWithCells, bool rename, int extra = 0) =>
        HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(profile: Profile(rename, extra));
            using var test = fixtures.Services();
            using var tab = new WorkItemItemTab(id, fixtures.Connection, test.Services, new NoOpener());
            tab.OnShown();
            await tab.WhenIdleAsync();
            tab.Detail.Top.AreChangesOpen = true;
            var view = new WorkItemDetailView { DataContext = tab.Detail };
            var window = new Window { Width = 1600, Height = 4000, Content = view };
            window.Show();

            var gap = LayoutWidths.Token("Space.2");
            var maximum = LayoutWidths.Token("Size.EnvironmentTable.Max");
            var found = new List<string>();
            foreach (var width in LayoutWidths.Sweep(1600, (int)LayoutWidths.Token("Size.SidePane.Min"), LayoutWidths.PaneContentFull()))
            {
                window.Width = width;
                Layouts.Settle(window, rounds: 2);
                found.AddRange(Check(window, view, width, gap, maximum, rowsWithCells, 3 + extra));
                found.AddRange(Badges(window, view, width, rename));
            }

            window.Close();
            return found;
        });

    // Each header badge inside its column; whole unless the change column is at its minimum, then trimmed with an
    // ellipsis and named by its column's tooltip; the long name's column wider than a plain cell while it is whole.
    private static IEnumerable<string> Badges(Window window, WorkItemDetailView view, int width, bool rename)
    {
        var table = view.GetVisualDescendants().OfType<EnvironmentTable>().SingleOrDefault(t => t.IsEffectivelyVisible);
        if (table is null)
        {
            yield break;
        }

        var header = table.GetVisualDescendants().OfType<EnvironmentTableRow>().First();
        var items = (ItemsControl)header.Children[1];
        var cell = LayoutWidths.Token("Size.ReleaseCell");
        var changeAtMinimum = table.ChangeWidth <= table.ChangeMinWidth + 0.5;
        foreach (var column in Enumerable.Range(0, items.ItemCount).Select(items.ContainerFromIndex).OfType<Control>())
        {
            var badge = column.GetVisualDescendants().OfType<Badge>().Single();
            var text = badge.GetVisualDescendants().OfType<TextBlock>().Single();
            var columnBox = Boxes.Of(column, window);
            var badgeBox = Boxes.Of(badge, window);
            if (badgeBox.Left < columnBox.Left - 0.5 || badgeBox.Right > columnBox.Right + 0.5)
            {
                yield return $"{width}: the {badge.Text} badge leaves its column";
            }

            var natural = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily };
            natural.Measure(Size.Infinity);
            var whole = text.Bounds.Width >= natural.DesiredSize.Width - 0.5;
            if (!whole && !changeAtMinimum)
            {
                yield return $"{width}: the {badge.Text} badge is cut ({text.Bounds.Width:0} of {natural.DesiredSize.Width:0} px) while the change column can still give way";
            }

            if (!whole && (badge.TextTrimming != TextTrimming.CharacterEllipsis || badge.GetVisualAncestors().TakeWhile(a => a != column).Select(a => ToolTip.GetTip((Control)a)).OfType<string>().FirstOrDefault() is not string tip || !tip.StartsWith(badge.Text!, StringComparison.Ordinal)))
            {
                yield return $"{width}: the {badge.Text} badge is cut without an ellipsis and a tooltip naming it";
            }

            if (rename && badge.Text == LongName && whole && columnBox.Width <= cell + 0.5)
            {
                yield return $"{width}: the {LongName} column is no wider than a plain cell ({columnBox.Width:0} px)";
            }
        }

        if (rename && width == 1600 && !Enumerable.Range(0, items.ItemCount).Select(items.ContainerFromIndex).OfType<Control>()
                .Any(c => c.GetVisualDescendants().OfType<Badge>().Single().Text == LongName))
        {
            yield return $"{width}: no {LongName} column";
        }
    }

    private static IEnumerable<string> Check(Window window, WorkItemDetailView view, int width, double gap, double maximum, int rowsWithCells, int columns)
    {
        var table = view.GetVisualDescendants().OfType<EnvironmentTable>().SingleOrDefault(t => t.IsEffectivelyVisible);
        if (table is null)
        {
            yield return $"{width}: no Environments table";
            yield break;
        }

        var tableBox = Boxes.Of(table, window);
        var paneRight = Boxes.Of(view, window).Right;
        if (tableBox.Width > maximum + 0.5)
        {
            yield return $"{width}: the table is {tableBox.Width:0} px wide, over {maximum}";
        }

        if (tableBox.Right > paneRight + 0.5)
        {
            yield return $"{width}: the table ends at {tableBox.Right:0}, past the pane ({paneRight:0})";
        }

        var rows = table.GetVisualDescendants().OfType<EnvironmentTableRow>().ToList();
        var header = Cells(rows[0], window);
        if (header.Count != columns)
        {
            yield return $"{width}: {header.Count} column headers, expected {columns}";
            yield break;
        }

        foreach (var (column, i) in header.Select((c, i) => (c, i)))
        {
            if (column.Right > paneRight + 0.5)
            {
                yield return $"{width}: column {i + 1} ends at {column.Right:0}, past the pane ({paneRight:0})";
            }
        }

        var checkedRows = 0;
        var columnEnd = 0.0;
        var widestChange = 0.0;
        foreach (var row in rows.Skip(1))
        {
            var change = Boxes.Of(row.Children[0], window);
            columnEnd = change.Right;
            var cells = Cells(row, window);
            var title = row.GetVisualDescendants().OfType<TitleFirstRowPanel>().Single();
            var name = title.Children.OfType<TextBlock>().First().Text;

            // The change's own parts stay inside its column.
            foreach (var part in title.Children.Where(c => c.IsVisible && c.Bounds.Width > 0))
            {
                var right = Boxes.Of(part, window).Right;
                widestChange = Math.Max(widestChange, right);
                if (right > change.Right + 0.5)
                {
                    yield return $"{width}: a part of {name} leaves the change column";
                }
            }

            // The status is never trimmed: shown whole in its full or its one-word form, or not shown (the title takes the room).
            foreach (var status in title.Children.OfType<TextBlock>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0
                && TitleFirstRowPanel.GetRole(c) is RowRole.Badges or RowRole.CompactBadges))
            {
                if (status.Bounds.Width < NaturalWidth(status) - 0.5)
                {
                    yield return $"{width}: {name}'s status \"{status.Text}\" is trimmed";
                }
            }

            if (cells.Count == 0)
            {
                continue;
            }

            checkedRows++;
            if (cells[0].Left < change.Right - 0.5)
            {
                yield return $"{width}: {name}'s first cell overlaps its change";
            }

            if (cells[0].Left - change.Right > gap + 0.5)
            {
                yield return $"{width}: {name}'s first cell is {cells[0].Left - change.Right:0} px after the change column";
            }

            for (var i = 0; i < cells.Count; i++)
            {
                if (Math.Abs(cells[i].Left - header[i].Left) > 0.5 || Math.Abs(cells[i].Width - header[i].Width) > 0.5)
                {
                    yield return $"{width}: {name}'s cell {i + 1} is not under its header";
                }

                if (cells[i].Right > paneRight + 0.5)
                {
                    yield return $"{width}: {name}'s cell {i + 1} leaves the pane";
                }

                // Its text inside the cell, else trimmed with an ellipsis (the cell's tooltip says it whole).
                foreach (var text in CellTexts(row, i).Where(t => t.IsEffectivelyVisible))
                {
                    var box = Boxes.Of(text, window);
                    var natural = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily };
                    natural.Measure(Size.Infinity);
                    if (box.Left < cells[i].Left - 0.5 || box.Right > cells[i].Right + 0.5)
                    {
                        yield return $"{width}: {name}'s cell {i + 1} text \"{text.Text}\" leaves its cell";
                    }
                    else if (box.Width < natural.DesiredSize.Width - 0.5 && text.TextTrimming != TextTrimming.CharacterEllipsis)
                    {
                        yield return $"{width}: {name}'s cell {i + 1} text \"{text.Text}\" is cut without an ellipsis";
                    }
                }
            }
        }

        // The column is as wide as its widest change needs and no wider, so no cell sits far from the text of its change
        // (while it has its natural width: once it gives way, a change may drop a part and end short of it).
        // A status sits at the column's end after the badges' spacing and its own 4 px margin (Inset.Summary), so it may
        // end that far short of the column without being too far from its change.
        if (table.ChangeWidth >= table.ChangeNaturalWidth - 0.5 && columnEnd - widestChange > gap + 4 + 0.5)
        {
            yield return $"{width}: the change column ends {columnEnd - widestChange:0} px after its widest change";
        }

        if (checkedRows != rowsWithCells)
        {
            yield return $"{width}: {checkedRows} rows with cells, expected {rowsWithCells}";
        }
    }

    // One cell's text blocks.
    private static IEnumerable<TextBlock> CellTexts(EnvironmentTableRow row, int index) =>
        row.Children[1] is ItemsControl items && items.ContainerFromIndex(index) is Control cell
            ? cell.GetVisualDescendants().OfType<TextBlock>()
            : [];

    // A row's cells (or the header's column headers): the containers of its second child, in order.
    private static List<Rect> Cells(EnvironmentTableRow row, Window window) =>
        row.Children[1] is ItemsControl items
            ? [.. Enumerable.Range(0, items.ItemCount).Select(items.ContainerFromIndex).OfType<Control>().Select(c => Boxes.Of(c, window))]
            : [];

    private sealed class NoOpener : DevOpsDeck.App.Shared.Items.IItemOpener
    {
        public DevOpsDeck.App.Shared.Items.IItemTab? OpenBeside(DevOpsDeck.App.Shared.Items.ItemRef item) => null;
    }
}
