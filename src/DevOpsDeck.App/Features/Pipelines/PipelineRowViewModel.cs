using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// One pipeline of the Pipelines view, updated in place: its name, its latest run's state, number, branch, who and age,
/// how many of its runs are running or queued, and a badge when it is paused or disabled.
/// </summary>
/// <param name="id">The pipeline (definition) id.</param>
public sealed partial class PipelineRowViewModel(int id) : FetchedRow
{
    public int Id { get; } = id;

    public string IdText => Id.ToString(CultureInfo.InvariantCulture);

    /// <summary>What it was last updated with.</summary>
    [ObservableProperty]
    public partial PipelineSummary? Summary { get; private set; }

    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    /// <summary>Its folder (empty for the root).</summary>
    [ObservableProperty]
    public partial string Folder { get; private set; } = string.Empty;

    /// <summary>The latest run's state as a dot: neutral when it has no run.</summary>
    [ObservableProperty]
    public partial StatusKind Status { get; private set; } = StatusKind.Neutral;

    /// <summary>The latest run's number (<c>20261214.2</c>), or "no runs".</summary>
    [ObservableProperty]
    public partial string LatestRun { get; private set; } = string.Empty;

    /// <summary>The latest run's branch, short (<c>main</c>, <c>!4840</c>), or empty.</summary>
    [ObservableProperty]
    public partial string Branch { get; private set; } = string.Empty;

    /// <summary>Who the latest run was requested for, or empty.</summary>
    [ObservableProperty]
    public partial string RequestedFor { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial PersonKey? RequestedForPerson { get; private set; }

    /// <summary>The latest run's age (a running run's from its start), or empty.</summary>
    [ObservableProperty]
    public partial string Age { get; private set; } = string.Empty;

    /// <summary>"Running", "Queued", "Succeeded", "Failed"…, or "No runs".</summary>
    [ObservableProperty]
    public partial string StateText { get; private set; } = string.Empty;

    /// <summary>"2 running", "1 queued", "1 running · 1 queued", or empty.</summary>
    [ObservableProperty]
    public partial string ActiveText { get; private set; } = string.Empty;

    /// <summary>The count badge's tooltip: "At least 1 running: …" (only the runs the app has read are counted).</summary>
    [ObservableProperty]
    public partial string ActiveToolTip { get; private set; } = string.Empty;

    /// <summary>The badges' compact form on a narrow row: how many runs are running or queued (<c>5</c>), or empty.</summary>
    [ObservableProperty]
    public partial string CompactActiveText { get; private set; } = string.Empty;

    /// <summary>"Paused" or "Disabled", or empty.</summary>
    [ObservableProperty]
    public partial string QueueBadge { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial BadgeTone QueueBadgeTone { get; private set; } = BadgeTone.Neutral;

    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>The latest run's branch and who it was for: <c>main · Alex Example</c>; empty without a run.</summary>
    public string MetaText => string.Join(" · ", new[] { Branch, RequestedFor }.Where(t => t.Length > 0));

    public bool HasBadges => HasActive || HasQueueBadge;

    public bool HasActive => ActiveText.Length > 0;

    public bool HasQueueBadge => QueueBadge.Length > 0;

    /// <summary>The pipeline as the app names it in the footer and notices.</summary>
    public string SubjectName => Name.Length > 0 ? Name : $"Pipeline {IdText}";

    /// <param name="pipeline">The pipeline as read.</param>
    /// <param name="now">The time ages are counted to.</param>
    /// <param name="active">Its runs known to be queued and running (<see cref="PipelineListRules.ActiveCounts"/>).</param>
    public void Update(PipelineSummary pipeline, DateTimeOffset now, (int Running, int Queued) active)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        Summary = pipeline;
        Name = pipeline.Name;
        Folder = pipeline.Folder;
        if (pipeline.Latest is { } run)
        {
            Status = PipelineRunRules.Status(run);
            LatestRun = run.RunName;
            Branch = PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId);
            RequestedFor = run.RequestedFor;
            RequestedForPerson = new PersonKey(run.RequestedForId, run.RequestedFor, Descriptor: run.RequestedForDescriptor);
            Age = TimeText.Age(PipelineRunRules.AgeFrom(run), now);
            StateText = PipelineRunRules.StateText(run);
        }
        else
        {
            Status = StatusKind.Neutral;
            LatestRun = "no runs";
            Branch = string.Empty;
            RequestedFor = string.Empty;
            RequestedForPerson = null;
            Age = string.Empty;
            StateText = "No runs yet";
        }

        ActiveText = PipelineListRules.ActiveText(active.Running, active.Queued);
        ActiveToolTip = PipelineListRules.ActiveToolTip(active.Running, active.Queued);
        CompactActiveText = active.Running + active.Queued > 0 ? (active.Running + active.Queued).ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        (QueueBadge, QueueBadgeTone) = pipeline.QueueState switch
        {
            PipelineQueueState.Paused => ("Paused", BadgeTone.Waiting),
            PipelineQueueState.Disabled => ("Disabled", BadgeTone.Neutral),
            PipelineQueueState.Unknown or PipelineQueueState.Enabled => (string.Empty, BadgeTone.Neutral),
        };
        ToolTip = PipelineListRules.ToolTip(pipeline);
        OnPropertyChanged(nameof(HasActive));
        OnPropertyChanged(nameof(HasQueueBadge));
        OnPropertyChanged(nameof(HasBadges));
        OnPropertyChanged(nameof(MetaText));
        OnPropertyChanged(nameof(SubjectName));
    }
}
