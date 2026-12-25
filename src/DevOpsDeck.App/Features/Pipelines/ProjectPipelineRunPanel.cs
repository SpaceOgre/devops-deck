using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The Pipelines page's runs and the selected one: the project's recent runs (<see cref="ProjectPipelineRunLists"/>) in
/// two groups, <see cref="Running"/> (newest queued first) and <see cref="Completed"/> (newest finished first), after the
/// <see cref="Scope"/> (everyone's or mine) and the <see cref="Filter"/>, both applied in memory. The rows are kept here
/// by build id and updated in place, so a refresh, a filter or a scope change keeps the selection while its run is still
/// shown (else the first row shown is selected). The list is leased only while the page is shown
/// (<see cref="IsPageVisible"/>). The detail pane is the slice's own <see cref="PipelineRunDetailViewModel"/>, with the
/// same actions and rules as on home.
/// </summary>
public sealed partial class ProjectPipelineRunPanel : ObservableObject, IPipelineDetailHost, IPipelineRunList, IProjectPanel
{
    /// <summary><c>--action</c> prefix: <c>select-run:9117</c> selects that run (and waits for its stages).</summary>
    public const string SelectRunAction = "select-run:";

    /// <summary><c>--action</c> name: selects the first completed run that failed.</summary>
    public const string SelectFailedAction = "select-failed-run";

    /// <summary><c>--action</c> prefix: <c>scope:mine</c> or <c>scope:everyone</c>.</summary>
    public const string ScopeAction = "scope:";

    /// <summary><c>--action</c> prefix: <c>window:30</c> reads the last 30 days (7, 30 or 90).</summary>
    public const string WindowAction = "window:";

    /// <summary><c>--action</c> prefix: <c>hide-pipeline:orders-api Merge queue</c> (a name or an id) hides that pipeline.</summary>
    public const string HidePipelineAction = "hide-pipeline:";

    /// <summary><c>--action</c> prefix: <c>show-pipeline:46</c> shows a hidden pipeline again.</summary>
    public const string ShowPipelineAction = "show-pipeline:";

    /// <summary><c>--action</c> name: hides the selected run's pipeline.</summary>
    public const string HideSelectedPipelineAction = "hide-selected-pipeline";

    /// <summary><c>--action</c> name: shows every hidden pipeline again.</summary>
    public const string ShowAllPipelinesAction = "show-all-pipelines";

    /// <summary><c>--action</c> name: opens the hide picker (for a screenshot; it reads the project's pipelines).</summary>
    public const string PickPipelinesAction = "pick-pipelines";

    /// <summary><c>--action</c> name: shows more rows of the group that has more (Completed first), as its "Show more" row.</summary>
    public const string ShowMoreAction = "show-more";

    /// <summary><c>run-pipeline:51</c> (or its name): Run new's dialog for that pipeline at its default branch (the palette's "Run pipeline").</summary>
    public const string RunPipelineAction = "run-pipeline:";

    private readonly SyncEngine _sync;
    private readonly ActionPipeline _actions;
    private Task _preparing = Task.CompletedTask;
    private readonly SettingsStore _settings;
    private readonly string _projectKey;
    private int _runningShown = ProjectPipelineRunRules.FirstShown;
    private int _completedShown = ProjectPipelineRunRules.FirstShown;
    private PipelineHiding _hiding;
    private bool _stale;
    private TaskCompletionSource _current = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly RowCache<int, PipelineRunRowViewModel> _rows = new();
    private IReadOnlyList<PipelineRunRowViewModel> _all = [];
    private ConnectionShared<ProjectPipelineRunLists>.Lease? _lease;
    private string? _me;
    private int _read;
    private bool _loaded;

    /// <param name="connection">The active connection.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="scope">Everyone's runs or mine.</param>
    /// <param name="opener">Opens the detail pane's links beside (the window's navigator); null: in the browser.</param>
    public ProjectPipelineRunPanel(ActiveConnection connection, AppServices services, PipelineRunScope scope = PipelineRunScope.Everyone, IItemOpener? opener = null)
    {
        Opener = opener;
        ArgumentNullException.ThrowIfNull(services);
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _sync = services.Sync;
        _actions = services.Actions;
        _settings = services.Settings;
        _projectKey = connection.Key.ToString();
        RunningMore = new ShowMoreRow(this, ShowMoreGroup.Running);
        CompletedMore = new ShowMoreRow(this, ShowMoreGroup.Completed);
        Definitions = PipelineDefinitions.For(connection, services.Sync);
        Detail = new PipelineRunDetailViewModel(this, services.Actions, services.Launcher, services.Clipboard, VisibleRows, services.Settings, () => services.Connection.Now(connection)) { Claude = services.Claude, DeployTargets = services.DeployTargets, Top = { Tagging = TagContext.For(services, connection) } };
        Scope = scope;
        var options = _settings.Current.PipelineRunOptions;
        WindowDays = options.Window;
        Hidden = options.HiddenIn(_projectKey);
        Picker.Changed += OnPickerChanged;
        UpdatePicker();
        Detail.Selection.SelectionChanged += OnSelectionChanged;
        Detail.Selection.GoneReason = RowSelection.NoLongerListed;
        Detail.Selection.ReadKeptWith(services.Sync.Visibility, () => Lists?.Value, (row, ct) => KeptPipelineRun.ReadAsync(Connection, row, () => Now, ct), KeptPipelineRun.IsFinal);
    }

    /// <summary>Raised after the shown rows changed (a refresh, a filter, the scope) and the selection was kept.</summary>
    public event EventHandler? RowsChanged;

    public ActiveConnection Connection { get; }

    public DateTimeOffset Now => _sync.Time.GetUtcNow();

    /// <summary>Opens the detail pane's links beside; null: in the browser.</summary>
    public IItemOpener? Opener { get; }

    public PipelineRunDetailViewModel Detail { get; }

    /// <inheritdoc />
    public IRowSelection Selection => Detail.Selection;

    /// <summary>Whether nothing is known of the list yet: never read or stored, and no failure says why. Beside another project it may wait for its turn.</summary>
    public bool IsUnread => Lists?.Source.LastUpdated is null && Error is null;

    public bool IsReading => Lists?.IsRefreshing == true;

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

    /// <summary>The list, while the page is shown; null otherwise.</summary>
    public ProjectPipelineRunLists? Lists => _lease?.Value;

    /// <summary>Runs not completed that match, newest queued first.</summary>
    public RowGroup<PipelineRunRowViewModel> Running { get; } = [];

    /// <summary>Completed runs that match, whatever their result, newest finished first.</summary>
    public RowGroup<PipelineRunRowViewModel> Completed { get; } = [];

    /// <summary>Everyone's runs or mine.</summary>
    [ObservableProperty]
    public partial PipelineRunScope Scope { get; set; }

    /// <summary>The filters, applied in memory to the runs of the scope.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltered))]
    public partial PipelineRunFilter Filter { get; set; } = PipelineRunFilter.None;

    public bool IsFiltered => !Filter.IsEmpty;

    /// <summary>How many days back the list reads (7, 30 or 90); a change is saved and reads again.</summary>
    [ObservableProperty]
    public partial int WindowDays { get; set; }

    /// <summary>The hidden pipelines' ids, ascending (saved per project); a change is saved and reads again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HiddenCount), nameof(HiddenText), nameof(HasHidden))]
    public partial IReadOnlyList<int> Hidden { get; set; } = [];

    /// <summary>What the list reads: the window and the hidden pipelines.</summary>
    public PipelineRunQuery Query => new(WindowDays, Hidden);

    public int HiddenCount => Hidden.Count;

    public bool HasHidden => Hidden.Count > 0;

    /// <summary>The chip while pipelines are hidden: <c>3 pipelines hidden</c>; null when none.</summary>
    public string? HiddenText => HiddenTextOf(Hidden.Count);

    /// <summary>The chip of <paramref name="count"/> hidden pipelines; null when none.</summary>
    public static string? HiddenTextOf(int count) => count switch
    {
        0 => null,
        1 => "1 pipeline hidden",
        var n => $"{n.ToString(CultureInfo.InvariantCulture)} pipelines hidden",
    };

    /// <summary>The project's pipelines (read when the picker opens, and while some are hidden).</summary>
    public PipelineDefinitions Definitions { get; }

    /// <summary>The hide picker's items: every pipeline known, ticked when shown.</summary>
    public Shared.Design.Controls.CheckListItems Picker { get; } = new();

    /// <summary>What the picker's button says: <c>All pipelines</c>, <c>12 of 15 pipelines</c>.</summary>
    public string PickerText => PickerTextOf(Picker, HasHidden);

    /// <summary>What the button of <paramref name="picker"/> says.</summary>
    public static string PickerTextOf(Shared.Design.Controls.CheckListItems picker, bool hasHidden) => hasHidden
        ? $"{picker?.CheckedCount.ToString(CultureInfo.InvariantCulture)} of {picker?.Count.ToString(CultureInfo.InvariantCulture)} pipelines"
        : "All pipelines";

    /// <summary>Completes once the pipelines the last opening of the picker read are listed (for tests and screenshots).</summary>
    public Task PickerRead { get; private set; } = Task.CompletedTask;

    /// <summary>Whether the hide picker is open; opening it reads the project's pipelines (once a day).</summary>
    [ObservableProperty]
    public partial bool IsPickerOpen { get; set; }

    /// <summary>The "Show more" row under Running (shown while it has more).</summary>
    public ShowMoreRow RunningMore { get; }

    /// <summary>The "Show more" row under Completed (shown while it has more).</summary>
    public ShowMoreRow CompletedMore { get; }

    /// <summary>The "Show more" row the keyboard is on (j/k stopped there), else null.</summary>
    [ObservableProperty]
    public partial ShowMoreRow? MoreStop { get; private set; }

    /// <summary>The keyboard comes to <paramref name="more"/>, or leaves the row it was on.</summary>
    internal void StopAt(ShowMoreRow? more) => MoreStop = more;

    /// <summary>Every run of the scope that matches, not completed (the header's count).</summary>
    public int RunningTotal { get; private set; }

    /// <summary>Every completed run of the scope that matches (the header's count).</summary>
    public int CompletedTotal { get; private set; }

    /// <summary>While a list for the window or hide-list now chosen is being read (the old one is not shown).</summary>
    public string? ReadingText => _stale
        ? $"Reading the {ProjectPipelineRunRules.WindowName(WindowDays).ToLowerInvariant()}{(Hidden.Count > 0 ? " without the hidden pipelines" : string.Empty)}…"
        : null;

    /// <summary>The line saying the hidden pipelines were left out after reading (or that all are hidden), else null.</summary>
    public string? HidingText => _loaded && !_stale ? ProjectPipelineRunRules.HidingText(_hiding) : null;

    public bool HasRunning => Running.Count > 0;

    public bool HasCompleted => Completed.Count > 0;

    public string? Error => Lists?.Error;

    public string Status => Lists?.Status ?? string.Empty;

    /// <summary>The line under the groups when the read stopped at its cap, else null.</summary>
    public string? CutText => _loaded && !_stale ? ProjectPipelineRunRules.CutText(_read, WindowDays, Hidden.Count > 0) : null;

    /// <summary>The line in place of the rows when the filters hide every run of the scope, else null.</summary>
    public string? NoMatchText => IsFiltered && Running.Count + Completed.Count == 0 && ScopeRuns().Count > 0
        ? "No run matches the filters."
        : null;

    /// <summary>The line in place of the rows when the scope has no run at all in the window, else null.</summary>
    public string? EmptyText => _loaded && !_stale && _hiding != PipelineHiding.AllHidden && ScopeRuns().Count == 0
        ? Scope == PipelineRunScope.Mine
            ? $"Nothing of yours ran in the last {WindowDays.ToString(CultureInfo.InvariantCulture)} days{(Hidden.Count > 0 ? " outside the hidden pipelines" : string.Empty)}."
            : $"No pipeline ran in the last {WindowDays.ToString(CultureInfo.InvariantCulture)} days{(Hidden.Count > 0 ? " outside the hidden pipelines" : string.Empty)}."
        : null;

    /// <summary>
    /// Whether the page is shown. Shown, it holds a lease on the list (which starts it, polling every 30 s); hidden, it
    /// gives the lease back, and the list stops when no other page holds one.
    /// </summary>
    public bool IsPageVisible
    {
        get => _lease is not null;
        set
        {
            if (value && _lease is null)
            {
                _lease = ProjectPipelineRunLists.Acquire(Connection, _sync, Query);
                _lease.IsBeside = IsBeside;
                _lease.IsPageVisible = true;
                _lease.Value.ValueChanged += OnValueChanged;
                _lease.Value.PropertyChanged += OnListsChanged;
                if (_lease.Value.Value is { } value1)
                {
                    Apply(value1);
                }

                Detail.Selection.IsShown = true;
            }
            else if (!value && _lease is { } lease)
            {
                Detail.StopPreparing();
                lease.Value.ValueChanged -= OnValueChanged;
                lease.Value.PropertyChanged -= OnListsChanged;
                _lease = null;
                lease.Dispose();
                Detail.Selection.IsShown = false;
            }

            OnPropertyChanged(nameof(Lists));
            OnListsChanged(this, new PropertyChangedEventArgs(null));
        }
    }

    /// <summary>The runs of the scope before the filter, as last read for the query now chosen: what the filter's choices come from.</summary>
    public IReadOnlyList<PipelineRunSnapshot> ScopeRuns() => _stale
        ? []
        : [.. _all.Select(r => r.Snapshot).OfType<PipelineRunSnapshot>().Where(r => ProjectPipelineRunRules.InScope(Scope, r, _me))];

    /// <summary>The rows in the order the page shows them, for j/k: running, then completed.</summary>
    public IReadOnlyList<PipelineRunRowViewModel> VisibleRows() => [.. Running, .. Completed];

    [RelayCommand]
    public void Refresh() => Lists?.RefreshNow();

    void IPipelineDetailHost.RefreshNow() => Refresh();

    (DateTimeOffset? At, bool Failed) IPipelineDetailHost.LastRead => Lists is { Source: var source } ? (source.LastUpdated, source.LastError is not null) : (null, false);

    /// <summary>
    /// Completes once the list has loaded (while shown) for the query now chosen (or its refresh failed) and the selected
    /// run's own timeline load (if any) is done.
    /// </summary>
    public async Task WhenLoadedAsync()
    {
        // Run new's dialog reads its pipeline before it shows.
        await _preparing;
        await Detail.WhenPreparedAsync();
        if (Lists is { } lists)
        {
            await lists.WhenLoadedAsync();
            if (_stale)
            {
                await _current.Task;
            }
        }

        await PickerRead;
        await Detail.Selection.KeptRead.Loaded;
        await Detail.AllLoaded;
    }

    /// <summary>
    /// Moves the keyboard by <paramref name="delta"/> stops: the shown rows and, after a group cut short, its "Show more"
    /// row (a stop, as a diff's gap). On a "Show more" row nothing is selected (its Enter shows more). Returns the row.
    /// </summary>
    public object? MoveSelection(int delta)
    {
        List<object> stops = [.. Running, .. (RunningMore.IsShown ? [RunningMore] : Array.Empty<object>()), .. Completed, .. (CompletedMore.IsShown ? [CompletedMore] : Array.Empty<object>())];
        if (stops.Count == 0)
        {
            return null;
        }

        var current = MoreStop is { } stop ? stops.IndexOf(stop) : Detail.Selection.Selected is { } row ? stops.IndexOf(row) : -1;
        var next = current < 0 ? (delta >= 0 ? 0 : stops.Count - 1) : Math.Clamp(current + delta, 0, stops.Count - 1);
        if (stops[next] is ShowMoreRow more)
        {
            MoreStop = more;
            Detail.Selection.Clear();
            return more;
        }

        MoreStop = null;
        var selected = (PipelineRunRowViewModel)stops[next];
        SelectShown(selected);
        return selected;
    }

    /// <summary>
    /// Shows <see cref="ProjectPipelineRunRules.MoreStep"/> more rows of <paramref name="group"/>. From its "Show more"
    /// stop the keyboard goes on to the first row shown now.
    /// </summary>
    public void ShowMore(ShowMoreGroup group)
    {
        var rows = group == ShowMoreGroup.Running ? Running : Completed;
        var first = rows.Count;
        if (group == ShowMoreGroup.Running)
        {
            _runningShown += ProjectPipelineRunRules.MoreStep;
        }
        else
        {
            _completedShown += ProjectPipelineRunRules.MoreStep;
        }

        var fromStop = MoreStop?.Group == group;
        AfterChange(keep: !fromStop, refreshed: true);
        if (fromStop)
        {
            MoreStop = null;
            if (first < rows.Count)
            {
                SelectShown(rows[first]);
            }
            else
            {
                Detail.Selection.Keep();
            }
        }
    }

    /// <summary>Reads the last <paramref name="days"/> days (7, 30 or 90; else false), saved at once.</summary>
    public bool SetWindow(int days)
    {
        if (!PipelineRunSettings.Windows.Contains(days))
        {
            return false;
        }

        WindowDays = days;
        return true;
    }

    /// <summary>Hides <paramref name="ids"/> (as well as those hidden), saved at once.</summary>
    public void Hide(IEnumerable<int> ids) => Hidden = [.. Hidden.Concat(ids).Distinct().Order()];

    /// <summary>Shows every hidden pipeline again.</summary>
    [RelayCommand]
    public void ShowAllPipelines() => Hidden = [];

    /// <summary>Opens the hide picker (the chip's click).</summary>
    [RelayCommand]
    public void OpenPicker() => IsPickerOpen = true;

    /// <summary>
    /// Starts a run action on the selection, or one of the panel's own: <see cref="SelectRunAction"/>,
    /// <see cref="SelectFailedAction"/>, <see cref="ScopeAction"/>.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(SelectRunAction, StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(name.AsSpan(SelectRunAction.Length).TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                return false;
            }

            // A run past the first screenful: its group shows more until it is there.
            foreach (var group in new[] { ShowMoreGroup.Running, ShowMoreGroup.Completed })
            {
                var more = group == ShowMoreGroup.Running ? RunningMore : CompletedMore;
                while (VisibleRows().All(r => r.Id != id) && more.IsShown && _rows.TryGetValue(id, out var wanted)
                    && (group == ShowMoreGroup.Running) == wanted.Snapshot?.IsActive)
                {
                    ShowMore(group);
                }
            }

            return Select(VisibleRows().FirstOrDefault(r => r.Id == id));
        }

        if (Switch(this, name) is { } isSwitched)
        {
            return isSwitched;
        }

        if (name.StartsWith(RunPipelineAction, StringComparison.OrdinalIgnoreCase))
        {
            // Any id is taken (0, a deploy pipeline): Run new refuses it in words rather than doing nothing.
            return PipelineIdOf(name[RunPipelineAction.Length..]) is { } pipeline && Do(() => StartRunNew(pipeline));
        }

        if (name.StartsWith(HidePipelineAction, StringComparison.OrdinalIgnoreCase))
        {
            return PipelineIdOf(name[HidePipelineAction.Length..]) is { } hide && Hidden.Contains(hide) is var already && (already || Do(() => Hide([hide])));
        }

        if (name.StartsWith(ShowPipelineAction, StringComparison.OrdinalIgnoreCase))
        {
            return PipelineIdOf(name[ShowPipelineAction.Length..]) is { } show && Hidden.Contains(show)
                && Do(() => Hidden = [.. Hidden.Where(id => id != show)]);
        }

        switch (name.ToLowerInvariant())
        {
            case SelectFailedAction:
                return Select(Completed.FirstOrDefault(r => r.Snapshot?.Result == RunResult.Failed));
            case HideSelectedPipelineAction:
                return Detail.Selected?.Snapshot is { } selected && Do(() => Hide([selected.PipelineId]));
            case ShowAllPipelinesAction:
                return Hidden.Count > 0 && Do(ShowAllPipelines);
            case PickPipelinesAction:
                IsPickerOpen = true;
                return true;
            case ShowMoreAction:
                var group = CompletedMore.IsShown ? ShowMoreGroup.Completed : RunningMore.IsShown ? ShowMoreGroup.Running : (ShowMoreGroup?)null;
                return group is { } g && Do(() => ShowMore(g));
            default:
                return Detail.StartAction(name);
        }

        static bool Do(Action action)
        {
            action();
            return true;
        }
    }

    /// <summary>The pipelines Run new may queue from the palette: those the page knows, less the profile's deploy pipelines.</summary>
    public IReadOnlyList<PipelineDefinition> RunnablePipelines()
    {
        var deploy = DeployPipelines.Of(Connection.Profile.Deployments);
        return [.. KnownPipelines().Where(p => !deploy.Contains(p.Id))];
    }

    // Run new from the palette: the pipeline at its default branch; the dialog opens once the pipeline is read.
    private void StartRunNew(int pipeline)
    {
        var name = KnownPipelines().FirstOrDefault(p => p.Id == pipeline)?.Name ?? $"pipeline {pipeline.ToString(CultureInfo.InvariantCulture)}";
        var creating = Detail.PrepareRunNew(pipeline, name, null, () =>
        {
            Refresh();
            PipelineRunLists.Peek(Connection)?.RefreshNow();
        });
        _preparing = creating;
        _ = ShowAsync(creating);

        async Task ShowAsync(Task<ActionRequest?> request)
        {
            if (await request is { } made)
            {
                await _actions.RunAsync(made with { Name = PipelineActions.RunNew.Name, Connection = Connection });
            }
        }
    }

    /// <summary>
    /// The project's pipelines the picker lists: those read (Definitions - List) and those the runs name, by name.
    /// </summary>
    public IReadOnlyList<PipelineDefinition> KnownPipelines()
    {
        var known = (Definitions.Known ?? []).ToDictionary(d => d.Id);
        foreach (var run in _all.Select(r => r.Snapshot).OfType<PipelineRunSnapshot>())
        {
            known.TryAdd(run.PipelineId, new PipelineDefinition(run.PipelineId, run.Pipeline));
        }

        foreach (var id in Hidden)
        {
            known.TryAdd(id, new PipelineDefinition(id, $"Pipeline {id.ToString(CultureInfo.InvariantCulture)}"));
        }

        return [.. known.Values.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Id)];
    }

    public void Dispose()
    {
        IsPageVisible = false;
        Picker.Changed -= OnPickerChanged;
        Detail.Selection.SelectionChanged -= OnSelectionChanged;
        Detail.Dispose();
    }

    partial void OnScopeChanged(PipelineRunScope value) => ResetAndApply();

    partial void OnFilterChanged(PipelineRunFilter value) => ResetAndApply();

    partial void OnWindowDaysChanged(int value)
    {
        if (_settings.Current.PipelineRunOptions.WindowDays != value)
        {
            _settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { WindowDays = value } });
        }

        QueryChanged();
    }

    partial void OnHiddenChanged(IReadOnlyList<int> value)
    {
        if (!_settings.Current.PipelineRunOptions.HiddenIn(_projectKey).SequenceEqual(value))
        {
            _settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions.WithHidden(_projectKey, value) });
        }

        UpdatePicker();
        QueryChanged();
    }

    partial void OnIsPickerOpenChanged(bool value)
    {
        if (value)
        {
            // Opening reads the project's pipelines (stored for a day; again when a run names one it lacks, at most hourly).
            PickerRead = ReadDefinitionsAsync();
        }
    }

    // The window or the hide-list changed: the list reads again at once, and until it answers nothing old is shown.
    private void QueryChanged()
    {
        if (Lists is { } lists)
        {
            lists.SetQuery(Query);
            if (lists.Value is { } value && value.IsFor(Query))
            {
                Apply(value);
                return;
            }

            _stale = true;
            _current = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        ResetAndApply();
    }

    // On the UI thread: the read's continuation comes back here, and the picker lists what it brought.
    private async Task ReadDefinitionsAsync()
    {
        await Definitions.GetAsync(_all.Select(r => r.Snapshot).OfType<PipelineRunSnapshot>().Select(r => r.PipelineId), CancellationToken.None);
        UpdatePicker();
    }

    /// <summary>
    /// Starts <see cref="ScopeAction"/> or <see cref="WindowAction"/> on <paramref name="list"/>, one project's runs or all
    /// projects': whether its value is one the page offers; null: <paramref name="name"/> is neither.
    /// </summary>
    public static bool? Switch(IPipelineRunList list, string name)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(WindowAction, StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(name.AsSpan(WindowAction.Length).Trim().TrimEnd('d'), NumberStyles.None, CultureInfo.InvariantCulture, out var days)
                && list.SetWindow(days);
        }

        if (!name.StartsWith(ScopeAction, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        PipelineRunScope? scope = name[ScopeAction.Length..].Trim().ToUpperInvariant() switch
        {
            "MINE" => PipelineRunScope.Mine,
            "EVERYONE" or "ALL" => PipelineRunScope.Everyone,
            _ => null,
        };
        list.Scope = scope ?? list.Scope;
        return scope is not null;
    }

    /// <summary>Whether <paramref name="name"/> selects a row, rather than doing something with the selected one.</summary>
    public static bool IsSelectAction(string name) => name is not null
        && (name.StartsWith(SelectRunAction, StringComparison.OrdinalIgnoreCase) || string.Equals(name, SelectFailedAction, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the page knows a pipeline by <paramref name="text"/>, its id or its name.</summary>
    public bool Knows(string text) => PipelineIdOf(text) is { } id && KnownPipelines().Any(p => p.Id == id);

    private void SelectShown(PipelineRunRowViewModel row) =>
        ((Shared.Lists.IRowSelection)Detail.Selection).SelectAt(VisibleRows().ToList().IndexOf(row));

    private int? PipelineIdOf(string text)
    {
        var value = text.Trim();
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            return id;
        }

        return KnownPipelines().FirstOrDefault(d => string.Equals(d.Name, value, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private void UpdatePicker()
    {
        var hidden = Hidden.ToHashSet();
        Picker.Set(KnownPipelines().Select(d => ((object)d.Id, d.Name, !hidden.Contains(d.Id))));
        OnPropertyChanged(nameof(PickerText));
    }

    // The user ticked or unticked in the picker: the unticked are the hidden ones.
    private void OnPickerChanged(object? sender, EventArgs e) =>
        Hidden = [.. Picker.All.Where(i => !i.IsChecked).Select(i => (int)i.Key).Order()];

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (Detail.Selection.Selected is not null)
        {
            MoreStop = null;
        }
    }

    private void ResetAndApply()
    {
        _runningShown = ProjectPipelineRunRules.FirstShown;
        _completedShown = ProjectPipelineRunRules.FirstShown;
        MoreStop = null;
        AfterChange();
    }

    private bool Select(PipelineRunRowViewModel? row)
    {
        if (row is null)
        {
            return false;
        }

        Detail.Selection.SelectRow(row);
        return true;
    }

    // A list read: the rows are updated in place by build id (new ones made, gone ones dropped), then shown.
    private void Apply(ProjectPipelineRunList read)
    {
        if (!read.IsFor(Query))
        {
            // Read for a window or hide-list no longer chosen (a cached one, or a refresh in flight when it changed): not
            // shown as if current. The list already reads the query now chosen.
            _stale = true;
            AfterChange();
            return;
        }

        var wasStale = _stale;
        _stale = false;
        _hiding = read.Hiding;
        var list = read.WithCurrentStagesOnly();
        var now = Now;
        var all = new List<PipelineRunRowViewModel>(list.Runs.Count);
        foreach (var run in list.Runs)
        {
            var row = _rows.Get(run.Id, id => new PipelineRunRowViewModel(id, Connection.ItemProject));
            row.Update(run, now);
            row.RecordFetch(Lists?.Source.LastUpdated);
            all.Add(row);
        }

        _all = all;
        _me = list.Me;
        _read = list.Read;
        _loaded = true;
        if (wasStale)
        {
            _runningShown = ProjectPipelineRunRules.FirstShown;
            _completedShown = ProjectPipelineRunRules.FirstShown;
            MoreStop = null;
        }

        // A run of the user's own that this read no longer has stays in its place, unless the read is for another window.
        AfterChange(refreshed: !wasStale);
        _rows.Keep(Detail.Selection.Kept is { } kept ? list.Runs.Select(r => r.Id).Append(kept.Id) : list.Runs.Select(r => r.Id));
        UpdatePicker();
        _current.TrySetResult();
    }

    // Once a whole refresh, a filter, a scope, a window or a hide-list change is applied: the groups follow (each its first
    // rows, and the selected run however far down), then the selection is kept.
    private void AfterChange(bool keep = true, bool refreshed = false)
    {
        var filter = Filter;
        var shown = ScopeRuns().Where(r => filter.IsEmpty || PipelineRunFilterRules.Matches(filter, r)).ToList();
        var running = ProjectPipelineRunRules.Running(shown).Select(r => _rows[r.Id]).ToList();
        var completed = ProjectPipelineRunRules.Completed(shown).Select(r => _rows[r.Id]).ToList();
        _runningShown = WithSelected(running, _runningShown);
        _completedShown = WithSelected(completed, _completedShown);
        var selection = Detail.Selection;
        selection.Arrange(shown.Select(r => (object)r.Id), refreshed);
        selection.Fill(Running, [.. running.Take(_runningShown)]);
        selection.Fill(Completed, [.. completed.Take(_completedShown)]);
        RunningTotal = running.Count;
        CompletedTotal = completed.Count;
        RunningMore.Update(running.Count - Running.Listed);
        CompletedMore.Update(completed.Count - Completed.Listed);
        if (MoreStop is { IsShown: false })
        {
            MoreStop = null;
        }

        OnPropertyChanged(nameof(RunningTotal));
        OnPropertyChanged(nameof(CompletedTotal));
        OnPropertyChanged(nameof(HasRunning));
        OnPropertyChanged(nameof(HasCompleted));
        OnPropertyChanged(nameof(NoMatchText));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(CutText));
        OnPropertyChanged(nameof(ReadingText));
        OnPropertyChanged(nameof(HidingText));

        // Before the first answer there is nothing to keep: the selection waits for the rows. While a new window or
        // hide-list is read, the selection stays as it is (its run is kept if the new list still has it). On a "Show
        // more" stop nothing is selected, on purpose.
        if (keep && _loaded && !_stale && MoreStop is null)
        {
            Detail.Selection.Keep();
        }

        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    // The number of rows to show so that the selected run, if in this group, is among them (in steps of MoreStep).
    private int WithSelected(List<PipelineRunRowViewModel> rows, int shown)
    {
        var index = Detail.Selection.Selected is { } selected ? rows.IndexOf(selected) : -1;
        while (index >= shown)
        {
            shown += ProjectPipelineRunRules.MoreStep;
        }

        return shown;
    }

    private void OnValueChanged(object? sender, ProjectPipelineRunList list) => Apply(list);

    private void OnListsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
        Detail.Top.RefreshRead();

        // A refresh for the new query that failed: whoever waits for it stops waiting (the error shows).
        if (_stale && Lists is { IsRefreshing: false, Error: not null })
        {
            _current.TrySetResult();
        }
    }
}
