using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.LogText;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// <see cref="LogView"/> in a real (headless) layout with the app's theme: only the rows in view are drawn for a
/// 50,000-line log, the start place (top, first error, end), find with its count and moves, Times, and selection.
/// </summary>
public class LogViewTests
{
    private static LogDocument Big()
    {
        var lines = new List<string>(50_000);
        for (var i = 0; i < 50_000; i++)
        {
            lines.Add(i switch
            {
                10_000 => "2026-12-14T08:10:17.9000000Z ##[group]Middle group",
                10_010 => "2026-12-14T08:10:17.9000000Z ##[endgroup]",
                40_000 => "2026-12-14T08:10:17.9000000Z ##[error]The only error",
                _ => $"2026-12-14T08:10:17.9000000Z Passed Test.Case_{i} [3 ms]",
            });
        }

        return LogParser.Parse("big", lines, zone: TimeZoneInfo.Utc);
    }

    private sealed record Seen(int FirstRow, int LastRow, int Rows, string MatchText, int MatchLine, int FirstErrorRow, int FirstAfterError, int LastAtEnd, string Selected, bool TimesBefore, bool TimesAfter);

    [Test]
    public async Task A_big_log_draws_only_what_is_in_view_and_finds_and_jumps()
    {
        var seen = await HeadlessApp.RunAsync(() =>
        {
            var view = new LogView { Document = Big(), Start = LogStart.Top };
            var window = new Window { Width = 800, Height = 400, Content = view };
            window.Show();
            window.UpdateLayout();
            var lines = view.Lines!;
            var (first, last) = lines.VisibleRows;
            var rows = lines.Outline!.Rows.Count;

            view.SearchText = "Case_49999";
            window.UpdateLayout();
            var matchText = view.MatchText;
            var matchLine = view.Matches.Single().Line;

            view.JumpToFirstError();
            window.UpdateLayout();
            var errorRow = lines.Outline.RowOf(view.Document!.FirstError);
            var afterError = lines.VisibleRows.First;

            lines.ScrollToEdge(end: true);
            window.UpdateLayout();
            var atEnd = lines.VisibleRows.Last;

            view.FocusLines();
            lines.SelectAll();
            var selected = lines.SelectedText();

            var timesBefore = view.ShowTimes;
            view.ShowTimes = false;
            window.UpdateLayout();
            var timesAfter = lines.ShowTimes;
            window.Close();
            return Task.FromResult(new Seen(first, last, rows, matchText, matchLine, errorRow, afterError, atEnd, selected, timesBefore, timesAfter));
        });

        await Assert.That(seen.FirstRow).IsEqualTo(0);
        await Assert.That(seen.LastRow).IsLessThan(40);          // only the rows in view, not 50,000
        await Assert.That(seen.Rows).IsEqualTo(50_000 - 11 + 1);  // the middle group starts folded: its title stays
        await Assert.That(seen.MatchText).IsEqualTo("1 of 1");
        await Assert.That(seen.MatchLine).IsEqualTo(49_999);
        await Assert.That(seen.FirstAfterError).IsLessThanOrEqualTo(seen.FirstErrorRow);
        await Assert.That(seen.FirstErrorRow - seen.FirstAfterError).IsLessThan(40); // the error is in view
        await Assert.That(seen.LastAtEnd).IsEqualTo(seen.Rows - 1);
        await Assert.That(seen.Selected).StartsWith("Passed Test.Case_0 [3 ms]\nPassed Test.Case_1 [3 ms]");
        await Assert.That(seen.Selected).DoesNotContain("08:10:17");
        await Assert.That(seen.TimesBefore).IsTrue();
        await Assert.That(seen.TimesAfter).IsFalse();
    }

    [Test]
    public async Task It_opens_at_the_first_error_or_at_the_end_as_asked()
    {
        var (errorFirst, errorRow, endLast, rows) = await HeadlessApp.RunAsync(() =>
        {
            var document = Big();
            var atError = new LogView { Document = document, Start = LogStart.FirstError };
            var window = new Window { Width = 800, Height = 400, Content = atError };
            window.Show();
            window.UpdateLayout();
            var first = atError.Lines!.VisibleRows.First;
            var row = atError.Lines.Outline!.RowOf(document.FirstError);

            var atEnd = new LogView { Document = document, Start = LogStart.End };
            window.Content = atEnd;
            window.UpdateLayout();
            var last = atEnd.Lines!.VisibleRows.Last;
            var count = atEnd.Lines.Outline!.Rows.Count;
            window.Close();
            return Task.FromResult((first, row, last, count));
        });

        await Assert.That(errorRow - errorFirst).IsBetween(0, 40);
        await Assert.That(endLast).IsEqualTo(rows - 1);
    }

    // A running step's log read again with more lines: the view follows the end while the user is there, and stays put
    // once they scrolled up (never pulled down).
    [Test]
    public async Task A_log_read_again_with_more_lines_follows_the_end_only_while_the_view_is_there()
    {
        var seen = await HeadlessApp.RunAsync(() =>
        {
            static LogDocument Lines(int count) =>
                LogParser.Parse("running", [.. Enumerable.Range(0, count).Select(i => $"2026-12-14T08:10:17.9000000Z Line {i}")], zone: TimeZoneInfo.Utc);

            var view = new LogView { Document = Lines(200), Start = LogStart.End };
            var window = new Window { Width = 800, Height = 400, Content = view };
            window.Show();
            window.UpdateLayout();
            var startLast = view.Lines!.VisibleRows.Last;

            view.Document = Lines(300);
            window.UpdateLayout();
            var followedLast = view.Lines.VisibleRows.Last;

            view.Lines.ScrollToLine(50);
            window.UpdateLayout();
            var scrolledFirst = view.Lines.VisibleRows.First;
            view.Document = Lines(400);
            window.UpdateLayout();
            var keptFirst = view.Lines.VisibleRows.First;
            window.Close();
            return Task.FromResult((startLast, followedLast, scrolledFirst, keptFirst));
        });

        await Assert.That(seen.startLast).IsEqualTo(199);
        await Assert.That(seen.followedLast).IsEqualTo(299);
        await Assert.That(seen.scrolledFirst).IsLessThan(200);
        await Assert.That(seen.keptFirst).IsEqualTo(seen.scrolledFirst);
    }

    [Test]
    public async Task Ctrl_F_in_the_lines_focuses_the_find_box_and_F3_moves_round()
    {
        var (focusedFind, current) = await HeadlessApp.RunAsync(() =>
        {
            var view = new LogView
            {
                Document = LogParser.Parse("small", ["sofa one", "nothing", "sofa two", "sofa three"]),
                SearchText = "sofa",
            };
            var window = new Window { Width = 600, Height = 300, Content = view };
            window.Show();
            window.UpdateLayout();
            view.FocusLines();
            window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
            var inFind = window.FocusManager?.GetFocusedElement() is TextBox;
            view.MoveMatch(1);
            view.MoveMatch(1);
            view.MoveMatch(1);
            var at = view.CurrentMatch;
            window.Close();
            return Task.FromResult((inFind, at));
        });

        await Assert.That(focusedFind).IsTrue();
        await Assert.That(current).IsEqualTo(0); // three matches: the third move comes round to the first
    }

    [Test]
    public async Task The_shared_find_box_moves_on_Enter_and_Shift_Enter_and_Esc_gives_the_keys_back_to_the_lines()
    {
        var (afterEnter, afterShiftEnter, count, inLines) = await HeadlessApp.RunAsync(() =>
        {
            var view = new LogView
            {
                Document = LogParser.Parse("small", ["sofa one", "nothing", "sofa two", "sofa three"]),
                SearchText = "sofa",
            };
            var window = new Window { Width = 600, Height = 300, Content = view };
            window.Show();
            window.UpdateLayout();
            view.FocusLines();
            window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
            var start = view.CurrentMatch;
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            var enter = view.CurrentMatch - start;
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Shift);
            var shiftEnter = view.CurrentMatch - start;
            var text = view.GetVisualDescendants().OfType<FindBox>().Single().CountText;
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            var lines = window.FocusManager?.GetFocusedElement() is not TextBox;
            window.Close();
            return Task.FromResult((enter, shiftEnter, text, lines));
        });

        await Assert.That(afterEnter).IsEqualTo(1);
        await Assert.That(afterShiftEnter).IsEqualTo(0);
        await Assert.That(count).EndsWith("of 3");
        await Assert.That(inLines).IsTrue();
    }
}
