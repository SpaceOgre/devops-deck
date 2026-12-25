using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Team;

/// <summary>What runs in one environment of an app.</summary>
/// <param name="Environment">The environment.</param>
/// <param name="Card">What the desktop's card says, in the same words.</param>
/// <param name="Status">The icon.</param>
public sealed record DeploymentRow(EnvironmentName Environment, DeploymentCard Card, StatusKind Status)
{
    /// <summary>What a tap opens: the run that the first line is about, else the one that runs there; null when it names none.</summary>
    public Screen? Opens => Card.RunId is { } run ? new RunScreen(run) : null;

    public string Spoken => $"{Environment.Name}: {Card.Spoken}";
}

/// <summary>An app of the profile with its environments in the profile's order.</summary>
public sealed record DeployedApp(string Name, IReadOnlyList<DeploymentRow> Rows);

/// <summary>What was read of the deploy targets, and whose approvals wait, from the same read.</summary>
public sealed record DeploymentsRead(DeploymentList List, PendingApprovals? Approvals);

/// <summary>
/// The Deployments tab: the profile's deploy targets as the desktop reads them and works them out. Whose approval one
/// waits for is known only from a read of now, never from what the phone kept: then it only waits.
/// </summary>
public sealed class DeploymentsPage
{
    private readonly ActiveConnection _connection;
    private readonly AnsweredApprovals _answered;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;
    private readonly ReadTurn _turn;
    private PendingApprovals? _pending;
    private bool _isStopped;

    internal DeploymentsPage(ActiveConnection connection, AnsweredApprovals answered, ISnapshotStore store, TimeProvider time)
    {
        _connection = connection;
        _answered = answered;
        _store = store;
        _time = time;
        Runs = new(ReadSubject.Deployments, time);
        Runs.Changed += OnRead;
        _turn = new(ReadAsync);
    }

    public event Action? Changed;

    public Load<DeploymentsRead> Runs { get; }

    /// <summary>Each app with its environments; empty until something was read.</summary>
    public IReadOnlyList<DeployedApp> Apps { get; private set; } = [];

    public PlaceLine Line => LineOf(Runs, _time);

    /// <summary>Since when the targets are, once they could not be read again: <c>These are from 10:31.</c>; else null.</summary>
    public string? Old => Runs is { Trouble: not null, Value.List.IsCurrent: true, ReadAt: { } at } ? $"These are from {Trouble.Clock(at, _time)}." : null;

    /// <summary>Each target's state, by the desktop's rules; empty until something was read.</summary>
    internal IReadOnlyList<TargetDeployments> Targets { get; private set; } = [];

    private string StoreKey => LoadDeployments.SourceKey(_connection);

    internal static PlaceLine LineOf<T>(Load<T> load, TimeProvider time, DateTimeOffset? readAt = null)
        where T : class =>
        new(null, load is { Value: null, IsReading: false, Trouble: not null } ? "Not read" : PlaceLine.ReadText(readAt ?? load.ReadAt, load.IsReading, time));

    /// <summary>What was stored since <paramref name="since"/>, until it is read.</summary>
    internal async Task ShowStoredAsync(DateTimeOffset since)
    {
        if (await _store.GetAsync(_connection.CacheKey, StoreKey, TeamJsonContext.Default.DeploymentList) is { } stored && stored.FetchedAt >= since)
        {
            Runs.Show(new(stored.Value, null), stored.FetchedAt);
        }
    }

    /// <summary>
    /// Reads the targets when they are due. While one waits, the approvals alone are asked at every return: the answer may be
    /// given in the browser.
    /// </summary>
    public Task OpenAsync() => _turn.Start(pulled: false);

    /// <summary>Reads them again (pulled down).</summary>
    public Task RefreshAsync() => _turn.Start(pulled: true);

    /// <summary>Says the same again as of now: how long ago things were.</summary>
    public void Tell()
    {
        if (Runs.Value is not null && !_isStopped)
        {
            Work();
        }
    }

    /// <summary>Whose approval <paramref name="approval"/> is, by the last read.</summary>
    internal ApprovalWaitsFor WhoseIs(Guid approval) =>
        _pending is not { } pending ? ApprovalWaitsFor.NotKnown
        : _answered.IsAnswered(approval) ? ApprovalWaitsFor.Others
        : pending.Mine.ContainsKey(approval) ? ApprovalWaitsFor.Me
        : pending.All.Contains(approval) ? ApprovalWaitsFor.Others
        : ApprovalWaitsFor.NotKnown;

    /// <summary>Since when an approval of mine waits; null when that is not known.</summary>
    internal DateTimeOffset? WaitsSince(Guid approval) => _pending?.Mine.GetValueOrDefault(approval);

    /// <summary>An approval was answered here, or may have been: the targets are read again when they are shown next.</summary>
    internal void Outdate() => Runs.Outdate(null);

    internal void Stop()
    {
        _isStopped = true;
        Runs.Stop();
    }

    private void OnRead()
    {
        if (Runs.Trouble is not null)
        {
            // What was read of the approvals is older than a read that failed.
            _pending = null;
        }

        Work();
    }

    private void Work()
    {
        // Everything that shows a target takes it from here. The phone starts nothing, so only what it answered is added to
        // the list; what an unfinished run only might do is taken out of it.
        var list = Runs.Value?.List;
        var isRead = list?.IsCurrent != false;
        Targets = list is null ? [] : DeploymentOverlay.TargetsOf(list, _connection.Profile, StartedRuns.For(_connection), _answered.Answer);
        var profile = _connection.Profile;
        var order = DeploymentCard.Columns(profile);
        var now = _time.GetUtcNow();
        Apps =
        [
            .. Targets.GroupBy(t => t.Target.App, StringComparer.OrdinalIgnoreCase).Select(app => new DeployedApp(
                app.Key,
                [
                    .. app.OrderBy(t => order.TakeWhile(e => !string.Equals(e, t.Target.Environment, StringComparison.OrdinalIgnoreCase)).Count()).Select(t => new DeploymentRow(
                        EnvironmentName.Of(profile, t.Target.Environment), DeploymentCard.Of(t, now, WhoseIs, isRead), DeploymentPresenter.Status(t))),
                ])),
        ];
        Changed?.Invoke();
    }

    private async Task ReadAsync(bool pulled)
    {
        if (!_isStopped && (pulled || Runs.IsDue || await IsAnsweredAsync()))
        {
            await AllAsync();
        }
    }

    // Whether an approval that is shown to wait does not any more: then the targets are not what they were.
    private async Task<bool> IsAnsweredAsync()
    {
        var waiting = Targets.SelectMany(t => t.Incoming.Concat(t.Superseded.Select(s => s.Deployment)))
            .Where(d => d.State == DeployStageState.Waiting)
            .SelectMany(d => (d.OtherApprovals ?? []).Concat(d.ApprovalId is { } id ? [id] : Array.Empty<Guid>()))
            .ToHashSet();
        if (waiting.Count == 0 || Runs.Trouble is not null)
        {
            return false;
        }

        PendingApprovals? now = null;
        try
        {
            now = await LoadApprovals.PendingAsync(_connection, CancellationToken.None);
        }
        catch (AdoApiException)
        {
            // Not known whose they are, then.
        }

        if (_isStopped)
        {
            return false;
        }

        _pending = now;
        Work();
        return now is { ListCapped: false } && !waiting.IsSubsetOf(now.All);
    }

    private async Task AllAsync()
    {
        var isRead = await Runs.RunAsync(async ct =>
        {
            var round = new ApprovalRound(_connection, _time);
            var list = await LoadDeployments.RunAsync(_connection, Runs.Value?.List, null, ct, () => round);
            ct.ThrowIfCancellationRequested();
            PendingApprovals? pending = null;
            if (list.Runs.Any(r => (r.Stages ?? []).Any(s => s.State == DeployStageState.Waiting)))
            {
                try
                {
                    pending = await LoadApprovals.PendingAsync(_connection, round, ct);
                }
                catch (AdoApiException)
                {
                    // The token may read runs and no approvals: what waits is said without whose it is.
                }
            }

            _pending = pending;
            return new(list, pending);
        });
        if (isRead && !_isStopped && Runs is { Value: { } read, ReadAt: { } at })
        {
            // No screen here says who started a run, so nobody is kept.
            var list = read.List with { Runs = [.. read.List.Runs.Select(r => r with { RequestedFor = "", RequestedForId = null, RequestedForDescriptor = null })] };
            await _store.SetAsync(_connection.CacheKey, StoreKey, list, at, TeamJsonContext.Default.DeploymentList);
        }
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, Converters =
    [
        typeof(Storage.StoredName<RunState>),
        typeof(Storage.StoredName<DeployStageState>),
        typeof(Storage.StoredName<DeployStop>),
    ])]
[JsonSerializable(typeof(DeploymentList))]
[JsonSerializable(typeof(ReleaseData))]
internal sealed partial class TeamJsonContext : JsonSerializerContext;
