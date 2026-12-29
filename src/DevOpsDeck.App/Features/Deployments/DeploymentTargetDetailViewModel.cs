using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// One link of a deploy target's detail pane: a run (or the approval it waits for), under the heading of the part of the
/// pane it starts (<c>Incoming</c>), shown on the row before the first link of that part.
/// </summary>
/// <param name="Link">The run or approval it opens beside (Enter, a click) or in the browser (Shift+Enter, Ctrl+click).</param>
/// <param name="Header">The part's heading when this is its first link, else null.</param>
public sealed record DeploymentLink(ItemLink Link, string? Header)
{
    public bool HasHeader => Header is not null;
}

/// <summary>
/// The selected deploy target and what it shows: its current deployment, what is incoming (and the approval a waiting one
/// waits for), the last failed attempt, what is superseded, and the history, as one list of links in that reading order
/// (the pane's link cursor: j/k, Enter beside, Shift+Enter in the browser); then the shared-stage note and whether Roll
/// back would be offered. Actions: Open in browser, Copy id, Copy link, on the current deployment.
/// </summary>
public sealed partial class DeploymentTargetDetailViewModel : ObservableObject, IDisposable
{
    private readonly ActiveConnection _connection;
    private readonly Func<IItemOpener?> _opener;
    private readonly ActionPipeline _actions;
    private readonly IUrlLauncher _launcher;
    private readonly BoundActions<TargetDeployments> _bound;
    private readonly Func<DeploymentLists?> _lists;
    private readonly Shared.Sync.SyncEngine _sync;
    private readonly Func<ActiveConnection?> _current;
    private readonly TimeProvider _time;
    private Task _preparing = Task.CompletedTask;

    public DeploymentTargetDetailViewModel(
        ActiveConnection connection,
        AppServices services,
        Func<IReadOnlyList<DeploymentTargetRowViewModel>> rows,
        Func<IItemOpener?> opener,
        Func<DeploymentLists?>? lists = null)
    {
        _lists = lists ?? (() => null);
        _sync = services?.Sync!;
        ArgumentNullException.ThrowIfNull(services);
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _opener = opener ?? throw new ArgumentNullException(nameof(opener));
        _actions = services.Actions;
        _launcher = services.Launcher;
        _current = () => services.Connection.Now(connection);
        _time = services.Time;
        Selection = new RowSelection<DeploymentTargetRowViewModel>(rows ?? throw new ArgumentNullException(nameof(rows)), row => row.Key);
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.SelectedRowChanged += OnSelectedRowChanged;
        _bound = new BoundActions<TargetDeployments>(services.Actions, () => Selected?.Target, connection: () => _connection);
        DeployAction = _bound.Add(DeploymentActions.Deploy, t => DeployToTarget.Check(t, _connection.Profile), t => Prepare(PrepareDeployAsync(t)));
        RedeployAction = _bound.Add(
            DeploymentActions.Redeploy,
            t => RedeployTarget.Check(t, _connection.Profile),
            t => RedeployTarget.Create(_connection, t, FindRun, _opener, RefreshAfterSend, _current));
        RollBackAction = _bound.Add(
            DeploymentActions.RollBack,
            RollBackTarget.Check,
            t => RollBackTarget.Create(_connection, t, AllTargets(t), FindRun, _opener, RefreshAfterSend, _current));
        OpenAction = _bound.Add(DeploymentActions.Open, OpenDeployTarget.Check, t => OpenDeployTarget.Open(_connection, t, _launcher));
        CopyIdAction = _bound.Add(DeploymentActions.CopyId, OpenDeployTarget.Check, t => OpenDeployTarget.CopyId(t, services.Clipboard));
        CopyLinkAction = _bound.Add(DeploymentActions.CopyLink, OpenDeployTarget.Check, t => OpenDeployTarget.CopyLink(_connection, t, services.Clipboard));
        Links = new LinkCursor(
            value => value is DeploymentLink link ? ItemLinks.OpenAsync(_opener(), link.Link.Ref, link.Link.OpenInBrowser) : Task.CompletedTask,
            value => value is DeploymentLink link ? link.Link.OpenInBrowser() : Task.CompletedTask);
    }

    /// <summary>The selection, moved by j/k and kept when the list changes.</summary>
    public RowSelection<DeploymentTargetRowViewModel> Selection { get; }

    public DeploymentTargetRowViewModel? Selected => Selection.Selected;

    public bool HasSelection => Selection.HasSelection;

    /// <summary>The pane's links in reading order: current, incoming (each waiting one's approval after it), failed, superseded, history.</summary>
    public LinkCursor Links { get; }

    public BoundAction DeployAction { get; }

    public BoundAction RedeployAction { get; }

    public BoundAction RollBackAction { get; }

    /// <summary>Why Deploy, Redeploy or Roll back is off on the selected target, one line each; empty when all apply.</summary>
    public IReadOnlyList<string> DeployReasons => [.. new[] { DeployAction, RedeployAction, RollBackAction }
        .Where(a => a.UnavailableReason is not null)
        .Select(a => $"{a.Action.Label.TrimEnd('…')}: {a.UnavailableReason}")];

    /// <summary>The same as the lines under the buttons; null when all apply.</summary>
    public string? DeployReason => DeployReasons is { Count: > 0 } reasons ? string.Join('\n', reasons) : null;

    /// <summary>
    /// What needs attention first: why approving what waits is pointless (<see cref="SupersededLines"/>), then the last
    /// attempt when it did not deploy; null for neither.
    /// </summary>
    public PaneAttention? Attention => Selected?.Target is { } target
        ? PaneAttention.Of(
            HasSupersededLines ? StatusKind.Waiting : target.Failed is { } last ? DeploymentPresenter.FailedStatus(last) : StatusKind.Neutral,
            [.. SupersededLines, target.Failed is { } failed ? $"The last attempt did not deploy: {failed.Label}\n{WordText.Capital(DeploymentPresenter.DeploymentNote(failed))}" : null])
        : null;

    /// <summary>The attempt the box tells of, as its button; null when the box says something else first.</summary>
    public CursorItem? FailedLink => !HasSupersededLines && Selected?.Target?.Failed is { } failed
        ? Links.Items.FirstOrDefault(i => i.Value is DeploymentLink link && link.Link.Ref == PipelineRunItemTab.RefOf(failed.RunId, _connection.ItemProject))
        : null;

    /// <summary>The pane's own lines of More.</summary>
    public IReadOnlyList<MenuEntry> More => [MenuEntry.For(CopyIdAction), MenuEntry.For(CopyLinkAction), MenuEntry.For(OpenAction)];

    /// <summary>
    /// Completes when a dialog being prepared (Deploy reads the version tags first) is shown or given up: screenshots and
    /// tests wait for it after starting Deploy.
    /// </summary>
    public Task WhenPreparedAsync() => _preparing;

    public BoundAction OpenAction { get; }

    public BoundAction CopyIdAction { get; }

    public BoundAction CopyLinkAction { get; }

    /// <summary>The header's title: the app (<c>orders-api</c>).</summary>
    public string Title => Selected?.App ?? string.Empty;

    /// <summary>The current deployment in one line: <c>v2.7.1 · deployed 9 Dec 14:05 · Alex Example</c>, or why none.</summary>
    public string CurrentLine => Selected?.Target is { } target
        ? target.Current is { } current ? $"{current.Label} · {DeploymentPresenter.DeploymentNote(current)}" : DeploymentPresenter.EmptyLineOrNone(target)
        : string.Empty;

    /// <summary>
    /// Why approving the selected target's waiting deployments is pointless, one line each in the targets' words
    /// (<see cref="DeploymentRules.SupersededWarning"/>): each waiting one a newer deployment supersedes, deployed or on its
    /// way; empty when none is.
    /// </summary>
    public IReadOnlyList<string> SupersededLines => Selected?.Target is { } target
        ? [.. target.Superseded.Where(s => s.Deployment.State == DeployStageState.Waiting)
            .Select(s => DeploymentRules.SupersededWarning(target, s))]
        : [];

    public bool HasSupersededLines => SupersededLines.Count > 0;

    /// <summary>The pipelines, stage and run tag the target reads: <c>Stage deploy_prod of pipeline 51 · runs found by the tag Prod</c>.</summary>
    public string SourceLine => Selected?.Target is { } target ? DeploymentPresenter.SourceLine(target.Target) : string.Empty;

    /// <summary>The shared-stage note, or null.</summary>
    public string? SharedStageLine => Selected?.Target is { } target ? DeploymentPresenter.SharedStageLine(target) : null;

    /// <summary>Whether Roll back would be offered, in words, under its own label.</summary>
    public string RollbackLine => Selected?.Target is { } target
        ? WordText.Capital(DeploymentPresenter.RollbackLine(target).Replace("Roll back: ", string.Empty, StringComparison.Ordinal))
        : string.Empty;

    /// <summary>The runs whose timeline could not be read, each with the reason; empty for none.</summary>
    public IReadOnlyList<string> UnknownLines => Selected?.Target?.UnknownRuns
        .Select(r => $"Whether run {r.RunId.ToString(System.Globalization.CultureInfo.InvariantCulture)} deployed is unknown: {r.Error}")
        .ToList() ?? [];

    public bool HasUnknown => UnknownLines.Count > 0;

    /// <summary>The line in place of the links when no deployment was found, else null.</summary>
    public string? EmptyLine => Selected?.Target is { IsEmpty: true } target ? DeploymentPresenter.EmptyLine(target) : null;

    /// <summary>Starts a <see cref="DeploymentActions"/> action on the selected target; false when unknown or not applicable.</summary>
    public bool StartAction(string name) => _bound.Start(name);

    internal bool CanStart(string name) => _bound.CanRun(name);

    /// <summary>A run the targets' list read, by id (its parameters, tags and whether it finished), or null.</summary>
    private DeployRunSnapshot? FindRun(int id) => _lists()?.Value?.Runs.FirstOrDefault(r => r.Id == id);

    // After a deploy, a redeploy or a roll back: what it changes shows in the targets, my runs and the approvals.
    private void RefreshAfterSend()
    {
        _lists()?.RefreshNow();
        PipelineRunLists.Peek(_connection)?.RefreshNow();
        ApprovalLists.Peek(_connection)?.RefreshNow();
    }

    private Task<ActionRequest?> Prepare(Task<ActionRequest?> preparing)
    {
        _preparing = preparing;
        return preparing;
    }

    private IReadOnlyList<TargetDeployments> AllTargets(TargetDeployments target) => _lists()?.Targets is { Count: > 0 } all ? all : [target];

    // Deploy offers the version tags (the Releases slice's contract) and the versions the targets' deployments carry.
    private async Task<ActionRequest?> PrepareDeployAsync(TargetDeployments target)
    {
        var targets = AllTargets(target);

        // An app queued with its own pipeline picks no version: no tags are read for it.
        var tags = DeployToTarget.QueuesOwnPipeline(target, _connection.Profile) ? [] : await DeployVersions.TagsAsync(_connection, _sync);
        return DeployToTarget.Create(_connection, target, targets, DeploymentActionRules.Versions(tags, targets), _opener, RefreshAfterSend, _current, _time);
    }

    public void Dispose()
    {
        Selection.SelectionChanged -= OnSelectionChanged;
        Selection.SelectedRowChanged -= OnSelectedRowChanged;
        Selection.Dispose();
    }

    /// <summary>The links of <paramref name="target"/> in reading order (current, the run why it is not known, incoming, failed, superseded, history).</summary>
    public IReadOnlyList<DeploymentLink> LinksOf(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var links = new List<DeploymentLink>();
        void Add(string header, IEnumerable<ItemLink> items)
        {
            var first = true;
            foreach (var item in items)
            {
                links.Add(new DeploymentLink(item, first ? header : null));
                first = false;
            }
        }

        if (target.Current is { } current)
        {
            Add("Current", [RunLink(current, DeploymentPresenter.DeploymentNote(current))]);
        }

        // Why what runs there is not known, where no other part has that run.
        if (target.Now is NotKnownSinceRerun { Rerun: { State: DeployStageState.NotRun, IsUnread: false } skipped })
        {
            Add("Run again", [RunLink(skipped, $"was asked for again and did not run · {skipped.RequestedFor}")]);
        }
        else if (target.Cause is { IsUnread: true } unread && target.History.All(d => d.RunId != unread.RunId))
        {
            Add("Could not be read", [RunLink(unread, $"what it did there is not known · {unread.RequestedFor}")]);
        }

        Add("Incoming", target.Incoming.SelectMany(d => IncomingLinks(target, d)));
        if (target.Failed is { } failed)
        {
            Add("Last attempt that did not deploy", [RunLink(failed, DeploymentPresenter.DeploymentNote(failed))]);
        }

        // Those superseded by a newer deployment still on its way are still incoming (and say so there).
        Add(
            "Superseded",
            target.Superseded.Where(s => !s.ByInFlight && target.Incoming.All(d => d.RunId != s.Deployment.RunId)).Select(s => RunLink(
                s.Deployment,
                $"{DeploymentPresenter.InFlightText(s.Deployment)} · superseded by {s.By.Label}, deployed")));
        Add(
            "History",
            target.History.Where(d => d.RunId != target.Current?.RunId).Select(d => RunLink(d, DeploymentPresenter.DeploymentNote(d))));
        return links;
    }

    private IEnumerable<ItemLink> IncomingLinks(TargetDeployments target, Deployment deployment)
    {
        var superseded = target.Superseded.FirstOrDefault(s => s.Deployment.RunId == deployment.RunId);
        var note = DeploymentPresenter.DeploymentNote(deployment)
            + (superseded is null ? string.Empty : superseded.By.Label == superseded.Deployment.Label
                ? $" · another run of {superseded.By.Label} is {DeploymentPresenter.InFlightText(superseded.By)}"
                : $" · superseded by {superseded.By.Label}, {DeploymentPresenter.InFlightText(superseded.By)}");
        yield return RunLink(deployment, note);
        if (deployment.ApprovalId is { } approval)
        {
            yield return new ItemLink(
                ApprovalItemTab.RefOf(approval, _connection.ItemProject), KindIcons.Approval, null, "Approval", $"{deployment.StageName} of {deployment.Label}",
                $"waiting for it since {PipelineRunRules.At(deployment.Time)}",
                () => _actions.RunAsync(OpenDeployTarget.OpenRun(_connection, deployment, _launcher)));
        }
    }

    private ItemLink RunLink(Deployment deployment, string note) => new(
        PipelineRunItemTab.RefOf(deployment.RunId, _connection.ItemProject),
        KindIcons.PipelineRun,
        null,
        deployment.Label,
        DeploymentPresenter.RunName(deployment),
        note,
        () => _actions.RunAsync(OpenDeployTarget.OpenRun(_connection, deployment, _launcher)));

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        Show(keep: false);
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
    }

    private void OnSelectedRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DeploymentTargetRowViewModel.Target))
        {
            Show(keep: true);
        }
    }

    private void Show(bool keep)
    {
        Links.Reset(
            Selected?.Target is { } target ? LinksOf(target) : [],
            keep,
            (a, b) => a is DeploymentLink x && b is DeploymentLink y && x.Link.Ref == y.Link.Ref);
        _bound.Refresh();
        OnPropertyChanged(nameof(DeployReasons));
        OnPropertyChanged(nameof(DeployReason));
        OnPropertyChanged(nameof(More));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CurrentLine));
        OnPropertyChanged(nameof(SourceLine));
        OnPropertyChanged(nameof(SharedStageLine));
        OnPropertyChanged(nameof(RollbackLine));
        OnPropertyChanged(nameof(UnknownLines));
        OnPropertyChanged(nameof(HasUnknown));
        OnPropertyChanged(nameof(EmptyLine));
        OnPropertyChanged(nameof(SupersededLines));
        OnPropertyChanged(nameof(HasSupersededLines));
        OnPropertyChanged(nameof(Attention));
        OnPropertyChanged(nameof(FailedLink));
    }
}
