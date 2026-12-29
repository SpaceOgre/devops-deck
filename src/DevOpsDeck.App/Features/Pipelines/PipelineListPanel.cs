using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>One folder of the Pipelines view: its title and its pipelines, by name.</summary>
/// <param name="folder">The folder (empty for the root).</param>
public sealed partial class PipelineFolderGroup(string folder) : ObservableObject
{
    public string Folder { get; } = folder;

    /// <summary>The project it is of, on a page of several; else null.</summary>
    public string? Project { get; init; }

    /// <summary>Whether a folder is above it (the groups sit <c>Inset.ListGroupGap</c> apart).</summary>
    [ObservableProperty]
    public partial bool HasGapAbove { get; set; }

    public string Title => PipelineListRules.FolderTitle(Folder);

    public ObservableCollection<PipelineRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    public partial int Count { get; set; }
}

/// <summary>
/// The Pipelines page's Pipelines view: one row per pipeline, grouped by folder (root first), each with its latest run,
/// read with one Definitions - List per refresh (<see cref="PipelineSummaryLists"/>, leased only while the view is shown).
/// The filter box filters by name or folder; the pipelines hidden on the page (the Runs view's picker) stay hidden. The
/// detail pane (<see cref="PipelineDetailViewModel"/>) shows the selected pipeline's recent runs and Run new.
/// </summary>
public sealed partial class PipelineListPanel : ObservableObject, IEntriesPanel
{
    /// <summary><c>--action select-pipeline:43</c>: selects that pipeline.</summary>
    public const string SelectAction = "select-pipeline:";

    private readonly SyncEngine _sync;
    private readonly SettingsStore _settings;
    private readonly string _projectKey;
    private readonly RowCache<int, PipelineRowViewModel> _rows = new();
    private readonly ObservableCollection<object> _entries = [];
    private ConnectionShared<PipelineSummaryLists>.Lease? _lease;
    private IReadOnlyList<PipelineRowViewModel> _visible = [];
    private PipelineRunLists? _heldMine;
    private ProjectPipelineRunLists? _heldProject;
    private DateTimeOffset _filterTypedAt = DateTimeOffset.MinValue;

    /// <param name="connection">The active connection.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="opener">Opens a recent run beside (the window's navigator); null: in the browser.</param>
    public PipelineListPanel(ActiveConnection connection, AppServices services, IItemOpener? opener = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Opener = opener;
        _sync = services.Sync;
        _settings = services.Settings;
        _projectKey = connection.Key.ToString();
        Entries = new(_entries);
        Detail = new PipelineDetailViewModel(this, services.Actions, services.Launcher, services.Clipboard, () => _visible, () => services.Connection.Now(connection));
        RefreshCommand = new RelayCommand(Refresh);
    }

    public ActiveConnection Connection { get; }

    /// <summary>The shared list while the view is shown; null hidden.</summary>
    public PipelineSummaryLists? Lists => _lease?.Value;

    /// <summary>Opens a recent run beside; null: in the browser.</summary>
    public IItemOpener? Opener { get; }

    /// <inheritdoc />
    public event EventHandler? RowsChanged;

    /// <summary>Whether it is one of several projects': its headings and notices then name its project.</summary>
    public bool NamesProject { get; init; }

    public PipelineDetailViewModel Detail { get; }

    /// <inheritdoc />
    public IRowSelection Selection => Detail.Selection;

    /// <inheritdoc />
    public bool IsBeside
    {
        get;
        set
        {
            field = value;
            _lease?.IsBeside = value;
        }
    }

    /// <inheritdoc />
    public DateTimeOffset? ReadAt => Lists?.Source.LastUpdated;

    /// <inheritdoc />
    public bool IsReading => Lists?.IsRefreshing == true;

    /// <summary>The folders shown, root first, each with its pipelines by name.</summary>
    public ObservableCollection<PipelineFolderGroup> Groups { get; } = [];

    /// <summary>Folder headings, pipeline rows and notices in scroll order.</summary>
    public ReadOnlyObservableCollection<object> Entries { get; }

    /// <summary>The rows shown, in order (the selection's rows).</summary>
    public IReadOnlyList<PipelineRowViewModel> VisibleRows => _visible;

    /// <summary>The filter box: pipelines whose name or folder holds every word (or whose id is typed).</summary>
    [ObservableProperty]
    public partial string Filter { get; set; } = string.Empty;

    /// <summary>"Updated 09:41", "Loading…" or nothing.</summary>
    public string Status => _lease?.Value.Status ?? string.Empty;

    public string? Error => _lease?.Value.Error;

    string? IEntriesPanel.Problem => Error;

    /// <summary>The latest read of the list failed.</summary>
    internal bool LastReadFailed => Lists?.Source.LastError is not null;

    public IRelayCommand RefreshCommand { get; }

    /// <summary>The time rows are aged against.</summary>
    public DateTimeOffset Now => _sync.Time.GetUtcNow();

    /// <summary>The app's clock (the filter's wait runs on it).</summary>
    internal TimeProvider Time => _sync.Time;

    /// <summary>"2 pipelines hidden on this page are left out." while some are; else null.</summary>
    [ObservableProperty]
    public partial string? HidingText { get; private set; }

    /// <summary>"No pipeline matches …" when the filter hides every row; else null.</summary>
    [ObservableProperty]
    public partial string? NoMatchText { get; private set; }

    /// <summary>"The project has no pipelines." once read and empty; else null.</summary>
    [ObservableProperty]
    public partial string? EmptyText { get; private set; }

    /// <summary>"Showing the first 5,000 pipelines." when the project has more; else null.</summary>
    [ObservableProperty]
    public partial string? CutText { get; private set; }

    /// <summary>How long the filter box must be still before an automatic selection reads its pipeline's runs.</summary>
    public static TimeSpan FilterQuiet { get; } = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// Whether a selection made now is the filter's (the first match chosen as the box is typed in), so its pipeline's runs
    /// wait until <see cref="FilterQuietAt"/>; false for a row the user picks.
    /// </summary>
    internal bool SelectingByFilter => !Detail.Selection.IsPicked && Now < FilterQuietAt;

    /// <summary>When the filter box will have been still for <see cref="FilterQuiet"/>.</summary>
    internal DateTimeOffset FilterQuietAt => _filterTypedAt + FilterQuiet;

    /// <summary>For tests: how many row view models are kept (one per pipeline listed).</summary>
    internal int KeptRows => _rows.Count;

    /// <summary>
    /// Whether the view is shown: shown, it holds a lease on the list (which starts it, polling every 60 s); hidden, it gives
    /// the lease back and stops Run new's read.
    /// </summary>
    public bool IsPageVisible
    {
        get => _lease is not null;
        set
        {
            if (value && _lease is null)
            {
                _lease = PipelineSummaryLists.Acquire(Connection, _sync);
                _lease.IsBeside = IsBeside;
                _lease.IsPageVisible = true;
                _lease.Value.ValueChanged += OnValueChanged;
                _lease.Value.PropertyChanged += OnListsChanged;

                // Shown again: the rows and the selection stay as they were until the list is there (from the cache, then
                // the next read); an absent list is never applied, so nothing empties and nothing is re-selected.
                if (_lease.Value.Value is not null)
                {
                    Apply();
                }
            }
            else if (!value && _lease is { } lease)
            {
                Detail.StopRunNew();
                lease.Value.ValueChanged -= OnValueChanged;
                lease.Value.PropertyChanged -= OnListsChanged;
                WatchHeld(null, null);
                _lease = null;
                lease.Dispose();
            }

            OnListsChanged(this, new PropertyChangedEventArgs(null));
        }
    }

    /// <summary>Refresh and F5: the list, and the selected pipeline's recent runs (also after a failed read).</summary>
    public void Refresh()
    {
        if (_lease is not { } lease)
        {
            return;
        }

        lease.Value.RefreshNow();
        Detail.ReadRecentRunsAgain();
    }

    /// <summary>After Run new: this list, the selected pipeline's recent runs, and the run lists that hold the new run.</summary>
    public void RefreshAfterRunNew()
    {
        Refresh();
        PipelineRunLists.Peek(Connection)?.RefreshNow();
        ProjectPipelineRunLists.Peek(Connection)?.RefreshNow();
    }

    /// <summary>Completes once the list has loaded and the selected pipeline's pane has read what it reads.</summary>
    public async Task WhenLoadedAsync()
    {
        if (_lease is { } lease)
        {
            await lease.Value.WhenLoadedAsync();
        }

        await Detail.WhenLoadedAsync();
    }

    /// <summary>Moves the selection by <paramref name="delta"/> rows across the folders; returns the new row.</summary>
    public object? MoveSelection(int delta) => Detail.Selection.Move(delta);

    /// <summary>
    /// <c>select-pipeline:&lt;id&gt;</c>; <c>run-pipeline:&lt;id&gt;</c> (the palette's "Run pipeline: …": selects it and
    /// starts Run new, refused as the button is for a deploy pipeline); else the pane's actions.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(SelectAction, StringComparison.OrdinalIgnoreCase))
        {
            return RowOf(name[SelectAction.Length..]) is { } row && Select(row);
        }

        if (name.StartsWith(ProjectPipelineRunPanel.RunPipelineAction, StringComparison.OrdinalIgnoreCase))
        {
            return RowOf(name[ProjectPipelineRunPanel.RunPipelineAction.Length..]) is { } row && Select(row)
                && Detail.StartAction(PipelineListActions.RunNew.Name);
        }

        return Detail.StartAction(name);
    }

    /// <summary>The pipelines the palette offers Run new for: those shown that are not the profile's deploy pipelines.</summary>
    public IEnumerable<PipelineRowViewModel> RunnableRows()
    {
        var deploy = DeployPipelines.Of(Connection.Profile.Deployments);
        return _visible.Where(r => !deploy.Contains(r.Id));
    }

    /// <summary>Whether the project has a pipeline with the id <paramref name="text"/>, also one that the filter hides.</summary>
    public bool Knows(string text) =>
        int.TryParse(text.AsSpan().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Lists?.Value?.Pipelines.Any(p => p.Id == id) == true;

    /// <summary>Whether the project's pipelines are known, once a read on its way has ended.</summary>
    public async Task<bool> ReadPipelinesAsync()
    {
        await WhenLoadedAsync();
        return Lists?.Value is not null;
    }

    private PipelineRowViewModel? RowOf(string id) =>
        int.TryParse(id.AsSpan().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? _visible.FirstOrDefault(r => r.Id == number)
            : null;

    private bool Select(PipelineRowViewModel row)
    {
        Detail.Selection.SelectRow(row);
        return true;
    }

    public void Dispose()
    {
        IsPageVisible = false;
        Detail.Dispose();
    }

    partial void OnFilterChanged(string value)
    {
        _filterTypedAt = Now;
        Apply();
    }

    // The run lists whose runs the counts use: a change there recounts (their lists that come later are watched from the
    // next apply: this view's own refresh, or when it is shown again).
    private void WatchHeld(PipelineRunLists? mine, ProjectPipelineRunLists? project)
    {
        if (!ReferenceEquals(mine, _heldMine))
        {
            if (_heldMine is { } old)
            {
                old.RowsChanged -= OnHeldChanged;
            }

            _heldMine = mine;
            if (mine is not null)
            {
                mine.RowsChanged += OnHeldChanged;
            }
        }

        if (!ReferenceEquals(project, _heldProject))
        {
            if (_heldProject is { } old)
            {
                old.ValueChanged -= OnHeldProjectChanged;
            }

            _heldProject = project;
            if (project is not null)
            {
                project.ValueChanged += OnHeldProjectChanged;
            }
        }
    }

    private void OnHeldChanged(object? sender, EventArgs e) => Apply();

    private void OnHeldProjectChanged(object? sender, ProjectPipelineRunList e) => Apply();

    private void OnValueChanged(object? sender, PipelineSummaryList list) => Apply();

    private void OnListsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Error));
        Detail.RefreshRead();
    }

    // A folder's rows, kept by id and updated in place (a new folder's too: the differ only creates it).
    private PipelineFolderGroup Fill(PipelineFolderGroup group, IReadOnlyList<PipelineSummary> pipelines, IReadOnlyList<PipelineRunSnapshot> held)
    {
        var now = Now;
        KeyedListDiffer.ApplyRows(
            group.Rows,
            pipelines,
            r => r.Id,
            p => p.Id,
            id => _rows.Get(id, i => new PipelineRowViewModel(i)),
            (row, p) =>
            {
                row.Update(p, now, PipelineListRules.ActiveCounts(p, held));
                row.RecordFetch(Lists?.Source.LastUpdated);
            });
        group.Count = group.Rows.Count;
        return group;
    }

    // The list as read, less the hidden pipelines and those the filter leaves out, by folder; rows kept by id. Nothing
    // happens until a list is there: an absent one (the view shown again, its cache not read yet) would empty the groups and
    // let the selection go.
    private void Apply()
    {
        if (_lease?.Value.Value is not { } list)
        {
            return;
        }

        var hidden = _settings.Current.PipelineRunOptions.HiddenIn(_projectKey).ToHashSet();
        var all = list.Pipelines;
        var shown = all.Where(p => !hidden.Contains(p.Id)).ToList();
        var matching = shown.Where(p => PipelineListRules.Matches(p, Filter)).ToList();
        WatchHeld(PipelineRunLists.Peek(Connection), ProjectPipelineRunLists.Peek(Connection));
        var held = PipelineListRules.HeldRuns(Connection);

        // Folders are case-insensitive in Azure DevOps: one group each, titled as first seen.
        var folders = matching
            .GroupBy(p => PipelineListRules.FolderKey(p.Folder), StringComparer.Ordinal)
            .Select(g => (Key: g.Key, Folder: g.First().Folder, Pipelines: (IReadOnlyList<PipelineSummary>)[.. g]))
            .ToList();

        // A pipeline that moved folder leaves its old group before it joins the new one, so it is never in two at once.
        var wanted = folders.ToDictionary(f => f.Key, f => f.Pipelines.Select(p => p.Id).ToHashSet(), StringComparer.Ordinal);
        foreach (var group in Groups)
        {
            var keep = wanted.GetValueOrDefault(PipelineListRules.FolderKey(group.Folder));
            for (var i = group.Rows.Count - 1; i >= 0; i--)
            {
                if (keep is null || !keep.Contains(group.Rows[i].Id))
                {
                    group.Rows.RemoveAt(i);
                }
            }
        }

        KeyedListDiffer.Apply(
            Groups,
            folders,
            g => PipelineListRules.FolderKey(g.Folder),
            f => f.Key,
            f => Fill(new PipelineFolderGroup(f.Folder) { Project = ProjectName }, f.Pipelines, held),
            (group, f) => Fill(group, f.Pipelines, held));
        _visible = [.. Groups.SelectMany(g => g.Rows)];
        for (var i = 0; i < Groups.Count; i++)
        {
            Groups[i].HasGapAbove = i > 0 || IsBeside;
        }

        // A row is kept per pipeline listed (hidden or filtered out ones too, to come back as they were); no longer
        // listed, it goes.
        _rows.Keep(all.Select(p => p.Id));

        var hiddenCount = all.Count(p => hidden.Contains(p.Id));
        HidingText = hiddenCount == 0
            ? null
            : hiddenCount == 1
                ? "1 pipeline hidden on this page is left out (the Runs view's pipeline picker shows it again)."
                : $"{hiddenCount.ToString(CultureInfo.InvariantCulture)} pipelines hidden on this page are left out (the Runs view's pipeline picker shows them again).";
        NoMatchText = shown.Count > 0 && matching.Count == 0 ? $"No pipeline matches \"{Filter.Trim()}\"." : null;
        EmptyText = all.Count == 0 ? "The project has no pipelines." : null;
        CutText = list.Truncated
            ? $"Showing the first {LoadPipelineSummaries.MaxPipelines.ToString("N0", CultureInfo.InvariantCulture)} pipelines, by name."
            : null;
        UpdateEntries();
        Detail.Selection.Keep();
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private string? ProjectName => NamesProject ? Connection.Project : null;

    private void UpdateEntries()
    {
        var entries = new List<object>(_visible.Count + Groups.Count);
        foreach (var group in Groups)
        {
            entries.Add(group);
            entries.AddRange(group.Rows);
        }

        foreach (var message in new[] { CutText, HidingText, NoMatchText, EmptyText })
        {
            if (message is not null)
            {
                entries.Add(new EntriesNotice(message, ProjectName));
            }
        }

        KeyedListDiffer.Apply(_entries, entries, entry => entry);
    }
}
