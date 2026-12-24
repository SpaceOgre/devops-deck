using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// My pipeline runs ("Running", "Failed" and "Rejected") and the selected one: the slice's public contract for any page that shows
/// them. A failed or rejected run can be hidden on this computer (<see cref="HideAction"/>; nothing is sent): it leaves
/// the groups until <see cref="ShowHidden"/> lists it again, greyed. Shown with <see cref="PipelineRunSections"/> (the groups) and <see cref="PipelineRunDetailView"/> (bound to
/// <see cref="Detail"/>); <see cref="PipelineKeyboard"/> maps the keys.
/// </summary>
public sealed partial class PipelineRunPanel : ObservableObject, IDisposable
{
    /// <summary><c>--action</c> name: selects the first run of "Failed" (and waits for its stages), for a screenshot.</summary>
    public const string SelectFailedAction = "select-failed-run";

    /// <summary><c>--action</c> name: selects the first rejected run (and waits for its stages), for a screenshot.</summary>
    public const string SelectRejectedAction = "select-rejected-run";

    /// <summary><c>--action</c> name: selects the first run in progress (not a queued one), for the cancel dialog's screenshot.</summary>
    public const string SelectRunningAction = "select-running-run";

    /// <summary><c>--action</c> and key (Del) name: hides the selected failed or rejected run from My work.</summary>
    public const string HideAction = "hide-run";

    /// <summary><c>--action</c> name: shows the selected hidden run again.</summary>
    public const string BringBackAction = "bring-back-run";

    /// <summary><c>--action</c> name: lists the hidden runs (the "Show" under the groups).</summary>
    public const string ShowHiddenAction = "show-hidden-runs";

    private readonly ConnectionShared<PipelineRunLists>.Lease _lease;
    private readonly SettingsStore _settings;
    private readonly ActionPipeline _actions;
    private (int Days, IReadOnlyList<HiddenRun>? Hidden) _shown;

    /// <param name="connection">The active connection.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="opener">Opens the detail pane's links beside (the window's navigator); null: in the browser.</param>
    public PipelineRunPanel(ActiveConnection connection, AppServices services, IItemOpener? opener = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(services);
        _lease = PipelineRunLists.Acquire(connection, services.Sync, services.Settings);
        Lists = _lease.Value;
        _settings = services.Settings;
        _actions = services.Actions;
        Lists.SettingsChanged();
        _shown = (Lists.Days, _settings.Current.PipelineRuns?.HiddenRuns);
        Detail = new PipelineRunDetailViewModel(new PipelineDetailHostWithOpener(Lists, opener), services.Actions, services.Launcher, services.Clipboard, VisibleRows, services.Settings, () => services.Connection.Now(connection)) { Claude = services.Claude, DeployTargets = services.DeployTargets, Top = { Tagging = TagContext.For(services, connection) } };
        Detail.Selection.ReadKeptWith(services.Sync.Visibility, () => Lists.Source.Value, (row, ct) => KeptPipelineRun.ReadAsync(Lists.Connection, row, () => Lists.Now, ct), KeptPipelineRun.IsFinal);
        Detail.Selection.KeptLeft += OnKeptLeft;
        Filter(refreshed: true);
        Lists.PropertyChanged += OnListsChanged;
        Lists.RowsChanged += OnListRowsChanged;
        Running.CollectionChanged += OnRowsChanged;
        Failed.CollectionChanged += OnRowsChanged;
        Rejected.CollectionChanged += OnRowsChanged;
        _settings.Changed += OnSettingsChanged;
        Detail.Selection.Keep();
    }

    /// <summary>Raised after a refresh changed the groups' rows and the selection was kept.</summary>
    public event EventHandler? RowsChanged;

    public PipelineRunLists Lists { get; }

    public PipelineRunDetailViewModel Detail { get; }

    public RowGroup<PipelineRunRowViewModel> Running { get; } = [];

    /// <summary>The lists' failed runs of the chosen days, without the hidden ones unless they are shown.</summary>
    public RowGroup<PipelineRunRowViewModel> Failed { get; } = [];

    public RowGroup<PipelineRunRowViewModel> Rejected { get; } = [];

    /// <summary>The group counts: the runs not hidden, nor kept after they left (<see cref="RowSelection{TRow}.Kept"/>).</summary>
    public int FailedCount => Failed.Count(r => r is { IsHidden: false, IsKept: false });

    public int RejectedCount => Rejected.Count(r => r is { IsHidden: false, IsKept: false });

    /// <summary>How many runs are hidden that would otherwise show.</summary>
    public int HiddenCount { get; private set; }

    public bool HasHidden => HiddenCount > 0;

    /// <summary>Whether older failures inside the chosen days may be missing (<see cref="PipelineRunList.OlderNotRead"/>).</summary>
    public bool HasOlderNotRead => Lists.Value?.OlderNotRead == true;

    public string HiddenText => $"{HiddenCount.ToString(CultureInfo.InvariantCulture)} hidden";

    /// <summary>Whether the hidden runs are listed, greyed; the page turns it off when it is left.</summary>
    public bool ShowHidden
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            SelectAwayFrom(value ? null : Detail.Selected);
            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowHiddenText));
            Refilter(refreshed: false);
        }
    }

    public string ShowHiddenText => ShowHidden ? "Hide them again" : "Show";

    /// <summary>What the list says with nothing running and nothing failed.</summary>
    public string EmptyText => Lists.Days == 1
        ? "Nothing of yours is running, and nothing failed in the last day."
        : $"Nothing of yours is running, and nothing failed in the last {Lists.Days.ToString(CultureInfo.InvariantCulture)} days.";

    /// <summary>
    /// Whether the panel selects the first row by itself (and again when the selected row goes). The home page turns it
    /// off: it keeps one selection across pull requests, runs and work items.
    /// </summary>
    public bool AutoSelect
    {
        get => Detail.Selection.AutoSelect;
        set => Detail.Selection.AutoSelect = value;
    }

    public bool HasRunning => Running.Count > 0;

    public bool HasFailed => Failed.Count > 0;

    public bool HasRejected => Rejected.Count > 0;

    /// <summary>Whether the list has loaded and nothing of mine runs or recently failed.</summary>
    public bool IsEmpty => Lists.Value is not null && Running.Count == 0 && Failed.Count == 0 && Rejected.Count == 0 && HiddenCount == 0;

    public string? Error => Lists.Error;

    public string Status => Lists.Status;

    /// <summary>Whether the page is shown: the list polls faster while any page showing it is.</summary>
    public bool IsPageVisible
    {
        get => _lease.IsPageVisible;
        set
        {
            _lease.IsPageVisible = value;
            if (!value)
            {
                Detail.StopPreparing();
            }

            Detail.Selection.IsShown = value;
        }
    }

    /// <summary>Whether the page shows this project beside another that comes first on it (<see cref="ProjectPace"/>).</summary>
    public bool IsBeside
    {
        get => _lease.IsBeside;
        set => _lease.IsBeside = value;
    }

    /// <summary>Whether nothing is known of the list yet: never read or stored, and no failure says why. Beside another project it may wait for its turn.</summary>
    public bool IsUnread => Lists.Source.LastUpdated is null && Error is null;

    /// <summary>The rows in the order the page shows them, for j/k: running, failed, then rejected.</summary>
    public IReadOnlyList<PipelineRunRowViewModel> VisibleRows() => [.. Running, .. Failed, .. Rejected];

    [RelayCommand]
    public void Refresh() => Lists.RefreshNow();

    /// <summary>Completes once the list has loaded and the selected run's own timeline load (if any) is done.</summary>
    public async Task WhenLoadedAsync()
    {
        await Lists.WhenLoadedAsync();
        await Detail.Selection.KeptRead.Loaded;
        await Detail.AllLoaded;
        await Detail.WhenPreparedAsync();
    }

    [RelayCommand]
    public void ToggleShowHidden() => ShowHidden = !ShowHidden;

    /// <summary>
    /// Hides a failed or rejected run from My work on this computer, at once, with Undo in the notice; nothing is sent.
    /// The next run is selected. A running run is not offered it.
    /// </summary>
    public bool Hide(PipelineRunRowViewModel? row)
    {
        if (row?.Snapshot is not { IsActive: false, FinishedAt: { } finished } run || row.IsHidden)
        {
            return false;
        }

        if (ReferenceEquals(row, Detail.Selected) && !ShowHidden)
        {
            SelectAwayFrom(row, evenIfShown: true);
        }

        Change(o => o.WithRunHidden(Lists.Connection, run.Id, finished, Lists.Now));
        _actions.ReportLocal($"{run.Name} is hidden from My work.", () => BringBack(run.Id));
        return true;
    }

    [RelayCommand]
    private void HideRow(PipelineRunRowViewModel? row) => Hide(row);

    [RelayCommand]
    private void BringBackRow(PipelineRunRowViewModel? row) => BringBack(row);

    /// <summary>Shows a hidden run again (and selects it).</summary>
    public bool BringBack(PipelineRunRowViewModel? row) => row is { IsHidden: true } && BringBack(row.Id);

    private bool BringBack(int id)
    {
        Change(o => o.WithRunShown(Lists.Connection, id, Lists.Now));
        if (VisibleRows().FirstOrDefault(r => r.Id == id) is { } row)
        {
            Detail.Selection.SelectRow(row);
        }

        return true;
    }

    private void Change(Func<PipelineRunSettings, PipelineRunSettings> change) =>
        _settings.Update(s => s with { PipelineRuns = change(s.PipelineRunOptions) });

    // Before a selected row leaves the list, the next run is selected (the one before it when it is last).
    private void SelectAwayFrom(PipelineRunRowViewModel? row, bool evenIfShown = false)
    {
        if (row is null || !ReferenceEquals(row, Detail.Selected) || !(evenIfShown || row.IsHidden))
        {
            return;
        }

        var rows = VisibleRows();
        var at = rows.ToList().IndexOf(row);
        var next = rows.Skip(at + 1).Concat(rows.Take(Math.Max(at, 0)).Reverse()).FirstOrDefault(r => !r.IsHidden);
        if (next is not null)
        {
            Detail.Selection.SelectRow(next);
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Lists.SettingsChanged();
        var now = (Lists.Days, settings.PipelineRuns?.HiddenRuns);
        if (now != _shown)
        {
            _shown = now;
            Refilter(refreshed: false);
        }
    }

    // What the groups show of the lists: failures of the chosen days, the hidden ones only while asked for.
    private void Filter(bool refreshed)
    {
        var since = Lists.Now - TimeSpan.FromDays(Lists.Days);
        var hidden = 0;
        List<PipelineRunRowViewModel> Shown(IEnumerable<PipelineRunRowViewModel> rows) =>
        [
            .. rows.Where(row =>
            {
                if (row.Snapshot is not { } run || run.FinishedAt < since)
                {
                    return false;
                }

                row.IsHidden = Lists.IsHidden(run);
                hidden += row.IsHidden ? 1 : 0;
                return ShowHidden || !row.IsHidden;
            }),
        ];
        var failed = Shown(Lists.Failed);
        var rejected = Shown(Lists.Rejected);
        var selection = Detail.Selection;
        selection.Arrange(Lists.Running.Concat(failed).Concat(rejected).Select(r => (object)r.Id), refreshed);
        selection.Fill(Running, Lists.Running);
        selection.Fill(Failed, failed);
        selection.Fill(Rejected, rejected);
        HiddenCount = hidden;
    }

    private void OnKeptLeft(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(FailedCount));
        OnPropertyChanged(nameof(RejectedCount));
    }

    private void Refilter(bool refreshed)
    {
        Filter(refreshed);
        OnPropertyChanged(nameof(HasHidden));
        OnPropertyChanged(nameof(HiddenCount));
        OnPropertyChanged(nameof(HiddenText));
        OnPropertyChanged(nameof(HasOlderNotRead));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(IsEmpty));
        Detail.Selection.Keep();
        OnPropertyChanged(nameof(FailedCount));
        OnPropertyChanged(nameof(RejectedCount));
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Whether <paramref name="name"/> hides, brings back or lists hidden runs: the panel's, not a run action.</summary>
    public static bool IsHideAction(string name) =>
        string.Equals(name, HideAction, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, BringBackAction, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, ShowHiddenAction, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="name"/> is one of the panel's own selecting actions, not a run action.</summary>
    public static bool IsSelectAction(string name) =>
        string.Equals(name, SelectFailedAction, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, SelectRejectedAction, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, SelectRunningAction, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Starts a run action on the selection, or <see cref="SelectFailedAction"/>, <see cref="SelectRejectedAction"/> or
    /// <see cref="SelectRunningAction"/>.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (IsHideAction(name))
        {
            if (string.Equals(name, ShowHiddenAction, StringComparison.OrdinalIgnoreCase))
            {
                ShowHidden = true;
                return HasHidden;
            }

            return string.Equals(name, HideAction, StringComparison.OrdinalIgnoreCase) ? Hide(Detail.Selected) : BringBack(Detail.Selected);
        }

        if (!IsSelectAction(name))
        {
            return Detail.StartAction(name);
        }

        var row = string.Equals(name, SelectFailedAction, StringComparison.OrdinalIgnoreCase) ? Failed.FirstOrDefault()
            : string.Equals(name, SelectRejectedAction, StringComparison.OrdinalIgnoreCase) ? Rejected.FirstOrDefault()
            : Running.FirstOrDefault(r => r.Snapshot?.State == RunState.Running);
        if (row is null)
        {
            return false;
        }

        Detail.Selection.SelectRow(row);
        return true;
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        Lists.PropertyChanged -= OnListsChanged;
        Lists.RowsChanged -= OnListRowsChanged;
        Running.CollectionChanged -= OnRowsChanged;
        Failed.CollectionChanged -= OnRowsChanged;
        Rejected.CollectionChanged -= OnRowsChanged;
        Detail.Selection.KeptLeft -= OnKeptLeft;
        Detail.Dispose();
        _lease.Dispose();
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasRunning));
        OnPropertyChanged(nameof(HasFailed));
        OnPropertyChanged(nameof(HasRejected));
        OnPropertyChanged(nameof(IsEmpty));
    }

    // Once a whole refresh is applied: a run that moved from Running to Failed is still the same run.
    private void OnListRowsChanged(object? sender, EventArgs e)
    {
        Refilter(refreshed: true);
    }

    private void OnListsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
        Detail.Top.RefreshRead();
    }
}
