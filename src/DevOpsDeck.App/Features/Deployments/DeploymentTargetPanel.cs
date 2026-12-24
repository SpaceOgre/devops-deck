using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The Deployments page's targets and the selected one: one group per app in profile order, each target a row
/// (<see cref="DeploymentTargetRowViewModel"/>, kept by key and updated in place), after the text filter. The targets
/// (<see cref="DeploymentLists"/>) are leased only while the page is shown (<see cref="IsPageVisible"/>).
/// </summary>
public sealed partial class DeploymentTargetPanel : ObservableObject, IDisposable
{
    /// <summary><c>--action</c> prefix: <c>select-target:orders-api/Prod</c> selects that target; <c>select-target</c> the first.</summary>
    public const string SelectAction = "select-target";

    private readonly ActiveConnection _connection;
    private readonly SyncEngine _sync;
    private readonly RowCache<string, DeploymentTargetRowViewModel> _rows = new(StringComparer.OrdinalIgnoreCase);
    private List<DeploymentTargetRowViewModel> _all = [];
    private ConnectionShared<DeploymentLists>.Lease? _lease;
    private bool _loaded;

    // The card Up or Down moved to and the column they aim at.
    private (DeploymentTargetRowViewModel? Row, int Column) _line;

    /// <param name="connection">The active connection; its profile names the targets.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="opener">Opens the detail pane's links beside (the window's navigator); null: in the browser.</param>
    public DeploymentTargetPanel(ActiveConnection connection, AppServices services, IItemOpener? opener = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _sync = services.Sync;
        Columns = DeploymentCard.Columns(_connection.Profile);
        Detail = new DeploymentTargetDetailViewModel(connection, services, VisibleRows, () => opener, () => Lists);
        Detail.Selection.RowPicked += (_, _) => ForgetLine();
        Detail.Selection.SelectionChanged += (_, _) =>
        {
            if (!ReferenceEquals(Detail.Selected, _line.Row))
            {
                ForgetLine();
            }
        };
    }

    /// <summary>Raised after the shown rows changed (a refresh, the filter) and the selection was kept.</summary>
    public event EventHandler? RowsChanged;

    public DeploymentTargetDetailViewModel Detail { get; }

    /// <summary>The targets, while the page is shown; null otherwise.</summary>
    public DeploymentLists? Lists => _lease?.Value;

    /// <summary>One group per app with a target shown, in profile order.</summary>
    public ObservableCollection<DeploymentAppGroup> Groups { get; } = [];

    /// <summary>The text filter: every word in the app, the environment, the labels or what the card says, ignoring case.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltered))]
    public partial string FilterText { get; set; } = string.Empty;

    public bool IsFiltered => !string.IsNullOrWhiteSpace(FilterText);

    public string? Error => Lists?.Error;

    /// <summary>The line above the targets when the profile marks no production environment, else null.</summary>
    public string? Warning => _connection.Profile.NoProductionWarning;

    public string Status => Lists?.Status ?? string.Empty;

    /// <summary>The line in place of the rows when the filter hides every target, else null.</summary>
    public string? NoMatchText => IsFiltered && _all.Count > 0 && Groups.Count == 0 ? "No deploy target matches the filter." : null;

    /// <summary>
    /// Whether the page is shown. Shown, it holds a lease on the targets (which starts them, polling every 30 s); hidden,
    /// it gives the lease back, and they stop when no other page holds one.
    /// </summary>
    public bool IsPageVisible
    {
        get => _lease is not null;
        set
        {
            if (value && _lease is null)
            {
                _lease = DeploymentLists.Acquire(_connection, _sync);
                _lease.IsPageVisible = true;
                _lease.Value.TargetsChanged += OnTargetsChanged;
                _lease.Value.PropertyChanged += OnListsChanged;
                if (_lease.Value.Value is not null)
                {
                    Apply(_lease.Value);
                }
            }
            else if (!value && _lease is { } lease)
            {
                lease.Value.TargetsChanged -= OnTargetsChanged;
                lease.Value.PropertyChanged -= OnListsChanged;
                _lease = null;
                lease.Dispose();
            }

            OnPropertyChanged(nameof(Lists));
            OnListsChanged(this, new PropertyChangedEventArgs(null));
        }
    }

    /// <summary>
    /// The environments' columns when the targets show as cards. Every target counts, also one the filter hides, so the
    /// columns stay where they are while filtering.
    /// </summary>
    public IReadOnlyList<string> Columns { get; }

    /// <summary>Whether the targets show as cards; the view says so when its width holds every column.</summary>
    [ObservableProperty]
    public partial bool ShowsCards { get; set; }

    /// <summary>Whose approval an approval is, for the cards' words; <see cref="ShowCards"/> after its answers changed.</summary>
    public Func<Guid, ApprovalWaitsFor> WaitsFor { get; set; } = _ => ApprovalWaitsFor.NotKnown;

    /// <summary>The rows in the order the page shows them, for j/k: cards by column.</summary>
    public IReadOnlyList<DeploymentTargetRowViewModel> VisibleRows() => [.. Groups.SelectMany(RowsOf)];

    /// <summary>
    /// How many of the <see cref="VisibleRows"/> the arrows Left (-1) and Right (+1) move among cards: to the app's next
    /// card, 0 at either end.
    /// </summary>
    public int StepsAside(int direction)
    {
        if (Detail.Selected is not { } selected || Groups.FirstOrDefault(g => g.Rows.Contains(selected)) is not { } group)
        {
            return 0;
        }

        var next = RowsOf(group).ToList().IndexOf(selected) + Math.Sign(direction);
        return next >= 0 && next < group.Rows.Count ? Math.Sign(direction) : 0;
    }

    /// <summary>
    /// The same for Up (-1) and Down (+1): to the next app's card in the same column, or the nearest one it has; the
    /// column aimed at is remembered while only these keys move the selection. 0 when there is no app that way.
    /// </summary>
    public int StepsToLine(int direction)
    {
        if (Detail.Selected is not { } selected)
        {
            return 0;
        }

        var at = Groups.ToList().FindIndex(g => g.Rows.Contains(selected)) + Math.Sign(direction);
        if (at < 0 || at >= Groups.Count)
        {
            return 0;
        }

        var column = ReferenceEquals(_line.Row, selected) ? _line.Column : selected.Column;
        var next = RowsOf(Groups[at]).MinBy(r => Math.Abs(r.Column - column))!;
        _line = (next, column);
        var rows = VisibleRows().ToList();
        return rows.IndexOf(next) - rows.IndexOf(selected);
    }

    /// <summary>Forgets the column Up and Down aim at: any other key or a click chose the card, even the same one.</summary>
    public void ForgetLine() => _line = default;

    /// <summary>Works out every card's words again; a filter, which matches them, is then applied again.</summary>
    public void ShowCards()
    {
        SetCards();
        if (IsFiltered && _loaded)
        {
            AfterChange();
        }
    }

    private void SetCards()
    {
        if (Lists is not { } lists)
        {
            return;
        }

        foreach (var row in _all)
        {
            row.ShowCard(lists.Now, WaitsFor, lists.Value?.IsCurrent != false);
        }
    }

    partial void OnShowsCardsChanged(bool value)
    {
        foreach (var group in Groups)
        {
            group.ShowsCards = value;
        }
    }

    private IEnumerable<DeploymentTargetRowViewModel> RowsOf(DeploymentAppGroup group) =>
        ShowsCards ? group.Rows.OrderBy(r => r.Column) : group.Rows;

    [RelayCommand]
    public void Refresh() => Lists?.RefreshNow();

    public Task WhenLoadedAsync() => Lists?.WhenLoadedAsync() ?? Task.CompletedTask;

    /// <summary>Whether <paramref name="name"/> is one of the panel's own selecting actions.</summary>
    public static bool IsSelectAction(string name) =>
        name.StartsWith(SelectAction, StringComparison.OrdinalIgnoreCase)
        && (name.Length == SelectAction.Length || name[SelectAction.Length] == ':');

    /// <summary>Starts <see cref="SelectAction"/> or an action on the selected target.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!IsSelectAction(name))
        {
            return Detail.StartAction(name);
        }

        var key = name.Length > SelectAction.Length ? name[(SelectAction.Length + 1)..].Trim() : null;
        var rows = VisibleRows();
        var row = key is null
            ? (rows.Count > 0 ? rows[0] : null)
            : rows.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return false;
        }

        Detail.Selection.SelectRow(row);
        return true;
    }

    public void Dispose()
    {
        IsPageVisible = false;
        Detail.Dispose();
    }

    /// <summary>Whether <paramref name="row"/> matches the filter <paramref name="text"/>: every word in its app, environment, labels or card (also shown as a row, so the width never changes what matches).</summary>
    public static bool Matches(DeploymentTargetRowViewModel row, string text)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var haystack = string.Join(' ', row.App, row.Environment, row.Current, row.Incoming, row.Failed, row.Card.Shown);
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(word => haystack.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    partial void OnFilterTextChanged(string value) => AfterChange(filterChanged: true);

    // A refresh applied: the rows are updated in place by key (new ones made, gone ones dropped), then shown.
    private void Apply(DeploymentLists lists)
    {
        var now = lists.Now;
        var all = new List<DeploymentTargetRowViewModel>(lists.Targets.Count);
        foreach (var target in lists.Targets)
        {
            var row = _rows.Get(target.Key, key => new DeploymentTargetRowViewModel(key));
            row.Update(target, now);
            row.Column = Columns.TakeWhile(c => !string.Equals(c, row.Environment, StringComparison.OrdinalIgnoreCase)).Count();
            row.RecordFetch(lists.Source.LastUpdated);
            all.Add(row);
        }

        _rows.Keep(all.Select(r => r.Key));
        _all = all;
        SetCards();
        _loaded = true;
        AfterChange();
    }

    // Once a whole refresh or a filter change is applied: the groups follow, then the selection is kept. A filter that
    // hides the selected target selects the first target shown, so the selection stays among the targets filtered.
    private void AfterChange(bool filterChanged = false)
    {
        var hadSelection = Detail.HasSelection;
        var text = FilterText;
        var shown = _all.Where(r => Matches(r, text)).ToList();
        var apps = shown.Select(r => r.App).Distinct(StringComparer.Ordinal).ToList();
        KeyedListDiffer.Apply(
            Groups,
            apps,
            group => group.App,
            app => app,
            app => new DeploymentAppGroup(app, Detail.Selection) { ShowsCards = ShowsCards, Columns = Columns.Count },
            (_, _) => { });
        foreach (var group in Groups)
        {
            var rows = shown.Where(r => r.App == group.App).ToList();
            KeyedListDiffer.Apply(group.Rows, rows, r => r.Key);
            TargetDeployments[] targets = [.. rows.Select(r => r.Target).OfType<TargetDeployments>()];
            group.Doing = DeploymentCard.Doing(targets);
            group.AlsoWaits = DeploymentCard.AlsoWaits(targets);
            var unknown = rows.SelectMany(r => r.Target?.UnknownRuns ?? []).DistinctBy(u => u.RunId).ToList();
            group.Note = unknown.Count switch
            {
                0 => null,
                1 => $"Whether run {unknown[0].RunId.ToString(System.Globalization.CultureInfo.InvariantCulture)} deployed is unknown: {unknown[0].Error}",
                var n => $"Whether {n.ToString(System.Globalization.CultureInfo.InvariantCulture)} runs deployed is unknown: their timelines could not be read.",
            };
        }

        OnPropertyChanged(nameof(NoMatchText));
        if (_loaded)
        {
            Detail.Selection.Keep();
            if (filterChanged && hadSelection && !Detail.HasSelection && shown.Count > 0)
            {
                Detail.Selection.Selected = shown[0];
            }
        }

        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnTargetsChanged(object? sender, EventArgs e)
    {
        if (Lists is { } lists)
        {
            Apply(lists);
        }
    }

    private void OnListsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
    }
}
