using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Decision 10: the deploy targets judge the deploy approvals' "newer run" (the Pipelines slice's
/// <see cref="IApprovalTargets"/>), so home's approvals and the Deployments page agree. Part of the slice's public
/// contract: a page that shows approvals makes one when the connection's profile has deploy targets
/// (<see cref="For"/>) and hands it to its <c>ApprovalPanel</c>. It holds a lease on <see cref="DeploymentLists"/> only
/// while <see cref="IsNeeded"/> (home: while an approval waits for me; the Deployments page: while it is shown; an approval
/// opened beside: while it waits for an answer), so a page with no approval waiting reads no deploy target. Until the
/// targets are read it judges nothing, and an approval of a pipeline they cover cannot be answered
/// (<see cref="ApprovalRules.WithTargets"/>). While the deployments are left out (<see cref="DeploymentsFeature.IsLeftOut"/>)
/// it holds no lease and counts as failed, so such an approval says that it was not compared and cannot be answered.
/// </summary>
public sealed class DeploymentApprovalTargets : IApprovalTargetsLease
{
    private readonly ActiveConnection _connection;
    private readonly SyncEngine _sync;
    private Shared.Sync.ConnectionShared<DeploymentLists>.Lease? _lease;
    private readonly SettingsStore _settings;
    private bool _isPageVisible;
    private bool _isNeeded;

    private DeploymentApprovalTargets(ActiveConnection connection, SyncEngine sync, SettingsStore settings)
    {
        _connection = connection;
        _sync = sync;
        _settings = settings;
    }

    public event EventHandler? Changed;

    /// <summary>The targets of <paramref name="connection"/>'s profile, or null when it has none (the approvals' own rule then stands).</summary>
    public static DeploymentApprovalTargets? For(ActiveConnection connection, SyncEngine sync, SettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        ArgumentNullException.ThrowIfNull(settings);
        return connection.Profile.HasDeployments ? new DeploymentApprovalTargets(connection, sync, settings) : null;
    }

    /// <summary>The targets, while needed; null otherwise.</summary>
    public DeploymentLists? Lists => _lease?.Value;

    /// <summary>Whether something must be judged: holds a lease on the targets while true and they are not left out, gives it back when false.</summary>
    public bool IsNeeded
    {
        get => _isNeeded;
        set
        {
            if (_isNeeded == value)
            {
                return;
            }

            _isNeeded = value;
            if (value)
            {
                _settings.Changed += OnSettingsChanged;
            }
            else
            {
                _settings.Changed -= OnSettingsChanged;
            }

            Follow(_settings.Current);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsLeftOut => DeploymentsFeature.IsLeftOut(_settings.Current, _connection.Key);

    // Holds the lease while it is needed and may be read. Whether that changed.
    private bool Follow(AppSettings settings)
    {
        var wanted = _isNeeded && !DeploymentsFeature.IsLeftOut(settings, _connection.Key);
        if (wanted && _lease is null)
        {
            _lease = DeploymentLists.Acquire(_connection, _sync);
            _lease.IsBeside = IsBeside;
            _lease.IsPageVisible = _isPageVisible;
            _lease.Value.TargetsChanged += OnTargetsChanged;
            _lease.Value.Source.Refreshed += OnRefreshed;
            _lease.Value.Source.PropertyChanged += OnSourceChanged;
            return true;
        }

        if (!wanted && _lease is { } lease)
        {
            lease.Value.TargetsChanged -= OnTargetsChanged;
            lease.Value.Source.Refreshed -= OnRefreshed;
            lease.Value.Source.PropertyChanged -= OnSourceChanged;
            _lease = null;
            lease.Dispose();
            return true;
        }

        return false;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (Follow(settings))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Whether the page shows this project beside another that comes first on it (<see cref="ProjectPace"/>).</summary>
    public bool IsBeside
    {
        get;
        set
        {
            field = value;
            _lease?.IsBeside = value;
        }
    }

    /// <summary>Whether the page holding it is shown: the targets poll on their visible interval while it is.</summary>
    public bool IsPageVisible
    {
        get => _isPageVisible;
        set
        {
            _isPageVisible = value;
            _lease?.IsPageVisible = value;
        }
    }

    public bool TryNewer(Guid approvalId, out NewerRunSnapshot? newer)
    {
        newer = null;
        if (_lease?.Value is not { Value: not null } lists || DeploymentRules.ApprovalVerdictOf(lists.Targets, approvalId) is not { } verdict)
        {
            return false;
        }

        newer = verdict.Newer;
        return true;
    }

    public ApprovalGuard? GuardOf(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (_lease?.Value is not { Value: { } list } lists)
        {
            return null;
        }

        if (IsUnmatched(approval) && !lists.IsReadSince(approval.Id))
        {
            return null;
        }

        if (TargetsOf(approval.Id).Count > 0)
        {
            return DeployGuards.ApprovalGuardOf(lists.Targets, approval.Id, list, _connection.Profile);
        }

        // A deploy pipeline's approval that no target waits for: where it deploys and what it replaces is not known, whatever
        // its resource is called. As a rerun: the stage's name, or the pipeline's for the stage that is never shown.
        return approval.Run is { } run && Covers(run.PipelineId)
            ? new ApprovalGuard(
                approval.IsAtImplicitStage || approval.Stage is null ? approval.Pipeline : approval.Stage,
                "None of the profile's deploy targets waits for this approval, so what it replaces is not known. It may put an older version back.",
                approval.IsAtImplicitStage || approval.Stage is null ? "pipeline" : "stage")
            : null;
    }

    // While nothing is needed nothing is judged: that is not read, so no approval of theirs is answered on it.
    public ApprovalReadState State => _lease?.Value switch
    {
        null when _isNeeded && IsLeftOut => ApprovalReadState.Failed,
        null => ApprovalReadState.Reading,
        { Source.LastError: not null } => ApprovalReadState.Failed,
        { HasRead: true } => ApprovalReadState.Read,
        _ => ApprovalReadState.Reading,
    };

    public ApprovalReadState StateOf(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return State is var state && state == ApprovalReadState.Read && IsUnmatched(approval) && !_lease!.Value.IsReadSince(approval.Id)
            ? ApprovalReadState.Reading
            : state;
    }

    // A pending approval of a deploy pipeline that no target waits for: the targets may have been read before it came.
    private bool IsUnmatched(ApprovalSnapshot approval) =>
        approval.Status == ApproverStatus.Pending && approval.Run is { } run && Covers(run.PipelineId) && TargetsOf(approval.Id).Count == 0;

    public bool Covers(int pipelineId) => _connection.Profile.Targets.Any(t => t.Pipelines.Contains(pipelineId));

    public IReadOnlyList<ApprovalTarget> TargetsOf(Guid approvalId) =>
    [
        .. (_lease?.Value.Targets ?? [])
            .Where(t => t.Deployments.Any(d => d.WaitsFor(approvalId)))
            .Select(t => Target(t, t.Deployments.First(d => d.WaitsFor(approvalId)))),
    ];

    private ApprovalTarget Target(TargetDeployments target, Deployment waiting) => new(target.Target.App, target.Target.Environment)
    {
        Now = target.Current is { } now ? new ApprovalVersion(now.Label, now.Version is not null, now.Time) : null,
        LastKnown = target.LastKnown is { } last ? new ApprovalVersion(last.Label, last.Version is not null, last.Time) : null,
        Comes = new ApprovalVersion(waiting.Label, waiting.Version is not null),
        Change = DeployGuards.ChangeOf(waiting, target),
        PartsNote = waiting.PartsNote,
        HasContents = _connection.Profile.Versioning is { } versioning
            && string.Equals(target.Target.App, versioning.Repository, StringComparison.OrdinalIgnoreCase),
    };

    public Task WhenReadAsync() => _lease?.Value.Source.FirstLoad ?? Task.CompletedTask;

    public void Dispose() => IsNeeded = false;

    private void OnTargetsChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    // The first real read, after the cached list was applied, and a failure or its end change State.
    private void OnRefreshed(object? sender, DeploymentList list) => Changed?.Invoke(this, EventArgs.Empty);

    private void OnSourceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SyncSource<DeploymentList>.LastError))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
