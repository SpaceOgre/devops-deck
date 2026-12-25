using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// One pending deploy approval: part of the slice's public contract, shown by the home page. Updated in place by
/// the list differ (<see cref="Update"/>), so selection survives a refresh.
/// </summary>
public sealed partial class ApprovalRowViewModel(Guid id, Guid? project = null) : FetchedRow, IPaneSubject
{
    public Guid Id { get; } = id;

    /// <summary>The approval as the actions read it.</summary>
    [ObservableProperty]
    public partial ApprovalSnapshot? Snapshot { get; private set; }

    /// <summary>The pipeline's name, the row's title.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The run's name.</summary>
    [ObservableProperty]
    public partial string RunName { get; private set; } = string.Empty;

    /// <summary>Who requested the run.</summary>
    [ObservableProperty]
    public partial string RequestedFor { get; private set; } = string.Empty;

    /// <summary>What waits: <c>Deploy to Prod · Prod</c>.</summary>
    [ObservableProperty]
    public partial string Waiting { get; private set; } = string.Empty;

    /// <summary>How long it has waited.</summary>
    [ObservableProperty]
    public partial string Age { get; private set; } = string.Empty;

    /// <summary>Pipeline, run, what waits, who requested it and the newer run when there is one.</summary>
    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>The branch as the run rows show it: <c>main</c>, <c>!4821</c>.</summary>
    [ObservableProperty]
    public partial string Branch { get; private set; } = string.Empty;

    /// <summary>The short commit and its message's first line; empty without a commit.</summary>
    [ObservableProperty]
    public partial string CommitLine { get; private set; } = string.Empty;

    /// <summary>Who requested the run; null when the run is not known.</summary>
    public PersonKey? Requester => Snapshot?.Run is { } run ? new PersonKey(run.RequestedForId, run.RequestedFor, Descriptor: run.RequestedForDescriptor) : null;

    /// <summary>Why the run was made: <c>Manual</c>.</summary>
    public string? RequestReason => Snapshot?.Run?.Reason;

    /// <summary>The resource and its type: <c>Prod (environment)</c>; "Not read" when unknown.</summary>
    [ObservableProperty]
    public partial string ResourceLine { get; private set; } = string.Empty;

    /// <summary>Since when it waits: <c>14 Dec 08:00 · 1h 30m ago</c>.</summary>
    [ObservableProperty]
    public partial string WaitingLine { get; private set; } = string.Empty;

    /// <summary>The requirement in words.</summary>
    [ObservableProperty]
    public partial string Requirement { get; private set; } = string.Empty;

    /// <summary>The instructions for the approvers, as plain text; empty for none.</summary>
    [ObservableProperty]
    public partial string Instructions { get; private set; } = string.Empty;

    /// <summary>The timeout in words; empty when not given.</summary>
    [ObservableProperty]
    public partial string Timeout { get; private set; } = string.Empty;

    /// <summary>The warning about a newer run; empty without one.</summary>
    [ObservableProperty]
    public partial string NewerWarning { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ApproverRow> Approvers { get; private set; } = [];

    /// <summary>The run's stages as the run detail shows them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoStages))]
    public partial IReadOnlyList<StageRow> Stages { get; private set; } = [];

    /// <summary>Whether no stage is known (the run or its timeline could not be read): the stages section says so.</summary>
    public bool HasNoStages => Stages.Count == 0;

    /// <summary>A two-line row's first line: app, environment and version.</summary>
    public string TargetLine => Snapshot is { } a ? ApprovalRules.TargetLine(a) : string.Empty;

    /// <summary>A two-line row's second line: who requested it or whom it waits for, and how long.</summary>
    public string WaitingForLine => Snapshot is { } a ? ApprovalRules.WaitingForLine(a, Age) : string.Empty;

    /// <summary>Whether it waits for others.</summary>
    public bool ForOthers => Snapshot?.ForOthers == true;

    /// <summary>Whether I may answer it now.</summary>
    public bool MayAnswer => Snapshot is { } a && AnswerApproval.Check(a).CanRun;

    public string PermissionText => MayAnswer ? "You can approve"
        : Snapshot is { CanAnswer: true, IAmBlocked: false, MyAnswer: null, Details: ApprovalReadState.Reading } ? "Reading…"
        : Snapshot is { CanAnswer: true, IAmBlocked: false, MyAnswer: null, Details: ApprovalReadState.Failed } ? "Not read"
        : "Only see";

    public BadgeTone PermissionTone => MayAnswer ? BadgeTone.Running : BadgeTone.Neutral;

    /// <summary>The pane's line for one that waits for others.</summary>
    public string AskedSentence => Snapshot is { ForOthers: true } a ? ApprovalRules.AskedSentence(a) : string.Empty;

    public string HeaderText => Snapshot?.Answer is { } answer
        ? answer.Mine == ApproverStatus.Rejected ? "Rejected by you"
            : answer.Overall == ApproverStatus.Pending ? "Approved by you, waiting for others"
            : answer.Overall == ApproverStatus.Approved ? "Approved by you"
            : WordText.Capital(PipelineRunRules.StatusText(answer.Overall))
        : Snapshot is { Status: not (ApproverStatus.Pending or ApproverStatus.NotYet) and var ended } ? WordText.Capital(PipelineRunRules.StatusText(ended))
        : ForOthers ? "Waiting for others" : "Waits for your approval";

    public bool HasNewer => NewerWarning.Length > 0;

    /// <summary>The badge about it: a higher version is newer; a run that was only queued later may have older code.</summary>
    public string NewerText => Snapshot?.Newer is { IsByVersion: true } ? "Newer run" : "Later run";

    public bool HasCommit => CommitLine.Length > 0;

    public bool HasInstructions => Instructions.Length > 0;

    public bool HasTimeout => Timeout.Length > 0;

    /// <summary>The approval as the app names it: <c>Deploy to Prod of web Deploy release-20261214.2</c>.</summary>
    public string Name => Snapshot is { } a ? WordText.Capital(a.StageOf) : Id.ToString("D");

    Shared.Items.ItemRef IPaneSubject.Ref => ApprovalItemTab.RefOf(Id, project);

    string IPaneSubject.SubjectName => Name;

    string IPaneSubject.ShortLabel => Snapshot?.ShortLabel ?? "Approval";

    string? IPaneSubject.Title => Title;

    string IPaneSubject.IconKey => KindIcons.Approval;

    HexColour? IPaneSubject.IconColour => null;

    /// <summary>The icon of the row and of its pane: waiting until it is over, then how it ended.</summary>
    public StatusKind Status => Snapshot switch
    {
        { Status: ApproverStatus.Approved } => StatusKind.Succeeded,
        { Answer.Mine: ApproverStatus.Rejected } or { Status: ApproverStatus.Unknown or ApproverStatus.Rejected or ApproverStatus.Skipped or ApproverStatus.Canceled or ApproverStatus.TimedOut } => StatusKind.Neutral,
        { Status: ApproverStatus.Pending or ApproverStatus.NotYet } or null => StatusKind.Waiting,
    };

    public void Update(ApprovalSnapshot approval, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(approval);
        Snapshot = approval;
        var run = approval.Run;
        Title = approval.Pipeline;
        RunName = approval.RunName;
        RequestedFor = run?.RequestedFor ?? string.Empty;
        Waiting = approval.Waiting;
        Age = TimeText.Age(approval.WaitingSince, now);
        Branch = run is null ? string.Empty : PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId);
        CommitLine = PipelineRunRules.CommitText(run);
        ResourceLine = approval.Resource is { } resource
            ? approval.ResourceType is { } type ? $"{resource} ({type})" : resource
            : "Not read";
        WaitingLine = approval.WaitingSince is { } since ? $"{PipelineRunRules.At(since)} · waiting {Age}" : "Not known";
        Requirement = ApprovalRules.Requirement(approval);
        Instructions = approval.Instructions ?? string.Empty;
        Timeout = ApprovalRules.TimeoutText(approval) ?? string.Empty;
        NewerWarning = ApprovalRules.NewerWarning(approval) ?? string.Empty;
        Approvers = PipelineRunRules.ApproverRows(approval.Approvers);
        Stages = [.. (run?.Stages ?? []).Select(s => StageRow.From(s, project))];
        var newer = approval.Newer is { } n ? $"\n{(n.IsByVersion ? "A newer run" : "A run queued later")} waits or ran there: {n.Name}" : string.Empty;
        var requester = run is null ? string.Empty : $" · requested by {run.RequestedFor}";
        ToolTip = $"{approval.Pipeline} · {approval.RunName}\n{approval.Waiting}{requester}{newer}";
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(HasNewer));
        OnPropertyChanged(nameof(NewerText));
        OnPropertyChanged(nameof(HasCommit));
        OnPropertyChanged(nameof(HasInstructions));
        OnPropertyChanged(nameof(HasTimeout));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(TargetLine));
        OnPropertyChanged(nameof(Requester));
        OnPropertyChanged(nameof(RequestReason));
        OnPropertyChanged(nameof(WaitingForLine));
        OnPropertyChanged(nameof(ForOthers));
        OnPropertyChanged(nameof(MayAnswer));
        OnPropertyChanged(nameof(PermissionText));
        OnPropertyChanged(nameof(PermissionTone));
        OnPropertyChanged(nameof(AskedSentence));
        OnPropertyChanged(nameof(HeaderText));
    }
}
