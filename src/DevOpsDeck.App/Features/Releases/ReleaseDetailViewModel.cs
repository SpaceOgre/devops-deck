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
}

/// <summary>
/// The selected version's pane: when and from what it was tagged, its sprint, where it is deployed (each environment's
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
    }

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

    /// <summary><c>Tagged Mon 14 Dec 08:05 UTC · annotated · commit 10a94bb0</c>, or what the next version is.</summary>
    [ObservableProperty]
    public partial string TaggedLine { get; private set; } = string.Empty;

    /// <summary>One line per environment: its latest deployment of the version, or that none reached it.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<EnvironmentLine> EnvironmentLines { get; private set; } = [];

    /// <summary>Whether the page shows environments (the profile has deploy targets).</summary>
    public bool HasEnvironments => _host.Environments.Count > 0;

    /// <summary><c>14 work items · 31 commits (5 linked to no work item)</c>, once loaded.</summary>
    [ObservableProperty]
    public partial string? ContentsSummary { get; private set; }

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
            Context = TaggedLine = string.Empty;
            EnvironmentLines = [];
            RunLinks.Reset([]);
            return;
        }

        var versioning = _host.Connection.Profile.Versioning!;
        Context = row.IsNext
            ? row.Next!.Range is null ? $"{row.SprintName} · next" : $"{row.SprintName} · next on {row.Next.Branch}"
            : row.OlderLine is { } older
                ? $"{row.SprintName} · hotfix on {ReleaseGroups.LineName(versioning, older)}"
                : $"{row.SprintName} · {ReleaseGroups.LineName(versioning, row.Version.Line)}";
        TaggedLine = row.Tag is { } tag
            ? TaggedText(tag) + RunNewsText(row)
            : NextLine(row.Next!);
        ShowEnvironments(row);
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
        if (!reload && key == _loadedKey && !(range is { IsFixed: false }))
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
            var when = latest is null ? string.Empty : $" {TimeOf(latest.Deployment.Time)}";
            lines.Add(new EnvironmentLine(
                environment,
                EnvironmentTone.Of(_host.Connection.Profile, environment),
                cell?.Status ?? StatusKind.Neutral,
                state is not (ReleaseCellState.NotRun or ReleaseCellState.NotInRunsRead),
                ReleaseCellViewModel.TextOf(state) + when,
                EnvironmentTone.ColourOf(_host.Connection.Profile, environment)));
            if (latest is not null)
            {
                runs.Add(RunLink(environment, latest));
            }
        }

        EnvironmentLines = lines;
        RunLinks.Reset(runs);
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
            ContentsSummary = null;
            ContentsNote = note;
            ReleasedEarlierText = null;
            EarlierPatchesText = null;
            Links.Reset([]);
            return;
        }

        var commits = contents.CommitCount.ToString(CultureInfo.InvariantCulture) + (contents.MayHaveMoreCommits ? "+" : string.Empty);
        var items = contents.WorkItemCount;
        ContentsSummary = $"{items.ToString(CultureInfo.InvariantCulture)} work {(items == 1 ? "item" : "items")} · {commits} commits"
            + (contents.UnlinkedCommits > 0 ? $" ({contents.UnlinkedCommits.ToString(CultureInfo.InvariantCulture)} linked to no work item)" : string.Empty);
        ContentsNote = contents.Note ?? (contents.MayHaveMoreCommits
            ? $"The range holds more than {LoadVersionContents.MaxCommits.ToString(CultureInfo.InvariantCulture)} commits: these are the work items of the first {LoadVersionContents.MaxCommits.ToString(CultureInfo.InvariantCulture)}, and it may have more."
            : items == 0 && contents.CommitCount > 0 ? "None of its commits is linked to a work item." : null);
        ReleasedEarlierText = contents.ReleasedEarlier.Count == 0
            ? null
            : string.Join("; ", contents.ReleasedEarlier.Select(e =>
                $"Released earlier in {e.Tag.Name}: {string.Join(", ", e.WorkItemIds.Select(i => i.ToString(CultureInfo.InvariantCulture)))}"));
        EarlierPatchesText = EarlierText(contents);
        var links = new List<object>();
        foreach (var group in contents.Groups)
        {
            links.Add(WorkItemLink(group.Head, group.IsLinked
                ? group.Children.Count > 0 ? $"and {group.Children.Count.ToString(CultureInfo.InvariantCulture)} under it" : string.Empty
                : "story of the items under it"));
            foreach (var child in group.Children)
            {
                links.Add(WorkItemLink(child, $"under {group.Head.Snapshot.Name}"));
            }
        }

        Links.Reset(links, keep: true, (a, b) => a is ItemLink x && b is ItemLink y && x.Ref == y.Ref);
    }

    private ItemLink WorkItemLink(LinkedWorkItem item, string note) => new(
        item.Ref,
        item.IconKey,
        item.TypeColour,
        item.Snapshot.Name,
        item.Title,
        string.IsNullOrEmpty(note) ? item.State : $"{item.State} · {note}",
        () => _actions.RunAsync(OpenWorkItemInBrowser.Create(_host.Connection, item.Snapshot, _launcher)));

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

    // What the runs read say when none of them deployed the tag.
    private string RunNewsText(ReleaseRowViewModel row) => row.RunNews switch
    {
        RunNews.Never => " · no deploy run went out from it (the runs read reach back to its tag)",
        RunNews.NotYet => " · no deploy run yet",
        RunNews.OutsideRunsRead => " · no deploy run among the runs read" + (_host.RunsReadSince is { } since
            ? $", which reach back to {ReleaseGroups.DayWithWeek(DateOnly.FromDateTime(since.UtcDateTime))} only"
            : ", and none on some environment"),
        _ => string.Empty,
    };

    // A next version's line: what its branch has since the last tag, or when it is expected.
    private static string NextLine(NextVersion next)
    {
        var expected = next.ExpectedOn is { } day ? $"expected {ReleaseGroups.DayWithWeek(day)}, at its sprint's freeze" : null;
        if (next.Range is { } range)
        {
            return $"Not tagged yet: what {next.Branch} has since {range.From.Name}." + (expected is null ? string.Empty : $" It is {expected}.");
        }

        return $"Not tagged yet{(expected is null ? string.Empty : $", {expected}")}. Its commits are counted from {next.After ?? "the version before it"} once that is tagged.";
    }

    private static string TaggedText(VersionTag tag)
    {
        var when = tag.Date is { } date ? $"Tagged {TimeOf(date)}" : "Tagged (date not read)";
        var kind = tag.IsAnnotated ? "annotated" : "lightweight";
        return $"{when} · {kind} · commit {tag.CommitId[..Math.Min(8, tag.CommitId.Length)]}";
    }

    // UTC, as the tag dates and sprint days are read.
    private static string TimeOf(DateTimeOffset time) =>
        time.ToUniversalTime().ToString("ddd d MMM HH:mm 'UTC'", CultureInfo.InvariantCulture);
}

/// <summary>One environment's line in the version pane.</summary>
/// <param name="Environment">The environment's name.</param>
/// <param name="Tone">Its badge tone (the <c>Environment.*</c> tokens).</param>
/// <param name="Status">The version's state there as a status colour.</param>
/// <param name="Ran">Whether anything deployed it there.</param>
/// <param name="Text">The state in words, with when.</param>
/// <param name="Colour">The profile's colour for an environment without a token (shown as a dot beside the neutral badge), else null.</param>
public sealed record EnvironmentLine(string Environment, BadgeTone Tone, StatusKind Status, bool Ran, string Text, HexColour? Colour = null)
{
    public bool HasColour => Colour is not null;
}
