using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>One environment's column header in the section.</summary>
/// <param name="Environment">Its name.</param>
/// <param name="Tone">Its badge tone (<see cref="EnvironmentTone"/>).</param>
/// <param name="Colour">The profile's colour beside a neutral badge, else null.</param>
/// <param name="Summary">The item there in a word: <c>on</c>, <c>partly 1/2</c>, <c>off</c>, <c>not known</c>, or empty.</param>
/// <param name="ToolTip">What runs there.</param>
public sealed record EnvironmentColumn(string Environment, BadgeTone Tone, HexColour? Colour, string Summary, string ToolTip)
{
    public bool HasColour => Colour is not null;
}

/// <summary>An environment in a word or two, under "Where it runs".</summary>
/// <param name="Text"><c>Prod v2.7.1</c> (all of the item is there), <c>Test: partly</c>, <c>Demo: not yet</c>.</param>
/// <param name="Tone">The environment's own tone while all of the item is there; else neutral.</param>
/// <param name="Colour">The profile's colour beside a neutral badge while all of it is there; else null.</param>
/// <param name="ToolTip">What runs there, in words.</param>
public sealed record EnvironmentChip(string Text, BadgeTone Tone, HexColour? Colour, string ToolTip)
{
    public bool HasColour => Colour is not null;

    /// <summary>The chip of <paramref name="run"/>; null when no change says anything about it.</summary>
    public static EnvironmentChip? Of(EnvironmentRun run, EnvironmentSummary? summary, EnvironmentColumn column)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(column);
        return summary?.State switch
        {
            EnvironmentPresence.On => new($"{run.Environment} {run.Current?.Label}".TrimEnd(), column.Tone, column.Colour, column.ToolTip),
            EnvironmentPresence.Pending => NotOn("pending"),
            EnvironmentPresence.Partly => NotOn("partly"),
            EnvironmentPresence.Off => NotOn("not yet"),
            EnvironmentPresence.Unknown => NotOn("not known"),
            null => null,
        };

        EnvironmentChip NotOn(string words) => new($"{run.Environment}: {words}", BadgeTone.Neutral, null, column.ToolTip);
    }
}

/// <summary>One cell: whether one environment has one change.</summary>
/// <param name="State">The answer.</param>
/// <param name="ToolTip">The answer in words, with what runs there.</param>
/// <param name="Incoming">The in-flight deployment that brings it, when coming.</param>
public sealed record EnvironmentCell(EnvironmentCellState State, string ToolTip, Deployment? Incoming = null)
{
    public bool IsIn => State == EnvironmentCellState.In;

    public bool IsComing => State == EnvironmentCellState.Coming && Incoming is not null;

    /// <summary>Whether the plain text shows: neither the dot (in) nor the coming deployment.</summary>
    public bool ShowsText => !IsIn && !IsComing;

    /// <summary>What shows instead of a dot: <c>–</c> not there, <c>?</c> not known (also where nothing is known to run), the version on its way when coming.</summary>
    public string Text => State switch
    {
        EnvironmentCellState.In => string.Empty,
        EnvironmentCellState.Unknown => "?",
        EnvironmentCellState.Coming => Incoming?.Label ?? "–",
        EnvironmentCellState.NotIn => "–",
        EnvironmentCellState.NothingDeployed => "?",
    };

    /// <summary>The coming deployment's status: waiting for approval, neutral while queued (as the Deployments page shows it), else running.</summary>
    public StatusKind ComingStatus => Incoming?.State switch
    {
        DeployStageState.Waiting => StatusKind.Waiting,
        DeployStageState.Queued => StatusKind.Neutral,
        DeployStageState.Running or DeployStageState.NotRun or DeployStageState.Succeeded
            or DeployStageState.Failed or DeployStageState.Canceled or null => StatusKind.Running,
    };
}

/// <summary>
/// One change's row in the section, on the pane's link cursor: a pull request in a project the app works with opens beside
/// (<c>pullrequest:4790</c>), anything else (a commit, a pull request of another project) in the browser.
/// </summary>
public sealed class EnvironmentChangeRow
{
    private readonly Func<Task> _openInBrowser;

    public EnvironmentChangeRow(WorkItemChangeResult result, IReadOnlyList<EnvironmentRun> runs, ActiveConnection connection, Func<Task> openInBrowser, string mainBranch = Shared.Profiles.VersioningSettings.DefaultMainBranch)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(runs);
        _openInBrowser = openInBrowser ?? throw new ArgumentNullException(nameof(openInBrowser));
        var change = result.Change;
        Change = change;
        Label = change.Label;
        Title = change.IsPullRequest ? change.Title ?? "Pull request" : "Commit";
        State = StateText(result, mainBranch);
        ShortState = ShortStateText(result);
        Version = VersionText(result);
        Cells = [.. result.Cells.Select((cell, index) => new EnvironmentCell(cell.State, CellText(result, cell, runs[index]), cell.Incoming))];
        ArgumentNullException.ThrowIfNull(connection);
        Ref = change.IsPullRequest
            ? connection.Beside(change.Artifact.ProjectId)?.Item(PullRequests.PullRequestsFeature.ItemKind, change.Artifact.PullRequestId!.Value.ToString(CultureInfo.InvariantCulture))
            : null;
        ToolTip = Ref is not null
            ? $"{Label}: {Title}. Opens beside; Ctrl+click opens it in the browser."
            : $"{Label}: {Title}. Opens in the browser.";
    }

    public WorkItemChange Change { get; }

    /// <summary><c>!4790</c> or a commit's first 8 characters.</summary>
    public string Label { get; }

    public string Title { get; }

    /// <summary>What the change is: <c>merged into release/2.7</c>, <c>open</c>, <c>abandoned</c>; empty for a commit linked as it is.</summary>
    public string State { get; }

    /// <summary>
    /// The one-word form of the state (<c>open</c>, <c>merged</c>, <c>port</c>), shown beside the title when the full state
    /// does not fit whole; never trimmed. Empty for a commit linked as it is.
    /// </summary>
    public string ShortState { get; }

    /// <summary>The version that first carried it (<c>first in v2.7.1</c>), or empty.</summary>
    public string Version { get; }

    /// <summary>One per environment; none for a change that is not checked.</summary>
    public IReadOnlyList<EnvironmentCell> Cells { get; }

    /// <summary>The pull request beside, or null (a commit, or a pull request of another project: the browser only).</summary>
    public ItemRef? Ref { get; }

    public string ToolTip { get; }

    public bool HasCells => Cells.Count > 0;

    /// <summary>The state and the version on one line: <c>merged into release/2.7 · first in v2.7.1</c>.</summary>
    public string Metadata => string.Join(" · ", new[] { State, Version }.Where(part => part.Length > 0));

    /// <summary>The pull request icon shows on a pull request only; a commit keeps its place, so the titles line up.</summary>
    public double IconOpacity => Change.IsPullRequest ? 1 : 0;

    public Task OpenInBrowserAsync() => _openInBrowser();

    /// <summary>
    /// The one-word state of each status (<see cref="ShortState"/>): <c>port</c> for a merged port, <c>merged</c>,
    /// <c>open</c>, <c>abandoned</c>, and why a change is not read in one word; empty for a commit.
    /// </summary>
    public static string ShortStateText(WorkItemChangeResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Change.Status switch
        {
            ChangeStatus.Merged when result.IsPort => "port",
            ChangeStatus.Merged => "merged",
            ChangeStatus.Committed => string.Empty,
            ChangeStatus.Open => "open",
            ChangeStatus.Abandoned => "abandoned",
            ChangeStatus.NoMergeCommit => "not checked",
            ChangeStatus.OtherProject => "other project",
            ChangeStatus.OtherRepository => "other repo",
            ChangeStatus.ReadFailed => "unread",
            ChangeStatus.NotRead => "not read",
        };
    }

    /// <summary>
    /// What the change is: <c>merged into release/2.7</c>, <c>port to main</c>, <c>not in main yet · merged into
    /// feature/x</c>, <c>open into release/2.7: not merged yet</c>, and why one is not read.
    /// </summary>
    public static string StateText(WorkItemChangeResult result, string mainBranch)
    {
        ArgumentNullException.ThrowIfNull(result);
        var change = result.Change;
        var branch = result.Branch;
        return change.Status switch
        {
            ChangeStatus.Merged when result.IsPort => $"port to {branch.Name}",
            ChangeStatus.Merged when branch.Counts => $"merged into {branch.Name}",
            ChangeStatus.Merged when branch.Kind == ChangeBranchKind.Other => $"not in {mainBranch} yet · merged into {branch.Name}",
            ChangeStatus.Merged => "merged",
            // A commit linked as it is: its row already says "Commit" and its id, so nothing more is shown.
            ChangeStatus.Committed => string.Empty,
            ChangeStatus.Open when result.IsPort => $"port to {branch.Name} · open: not merged yet",
            ChangeStatus.Open when branch.Counts => $"open into {branch.Name}: not merged yet",
            ChangeStatus.Open when branch.Kind == ChangeBranchKind.Other => $"open into {branch.Name}: not counted",
            ChangeStatus.Open => "open: not merged yet",
            ChangeStatus.Abandoned => "abandoned: never merged, so it counts nowhere",
            ChangeStatus.NoMergeCommit => "completed, but Azure DevOps sent no merge commit: not checked",
            ChangeStatus.OtherProject => "in another project: not read",
            ChangeStatus.OtherRepository => "not in the versioned repository: what is deployed is not built from it",
            ChangeStatus.ReadFailed => $"could not be read: {change.Error}",
            ChangeStatus.NotRead => "not read",
        };
    }

    /// <summary>
    /// The version part: <c>first in v2.7.1</c>; not tagged yet, <c>not tagged yet · v2.9.0, expected at the code freeze
    /// Mon 28 Dec</c> (a port: <c>goes out with v2.9.0</c>); else empty.
    /// </summary>
    public static string VersionText(WorkItemChangeResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.FirstVersion is { } version ? $"first in {version}"
            : result.Expected is not { } expected ? string.Empty
            : result.IsPort ? $"goes out with {expected.Version}"
            : $"not tagged yet · {expected.Text}";
    }

    private static string CellText(WorkItemChangeResult result, ChangeCell cell, EnvironmentRun run)
    {
        var text = cell.State switch
        {
            EnvironmentCellState.In => $"On {run.Environment}: {run.Label} contains it.",
            EnvironmentCellState.NotIn => $"Not on {run.Environment}: {run.Label} does not contain it.",
            EnvironmentCellState.NothingDeployed => NotKnown(run),
            EnvironmentCellState.Coming when run.Current is null && cell.Incoming is { } coming =>
                $"{NotKnown(run)} {WorkItemEnvironmentsRule.DeploymentText(coming)}, {DeploymentPresenter.InFlightText(coming)}, contains it.",
            EnvironmentCellState.Coming when cell.Incoming is { } incoming =>
                $"Not on {run.Environment} yet: {run.Label} does not contain it, but {WorkItemEnvironmentsRule.DeploymentText(incoming)}, {DeploymentPresenter.InFlightAside(incoming)}, does.",
            EnvironmentCellState.Coming or EnvironmentCellState.Unknown => $"Not known for {run.Environment} ({run.Label}): the check could not be made.",
        };
        return result.IsPort && cell.State != EnvironmentCellState.In
            ? $"{text} A port to {result.Branch.Name}: it goes out with {(result.FirstVersion ?? result.Expected?.Version ?? "the next minor version")}; the fix it ports counts on its own."
            : text;
    }

    private static string NotKnown(EnvironmentRun run) => run.NotKnownSince is { } since
        ? $"Not known for {run.Environment} {since}."
        : $"Not known for {run.Environment}: the runs read do not say what runs there.";
}

/// <summary>
/// The work item pane's Environments section: which environment has the selected item, worked out live
/// for that item only. Exists only with deploy targets and a versioned repository in the profile
/// (<see cref="WorkItemEnvironmentsRule.Applies"/>), an item with pull request or commit links, and while Azure DevOps
/// refuses neither the runs nor the repositories it is worked out from. Holds the leases on
/// the deploy targets (<see cref="DeploymentLists"/>) and the version tags (<see cref="ReleaseLists"/>) only while such an
/// item is selected and its page shown (<see cref="IsPageVisible"/>); a side pane tab releases them once its answer is in
/// (<see cref="ReleasesLeasesWhenDone"/>), so nothing polls for a tab in the background.
/// </summary>
public sealed partial class WorkItemEnvironmentsPane : ObservableObject, IDisposable
{
    private readonly Func<ActiveConnection> _connection;
    private readonly Func<WorkItemPaneServices?> _services;
    private readonly Func<WorkItemRowViewModel?> _selected;
    private readonly Action _linksChanged;
    private readonly Func<WorkItemChange, Task> _openInBrowser;
    private ConnectionShared<DeploymentLists>.Lease? _deployments;
    private ConnectionShared<ReleaseLists>.Lease? _releases;
    private bool _repositoryKnown = true;

    public WorkItemEnvironmentsPane(
        Func<ActiveConnection> connection,
        Func<WorkItemPaneServices?> services,
        Func<WorkItemRowViewModel?> selected,
        Action linksChanged,
        Func<WorkItemChange, Task> openInBrowser)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _selected = selected ?? throw new ArgumentNullException(nameof(selected));
        _linksChanged = linksChanged ?? throw new ArgumentNullException(nameof(linksChanged));
        _openInBrowser = openInBrowser ?? throw new ArgumentNullException(nameof(openInBrowser));
        Load.PropertyChanged += OnLoadChanged;
    }

    /// <summary>The read and the checks for the selected item.</summary>
    public SelectionLoad Load { get; } = new();

    /// <summary>Whether the section shows: the profile allows it and the selected item has git links.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<EnvironmentColumn> Columns { get; private set; } = [];

    /// <summary>The same in short: one chip per environment that a change says something about.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChips))]
    public partial IReadOnlyList<EnvironmentChip> Chips { get; private set; } = [];

    /// <summary>A change says something about an environment; without one the overall line says why.</summary>
    public bool HasChips => Chips.Count > 0;

    /// <summary>The table of changes has something to show.</summary>
    public bool HasAnswer => Answer is not null;

    [ObservableProperty]
    public partial IReadOnlyList<EnvironmentChangeRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string Overall { get; private set; } = string.Empty;

    /// <summary>
    /// Which pull requests the table looks at, when not all of them: "Looks at 3 of 5 pull requests: the merged and open
    /// ones in orders-api. All five are under Pull requests." (<see cref="WorkItemEnvironmentsRule.LooksAt"/>).
    /// </summary>
    [ObservableProperty]
    public partial string LooksAt { get; private set; } = string.Empty;

    /// <summary>The quiet "also linked, not counted" line: commit links.</summary>
    [ObservableProperty]
    public partial string AlsoLinked { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    /// <summary>Where the work item's fields say otherwise, muted under the overall line.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<EnvironmentDisagreement> Disagreements { get; private set; } = [];

    /// <summary>The last answer, for tests.</summary>
    public WorkItemEnvironments? Answer { get; private set; }

    public bool IsLoadingFirst => Load.IsLoading && Answer is null;

    /// <summary>Whether the page that shows the pane is shown: hidden, the leases go.</summary>
    public bool IsPageVisible
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            if (value)
            {
                Start();
            }
            else
            {
                Load.Stop();
                ReleaseLeases();
            }
        }
    }

    /// <summary>Release the leases once an answer is in (a side pane tab: no page lifecycle tells it when it is hidden).</summary>
    public bool ReleasesLeasesWhenDone { get; set; }

    /// <summary>Whether it holds the leases now (for tests).</summary>
    public bool HoldsLeases => _deployments is not null;

    /// <summary>The selection changed or its details came in: show what is known and start what is missing.</summary>
    public void Start()
    {
        Load.Stop();
        var row = _selected();
        var connection = _connection();
        var services = _services();
        var links = row?.PaneData?.Details?.GitLinks;
        var applies = services?.Sync is not null && row?.Snapshot is not null
            && WorkItemEnvironmentsRule.Applies(connection.Profile) && links is { Any: true }
            && WorkItemRules.OtherProjectOf(row.Snapshot, connection.Project) is null;
        var leftOut = services?.Settings is { } settings && IsLeftOut(settings.Current, connection.Key);
        if (!applies || leftOut)
        {
            Clear(isShown: false);
            if (leftOut || row?.PaneData?.Details is not null || row is null)
            {
                // The selected item has no git links (or nothing is selected): nothing to hold the lists for.
                ReleaseLeases();
            }

            return;
        }

        IsShown = true;
        if (!IsPageVisible)
        {
            return;
        }

        var data = row!.PaneData!;
        var item = row.Snapshot!;
        var gitLinks = links!;
        AcquireLeases(connection, services!.Sync!);
        var deployments = _deployments!.Value;
        var releases = _releases!.Value;
        var fields = WorkItemEnvironmentFields.Of(connection.Profile);
        Load.Start(async ct =>
        {
            await deployments.WhenLoadedAsync();
            await releases.WhenLoadedAsync();
            // The pull requests are the Pull requests section's read (this section reads none); classified against the
            // versioned repository as now known, so a read made before it was known is put right without a request.
            var pullRequests = await data.WhenPullRequestsReadAsync(ct);
            // The section reads the first 20; the versioned repository's past them are read here, uncapped (as before
            // the section), and kept with its reads (a failure is not kept: the next selection asks again).
            var versioned = releases.Value?.RepositoryId;
            var read = await LoadWorkItemPullRequests.ReadRemainingAsync(connection, pullRequests, versioned, ct);
            if (!ReferenceEquals(read, pullRequests))
            {
                data.MergePullRequests(pullRequests, read);
            }

            _repositoryKnown = versioned is not null;
            var changes = LoadWorkItemEnvironments.Changes(gitLinks.Artifacts, read, connection.ProjectId, versioned);
            var runs = WorkItemEnvironmentsRule.Runs(connection.Profile, deployments.Targets, deployments.Value);
            return await LoadWorkItemEnvironments.CheckAsync(
                item,
                changes,
                gitLinks.Unreadable,
                runs,
                new ReleaseOutlook(connection.Profile.Versioning, releases.Value?.Tags ?? [], releases.SprintVersions, services.Time.LocalTimeZone),
                fields,
                async (pair, token) =>
                {
                    if (!data.Ancestry.TryGetValue(pair, out var answer))
                    {
                        answer = await releases.Ancestry.ContainsAsync(pair.Holder, pair.Commit, token);
                        data.Ancestry[pair] = answer;
                    }

                    return answer;
                },
                pair => data.Ancestry.ContainsKey(pair) || releases.Ancestry.IsKnown(pair.Holder, pair.Commit),
                ct);
        }, answer =>
        {
            Show(answer, connection);
            if (ReleasesLeasesWhenDone)
            {
                ReleaseLeases();
            }
        }, "Could not work out the environments");
    }

    /// <summary>Completes once the answer for the selection is in (or failed).</summary>
    public Task WhenIdleAsync() => Load.Loaded;

    public void Dispose()
    {
        Load.PropertyChanged -= OnLoadChanged;
        Load.Dispose();
        ReleaseLeases();
    }

    private void Show(WorkItemEnvironments answer, ActiveConnection connection)
    {
        Answer = answer;
        Columns = [.. answer.Runs.Select((run, index) => new EnvironmentColumn(
            run.Environment,
            EnvironmentTone.Of(connection.Profile, run.Environment),
            EnvironmentTone.ColourOf(connection.Profile, run.Environment),
            SummaryText(answer.Summaries[index]),
            ColumnToolTip(run, answer.Summaries[index])))];
        Chips = [.. answer.Runs.Select((run, index) => EnvironmentChip.Of(run, answer.Summaries[index], Columns[index])).OfType<EnvironmentChip>()];
        var main = connection.Profile.Versioning?.MainBranchName ?? Shared.Profiles.VersioningSettings.DefaultMainBranch;
        Rows = [.. answer.Changes.Where(r => WorkItemEnvironmentsRule.IsInTable(r.Change)).Select(result => new EnvironmentChangeRow(
            result,
            answer.Runs,
            connection,
            () => _openInBrowser(result.Change),
            main))];
        Overall = answer.Overall;
        LooksAt = WorkItemEnvironmentsRule.LooksAt(answer.Changes.Select(r => r.Change).ToList(), _selected()?.PaneData?.Details?.GitLinks, connection.Profile.Versioning?.Repository, _repositoryKnown);
        AlsoLinked = answer.AlsoLinked;
        Notes = answer.Notes;
        Disagreements = answer.Disagreements;
        OnPropertyChanged(nameof(HasAnswer));
        OnPropertyChanged(nameof(IsLoadingFirst));
        _linksChanged();
    }

    private void Clear(bool isShown)
    {
        IsShown = isShown;
        Answer = null;
        Columns = [];
        Chips = [];
        if (Rows.Count > 0)
        {
            Rows = [];
            _linksChanged();
        }

        Overall = string.Empty;
        LooksAt = string.Empty;
        AlsoLinked = string.Empty;
        Notes = [];
        Disagreements = [];
        OnPropertyChanged(nameof(HasAnswer));
        OnPropertyChanged(nameof(IsLoadingFirst));
    }

    /// <summary>Clears what the previous selection showed (a new selection).</summary>
    public void Reset() => Clear(isShown: false);

    private static string ColumnToolTip(EnvironmentRun run, EnvironmentSummary? summary)
    {
        var text = $"{run.Environment} runs {run.Label}.";
        foreach (var incoming in run.InFlight)
        {
            text += $" {WorkItemEnvironmentsRule.DeploymentText(incoming.Deployment)} {(incoming.Deployment.MayGoTo is null ? "is " : string.Empty)}{DeploymentPresenter.InFlightText(incoming.Deployment)}.";
        }

        return summary switch
        {
            { State: EnvironmentPresence.On } on when WorkItemEnvironmentsRule.SinceText(on) is { Length: > 0 } since => $"{text} The item is on it {since}.",
            { State: EnvironmentPresence.Pending, Open: { } open } => $"{text} What is merged into {summary.Branch} is there; {string.Join(", ", open)} is still open.",
            { State: EnvironmentPresence.Unknown, Unchecked: { Count: > 0 } reasons } => $"{text} Not known: {string.Join("; ", reasons)}.",
            { State: EnvironmentPresence.On or EnvironmentPresence.Pending or EnvironmentPresence.Partly or EnvironmentPresence.Off or EnvironmentPresence.Unknown } or null => text,
        };
    }

    private static string SummaryText(EnvironmentSummary? summary) => summary?.State switch
    {
        EnvironmentPresence.On => "on",
        EnvironmentPresence.Pending => "pending",
        EnvironmentPresence.Partly => $"partly {summary.In.ToString(CultureInfo.InvariantCulture)}/{summary.Of.ToString(CultureInfo.InvariantCulture)}",
        EnvironmentPresence.Off => "off",
        EnvironmentPresence.Unknown => "not known",
        null => string.Empty,
    };

    private static bool IsLeftOut(Shared.Settings.AppSettings settings, ProjectKey project) =>
        DeploymentsFeature.IsLeftOut(settings, project)
        || AccessSettings.Of(settings, project).LeavesOut(AccessSettings.PageKey(ReleasesFeature.PageKey), AccessArea.Releases);

    private void AcquireLeases(ActiveConnection connection, SyncEngine sync)
    {
        if (_deployments is not null && ReferenceEquals(_deployments.Value.Connection, connection))
        {
            return;
        }

        ReleaseLeases();
        _deployments = DeploymentLists.Acquire(connection, sync);
        _deployments.IsPageVisible = true;
        _deployments.Value.TargetsChanged += OnListsChanged;
        _releases = ReleaseLists.Acquire(connection, sync);
        _releases.IsPageVisible = true;
        _releases.Value.Changed += OnListsChanged;
    }

    private void ReleaseLeases()
    {
        if (_deployments is { } deployments)
        {
            deployments.Value.TargetsChanged -= OnListsChanged;
            deployments.Dispose();
            _deployments = null;
        }

        if (_releases is { } releases)
        {
            releases.Value.Changed -= OnListsChanged;
            releases.Dispose();
            _releases = null;
        }
    }

    // A refresh of the deploy targets or the tags: check again (the pull requests are kept, the pairs asked before cost nothing).
    private void OnListsChanged(object? sender, EventArgs e)
    {
        if (IsShown && IsPageVisible && Answer is not null && !Load.IsLoading)
        {
            Start();
        }
    }

    private void OnLoadChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(IsLoadingFirst));
}
