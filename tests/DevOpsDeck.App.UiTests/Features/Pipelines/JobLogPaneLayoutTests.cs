using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// An open job in a real (headless) <see cref="PipelineRunDetailView"/>: fixture run 9117 read as a side pane tab, its
/// first failed job open (Search API tests, at Run tests), from 1600 px down to the side pane's minimum. From the pane that
/// holds the column's minimum, the divider and the log's minimum (<see cref="LogStepsLimits.PaneMin"/>) the steps are a
/// full-height column left of the log, at least its minimum wide, the log at least its own; narrower they are above the
/// log, the whole width and at most <c>Size.LogSteps.Max</c> high. Either way the open step is in the steps' view, the
/// run's header and actions stay inside the pane, and nothing leaves it. A step without a log says so in the log's area.
/// </summary>
public class JobLogPaneLayoutTests
{
    private static readonly int[] _switchWidths = [440, 1600, 440, 1600];

    [Test]
    public async Task The_steps_are_a_column_beside_the_log_when_it_fits_and_above_it_otherwise()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view, tab, fixtures, test) = await OpenAsync();
            var limits = LayoutWidths.LogStepsLimits();
            var found = new List<string>();
            foreach (var width in LayoutWidths.Sweep(1600, (int)LayoutWidths.Token("Size.SidePane.Min")))
            {
                window.Width = width;
                Layouts.Settle(window);
                found.AddRange(Check(view, tab.Detail.JobLog, width, limits));
            }

            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments(1200)]
    [Arguments(440)]
    public async Task A_step_without_a_log_says_so_in_the_logs_area(int width)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view, tab, fixtures, test) = await OpenAsync();
            window.Width = width;
            await Assert.That(tab.Detail.StartAction("open-step:Publish test results")).IsTrue();
            Layouts.Settle(window);
            var found = new List<string>();
            var line = view.FindControl<TextBlock>("NoLogLine")!;
            var area = view.FindControl<DockPanel>("LogArea")!;
            var steps = view.FindControl<Border>("StepsHost")!;
            if (!line.IsEffectivelyVisible || line.Text != "Publish test results has no log: skipped, nothing was written.")
            {
                found.Add($"{width}: no line for the step without a log ({line.Text})");
            }
            else if (!Inside(Boxes.Of(line, view), Boxes.Of(area, view)) || Boxes.Of(line, view).Intersects(Boxes.Of(steps, view)))
            {
                found.Add($"{width}: the line is not in the log's area");
            }

            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments(1200)]
    [Arguments(440)]
    public async Task F_moves_the_keyboard_between_the_steps_and_the_logs_lines(int width)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view, tab, fixtures, test) = await OpenAsync();
            window.Width = width;
            Layouts.Settle(window);
            var found = new List<string>();
            var steps = view.FindControl<Border>("StepsHost")!;
            var log = view.FindControl<LogView>("Log")!;
            log.FocusLines();
            Layouts.Settle(window);
            foreach (var (into, host) in new (string, Visual)[] { ("the steps", steps), ("the log", log) })
            {
                await Assert.That(tab.Detail.StartAction(PipelineRunDetailViewModel.FocusLogStepsAction)).IsTrue();
                Layouts.Settle(window);
                var focused = window.FocusManager?.GetFocusedElement() as Visual;
                if (focused is null || (focused != host && !host.IsVisualAncestorOf(focused)))
                {
                    found.Add($"{width}: F did not move the keyboard into {into} ({focused?.GetType().Name ?? "nothing"})");
                }
            }

            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    // A refresh rebuilt every row, so the column's scroll went back to the top and the keyboard's row
    // lost its focus (j/k, F and Esc stopped until a click).
    [Test]
    [Arguments(1200)]
    [Arguments(440)]
    public async Task A_refresh_with_a_job_open_keeps_the_keyboards_row_and_the_columns_scroll(int width)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view, tab, fixtures, test) = await OpenAsync();
            window.Width = width;
            var log = tab.Detail.JobLog;
            var stages = tab.Detail.Selected!.Stages;
            log.Update(WithJobs(stages, 300));
            Layouts.Settle(window);
            var scroll = view.FindControl<ScrollViewer>("StepsScroll")!;
            scroll.Offset = new Vector(0, 3000);
            Layouts.Settle(window);
            var found = new List<string>();
            var list = view.FindControl<ItemsControl>("OutlineList")!;
            var viewport = Boxes.Of(scroll, view);
            var button = list.GetRealizedContainers()
                .Select(c => c.GetVisualDescendants().OfType<Button>().FirstOrDefault())
                .FirstOrDefault(b => b is { DataContext: LogJobRow { IsOpen: false } } && Inside(Boxes.Of(b, view), viewport));
            if (button is null)
            {
                found.Add($"{width}: no job row in view after scrolling");
                return found;
            }

            button.Focus(NavigationMethod.Directional);
            Layouts.Settle(window);
            var key = ((LogJobRow)button.DataContext!).Key;
            var offset = scroll.Offset.Y;
            // The run's test results are read beside it and may still be arriving.
            var before = fixtures.RequestsWithoutTests.Count;

            log.Update(WithJobs(stages, 300)); // a refresh: new rows from the list
            Layouts.Settle(window);

            var focused = (window.FocusManager?.GetFocusedElement() as Control)?.DataContext;
            if (focused is not LogJobRow job || job.Key != key)
            {
                found.Add($"{width}: the focus went from {key} to {focused?.ToString() ?? "nothing"}");
            }

            if (Math.Abs(scroll.Offset.Y - offset) > 0.5)
            {
                found.Add($"{width}: the column scrolled from {offset:0} to {scroll.Offset.Y:0}");
            }

            if (fixtures.RequestsWithoutTests.Skip(before).ToList() is { Count: > 0 } more)
            {
                found.Add($"{width}: the refresh of the column read more: {string.Join(", ", more)}");
            }

            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    // The keyboard stays on the job opened from the column (its row moves as the steps change places).
    [Test]
    public async Task Opening_another_job_from_the_column_keeps_the_focus_on_it()
    {
        var focused = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view, tab, fixtures, test) = await OpenAsync();
            window.Width = 1200;
            Layouts.Settle(window);
            var list = view.FindControl<ItemsControl>("OutlineList")!;
            var button = list.GetRealizedContainers()
                .Select(c => c.GetVisualDescendants().OfType<Button>().FirstOrDefault())
                .First(b => b is { DataContext: LogJobRow { Name: "Contract tests" } })!;
            button.Focus(NavigationMethod.Directional);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await tab.Detail.JobLog.Loaded;
            Layouts.Settle(window);
            var now = (window.FocusManager?.GetFocusedElement() as Control)?.DataContext as LogJobRow;
            var result = (now?.Name, now?.IsOpen, tab.Detail.JobLog.Title);
            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return result;
        });

        await Assert.That(focused.Name).IsEqualTo("Contract tests");
        await Assert.That(focused.IsOpen).IsTrue();
        await Assert.That(focused.Title).IsEqualTo("Integration tests › Contract tests");
    }

    // The column was not virtualised, so a run with hundreds of jobs built every row.
    [Test]
    [Arguments(1200)]
    [Arguments(440)]
    public async Task A_run_with_300_jobs_builds_only_the_rows_in_view(int width)
    {
        var (realized, total) = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view, tab, fixtures, test) = await OpenAsync();
            window.Width = width;
            tab.Detail.JobLog.Update(WithJobs(tab.Detail.Selected!.Stages, 300));
            Layouts.Settle(window);
            var list = view.FindControl<ItemsControl>("OutlineList")!;
            var result = (list.GetRealizedContainers().Count(), tab.Detail.JobLog.Outline.Count);
            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return result;
        });

        await Assert.That(total).IsGreaterThan(300);
        await Assert.That(realized).IsLessThan(60); // 900 px of 28 px rows, with the panel's own margin
    }

    // The column's maximum was set at its last layout only, so after narrowing the pane a drag could
    // squeeze the log under its minimum, and after widening the old smaller maximum still held. A drag sets the column's
    // width; the grid keeps it within the maximum.
    [Test]
    public async Task A_drag_after_the_pane_is_resized_keeps_to_the_new_limits()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view, tab, fixtures, test) = await OpenAsync();
            var limits = LayoutWidths.LogStepsLimits();
            var pane = view.FindControl<Grid>("LogPane")!;
            var area = view.FindControl<DockPanel>("LogArea")!;
            var column = pane.ColumnDefinitions[0];

            window.Width = 900;
            Layouts.Settle(window);
            column.Width = new GridLength(800); // dragged far right
            Layouts.Settle(window);
            var narrowed = (column.ActualWidth, area.Bounds.Width);

            window.Width = 1600;
            Layouts.Settle(window);
            column.Width = new GridLength(800);
            Layouts.Settle(window);
            var widened = column.ActualWidth;
            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return (narrowed, widened, limits);
        });

        await Assert.That(seen.narrowed.ActualWidth).IsEqualTo(900 - seen.limits.Splitter - seen.limits.LogMin);
        await Assert.That(seen.narrowed.Item2).IsGreaterThanOrEqualTo(seen.limits.LogMin - 0.5);
        await Assert.That(seen.widened).IsEqualTo(800);
    }

    // No width is set with the divider's keys: the divider takes no focus (as every
    // pane divider, GridSplitter.pane), so no key moves it and a drag is the only way; this pins that.
    [Test]
    public async Task The_divider_takes_no_focus_so_only_a_drag_moves_it()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view, tab, fixtures, test) = await OpenAsync();
            window.Width = 1200;
            Layouts.Settle(window);
            var column = view.FindControl<Grid>("LogPane")!.ColumnDefinitions[0];
            var before = column.ActualWidth;
            var splitter = view.FindControl<GridSplitter>("StepsSplitter")!;
            var focused = splitter.Focus();
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Layouts.Settle(window);
            var result = (focused, splitter.Focusable, moved: column.ActualWidth != before);
            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return result;
        });

        await Assert.That(seen.focused).IsFalse();
        await Assert.That(seen.Focusable).IsFalse();
        await Assert.That(seen.moved).IsFalse();
    }

    // A saved width is the column's in a wide pane; a dragged one is saved for the next run pane.
    [Test]
    public async Task A_saved_width_is_used_and_a_dragged_width_is_saved()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            var fixtures = new DefaultFixtures(withApprovals: false);
            var test = fixtures.Services();
            test.Services.Settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { LogStepsWidth = 400 } });
            var (window, view, tab, _, _) = await OpenAsync(fixtures, test);
            window.Width = 1600;
            Layouts.Settle(window);
            var column = view.FindControl<Grid>("LogPane")!.ColumnDefinitions[0];
            var used = column.ActualWidth;
            var splitter = view.FindControl<GridSplitter>("StepsSplitter")!;
            column.Width = new GridLength(450); // what a drag leaves
            Layouts.Settle(window);
            splitter.RaiseEvent(new Avalonia.Input.VectorEventArgs { RoutedEvent = Avalonia.Controls.Primitives.Thumb.DragCompletedEvent, Vector = new Vector(50, 0) });
            var saved = test.Services.Settings.Current.PipelineRunOptions.LogStepsWidth;
            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return (used, saved);
        });

        await Assert.That(seen.used).IsEqualTo(400);
        await Assert.That(seen.saved).IsEqualTo(450);
    }

    // An unknown width counted as wide, so a 440 px side pane drew the column beside, then flipped.
    [Test]
    public async Task A_narrow_pane_lays_the_steps_out_above_the_log_from_its_first_frame()
    {
        var layouts = await HeadlessApp.RunAsync(async () =>
        {
            var fixtures = new DefaultFixtures(withApprovals: false);
            var test = fixtures.Services();
            var tab = new PipelineRunItemTab(9117, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await Assert.That(tab.Detail.StartAction("open-job")).IsTrue();
            await tab.Detail.JobLog.Loaded;
            var seen = new List<bool> { tab.Detail.JobLog.IsStepsBeside };
            tab.Detail.JobLog.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(JobLogViewModel.Column))
                {
                    seen.Add(tab.Detail.JobLog.IsStepsBeside);
                }
            };
            var view = new PipelineRunDetailView { DataContext = tab.Detail };
            var window = new Window { Width = 440, Height = 900, Content = view };
            window.Show();
            Layouts.Settle(window);
            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return seen;
        });

        await Assert.That(layouts).DoesNotContain(true);
    }

    // A log open across the switch between the two layouts: the same step, the same lines read once, the same place.
    [Test]
    public async Task A_log_open_across_the_layout_switch_keeps_its_step_its_place_and_reads_nothing_more()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            var (window, view, tab, fixtures, test) = await OpenAsync();
            var log = tab.Detail.JobLog;
            await Assert.That(tab.Detail.StartAction("open-job:Indexer tests")).IsTrue(); // 50,033 lines
            await log.Loaded;
            window.Width = 1600;
            Layouts.Settle(window);
            var lines = view.GetVisualDescendants().OfType<LogLines>().Single();
            lines.Offset = new Vector(0, 10 * lines.Bounds.Height);
            Layouts.Settle(window);
            var step = log.Step;
            var document = log.Document;
            var offset = lines.Offset.Y;
            // The run's test results are read beside it and may still be arriving.
            var before = fixtures.RequestsWithoutTests.Count;
            var found = new List<string>();
            foreach (var width in _switchWidths)
            {
                window.Width = width;
                Layouts.Settle(window);
                if (!ReferenceEquals(log.Step, step) || !ReferenceEquals(log.Document, document) || !(log.Step?.IsSelected ?? false))
                {
                    found.Add($"{width}: the step or its lines changed");
                }
            }

            if (Math.Abs(view.GetVisualDescendants().OfType<LogLines>().Single().Offset.Y - offset) > 0.5)
            {
                found.Add($"the log moved from {offset:0} to {lines.Offset.Y:0}");
            }

            if (fixtures.RequestsWithoutTests.Skip(before).ToList() is { Count: > 0 } more)
            {
                found.Add($"the switch read more: {string.Join(", ", more)}");
            }

            window.Close();
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
            return (found, offset);
        });

        await Assert.That(seen.offset).IsGreaterThan(0);
        await Assert.That(seen.found).IsEmpty();
    }

    // The run's stages with one more stage of <paramref name="count"/> jobs, as new rows each time (what a refresh gives).
    private static IReadOnlyList<StageRow> WithJobs(IReadOnlyList<StageRow> stages, int count)
    {
        var jobs = Enumerable.Range(1, count)
            .Select(i => new JobRow(
                new JobSnapshot(new Guid(i, 0, 0, new byte[8]), $"Matrix job {i:000}", i, StageState.Completed, StageResult.Succeeded, null, null, null, null, []),
                "Matrix",
                null))
            .ToList();
        return [.. stages, new StageRow("Matrix", StatusKind.Succeeded, "succeeded", []) { Jobs = jobs }];
    }

    private static Task<(Window Window, PipelineRunDetailView View, PipelineRunItemTab Tab, DefaultFixtures Fixtures, TestServices Test)> OpenAsync()
    {
        var fixtures = new DefaultFixtures(withApprovals: false);
        return OpenAsync(fixtures, fixtures.Services());
    }

    private static async Task<(Window Window, PipelineRunDetailView View, PipelineRunItemTab Tab, DefaultFixtures Fixtures, TestServices Test)> OpenAsync(
        DefaultFixtures fixtures, TestServices test)
    {
        var tab = new PipelineRunItemTab(9117, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var view = new PipelineRunDetailView { DataContext = tab.Detail };
        var window = new Window { Width = 1600, Height = 900, Content = view };
        window.Show();
        Layouts.Settle(window);
        await Assert.That(tab.Detail.StartAction("open-job")).IsTrue();
        await tab.Detail.JobLog.Loaded;
        Layouts.Settle(window);
        return (window, view, tab, fixtures, test);
    }

    private static IEnumerable<string> Check(PipelineRunDetailView view, JobLogViewModel log, int width, LogStepsLimits limits)
    {
        var pane = Boxes.Of(view, view);
        var steps = Boxes.Of(view.FindControl<Border>("StepsHost")!, view);
        var area = Boxes.Of(view.FindControl<DockPanel>("LogArea")!, view);
        var scroll = view.FindControl<ScrollViewer>("StepsScroll")!;
        var beside = pane.Width >= limits.PaneMin;
        if (log.IsStepsBeside != beside)
        {
            yield return $"{width}: steps beside the log is {log.IsStepsBeside} in a {pane.Width:0} px pane";
        }

        if (beside)
        {
            if (steps.Right > area.Left + 0.5)
            {
                yield return $"{width}: the column ({steps.Right:0}) runs into the log ({area.Left:0})";
            }

            if (Math.Abs(steps.Top - area.Top) > 0.5 || Math.Abs(steps.Bottom - area.Bottom) > 0.5)
            {
                yield return $"{width}: the column is not as tall as the log ({steps.Top:0}-{steps.Bottom:0} beside {area.Top:0}-{area.Bottom:0})";
            }

            if (steps.Width < limits.Min - 0.5 || area.Width < limits.LogMin - 0.5)
            {
                yield return $"{width}: the column is {steps.Width:0} px and the log {area.Width:0} px, under their minimums";
            }
        }
        else
        {
            if (steps.Bottom > area.Top + 0.5)
            {
                yield return $"{width}: the steps ({steps.Bottom:0}) run into the log ({area.Top:0})";
            }

            if (scroll.Bounds.Height > LayoutWidths.Token("Size.LogSteps.Max") + 0.5)
            {
                yield return $"{width}: the steps take {scroll.Bounds.Height:0} px above the log";
            }

            if (steps.Width < pane.Width - 0.5)
            {
                yield return $"{width}: the steps above the log are {steps.Width:0} px of {pane.Width:0}";
            }
        }

        foreach (var (name, box) in new[] { ("steps", steps), ("log", area), ("run's header", Boxes.Of(view.FindControl<Grid>("RunHeader")!, view)), ("actions", Boxes.Of(view.FindControl<WrapPanel>("RunActions")!, view)) })
        {
            if (box.Right > pane.Right + 0.5 || box.Left < pane.Left - 0.5)
            {
                yield return $"{width}: the {name} leave the pane ({box.Left:0}-{box.Right:0} of {pane.Width:0})";
            }
        }

        // The open step in the steps' view.
        var list = view.FindControl<ItemsControl>("OutlineList")!;
        if (log.Step is { } step && list.ContainerFromItem(step) is Control row)
        {
            var rowBox = Boxes.Of(row, view);
            var viewport = Boxes.Of(scroll, view);
            if (rowBox.Top < viewport.Top - 0.5 || rowBox.Bottom > viewport.Bottom + 0.5)
            {
                yield return $"{width}: the open step ({rowBox.Top:0}-{rowBox.Bottom:0}) is out of the steps' view ({viewport.Top:0}-{viewport.Bottom:0})";
            }
        }
        else
        {
            yield return $"{width}: no open step";
        }
    }

    private static bool Inside(Rect inner, Rect outer) =>
        inner.Left >= outer.Left - 0.5 && inner.Right <= outer.Right + 0.5 && inner.Top >= outer.Top - 0.5 && inner.Bottom <= outer.Bottom + 0.5;
}
