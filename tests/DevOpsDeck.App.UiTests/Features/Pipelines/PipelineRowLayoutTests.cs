using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// The Pipelines view's pipeline row, swept from 1600 px down to 300 (<see cref="LayoutWidths.Sweep"/>'s widths) with a
/// crowded pipeline (a long name, a long branch and requester, running and queued runs, paused), a running one, one
/// without runs and a disabled one with nothing running: no part overlaps another or leaves the row, the dot, run number and age stay whole, the branch and who
/// give way (trim, then go), and the title trims.
/// </summary>
public class PipelineRowLayoutTests
{
    private const int Narrowest = 300;

    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    [Test]
    public async Task The_row_gives_way_without_overlapping_and_keeps_dot_run_number_and_age()
    {
        var seen = await HeadlessApp.RunAsync(() => Task.FromResult(SweepAll()));

        await Assert.That(seen.Problems).IsEmpty();
        await Assert.That(seen.TitleTrimmed).IsTrue();
        await Assert.That(seen.MetadataTrimmed).IsTrue();
    }

    private static IEnumerable<PipelineRowViewModel> Samples()
    {
        var latest = new PipelineRunSnapshot(
            9201, 7, "payments-gateway Integration and contract tests", "20261214.12", RunState.Running, RunResult.None,
            "refs/heads/feature/payments/validate-iso-4217-currency-codes", null, null, null, "Alexandra Longername-Example", "Push",
            _now.AddHours(-2), _now.AddHours(-2).AddMinutes(1), null, null, null);
        var crowded = new PipelineSummary(7, latest.Pipeline, @"Services\Payments\Gateway", PipelineQueueState.Paused, latest, null);
        var running = new PipelineSummary(44, "orders-api PR", "Services", PipelineQueueState.Enabled, latest with { Pipeline = "orders-api PR", RunName = "20261214.5", SourceBranch = "refs/pull/4840/merge", PullRequestId = 4840, RequestedFor = "Ivo Sample" }, null);
        var none = new PipelineSummary(53, "orders-api Redeploy", "Deploy", PipelineQueueState.Enabled, null, null);
        var disabled = crowded with { Id = 8, QueueState = PipelineQueueState.Disabled };
        foreach (var (pipeline, active) in new[] { (crowded, (2, 3)), (running, (1, 0)), (none, (0, 0)), (disabled, (0, 0)) })
        {
            var row = new PipelineRowViewModel(pipeline.Id);
            row.Update(pipeline, _now, active);
            yield return row;
        }
    }

    private static (List<string> Problems, bool TitleTrimmed, bool MetadataTrimmed) SweepAll()
    {
        var problems = new List<string>();
        bool titleTrimmed = false, metadataTrimmed = false;
        foreach (var model in Samples())
        {
            var row = new PipelineRow { DataContext = model };
            var window = new Window { Width = 1600, Height = 200, Content = new Border { Child = row, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top } };
            window.Show();
            var panel = row.GetVisualDescendants().OfType<TitleFirstRowPanel>().First();
            double widestTitle = 0, widestMetadata = 0;
            foreach (var width in LayoutWidths.Sweep(1600, Narrowest))
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var name = $"#{model.Id} at {width}";
                var parts = panel.Children
                    .Where(c => TitleFirstRowPanel.GetRole(c) != RowRole.None)
                    .Select(c => (Role: TitleFirstRowPanel.GetRole(c), Control: c, Rect: Boxes.Visible(c, row)))
                    .Where(p => p.Rect.Width > 0 && p.Rect.Height > 0)
                    .ToList();
                for (var i = 0; i < parts.Count; i++)
                {
                    for (var j = i + 1; j < parts.Count; j++)
                    {
                        if (parts[i].Rect.Intersects(parts[j].Rect))
                        {
                            problems.Add($"{name}: {parts[i].Role} {parts[i].Rect} overlaps {parts[j].Role} {parts[j].Rect}");
                        }
                    }

                    if (parts[i].Rect.Right > width + 0.5)
                    {
                        problems.Add($"{name}: {parts[i].Role} leaves the row ({parts[i].Rect})");
                    }
                }

                // The dot, the run number and the age stay whole at every width.
                foreach (var role in new[] { RowRole.Leading, RowRole.Id, RowRole.Age })
                {
                    var part = parts.FirstOrDefault(p => p.Role == role);
                    var control = panel.Children.First(c => TitleFirstRowPanel.GetRole(c) == role);
                    var empty = control is TextBlock { Text: null or "" };
                    if (!empty && (part.Control is null || part.Rect.Width < control.DesiredSize.Width - 0.5))
                    {
                        problems.Add($"{name}: the {role} is not whole ({part.Rect})");
                    }
                }

                var title = parts.FirstOrDefault(p => p.Role == RowRole.Title);
                if (title.Control is not null)
                {
                    widestTitle = Math.Max(widestTitle, title.Rect.Width);
                    titleTrimmed |= title.Rect.Width < widestTitle - 0.5;
                }

                var metadata = parts.FirstOrDefault(p => p.Role == RowRole.Metadata);
                if (metadata.Control is not null)
                {
                    widestMetadata = Math.Max(widestMetadata, metadata.Rect.Width);
                    metadataTrimmed |= metadata.Rect.Width < widestMetadata - 0.5;
                }
            }

            window.Close();
        }

        return (problems, titleTrimmed, metadataTrimmed);
    }
}
