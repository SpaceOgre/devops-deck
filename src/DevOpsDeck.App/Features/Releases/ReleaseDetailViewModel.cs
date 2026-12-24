using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>What the version pane needs from the page: the connection, the release data, the deployments and the opener.</summary>
public interface IReleaseDetailHost
{
    ActiveConnection Connection { get; }

    /// <summary>Opens the pane's links beside (the window's navigator); null: in the browser.</summary>
    IItemOpener? Opener { get; }

    /// <summary>The release data while the page is shown, else null.</summary>
    ReleaseLists? Lists { get; }

    /// <summary>Every deployment of a version to an environment the cells show (empty without deploy targets).</summary>
    IReadOnlyList<VersionDeployment> Deployments { get; }

    /// <summary>The environments the cells show, in promotion order.</summary>
    IReadOnlyList<string> Environments { get; }

    /// <summary>Since when the runs read cover every environment the cells show, or null when some has none read.</summary>
    DateTimeOffset? RunsReadSince { get; }

    /// <summary>Whether the last read of the versions, or of the deployments, failed: what is shown is older.</summary>
    bool IsReadFailed { get; }
}

/// <summary>
/// The selected version's pane: its top (<see cref="ReleasePaneTop"/>), where it is deployed (each environment's
/// latest deployment of it, its run opening beside on a click) and its contents, read on demand for the selection only
/// (<see cref="LoadVersionContents"/> through one <see cref="SelectionLoad"/>): the commits counted, their work items as
/// links on the pane's link cursor (j/k, Enter beside, Shift+Enter in the browser), what an earlier patch released, and
/// the cap's line. Actions: Open in browser, Copy id, Copy link. No Avalonia types.
/// </summary>
public sealed partial class ReleaseDetailViewModel : ObservableObject, IPaneRefresh, IDisposable
{
    private readonly IReleaseDetailHost _host;
    private readonly ActionPipeline _actions;
    private readonly IUrlLauncher _launcher;
    private readonly BoundActions<ReleaseRowViewModel> _bound;
    private string? _loadedKey;

    public ReleaseDetailViewModel(
        IReleaseDetailHost host,
        ActionPipeline actions,
        IUrlLauncher launcher,
        ITextClipboard clipboard,
        Func<IReadOnlyList<ReleaseRowViewModel>> rows)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        ArgumentNullException.ThrowIfNull(clipboard);
        Selection = new RowSelection<ReleaseRowViewModel>(rows ?? throw new ArgumentNullException(nameof(rows)), row => row.Key);
        Selection.SelectionChanged += (_, _) =>
        {
            ShowRow();
            LoadContents(reload: true);
        };
        Selection.SelectedRowChanged += (_, _) => ShowRow();
        _bound = new BoundActions<ReleaseRowViewModel>(actions, () => Selected);
        OpenAction = _bound.Add(ReleaseActions.Open, null, row => OpenVersion.Open(_host.Connection, row, _launcher));
        CopyIdAction = _bound.Add(ReleaseActions.CopyId, OpenVersion.CheckCopyId, row => OpenVersion.CopyId(row, clipboard));
        CopyLinkAction = _bound.Add(ReleaseActions.CopyLink, null, row => OpenVersion.CopyLink(_host.Connection, row, clipboard));
        Links = ItemLink.Cursor(() => _host.Opener);
        RunLinks = ItemLink.Cursor(() => _host.Opener);
        Top = new ReleasePaneTop(this, host);
    }

    /// <summary>What the pane shows above its contents: when it was tagged, what needs attention first, More.</summary>
    public ReleasePaneTop Top { get; }

    public RowSelection<ReleaseRowViewModel> Selection { get; }

    public ReleaseRowViewModel? Selected => Selection.Selected;

    public bool HasSelection => Selection.HasSelection;

    /// <summary>The contents' work items, walked by j/k in the focused pane.</summary>
    public LinkCursor Links { get; }

    /// <summary>The environments' runs (a click opens one beside): not on the link cursor, which walks the work items.</summary>
    public LinkCursor RunLinks { get; }

    /// <summary>The contents read on demand.</summary>
    public SelectionLoad ContentsLoad { get; } = new();

    public BoundAction OpenAction { get; }

    public BoundAction CopyIdAction { get; }

    public BoundAction CopyLinkAction { get; }

    /// <summary><c>Sprint 23 · v2.8</c>, or <c>Sprint 23 · next on release/2.8</c>.</summary>
    [ObservableProperty]
    public partial string Context { get; private set; } = string.Empty;

    /// <summary>One line per environment: its latest deployment of the version, or that none reached it.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<EnvironmentLine> EnvironmentLines { get; private set; } = [];

    /// <summary>Whether the page shows environments (the profile has deploy targets).</summary>
    public bool HasEnvironments => _host.Environments.Count > 0;

    /// <summary><c>14 work items · 31 commits</c>, once loaded.</summary>
    [ObservableProperty]
    public partial string? ContentsSummary { get; private set; }

    /// <summary><c>5 commits are linked to no work item.</c>, or null.</summary>
    [ObservableProperty]
    public partial string? UnlinkedText { get; private set; }

    /// <summary>The cap's line, the note, the first version's line, or null.</summary>
    [ObservableProperty]
    public partial string? ContentsNote { get; private set; }

    /// <summary>What earlier patches released and is left out: <c>Released earlier in v2.7.1: 4103</c>.</summary>
    [ObservableProperty]
    public partial string? ReleasedEarlierText { get; private set; }

    /// <summary>
    /// An <c>x.y.0</c>'s older-line patches: <c>Also carries the port of 1 fix that an older line released first. Checked
    /// against 5 patches of older lines tagged in its window.</c>, with <c>And 3 more not checked: …</c> past the cap; else null.
    /// </summary>
    [ObservableProperty]
    public partial string? EarlierPatchesText { get; private set; }

    /// <summary>The loaded contents, for tests.</summary>
    [ObservableProperty]
    public partial VersionContents? Contents { get; private set; }

    public bool StartAction(string name) => _bound.Start(name);

    internal bool CanStart(string name) => _bound.CanRun(name);

    public void Dispose() => ContentsLoad.Dispose();

    /// <summary>After the deployments changed: the environments again.</summary>
    public void RefreshEnvironments() => ShowRow();

    /// <summary>After the release data changed: the environments again, and the contents when the version's range changed or ends at a branch.</summary>
    public void RefreshContents()
    {
        ShowRow();
        LoadContents(reload: false);
    }

    private void ShowRow()
    {
        _bound.Refresh();
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasEnvironments));
        if (Selected is not { } row)
        {
            Context = string.Empty;
            EnvironmentLines = [];
            RunLinks.Reset([]);
            Top.Refresh();
            return;
        }

        var versioning = _host.Connection.Profile.Versioning!;
        Context = row.IsNext
            ? row.Next!.Range is null ? $"{row.SprintName} · next" : $"{row.SprintName} · next on {row.Next.Branch}"
            : row.OlderLine is { } older
                ? $"{row.SprintName} · hotfix on {ReleaseGroups.LineName(versioning, older)}"
                : $"{row.SprintName} · {ReleaseGroups.LineName(versioning, row.Version.Line)}";
        ShowEnvironments(row);
        Top.Refresh();
    }

    /// <summary>
    /// F5 (<see cref="IPaneRefresh"/>): reads the selected version's contents again, keeping those shown until the answer
    /// replaces them: its range's commits and their work items (whose states may have moved), also for a range kept in
    /// memory; the earlier patches' commits, between tags, stay kept. A failed read is tried again. Not when
    /// nothing was read for it (a first version, a next one with nothing to count), nor when a read started since F5.
    /// </summary>
    public bool RefreshInPane(long since)
    {
        if (Selected is null || _loadedKey is null || ContentsLoad.StartedSince(since))
        {
            return false;
        }

        LoadContents(reload: true, keepShown: true);
        return true;
    }

    private void LoadContents(bool reload, bool keepShown = false)
    {
        if (Selected is not { } row)
        {
            _loadedKey = null;
            ContentsLoad.Stop();
            ShowContents(null, null);
            return;
        }

        var range = row.Next is { } next ? next.Range : _host.Lists?.Value is { } data ? VersionRanges.Of(row.Version, data.Tags) : null;
        var key = range?.Key ?? row.Key;
        var isOutdated = Contents is { } shown && _host.Lists?.Contents.IsOutdated(shown) == true;
        if (!reload && key == _loadedKey && !isOutdated && !(range is { IsFixed: false }))
        {
            return;
        }

        _loadedKey = key;
        if (range is null || _host.Lists is not { Value: { } current } lists)
        {
            ContentsLoad.Stop();
            ShowContents(null, range is null && _host.Lists?.Value is not null
                ? row.IsNext
                    ? $"Nothing to read yet: {row.Name} has no commits to count until {row.Next!.After ?? "the version before it"} is tagged."
                    : $"{row.Name} is the first version: there is no earlier one to compare it with."
                : null);
            return;
        }

        if (reload && !keepShown)
        {
            ShowContents(null, null);
        }

        ContentsLoad.Start(
            ct => lists.Contents.RunAsync(current, range, ct, again: keepShown),
            contents =>
            {
                ShowContents(contents, null);
                row.RecordFetch(contents.FetchedAt);
            },
            "Could not load the version's contents");
    }

    private void ShowEnvironments(ReleaseRowViewModel row)
    {
        var lines = new List<EnvironmentLine>();
        var runs = new List<object>();
        foreach (var environment in row.IsNext ? [] : _host.Environments)
        {
            var cell = row.Cells.FirstOrDefault(c => string.Equals(c.Environment, environment, StringComparison.OrdinalIgnoreCase));
            var latest = ReleaseAttempts.Latest(_host.Deployments, row.Version, environment);
            var state = cell?.State ?? ReleaseCellState.NotRun;
            lines.Add(new EnvironmentLine(
                environment,
                state,
                cell?.Status ?? StatusKind.Neutral,
                latest is null ? null : TimeOf(latest.Deployment.Time)));
            if (latest is not null)
            {
                runs.Add(RunLink(environment, latest));
            }
        }

        RunLinks.Reset(runs);
        var links = RunLinks.Items.GetEnumerator();
        EnvironmentLines = [.. lines.Select(l => l.When is not null && links.MoveNext() ? l with { Run = links.Current } : l)];
    }

    private ItemLink RunLink(string environment, VersionDeployment deployment)
    {
        var run = deployment.Deployment;
        var id = run.RunId.ToString(CultureInfo.InvariantCulture);
        var url = OpenDeployTarget.Url(_host.Connection, run);
        return new ItemLink(
            new ItemRef(PipelinesFeature.RunItemKind, id),
            KindIcons.PipelineRun,
            null,
            $"#{id}",
            $"{run.PipelineName} {run.RunName}",
            $"{environment} · {ReleaseCellViewModel.TextOf(deployment.State switch
            {
                DeployAttemptState.Succeeded => ReleaseCellState.Succeeded,
                DeployAttemptState.Failed => ReleaseCellState.Failed,
                DeployAttemptState.Canceled => ReleaseCellState.Canceled,
                DeployAttemptState.Running => ReleaseCellState.Running,
                DeployAttemptState.Queued => ReleaseCellState.Queued,
                DeployAttemptState.MayCome => ReleaseCellState.MayCome,
                _ => ReleaseCellState.Waiting,
            })}",
            () => _actions.RunAsync(ActionRequest.OpenInBrowser($"run {id}", "the run's results", url, _launcher.OpenAsync)));
    }

    private void ShowContents(VersionContents? contents, string? note)
    {
        Contents = contents;
        if (contents is null)
        {
            ContentsSummary = UnlinkedText = null;
            ContentsNote = note;
            ReleasedEarlierText = null;
            EarlierPatchesText = null;
            Links.Reset([]);
            return;
        }

        var items = contents.WorkItemCount;
        var commits = contents.MayHaveMoreCommits ? $"{Number(contents.CommitCount)}+ commits" : WordText.Count(contents.CommitCount, "commit");

        // Without the repository's id no work item was read: 0 of them would say more than is known.
        ContentsSummary = items == 0 && contents.Note is not null ? commits : $"{WordText.Count(items, "work item")} · {commits}";
        UnlinkedText = contents.UnlinkedCommits == 0 || (items == 0 && contents.UnlinkedCommits == contents.CommitCount) ? null
            : $"{WordText.Count(contents.UnlinkedCommits, "commit")} {(contents.UnlinkedCommits == 1 ? "is" : "are")} linked to no work item.";
        var more = contents.MayHaveMoreCommits
            ? $"The range holds more than {Number(LoadVersionContents.MaxCommits)} commits: these are the work items of the first {Number(LoadVersionContents.MaxCommits)}, and it may have more."
            : null;
        ContentsNote = contents.Note is null && more is null
            ? items == 0 && contents.CommitCount > 0 && contents.ReleasedEarlier.Count == 0 ? "None of its commits is linked to a work item." : null
            : string.Join(' ', new[] { contents.Note, more }.OfType<string>());
        ReleasedEarlierText = contents.ReleasedEarlier.Count == 0
            ? null
            : string.Join("; ", contents.ReleasedEarlier.Select(e =>
                $"Released earlier in {e.Tag.Name}: {string.Join(", ", e.WorkItemIds.Select(i => i.ToString(CultureInfo.InvariantCulture)))}"));
        EarlierPatchesText = EarlierText(contents);
        var links = new List<object>();
        foreach (var group in contents.Groups)
        {
            links.Add(WorkItemLink(group.Head, group.IsLinked ? group.Head.State : $"{group.Head.State} · heads those under it", null));
            links.AddRange(group.Children.Select(child => WorkItemLink(child, child.State, group.Head.Snapshot.Name)));
        }

        Links.Reset(links, keep: true, (a, b) => a is ItemLink x && b is ItemLink y && x.Ref == y.Ref);
    }

    private ItemLink WorkItemLink(LinkedWorkItem item, string note, string? under) => new(
        item.Ref,
        item.IconKey,
        item.TypeColour,
        item.Snapshot.Name,
        item.Title,
        note,
        () => _actions.RunAsync(OpenWorkItemInBrowser.Create(_host.Connection, item.Snapshot, _launcher)),
        under);

    /// <summary>
    /// What a version's older-line patches did to its list: the ports it carries (fixes an older line's patch released
    /// first, ported to main), how many patches were checked, and every one that could be in its window and was not (past
    /// the cap, with no range, with no date read); or that the window itself is not known. Null when it is no
    /// <c>x.y.0</c> or none was in its window.
    /// </summary>
    public static string? EarlierText(VersionContents contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        if (contents.Earlier is not { } check)
        {
            return null;
        }

        if (check.WindowUnknown is { } why)
        {
            return $"Older lines' patches were not checked: {why}, so the window they were tagged in is not known. A fix one of them released may be listed here as new.";
        }

        if (check.Checked == 0 && check.NotChecked == 0)
        {
            return null;
        }

        var ports = contents.PortCount;
        var text = ports > 0
            ? (ports == 1
                ? "Also carries the port of 1 fix that an older line released first. "
                : $"Also carries the ports of {Number(ports)} fixes that older lines released first. ")
            : string.Empty;
        text += $"Checked against {Number(check.Checked)} {(check.Checked == 1 ? "patch" : "patches")} of older lines tagged in its window.";
        if (check.NotChecked > 0)
        {
            var parts = new List<string>(3);
            if (check.PastCap > 0)
            {
                parts.Add($"{Number(check.PastCap)} past the {Number(LoadVersionContents.MaxEarlierPatches)} read");
            }

            if (check.NoRange > 0)
            {
                parts.Add($"{Number(check.NoRange)} with no tag before it to compare with");
            }

            if (check.Undated > 0)
            {
                parts.Add($"{Number(check.Undated)} with no date read, which may be in it");
            }

            text += $" Not checked: {string.Join(", ", parts)}. A fix one of them released may be listed here as new.";
        }

        return text;
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>UTC, as the tag dates and sprint days are read.</summary>
    internal static string TimeOf(DateTimeOffset time) =>
        time.ToUniversalTime().ToString("ddd d MMM HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
