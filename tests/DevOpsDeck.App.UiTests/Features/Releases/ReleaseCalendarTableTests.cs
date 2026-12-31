using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Releases;

/// <summary>
/// The Releases calendar's words and tables, over invented rows (the fixtures have no version with only some of its parts on
/// an environment): the version or branch always shows, the parts have words of their own, "since" gives way first and what
/// waits last, a long sprint name keeps off its bar, and the row pointed at has its table under the calendar.
/// </summary>
public class ReleaseCalendarTableTests
{
    private static readonly string[] _parts = ["Storefront (web)", "Order service", "Docs site"];
    private static readonly string[] _environments = ["Test", "Prod", "Demo", "Acceptance with customers", "Training"];

    [Test]
    public async Task The_version_always_shows_and_the_words_give_way_in_order()
    {
        var (problems, widest, labels) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            var (view, window) = Shown(test, Calendar(), 1600);
            var panel = view.GetVisualDescendants().OfType<ReleaseCalendarPanel>().Single();
            var found = new List<string>();
            var atWidest = new List<string>();
            foreach (var width in LayoutWidths.Sweep(1600, 360))
            {
                window.Width = width;
                Settle(window);
                var words = panel.Drawn.Where(d => d.Piece == CalendarPiece.Text).ToList();
                if (width == 1600)
                {
                    atWidest.AddRange(words.Select(w => w.Text!));
                }

                foreach (var word in words)
                {
                    foreach (var other in panel.Drawn.Where(o => o.Piece != CalendarPiece.Fill && !ReferenceEquals(o, word) && o.Rect.Intersects(word.Rect)))
                    {
                        found.Add($"{width}: \"{word.Text}\" lies on {other.Piece} {other.Text}");
                    }

                    if (word.Rect.Right > panel.Bounds.Width + 0.5)
                    {
                        found.Add($"{width}: \"{word.Text}\" leaves the calendar");
                    }
                }

                // Per environment row: "since" only beside the parts note, and what waits before either wherever it has room at all.
                for (var i = 0; i < _environments.Length; i++)
                {
                    var row = panel.Drawn.Where(d => d.Piece == CalendarPiece.Text && Math.Abs(d.Rect.Center.Y - Middle(panel, 1 + i)) < 2).ToList();
                    var environment = panel.Calendar!.Environments[i];
                    var parts = CalendarTables.Words(environment.Running).Note;
                    if (parts is not null && environment.Running is not RunningUnknown
                        && row.Any(d => d.Text == environment.Since) && row.All(d => d.Text != parts))
                    {
                        found.Add($"{width}: {environment.Environment} says since without its parts");
                    }

                    if (width >= 500 && environment.Note is { } note && row.All(d => d.Text != note.Text) && row.Any(d => d.Text == parts || d.Text == environment.Since))
                    {
                        found.Add($"{width}: {environment.Environment} left out what waits before the rest");
                    }
                }

                foreach (var label in view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("small") && t.IsEffectivelyVisible))
                {
                    if (label.Text is "v2.7.3" or "main" && label.TextLayout.TextLines.Any(l => l.HasCollapsed))
                    {
                        found.Add($"{width}: the label {label.Text} is cut");
                    }
                }

                // The short names of environments stay whole beside what runs there.
                foreach (var badge in view.GetVisualDescendants().OfType<Badge>().Where(b => b.Text is "Test" or "Prod" or "Demo"))
                {
                    if (badge.GetVisualDescendants().OfType<TextBlock>().Any(t => t.TextLayout.TextLines.Any(l => l.HasCollapsed)))
                    {
                        found.Add($"{width}: the name {badge.Text} is cut");
                    }
                }

                var sprint = Boxes.Visible(view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text?.StartsWith("Sprint 24", StringComparison.Ordinal) == true), view);
                var bars = Boxes.Visible(panel, view);
                if (sprint.Right > bars.X - 4)
                {
                    found.Add($"{width}: the sprint's name touches its bar ({sprint}, {bars})");
                }
            }

            var said = view.GetVisualDescendants().OfType<TextBlock>().Where(t => AutomationProperties.GetName(t) is not null)
                .Select(t => $"{t.Text}|{AutomationProperties.GetName(t)}").ToList();
            window.Close();
            await Task.CompletedTask;
            return (found, atWidest, said);
        });

        await Assert.That(problems).IsEmpty();
        // The branch and the version stand in their bars though only some parts of them are there.
        await Assert.That(widest).Contains("main");
        await Assert.That(widest).Contains("v2.7.3");
        await Assert.That(widest).Contains("3 parts only");
        await Assert.That(widest).Contains("API only");
        await Assert.That(widest).Contains("different versions");
        await Assert.That(widest).Contains("parts differ");
        await Assert.That(labels).Contains("main|main, 3 parts only");
        await Assert.That(labels).Contains("v2.7.3|v2.7.3, API only");
        await Assert.That(labels).Contains("different versions|different versions");
        await Assert.That(labels).Contains("not known|not known");
    }

    [Test]
    public async Task The_row_pointed_at_has_its_table_under_the_calendar()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            var calendar = Calendar();
            var (view, window) = Shown(test, calendar, 900);
            var panel = view.GetVisualDescendants().OfType<ReleaseCalendarPanel>().Single();
            var body = view.FindControl<Grid>("Body")!;
            ToolTip.SetShowDelay(body, 0);
            var found = new List<string>();
            var hover = view.Hover;

            void Over(int row, double x = 300)
            {
                window.MouseMove(panel.TranslatePoint(new Point(x, Middle(panel, row)), window)!.Value, RawInputModifiers.None);
                Settle(window);
            }

            Rect TableBox() => Boxes.Of(hover.Table!.GetVisualAncestors().OfType<ToolTip>().First(), window);
            void Expect(bool holds, string what)
            {
                if (!holds)
                {
                    found.Add(what);
                }
            }

            Over(1);
            Expect(hover.IsOpen, "no table at a row");
            var bottom = Boxes.Of(body, window).Bottom;
            Expect(TableBox().Y >= bottom, $"the table covers the calendar ({TableBox()}, {bottom})");
            Expect(hover.Table!.Words.Contains("Test") && hover.Table.Words.Contains("main @ 4c1d9e2"), $"Test's table: {string.Join('|', hover.Table.Words)}");
            Expect(hover.Table.Words.Contains("Only Storefront (web), Order service and Docs site"), "the parts are not in the table");
            Expect(hover.Table.Words.Contains("v2.8.0 failed on web") && hover.Table.Words.Contains("Thu 10 Dec 09:00"), "the failure's time is not in the table");

            // Along the row, and between the rows, it stays the same one.
            var first = hover.Table;
            Over(1, 40);
            Expect(ReferenceEquals(first, hover.Table), "made again along the row");

            // The label too, and another row in its place.
            var label = view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text?.StartsWith("Sprint 24", StringComparison.Ordinal) == true);
            window.MouseMove(label.TranslatePoint(new Point(2, 4), window)!.Value, RawInputModifiers.None);
            Settle(window);
            Expect(hover.IsOpen && hover.Table!.Words.Contains("Sprint 24 - A sprint with a very long name that the label cuts"), "no whole sprint name at its label");
            Expect(hover.Table!.Words.Contains("v2.8.0 tagged"), "the tag is not in the table");
            Expect(TableBox().Y >= bottom, "the sprint's table covers the calendar");

            // Esc closes it and does no more; the same row keeps it away, another brings it back.
            var escape = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape };
            window.RaiseEvent(escape);
            Expect(!hover.IsOpen && escape.Handled, "Esc did not close the table");
            window.MouseMove(label.TranslatePoint(new Point(4, 4), window)!.Value, RawInputModifiers.None);
            Settle(window);
            Expect(!hover.IsOpen, "back at once after Esc");
            Over(2);
            Expect(hover.IsOpen, "no table after Esc on another row");

            // Off the calendar.
            window.MouseMove(new Point(1, window.Height - 2), RawInputModifiers.None);
            Settle(window);
            Expect(!hover.IsOpen, "still open off the calendar");

            // A read that keeps the row keeps the table with its new words, one that drops it closes it.
            var model = (ReleaseHeadViewModel)view.DataContext!;
            Over(2);
            model.Update(null, calendar with { TodayText = "today, 15 Dec", Today = 15.5 });
            Settle(window);
            Expect(hover.IsOpen && hover.Table!.Words.Contains("Prod"), "lost through a read");
            model.Update(null, calendar with { Today = 16.5, Environments = [calendar.Environments[0]] });
            Settle(window);
            Expect(!hover.IsOpen, "open though its row is gone");

            // A low window: never on the row pointed at, and the oldest rows left out where there is no room.
            model.Update(null, Calendar(history: 40));
            window.Height = 420;
            Settle(window);
            Over(1);
            var row = panel.TranslatePoint(new Point(0, Middle(panel, 1) - 15), window)!.Value.Y;
            var table = TableBox();
            Expect(table.Bottom <= row + 0.5 || table.Y >= row + 30 - 0.5, $"covers its row ({table}, row at {row})");
            Expect(table.Y >= -0.5 && table.Bottom <= 420.5, $"leaves the window ({table})");
            Expect(hover.Table!.Words.Any(w => w.EndsWith("earlier ones are not shown", StringComparison.Ordinal)), "the left out rows are not told");

            window.Close();
            await Task.CompletedTask;
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    // The middle of a calendar row, counting the sprint's row and then the environments'.
    private static double Middle(ReleaseCalendarPanel panel, int row)
    {
        double Token(string key) => (double)Application.Current!.FindResource(key)!;
        var height = Token("Size.Calendar.Row");
        return Token("Size.Calendar.Axis") + (height * row) + (row > 0 ? Token("Size.Calendar.Gap") : 0) + (height / 2);
    }

    private static (ReleaseHeadView View, Window Window) Shown(TestServices test, ReleaseCalendar calendar, double width)
    {
        var headers = _environments.Select((e, i) => new EnvironmentHeader(e, i % 2 == 0 ? BadgeTone.Orange : BadgeTone.Green)).ToList();
        var model = new ReleaseHeadViewModel(test.Services.Settings, headers);
        model.Update(null, calendar);
        if (model.IsFolded)
        {
            model.ToggleFold();
        }

        var view = new ReleaseHeadView { DataContext = model };
        var window = new Window { Width = width, Height = 900, Content = new Border { Child = view, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top } };
        window.Show();
        Settle(window);
        return (view, window);
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static CalendarRun Run(string app, string name, string label, params string[] only) => new(app, name, label, only);

    private static CalendarSpan Span(double from, double to, CalendarRunning running, bool isNow = false) =>
        new(from, to, running, isNow, IsVersion: true, "tip") { Since = new DateOnly(2026, 11, 30).AddDays((int)from), Until = new DateOnly(2026, 11, 30).AddDays((int)to), IsSinceKnown = true };

    private static CalendarEnvironment Environment(string name, CalendarRunning running, CalendarNote? note = null, int history = 1, IReadOnlyList<CalendarMark>? failures = null)
    {
        var spans = Enumerable.Range(0, history).Select(i => Span(8d * i / history, 8d * (i + 1) / history, new RunningAlike(Run("api", $"v2.6.{i}", $"v2.6.{i}")))).ToList();
        if (running is not RunningUnknown)
        {
            spans.Add(Span(8, 14.5, running, isNow: true));
        }

        return new CalendarEnvironment(name, running, spans, failures ?? [], running is RunningUnknown ? null : "since 8 Dec", note, $"{name}: said.");
    }

    private static ReleaseCalendar Calendar(int history = 1)
    {
        var waits = new CalendarNote("v2.8.0 waits", StatusKind.Waiting);
        var part = new CalendarPart(CalendarPhase.Development, 0, 28, true, ["Development", "Dev"], "tip") { First = new(2026, 11, 30), Last = new(2026, 12, 27) };
        var sprint = new CalendarSprint(
            "v2.8", "Sprint 24 - A sprint with a very long name that the label cuts", [part], null, [new CalendarTag(12, "tip") { Name = "v2.8.0", Day = new(2026, 12, 12) }], "said");
        return new ReleaseCalendar(new DateOnly(2026, 11, 30), 28, 14.5, "today, 14 Dec", [sprint],
        [
            Environment("Test", new RunningAlike(Run("web", "main", "main @ 4c1d9e2", _parts)), history: history,
                failures: [new CalendarMark(10, StatusKind.Failed, "v2.8.0 failed on web", "Thu 10 Dec 09:00")]),
            Environment("Prod", new RunningAlike(Run("api", "v2.7.3", "v2.7.3", "API")), waits),
            Environment("Demo", new RunningApart([Run("api", "v2.7.0", "v2.7.0"), Run("web", "v2.7.1", "v2.7.1")])),
            Environment("Acceptance with customers", new RunningApart([Run("api", "v2.7.2", "v2.7.2"), Run("web", "v2.7.2", "v2.7.2", "API")]), waits),
            Environment("Training", new RunningUnknown()),
        ]);
    }
}
