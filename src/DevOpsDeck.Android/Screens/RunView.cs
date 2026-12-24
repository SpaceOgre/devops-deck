using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>One pipeline run: what failed first, its stages with their jobs and steps, and the failed tests. It only shows.</summary>
internal sealed class RunView : ScreenView
{
    // A run can have hundreds of failed tests; the browser has a page for them.
    private const int MostTests = 50;
    private const int MostLinesOfATest = 6;
    private const int MostOfAnError = 200;

    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly RunPage _page;
    private readonly Border _header = new();
    private readonly StackPanel _body;

    internal RunView(Shell shell, PhoneSession session, int id)
    {
        _shell = shell;
        _session = session;
        _page = session.Run(id);
        Children.Add(_header);
        (var whole, _body) = Scrolled(_page.RefreshAsync);
        Children.Add(whole.At(row: 1));
        _page.Changed += Draw;
        Draw();
    }

    private DateTimeOffset Now => _session.Time.GetUtcNow();

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is RunScreen { Id: var id } && id == _page.Id;

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        var run = _page.Shown;
        var title = run?.Pipeline ?? _page.Row?.Pipeline;
        var number = run?.RunName ?? _page.Row?.Name;
        _header.Child = Part("header", [title, number], () => ItemHeader.Build(_shell, "Run", title is null ? "Pipeline run" : $"{title} {number}", _page.Address));

        List<Control> parts = [];
        var trouble = _page.Run is { Trouble: { } ofRun, IsReading: false } ? ofRun : _page.Stages is { Trouble: { } ofStages, IsReading: false } ? ofStages : null;
        if (trouble is not null)
        {
            var at = _page.Run.ReadAt is { } read ? Trouble.Clock(read, _session.Time) : null;
            parts.Add(Part("trouble", [trouble, at], () => TroubleBanner(trouble, trouble.Kind switch
            {
                TroubleKind.NoNetwork when at is not null => $"This is from {at}.",
                TroubleKind.NoNetwork => "Pull down to try again.",
                _ => null,
            })));
        }
        else if (_page.Run.IsSlow || _page.Stages.IsSlow || _page.Tests.IsSlow)
        {
            parts.Add(Slow());
        }

        if (title is not null)
        {
            parts.Add(Part("facts", [title, number, run], () => Facts(title, number, run)));
        }

        if (_page.Waits is { Count: > 0 } waits)
        {
            var isUnread = _page.Approvals is { Trouble: not null, IsReading: false };
            parts.Add(Part("waiting", [.. waits, isUnread], () => Waiting(waits, isUnread)));
        }

        if (_page.Problem is { } problem)
        {
            parts.Add(Part("problem", [problem], () => RunRows.Box(problem.Title, [.. problem.Lines.Select(l => Ui.Small(l, "Text.Secondary"))], problem.Status)));
        }

        if (run?.Stages is { Count: > 0 } stages)
        {
            var hasStages = !run.HasOnlyImplicitStage;
            parts.Add(Part("stages", [hasStages], () => Ui.Section(hasStages ? "Stages" : "Jobs")));
            parts.AddRange(stages.SelectMany(s => Stage(s, hasStages)));
        }
        else if (run?.Stages is not null && _page.Stages.Value is not null)
        {
            parts.Add(Part("no stages", [run.IsActive], () => Line(run.IsActive ? "Nothing of it has started yet." : "It has no stages: nothing of it ran.")));
        }
        else if (trouble is null)
        {
            parts.Add(Part("reading", [], () => Line("Reading")));
        }

        if (_page.ShowsTests)
        {
            parts.Add(Part("tests", [_page.Tests.Value, _page.Tests.IsReading && _page.Tests.Value is null, _page.Tests.Trouble], Tests));
        }

        Fill(_body, parts);
    }

    private Control Facts(string title, string? number, PipelineRunSnapshot? run)
    {
        var name = Ui.Text(title, TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(name, 1);
        var facts = Ui.Column(Sizes.SmallGap, name);
        if (run is null)
        {
            facts.Children.Add(Ui.Small(number ?? string.Empty, "Text.Secondary"));
            return Ui.Padded(facts, Sizes.SmallGap);
        }

        facts.Children.Add(Ui.Small($"{number}, {PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId)}", "Text.Secondary"));
        var took = run.IsActive ? string.Empty : PipelineRunRules.Duration(run, Now);
        var after = took.Length > 0 ? $", took {took}" : string.Empty;
        facts.Children.Add(PipelineRunRules.AgeFrom(run) is { } at
            ? new AgeText(at, _session.Time, age => $"{run.RequestedFor}, {(age == "now" ? "just now" : $"{age} ago")}{after}", "Text.Secondary")
            : Ui.Small(run.RequestedFor, "Text.Secondary"));

        // The box under it says what failed.
        if (run.IsActive || run.Result != RunResult.Failed)
        {
            facts.Children.Add(Ui.Badge(PipelineRunRules.StateText(run), PipelineRunRules.Status(run)));
        }

        return Ui.Padded(facts, Sizes.SmallGap);
    }

    // Read only: the answer is given where Azure DevOps shows everything it needs.
    private Control Waiting(IReadOnlyList<StageWait> waits, bool isUnread)
    {
        var first = waits[0];
        var lines = new List<Control>();
        if (first.Title is { } title)
        {
            lines.Add(Ui.Small(title, "Text.Secondary"));
        }

        if (first.Since is { } since)
        {
            lines.Add(new AgeText(since, _session.Time, age => age == "now" ? "Waiting since just now" : $"Waiting for {age}", "Text.Secondary"));
        }

        lines.AddRange(waits.Skip(1).Select(w => Ui.Small(RunWords.Waits(w), "Text.Secondary")));
        if (isUnread)
        {
            lines.Add(Ui.Small("Whether it waits for you could not be read.", "Text.Secondary"));
        }

        var open = Ui.Secondary(!first.IsMine ? "Open in browser" : "Open in browser to approve", () => _shell.OpenInBrowser(_page.Address), icon: "Icon.External");
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(0, Sizes.SmallGap, 0, 0);
        lines.Add(open);
        return RunRows.Box(RunWords.Waits(first), lines, StatusKind.Waiting);
    }

    private IEnumerable<Control> Stage(StageSnapshot stage, bool isNamed)
    {
        var jobs = stage.Jobs ?? [];
        var isOpen = _page.IsOpen(stage);
        if (isNamed)
        {
            var (beside, under) = (RunWords.Beside(stage, Now), RunWords.Under(stage));
            yield return Part($"stage {stage.RefName}", [stage.Name, stage.State, stage.Result, beside, under, jobs.Count > 0, isOpen], () =>
            {
                // Who rejected it says "rejected" too.
                Control second = under is null ? Ui.Small(beside, "Text.Secondary")
                    : stage.StoppedBy is not null ? Ui.Small(under, RunRows.Colour(PipelineRunRules.Status(stage)))
                    : Ui.Column(Sizes.SmallGap, Ui.Small(beside, "Text.Secondary"), Ui.Small(under, RunRows.Colour(PipelineRunRules.Status(stage))));

                return Row(RunWords.Status(stage), Ui.Text(stage.Name, bold: true), second, $"Stage {stage.Name}, {beside}{(under is null ? null : $", {under}")}", 0,
                    jobs.Count > 0 ? isOpen : null, () => _page.Toggle(stage));
            });
        }

        if (isOpen || !isNamed)
        {
            foreach (var row in jobs.SelectMany(j => Job(j, isNamed ? 1 : 0)))
            {
                yield return row;
            }
        }
        else
        {
            // Closed, it still has what failed: that is what one came for.
            foreach (var job in jobs.Where(j => j.Result == StageResult.Failed && (stage.StoppedBy is null || j.StartTime is not null)))
            {
                yield return Failure(job, withJob: jobs.Count > 1);
            }
        }

        if (stage.NoJobsRecorded)
        {
            yield return Part($"none {stage.RefName}", [isNamed], () => Line(isNamed ? PipelineRunRules.NoJobsRecordedLine : PipelineRunRules.NoJobsRecordedImplicitLine));
        }
    }

    private Control Failure(JobSnapshot job, bool withJob)
    {
        var step = job.Steps.FirstOrDefault(s => s.Result == StageResult.Failed);
        return Part($"failure {job.Id}", [job.Name, job.Error, step, withJob], () =>
        {
            var log = step is null ? job.LogId : step.LogId;
            var name = step?.Name ?? job.Name;
            var words = string.Join(" ", new[]
            {
                withJob && step is not null ? $"{job.Name}." : null, Sentence(RunFailure.Clean(job.Error, MostOfAnError)), log is null ? null : "Tap to read its log",
            }.OfType<string>());
            return Row(StatusKind.Failed, Ui.Text(name), words.Length > 0 ? Ui.Small(words, "Text.Secondary") : null, $"{name} failed. {words}", 1, null, log is { } id ? () => Open(id) : null);
        });
    }

    private IEnumerable<Control> Job(JobSnapshot job, int level)
    {
        var isOpen = _page.IsOpen(job);
        var beside = RunWords.Beside(job.State, job.Result, job.StartTime, job.FinishTime, Now);
        var error = RunFailure.Clean(job.Error, MostOfAnError);
        yield return Part($"job {job.Id}", [job.Name, job.State, job.Result, beside, error, job.Steps.Count > 0, job.LogId, isOpen, level], () =>
        {
            Control second = Ui.Small(beside, "Text.Secondary");
            if (error is not null)
            {
                second = Ui.Column(Sizes.SmallGap, second, Ui.Small(error, "Status.Failed.Foreground"));
            }

            return Row(PipelineRunRules.JobStatus(job.State, job.Result), Ui.Text(job.Name), second, $"Job {job.Name}, {beside}{(error is null ? null : $", {error}")}", level,
                job.Steps.Count > 0 ? isOpen : null, job.Steps.Count > 0 ? () => _page.Toggle(job) : job.LogId is { } log ? () => Open(log) : null);
        });
        if (!isOpen)
        {
            yield break;
        }

        foreach (var step in job.Steps)
        {
            var took = RunWords.Beside(step.State, step.Result, step.StartTime, step.FinishTime, Now);
            var words = step.LogId is null && step.State == StageState.Running ? $"{took}. Its log comes when it has finished" : took;
            yield return Part($"step {step.Id}", [step, words, level], () => Row(
                PipelineRunRules.JobStatus(step.State, step.Result), Ui.Text(step.Name, colour: step.LogId is null ? "Text.Secondary" : "Text.Primary"), Ui.Small(words), $"Step {step.Name}, {words}{(step.LogId is null ? null : ", read its log")}",
                level + 1, null, step.LogId is { } log ? () => Open(log) : null));
        }
    }

    /// <summary>A row further in by its level; one that opens has a chevron, which a screen reader hears as shown or hidden.</summary>
    private static Control Row(StatusKind status, TextBlock title, Control? second, string name, int level, bool? isOpen, Action? tap)
    {
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.Gap };
        content.Children.Add(Ui.Beside(Ui.StatusIcon(status, level > 0 ? Sizes.SmallIcon : Sizes.Icon), second is null ? title : Ui.Column(Sizes.SmallGap, title, second)));
        if (isOpen is { } open)
        {
            content.Children.Add(Ui.Icon(open ? "Icon.ChevronDown" : "Icon.ChevronRight", Sizes.SmallIcon, "Text.Muted").At(column: 1));
        }

        var row = Ui.RowOf(content, isOpen is null ? name : $"{name}, {(isOpen.Value ? "jobs and steps shown" : "jobs and steps hidden")}", tap);
        row.Margin = new Thickness(level * (Sizes.Icon + Sizes.IconGap), 0, 0, 0);
        return row;
    }

    private StackPanel Tests()
    {
        var tests = _page.Tests.Value;
        var section = new StackPanel { Children = { Ui.Section("Failed tests", tests is { FailedTotal: > 0 and var failed } ? Ui.Count((int)failed) : null) } };
        if (_page.Tests is { Trouble: { } trouble, IsReading: false })
        {
            // It is only these: the run and its stages were read.
            section.Children.Add(TroubleBanner(trouble));
        }
        else if (tests is null)
        {
            section.Children.Add(Line("Reading"));
        }

        if (tests is null)
        {
            return section;
        }

        if (tests.Failed.Count == 0)
        {
            section.Children.Add(Line(tests.IsEmpty ? "It published no test results." : tests.FailedTotal > 0 ? "They could not be listed. The browser has them." : "No test failed."));
        }

        section.Children.AddRange(tests.Failed.Take(MostTests).Select(t =>
        {
            var message = string.IsNullOrWhiteSpace(t.Message) ? null : t.Message.Trim();
            var words = message is null ? null : Ui.Small(message, "Text.Secondary");
            if (words is not null)
            {
                words.MaxLines = MostLinesOfATest;
                words.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
            }

            return Ui.ListRow(null, Ui.Text(t.Name), words, t.Name, null);
        }));
        if (tests.FailedTotal > Math.Min(tests.Failed.Count, MostTests) && tests.Failed.Count > 0)
        {
            section.Children.Add(Line($"The first {Ui.Count(Math.Min(tests.Failed.Count, MostTests))} are shown. The browser has all of them."));
        }

        return section;
    }

    private void Open(int log) => _shell.Navigation.Push(new LogScreen(_page.Id, log));

    private static string? Sentence(string? text) => text is null || text.EndsWith('.') || text.EndsWith('…') ? text : text + ".";
}
