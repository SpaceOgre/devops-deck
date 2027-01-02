using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// One pipeline run row: part of the slice's public contract, shown by the home page. Updated in place by the list
/// differ (<see cref="Update"/>), so selection survives a refresh. A run whose timeline the list did not read gets it
/// when selected (<see cref="ApplyStages"/>), kept until the run changes.
/// </summary>
public sealed partial class PipelineRunRowViewModel(int id, Guid? project = null) : FetchedRow, IPaneSubject
{
    private IReadOnlyList<StageSnapshot>? _loadedStages;

    public int Id { get; } = id;

    /// <summary>Hidden from My work and listed greyed there while the hidden ones are shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMuted))]
    public partial bool IsHidden { get; set; }

    public override bool IsMuted => IsHidden || IsKept;

    /// <summary>The build id as text.</summary>
    public string IdText { get; } = id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The run as the actions read it: the list's snapshot, with the stages loaded on selection when it had none.</summary>
    [ObservableProperty]
    public partial PipelineRunSnapshot? Snapshot { get; private set; }

    [ObservableProperty]
    public partial StatusKind Status { get; private set; }

    /// <summary>The pipeline's name, the row's title.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The run's number or name.</summary>
    [ObservableProperty]
    public partial string RunName { get; private set; } = string.Empty;

    /// <summary>The branch without <c>refs/heads/</c>, or <c>!4821</c> for a pull request run.</summary>
    [ObservableProperty]
    public partial string Branch { get; private set; } = string.Empty;

    /// <summary>The stage in progress or the first failed stage, for the badge; empty for none.</summary>
    [ObservableProperty]
    public partial string StageBadge { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial BadgeTone StageBadgeTone { get; private set; }

    /// <summary>The badge's tooltip and automation name: <c>Stage: …</c>, or <c>Job: …</c> on a run without stages.</summary>
    [ObservableProperty]
    public partial string StageBadgeToolTip { get; private set; } = string.Empty;

    /// <summary>The badge's compact form for a narrow row (the Pipelines page): <c>Approval</c>, <c>Rejected</c> or the stage's name.</summary>
    [ObservableProperty]
    public partial string StageBadgeCompact { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Age { get; private set; } = string.Empty;

    /// <summary>Pipeline, run name, reason and branch.</summary>
    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>The state and result in words: <c>Failed</c>, <c>Running</c>.</summary>
    [ObservableProperty]
    public partial string StateText { get; private set; } = string.Empty;

    /// <summary>The short commit id and the message's first line when the run carries it; empty without a commit.</summary>
    [ObservableProperty]
    public partial string CommitLine { get; private set; } = string.Empty;

    /// <summary>Who it was requested for and why: <c>Alex Example · Push</c>.</summary>
    [ObservableProperty]
    public partial string RequestedLine { get; private set; } = string.Empty;

    /// <summary>Who it was requested for, by name (the Pipelines page's rows).</summary>
    [ObservableProperty]
    public partial string RequestedFor { get; private set; } = string.Empty;

    /// <summary>
    /// How long a completed run took (<c>took 4m 12s</c>), for the Pipelines page's rows; empty while it runs (its age
    /// counts from the start then, so it would say the same) and when it never started.
    /// </summary>
    [ObservableProperty]
    public partial string Duration { get; private set; } = string.Empty;

    public bool HasDuration => Duration.Length > 0;

    /// <summary>Who it was requested for, for their avatar.</summary>
    [ObservableProperty]
    public partial PersonKey? RequestedForPerson { get; private set; }

    /// <summary>Queued, started and finished times and the duration.</summary>
    [ObservableProperty]
    public partial string TimesLine { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsJobsOnly), nameof(SectionTitle), nameof(SectionCount))]
    public partial IReadOnlyList<StageRow> Stages { get; private set; } = [];

    /// <summary>
    /// Whether its only stage is the implicit one of a pipeline whose YAML has no stages: the pane's section is "Jobs"
    /// with the jobs directly under it, as Azure DevOps' own pages show such a run.
    /// </summary>
    public bool ShowsJobsOnly => Stages is [{ IsImplicit: true }];

    /// <summary>The pane's section title: <c>Stages</c>, or <c>Jobs</c> (<see cref="ShowsJobsOnly"/>).</summary>
    public string SectionTitle => ShowsJobsOnly ? "Jobs" : "Stages";

    /// <summary>The section's count: the stages, or the jobs (<see cref="ShowsJobsOnly"/>).</summary>
    public int SectionCount => ShowsJobsOnly ? Stages[0].JobCount : Stages.Count;

    /// <summary>The pull request a pull request run validates, as a link (opens it beside), or null.</summary>
    [ObservableProperty]
    public partial ItemLinkRow? PullRequestLink { get; private set; }

    /// <summary>The state of the run when the pull request was read for it: null before.</summary>
    internal string? PullRequestReadFor { get; set; }

    /// <summary>Puts the pull request's title and state on the link.</summary>
    internal void NamePullRequest(string text)
    {
        if (PullRequestLink is { } link && link.Note != text)
        {
            PullRequestLink = new ItemLinkRow(link.Ref, link.IconKey, link.Label, text);
        }
    }

    public bool HasBadge => StageBadge.Length > 0;

    public bool HasCommit => CommitLine.Length > 0;

    /// <summary>Whether the stages are known (from the list or loaded on selection).</summary>
    public bool HasTimeline => Snapshot?.Stages is not null;

    /// <summary>Whether selecting it should read its timeline: the list did not, or could not.</summary>
    public bool NeedsTimeline => Snapshot is { Stages: null };

    /// <summary>The run as the app names it: <c>orders-api CI 20261214.3</c>.</summary>
    public string Name => Snapshot?.Name ?? IdText;

    Shared.Items.ItemRef IPaneSubject.Ref => PipelineRunItemTab.RefOf(Id, project);

    string IPaneSubject.SubjectName => Name;

    string IPaneSubject.ShortLabel => IdText;

    string? IPaneSubject.Title => Title;

    string IPaneSubject.IconKey => KindIcons.PipelineRun;

    HexColour? IPaneSubject.IconColour => null;

    StatusKind IPaneSubject.Status => Status;

    /// <summary>How old a read may be before a running time stops counting from it.</summary>
    private static readonly TimeSpan _countsFor = TimeSpan.FromMinutes(2);

    private DateTimeOffset? _readAt;

    /// <param name="run">The run.</param>
    /// <param name="now">The time now.</param>
    /// <param name="readAt">When it was read; null: now. A running time is not counted past a read over two minutes old.</param>
    public void Update(PipelineRunSnapshot run, DateTimeOffset now, DateTimeOffset? readAt = null)
    {
        _readAt = readAt;
        ArgumentNullException.ThrowIfNull(run);
        // Stages loaded on selection stay while the run is the same completed run; a refresh that read them wins.
        if (run.Stages is null && _loadedStages is not null && Snapshot is { IsActive: false } before
            && !run.IsActive && before.FinishedAt == run.FinishedAt)
        {
            run = run with { Stages = _loadedStages };
        }
        else
        {
            _loadedStages = null;
        }

        Show(run, now);
    }

    /// <summary>Applies the stages read for the selected run.</summary>
    public void ApplyStages(IReadOnlyList<StageSnapshot> stages, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(stages);
        if (Snapshot is not { } run)
        {
            return;
        }

        _loadedStages = stages;
        _readAt = now;
        Show(run with { Stages = stages }, now);
    }

    private void Show(PipelineRunSnapshot run, DateTimeOffset now)
    {
        var before = Snapshot;
        Snapshot = run;
        Status = PipelineRunRules.Status(run);
        Title = run.Pipeline;
        RunName = run.RunName;
        Branch = PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId);
        if (PullRequestLink?.Ref.Id != run.PullRequestId?.ToString(CultureInfo.InvariantCulture))
        {
            PullRequestLink = run.PullRequestId is { } pullRequest
                ? new ItemLinkRow(
                    new Shared.Items.ItemRef(PullRequests.PullRequestsFeature.ItemKind, pullRequest.ToString(CultureInfo.InvariantCulture)) { Project = project },
                    KindIcons.PullRequest,
                    $"!{pullRequest.ToString(CultureInfo.InvariantCulture)}",
                    "the pull request this run validates")
                : null;
        }
        (StageBadge, StageBadgeTone) = PipelineRunRules.StageBadge(run);
        StageBadgeCompact = PipelineRunRules.StageBadgeCompact(run);
        StageBadgeToolTip = PipelineRunRules.StageBadgeToolTip(run);
        Age = TimeText.Age(PipelineRunRules.AgeFrom(run), now);
        StateText = PipelineRunRules.StateText(run);
        ToolTip = $"{run.Pipeline} · {run.RunName}\n{run.Reason} · {Branch}";
        CommitLine = PipelineRunRules.CommitText(run);
        RequestedLine = $"{run.RequestedFor} · {run.Reason}";
        RequestedFor = run.RequestedFor;
        Duration = run.IsActive || PipelineRunRules.Duration(run, now) is not { Length: > 0 } took ? string.Empty : $"took {took}";
        RequestedForPerson = new PersonKey(run.RequestedForId, run.RequestedFor, Descriptor: run.RequestedForDescriptor);
        TimesLine = Times(run, _readAt is { } read && now - read > _countsFor ? read : now);
        Stages = [.. (run.Stages ?? []).Select((s, at) => Unchanged(before, run, at) ?? StageRow.From(s, now, project))];
        OnPropertyChanged(nameof(HasBadge));
        OnPropertyChanged(nameof(HasCommit));
        OnPropertyChanged(nameof(HasDuration));
        OnPropertyChanged(nameof(HasTimeline));
        OnPropertyChanged(nameof(NeedsTimeline));
        OnPropertyChanged(nameof(Name));
    }

    // A finished run's stage that was read again as it was keeps its row, so that the view keeps its controls: an open menu and
    // the keyboard stay. While a run goes on its times move, and every row is made again.
    private StageRow? Unchanged(PipelineRunSnapshot? before, PipelineRunSnapshot run, int at) =>
        before is { IsActive: false, Stages: { } stages } && !run.IsActive && at < stages.Count && at < Stages.Count
            && StageReads.AreSame(stages[at], run.Stages![at])
            ? Stages[at]
            : null;

    private static string Times(PipelineRunSnapshot run, DateTimeOffset now)
    {
        static string At(DateTimeOffset time) => PipelineRunRules.At(time);

        var parts = new List<string>();
        if (run.QueuedAt is { } queued)
        {
            parts.Add($"queued {At(queued)}");
        }

        if (run.StartedAt is { } started)
        {
            parts.Add($"started {At(started)}");
        }

        if (run.FinishedAt is { } finished)
        {
            parts.Add($"finished {At(finished)}");
        }

        var duration = PipelineRunRules.Duration(run, now);
        if (duration.Length > 0)
        {
            parts.Add(Worked(run, duration, now));
        }

        return parts.Count == 0 ? "Not queued yet" : string.Join(" · ", parts);
    }

    // How long it has run, with the time it stood waiting for an approval said apart.
    private static string Worked(PipelineRunSnapshot run, string duration, DateTimeOffset now)
    {
        var end = run.FinishedAt ?? now;
        var approvals = (run.Stages ?? []).Where(s => s.ApprovalAskedAt is not null).ToList();
        var held = run.FinishedAt is null ? approvals.Where(s => s.AwaitingApproval).ToList() : [];
        if (held.Count > 0)
        {
            var since = PipelineRunRules.Duration(held.Min(s => s.ApprovalAskedAt), null, now);
            return (run.Stages ?? []).Any(s => s is { State: StageState.Running, AwaitingApproval: false })
                ? $"running for {duration}, {(held.Count == 1 ? "one stage" : $"{held.Count.ToString(CultureInfo.InvariantCulture)} stages")} waiting for approval for {since}"
                : $"waiting for approval for {since}";
        }

        // Stages that waited side by side waited once.
        var waited = TimeSpan.Zero;
        var until = DateTimeOffset.MinValue;
        foreach (var (asked, answeredAt) in approvals.Select(s => (Asked: s.ApprovalAskedAt!.Value, Answered: s.ApprovalAnsweredAt ?? end)).OrderBy(w => w.Asked))
        {
            var from = asked > until ? asked : until;
            if (answeredAt > from)
            {
                waited += answeredAt - from;
                until = answeredAt;
            }
        }

        if (waited < TimeSpan.FromMinutes(1))
        {
            return run.FinishedAt is null ? $"running for {duration}" : $"took {duration}";
        }

        var wait = PipelineRunRules.Duration(end - waited, end, now);
        if (run.FinishedAt is not null)
        {
            return $"took {duration}, {wait} of it waiting for approval";
        }

        var answered = approvals.Max(s => s.ApprovalAnsweredAt);
        return $"waited {wait} for approval, running for {PipelineRunRules.Duration(answered, null, now)}";
    }
}
