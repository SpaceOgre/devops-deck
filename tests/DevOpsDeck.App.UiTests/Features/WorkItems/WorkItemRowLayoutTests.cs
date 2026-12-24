using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.WorkItems;

/// <summary>
/// The work item row (<see cref="WorkItemRow"/>, two lines) laid out in a real (headless, Skia with Inter) visual tree from
/// 1600 px down to 300 (<see cref="LayoutWidths.Sweep"/>'s widths), with the gallery's invented samples
/// (<see cref="WorkItemRowSamples"/>) and the fixtures' rows on the Sprints page and home. On each width: no part overlaps
/// another (on its line or the other), nothing is drawn outside the row, the type icon, id and age are whole on line 1,
/// the state label is whole on line 2, the assignee's avatar is whole in front of its name or gone with it, line 1 trims
/// only its title, and a child's two lines share their indent. Across the sweep the environment badges go compact, the
/// assignee trims, the progress goes compact and the title trims; below the list pane's minimum (to 120 px, overlaps
/// only) the assignee goes, avatar and all.
/// </summary>
public class WorkItemRowLayoutTests
{
    private const int Narrowest = 300;

    // Below any list pane: the assignee goes after the environment badges, so only here does a sample drop it.
    private const int AssigneeGoneBy = 120;

    // Inset.UnderTitle and Inset.Nested, the tokens' left values.
    private const double UnderTitle = 24;
    private const double Nested = 24;

    [Test]
    public async Task The_samples_give_way_without_overlapping()
    {
        var seen = await HeadlessApp.RunAsync(() =>
        {
            var all = new Seen();
            foreach (var sample in WorkItemRowSamples.Rows())
            {
                Sweep(sample.Row, sample.Case, all, AssigneeGoneBy);
            }

            return Task.FromResult(all);
        });

        await Assert.That(seen.Problems).IsEmpty();
        await Assert.That(seen.TitleTrimmed).IsTrue();
        await Assert.That(seen.EnvironmentsCompact).IsTrue();
        await Assert.That(seen.AssigneeTrimmed).IsTrue();
        await Assert.That(seen.AssigneeDropped).IsTrue();
        await Assert.That(seen.ProgressCompact).IsTrue();
        await Assert.That(seen.ChildrenChecked).IsTrue();
    }

    [Test]
    public async Task The_progress_badge_says_what_it_counts_on_hover_and_to_a_screen_reader()
    {
        var problems = await HeadlessApp.RunAsync(() =>
        {
            var found = new List<string>();
            var model = WorkItemRowSamples.Rows().First(s => s.Row.HasProgress).Row;
            var row = new WorkItemRow { DataContext = model };
            var window = new Window { Content = row };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var holder = row.GetVisualDescendants().OfType<FitSwitch>().Last();
            var badges = holder.GetVisualDescendants().OfType<Badge>().ToList();
            var tip = ToolTip.GetTip(holder) as string;
            if (tip != model.ProgressToolTip || tip.Length == 0 || badges.Count != 2
                || badges.Any(b => AutomationProperties.GetName(b) != tip))
            {
                found.Add($"tooltip {tip}, names {string.Join(" | ", badges.Select(AutomationProperties.GetName))}");
            }

            window.Close();
            return Task.FromResult(found);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments(4140)] // the long-titled story with progress, someone else's
    [Arguments(4144)] // an unassigned bug without a story
    [Arguments(4141)] // a task under that story
    [Arguments(4131)] // a story with progress and three environment badges (its fields)
    [Arguments(4132)] // a task with two environment badges
    [Arguments(4139)] // a bug with one
    public async Task A_sprints_page_row_gives_way_without_overlapping(int id)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new SprintsViewModel(test.Services.Connection.Current!, test.Services);
            page.OnShown();
            await page.WhenLoadedAsync();
            Dispatcher.UIThread.RunJobs();
            var seen = new Seen();
            Sweep(page.Board.VisibleRows().First(r => r.Id == id), $"#{id}", seen);
            page.OnHidden();
            return seen.Problems;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments(4166, false)] // the backlog's long-titled story, someone else's, closed (its chevron)
    [Arguments(4166, true)] // the same, open
    [Arguments(4160, false)] // my story with four children, closed
    [Arguments(4160, true)] // the same, open
    [Arguments(4164, true)] // a task in a state the process does not map ("Blocked"), under its open story
    [Arguments(4163, true)] // a bug at task level under my story
    [Arguments(4165, false)] // an unassigned story without children: the fold column without a chevron
    public async Task A_backlog_view_row_gives_way_without_overlapping(int id, bool open)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new SprintsViewModel(test.Services.Connection.Current!, test.Services);
            page.OnShown();
            _ = page.StartAction("view:backlog");
            await page.WhenLoadedAsync();
            _ = page.StartAction($"select-work-item:{id}");
            _ = open && page.Backlog.SetStoryOpen(id, true);
            Dispatcher.UIThread.RunJobs();
            var seen = new Seen();
            var model = page.Backlog.VisibleRows().First(r => r.Id == id);
            if (!model.HasFoldColumn || (model.IsStoryHeader && model.IsOpen != (open && model.CanFold)))
            {
                seen.Problems.Add($"#{id}: the fold column {model.HasFoldColumn}, open {model.IsOpen}, can fold {model.CanFold}");
            }

            Sweep(model, $"#{id} on the backlog ({(open ? "open" : "closed")})", seen);
            page.OnHidden();
            return seen.Problems;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_story_shown_outside_its_sprint_says_so_greyed_and_the_note_gives_way_first()
    {
        // Story 4135 (Sprint 23) also heads its task 4138 in Sprint 24: that row's title is greyed (Text.Muted, as Azure
        // DevOps greys a parent from another sprint) and the same story in its own sprint is not; its "Story in Sprint 23"
        // note shows while the row is wide, never overlaps, and goes before the assignee trims.
        var (problems, shownWide, goneFirst, greyed) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new SprintsViewModel(test.Services.Connection.Current!, test.Services);
            page.OnShown();
            await page.WhenLoadedAsync();
            Dispatcher.UIThread.RunJobs();
            var model = page.Board.VisibleRows().Last(r => r.Id == 4135);
            var own = page.Board.VisibleRows().First(r => r.Id == 4135);
            var seen = new Seen();
            Sweep(model, "#4135 in Sprint 24", seen);

            var row = new WorkItemRow { DataContext = model };
            var window = new Window { Width = 1600, Height = 400, Content = new Border { Child = row, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left } };
            window.Show();
            var second = row.GetVisualDescendants().OfType<PriorityRowPanel>().ToList()[1];
            var note = second.Children.OfType<TextBlock>().Single(t => t.Text == model.SprintNote);
            var muted = ((ISolidColorBrush)row.FindResource(row.ActualThemeVariant, "Text.Muted")!).Color;
            var greyed = ColourOf(TitleOf(row)) == muted && !ReferenceEquals(own, model);
            var ownRow = new WorkItemRow { DataContext = own };
            var ownWindow = new Window { Width = 1600, Height = 400, Content = ownRow };
            ownWindow.Show();
            Dispatcher.UIThread.RunJobs();
            greyed &= ColourOf(TitleOf(ownRow)) != muted;
            ownWindow.Close();
            var assignee = second.Children.OfType<DockPanel>().Single();
            var wide = false;
            var first = true;
            double? assigneeWidest = null;
            foreach (var width in LayoutWidths.Sweep(1600, Narrowest))
            {
                row.Width = width;
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var noteWidth = second.WidthOf(note);
                var assigneeWidth = second.WidthOf(assignee);
                assigneeWidest ??= assigneeWidth;
                wide |= width == 1600 && noteWidth > 0;
                if (noteWidth > 0 && assigneeWidth < assigneeWidest - 0.5)
                {
                    first = false;
                }
            }

            window.Close();
            page.OnHidden();
            return (seen.Problems, wide, first, greyed);
        });

        await Assert.That(problems).IsEmpty();
        await Assert.That(shownWide).IsTrue();
        await Assert.That(goneFirst).IsTrue();
        await Assert.That(greyed).IsTrue();
    }

    private static Color? ColourOf(TextBlock text) => (text.Foreground as ISolidColorBrush)?.Color;

    // The title on a row's line 1: the text that gives way.
    private static TextBlock TitleOf(WorkItemRow row) =>
        row.GetVisualDescendants().OfType<PriorityRowPanel>().First().Children.OfType<TextBlock>()
            .Single(t => PriorityRowPanel.GetGiveWay(t) == 9);

    [Test]
    [Arguments(4110)] // Robin Sample's story, not mine: the assignee shows
    [Arguments(4101)] // my story: two environment badges
    [Arguments(4102)] // my task under it: two
    [Arguments(4103)] // my bug: one
    [Arguments(4114)] // my task alone: only its state on line 2
    public async Task A_home_row_gives_way_without_overlapping(int id)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new WorkItemPanel(fixtures.Connection, test.Services);
            await panel.WhenLoadedAsync();
            Dispatcher.UIThread.RunJobs();
            var seen = new Seen();
            Sweep(panel.VisibleRows().First(r => r.Id == id), $"#{id}", seen);
            return seen.Problems;
        });

        await Assert.That(problems).IsEmpty();
    }

    private sealed class Seen
    {
        public List<string> Problems { get; } = [];

        public bool TitleTrimmed { get; set; }

        public bool EnvironmentsCompact { get; set; }

        public bool AssigneeTrimmed { get; set; }

        public bool AssigneeDropped { get; set; }

        public bool ProgressCompact { get; set; }

        public bool ChildrenChecked { get; set; }
    }

    private static void Sweep(WorkItemRowViewModel model, string name, Seen seen, int narrowest = Narrowest)
    {
        var row = new WorkItemRow { DataContext = model };
        var window = new Window { Width = 1600, Height = 400, Content = new Border { Child = row, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left } };
        window.Show();
        var lines = row.GetVisualDescendants().OfType<PriorityRowPanel>().ToList();
        var (first, second) = (lines[0], lines[1]);
        var title = first.Children.OfType<TextBlock>().Single(t => PriorityRowPanel.GetGiveWay(t) == 9);
        var assignee = second.Children.OfType<DockPanel>().Single();
        var avatar = assignee.GetVisualDescendants().OfType<Avatar>().Single();
        var state = second.Children.OfType<StateLabel>().Single();
        var environments = model.Environments.Any ? second.Children.OfType<FitSwitch>().First() : null;
        var progress = model.HasProgress ? second.Children.OfType<FitSwitch>().Last() : null;
        var natural = new Dictionary<Control, double>();
        var widestTitle = 0.0;
        var widestAssignee = 0.0;
        foreach (var width in LayoutWidths.Sweep(1600, narrowest))
        {
            row.Width = width;
            window.Width = width;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var at = $"{name} at {width}";

            var shown = lines
                .SelectMany(line => line.Children.Where(c => c.IsVisible).Select(c => (Line: line, Part: c)))
                .Select(p => (p.Line, p.Part, Rect: Boxes.Visible(p.Part, row)))
                .Where(p => p.Rect.Width > 0 && p.Rect.Height > 0)
                .ToList();
            // The Backlog view's chevron: inside the row, clear of both lines.
            if (row.GetVisualDescendants().OfType<Button>().FirstOrDefault(c => c.IsEffectivelyVisible) is { } chevron)
            {
                var place = Boxes.Visible(chevron, row);
                if (place.X < -0.5 || place.Bottom > row.Bounds.Height + 0.5 || place.Width <= 0)
                {
                    seen.Problems.Add($"{at}: the chevron {place} is not inside the row ({row.Bounds.Size})");
                }

                foreach (var part in shown.Where(p => p.Rect.Intersects(place)))
                {
                    seen.Problems.Add($"{at}: the chevron {place} overlaps {Describe(part.Part)} {part.Rect}");
                }
            }
            else if (model.CanFold)
            {
                seen.Problems.Add($"{at}: a story with tasks or bugs shows no chevron");
            }

            for (var i = 0; i < shown.Count; i++)
            {
                for (var j = i + 1; j < shown.Count; j++)
                {
                    if (shown[i].Rect.Intersects(shown[j].Rect))
                    {
                        seen.Problems.Add($"{at}: {Describe(shown[i].Part)} {shown[i].Rect} overlaps {Describe(shown[j].Part)} {shown[j].Rect}");
                    }
                }

                var rect = shown[i].Rect;
                if (width >= Narrowest && (rect.X < -0.5 || rect.Right > width + 0.5 || rect.Y < -0.5 || rect.Bottom > row.Bounds.Height + 0.5))
                {
                    seen.Problems.Add($"{at}: {Describe(shown[i].Part)} {rect} is drawn outside the row ({row.Bounds.Size})");
                }
            }

            if (width < Narrowest)
            {
                // Below the list pane's minimum only overlaps (above) and the assignee's going are checked.
                var part = Boxes.Visible(assignee, row);
                seen.AssigneeDropped |= assignee.IsVisible && part.Width <= 0;
                seen.AssigneeTrimmed |= assignee.IsVisible && part.Width > 0 && part.Width < widestAssignee - 0.5;
                seen.ProgressCompact |= progress is { ShowsCompact: true };
                continue;
            }

            foreach (var line in lines)
            {
                foreach (var part in line.Children.Where(c => c.IsVisible))
                {
                    natural[part] = Math.Max(natural.GetValueOrDefault(part), line.WidthOf(part));
                }
            }

            // Line 1 trims only its title: the icon, the id and the age stay whole.
            foreach (var part in first.Children.Where(c => c != title))
            {
                if (Boxes.Visible(part, row).Width < natural[part] - 0.5)
                {
                    seen.Problems.Add($"{at}: {Describe(part)} on line 1 is not whole ({Boxes.Visible(part, row).Width} of {natural[part]})");
                }
            }

            // The state never gives way.
            if (Boxes.Visible(state, row).Width < natural[state] - 0.5)
            {
                seen.Problems.Add($"{at}: the state is not whole ({Boxes.Visible(state, row).Width} of {natural[state]})");
            }

            // The avatar belongs to the name beside it: whole inside the assignee's part, or gone with it.
            var assigneePart = Boxes.Visible(assignee, row);
            if (avatar.IsEffectivelyVisible)
            {
                var avatarRect = Boxes.Visible(avatar, row);
                if (assigneePart.Width <= 0 ? avatarRect.Width > 0 : !assigneePart.Contains(avatarRect) || avatarRect.Width < avatar.Width - 0.5)
                {
                    seen.Problems.Add($"{at}: the avatar is not whole in front of the name, nor gone with it ({avatarRect} in {assigneePart})");
                }
            }

            if (assignee.IsVisible)
            {
                seen.AssigneeDropped |= assigneePart.Width <= 0;
                if (assigneePart.Width > 0)
                {
                    widestAssignee = Math.Max(widestAssignee, assigneePart.Width);
                    seen.AssigneeTrimmed |= assigneePart.Width < widestAssignee - 0.5;
                }
            }

            if (environments is not null)
            {
                seen.EnvironmentsCompact |= environments.ShowsCompact && Boxes.Visible(environments, row).Width > 0;
            }

            if (progress is not null)
            {
                seen.ProgressCompact |= progress.ShowsCompact;
                if (Boxes.Visible(progress, row).Width <= 0)
                {
                    seen.Problems.Add($"{at}: the progress is gone");
                }
            }

            // A child's two lines share their indent: line 2 starts under the title.
            var firstX = first.TranslatePoint(default, row)!.Value.X;
            var secondX = second.TranslatePoint(default, row)!.Value.X;
            if (Math.Abs(secondX - firstX - UnderTitle) > 0.5)
            {
                seen.Problems.Add($"{at}: line 2 starts at {secondX}, not under the title ({firstX} + {UnderTitle})");
            }

            // The Backlog view's fold column (Size.Control) comes first on its rows; a child is indented under it as well.
            var fold = model.HasFoldColumn ? LayoutWidths.Token("Size.Control") : 0;
            if (model.IsChild)
            {
                seen.ChildrenChecked = true;
                if (Math.Abs(firstX - (fold + Nested)) > 0.5)
                {
                    seen.Problems.Add($"{at}: a child's line 1 starts at {firstX}, not indented by {fold + Nested}");
                }
            }
            else if (Math.Abs(firstX - fold) > 0.5)
            {
                seen.Problems.Add($"{at}: line 1 starts at {firstX}, not at {fold}");
            }

            var titleWidth = Boxes.Visible(title, row).Width;
            widestTitle = Math.Max(widestTitle, titleWidth);
            seen.TitleTrimmed |= titleWidth < widestTitle - 0.5;
        }

        window.Close();
    }

    private static string Describe(Control control) => control switch
    {
        TextBlock text => $"'{text.Text}'",
        _ => control.GetType().Name,
    };
}
