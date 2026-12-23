using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// The Pipelines page's run row, swept from 1600 px down to 300 (the list pane's minimum less its insets) with a crowded
/// run, a running one and a plain one: nothing overlaps or leaves the row, the dot, run number and age always show whole,
/// the avatar is whole or gone, the stage badge goes compact, and the title gives way last.
/// </summary>
public class PipelineRunPageRowLayoutTests
{
    private const int Narrowest = 300;

    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    [Test]
    public async Task The_row_gives_way_in_order_and_keeps_dot_run_number_and_age()
    {
        var (problems, titleTrimmed, requesterDropped, badgeCompact) = await HeadlessApp.RunAsync(() => Task.FromResult(SweepAll()));

        await Assert.That(problems).IsEmpty();
        await Assert.That(titleTrimmed).IsTrue();
        await Assert.That(requesterDropped).IsTrue();
        await Assert.That(badgeCompact).IsTrue();
    }

    private static IEnumerable<PipelineRunRowViewModel> Samples()
    {
        var crowded = new PipelineRunSnapshot(
            9201, 7, "payments-gateway Integration and contract tests", "20261214.12", RunState.Completed, RunResult.Failed,
            "refs/heads/feature/payments/validate-iso-4217-currency-codes", null, null, null, "Alexandra Longername-Example", "Push",
            _now.AddHours(-2), _now.AddHours(-2).AddMinutes(1), _now.AddHours(-1), null,
            [new StageSnapshot("Contract tests against the staging environment", "contract", 1, StageState.Completed, StageResult.Failed, [])],
            "5a3c1e00-0000-4000-8000-000000000011", "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEx");
        var running = crowded with
        {
            Id = 9202,
            Pipeline = "orders-api PR",
            RunName = "20261214.5",
            State = RunState.Running,
            Result = RunResult.None,
            SourceBranch = "refs/pull/4840/merge",
            PullRequestId = 4840,
            FinishedAt = null,
            RequestedFor = "Ivo Sample",
            Stages = [new StageSnapshot("Validate", "validate", 1, StageState.Running, StageResult.None, [])],
        };
        var plain = crowded with { Id = 9203, Pipeline = "web Nightly", RunName = "20261214.1", Result = RunResult.Succeeded, SourceBranch = "refs/heads/main", Stages = null, RequestedFor = "Sample Project Build Service", RequestedForId = null, RequestedForDescriptor = null };
        foreach (var run in (PipelineRunSnapshot[])[crowded, running, plain])
        {
            var row = new PipelineRunRowViewModel(run.Id);
            row.Update(run, _now);
            yield return row;
        }
    }

    private static (List<string> Problems, bool TitleTrimmed, bool RequesterDropped, bool BadgeCompact) SweepAll()
    {
        var problems = new List<string>();
        bool titleTrimmed = false, requesterDropped = false, badgeCompact = false;
        foreach (var row in Samples())
        {
            var control = new PipelineRunPageRow { DataContext = row };
            var window = new Window { Width = 1600, Height = 200, Content = new Border { Child = control, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left } };
            window.Show();
            var line = control.GetVisualDescendants().OfType<PriorityRowPanel>().Single();
            var natural = new Dictionary<Control, double>();
            foreach (var width in LayoutWidths.Sweep(1600, Narrowest))
            {
                window.Width = width;
                control.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var name = $"#{row.Id} at {width}";
                var parts = line.Children.Where(c => c.IsVisible).ToList();
                foreach (var part in parts)
                {
                    natural[part] = Math.Max(natural.GetValueOrDefault(part), line.WidthOf(part));
                }

                var shown = parts.Select(p => (Name: Describe(p), Rect: Boxes.Visible(p, control))).Where(p => p.Rect.Width > 0 && p.Rect.Height > 0).ToList();
                for (var i = 0; i < shown.Count; i++)
                {
                    for (var j = i + 1; j < shown.Count; j++)
                    {
                        if (shown[i].Rect.Intersects(shown[j].Rect))
                        {
                            problems.Add($"{name}: {shown[i].Name} {shown[i].Rect} overlaps {shown[j].Name} {shown[j].Rect}");
                        }
                    }
                }

                problems.AddRange(shown.Where(p => p.Rect.Right > control.Bounds.Width + 0.5 || p.Rect.X < -0.5 || p.Rect.Bottom > control.Bounds.Height + 0.5)
                    .Select(p => $"{name}: {p.Name} {p.Rect} is drawn outside the row"));
                problems.AddRange(parts
                    .Where(p => PriorityRowPanel.GetGiveWay(p) == 0 && (line.WidthOf(p) < natural[p] - 0.5 || Boxes.Visible(p, control).Width < natural[p] - 0.5))
                    .Select(p => $"{name}: {Describe(p)} gave way ({line.WidthOf(p)} of {natural[p]})"));

                var title = parts.Single(p => PriorityRowPanel.GetGiveWay(p) == 9);
                if (line.WidthOf(title) < natural[title] - 0.5)
                {
                    titleTrimmed = true;
                    problems.AddRange(parts
                        .Where(p => p != title && PriorityRowPanel.GetGiveWay(p) > 0 && !HasGivenWay(line, p, natural[p]))
                        .Select(p => $"{name}: the title is trimmed while {Describe(p)} still has {line.WidthOf(p)} of {natural[p]}"));
                }

                var requester = parts.OfType<DockPanel>().Single();
                requesterDropped |= line.WidthOf(requester) == 0;
                badgeCompact |= parts.OfType<FitSwitch>().Any(f => f.ShowsCompact);
                foreach (var avatar in control.GetVisualDescendants().OfType<Avatar>().Where(a => a.IsEffectivelyVisible))
                {
                    var rect = Boxes.Visible(avatar, control);
                    if (rect.Width > 0 && (rect.Width < avatar.Width - 0.5 || rect.Height < avatar.Height - 0.5))
                    {
                        problems.Add($"{name}: the avatar shows {rect.Size}, not {avatar.Width}");
                    }
                }
            }

            window.Close();
        }

        return (problems, titleTrimmed, requesterDropped, badgeCompact);
    }

    private static bool HasGivenWay(PriorityRowPanel line, Control part, double natural)
    {
        var width = line.WidthOf(part);
        if (width <= 0)
        {
            return true;
        }

        var minimum = PriorityRowPanel.GetMinimum(part);
        minimum = !double.IsNaN(minimum) ? minimum : part is IAdaptiveWidth adaptive ? adaptive.MinimumWidth : natural;
        return !PriorityRowPanel.GetDrops(part) && width <= minimum + 0.5;
    }

    private static string Describe(Control control) => control is TextBlock text ? $"'{text.Text}'" : control.GetType().Name;
}
