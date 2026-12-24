using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// What a work item's pane shows in its header, its row of buttons and its facts, and how its Overview is folded
/// (<see cref="WorkItemDetailViewModel.Top"/>). The actions, their checks and requests are the pane's.
/// </summary>
public sealed partial class WorkItemPaneTop : ObservableObject, IDisposable
{
    private readonly WorkItemDetailViewModel _pane;
    private readonly IWorkItemDetailHost _lists;
    private (int Id, WorkItemFacts Facts)? _read;
    private bool _settingsFailed;

    internal WorkItemPaneTop(WorkItemDetailViewModel pane, IWorkItemDetailHost lists)
    {
        _pane = pane;
        _lists = lists;
        pane.Selection.KeptRead.PropertyChanged += OnReadChanged;
        pane.Details.PropertyChanged += OnReadChanged;
        pane.Environments.PropertyChanged += OnEnvironmentsChanged;
    }

    /// <summary>The team's backlog settings (2 requests), which name the estimate's field: once per connection, when nothing read them.</summary>
    public SelectionLoad Settings { get; } = new();

    private WorkItemSnapshot? Item => _pane.Selected?.Snapshot;

    // Null for another project's item: it takes no action here, and the team's settings are not its own.
    private WorkItemSnapshot? OwnItem => _pane.OtherProjectNote is null ? Item : null;

    // What was read of this item; an older revision's stay until the new read replaces them.
    private WorkItemFacts? Facts => _read is { } read && read.Id == _pane.Selected?.Id ? read.Facts : null;

    private BacklogSizeFields? Sizes => OwnItem is null ? null : _pane.Backlog?.Sizes;

    private DateTimeOffset Now => (_pane.Services?.Time ?? TimeProvider.System).GetUtcNow();

    /// <summary>The pane is much older than the list it comes from, or the latest read of the list or of its texts failed.</summary>
    public bool IsReadOld
    {
        get
        {
            if (_pane.Selected is not { FetchedAt: { } read })
            {
                return false;
            }

            var (at, failed) = _lists.LastRead;
            var kept = _pane.Selection.KeptRead;
            return failed || kept.Failed || _pane.Details.Failed || (at - read > PaneAttention.OldAfter && !kept.IsLoading);
        }
    }

    // ---- The row of buttons ----

    /// <summary>Whether the first button is the state's: its type's states are known, and it is this project's.</summary>
    public bool OffersState => OwnItem is not null && _pane.Selected!.States.Count > 0;

    /// <summary>Without that button the header says the state.</summary>
    public bool ShowsStateInHeader => Item is not null && !OffersState;

    /// <summary>Every state of the type in workflow order, each in its colour; the current one is ticked.</summary>
    public IReadOnlyList<MenuEntry> States => !OffersState ? [] :
    [
        .. _pane.Selected!.States.Select(state =>
        {
            var option = _pane.StateOptions.FirstOrDefault(o => o.Name == state.Name);
            var colour = HexColour.Parse(state.Color);
            return new MenuEntry(state.Name, option?.Command)
            {
                Name = WorkItemActions.StatePrefix + state.Name,
                Keys = option?.Shortcut,
                Colour = colour,
                Status = colour is null ? WorkItemRules.Status(state.Category) : null,
                IsCurrent = option is null,
            };
        }),
    ];

    /// <summary>There is a state after this one.</summary>
    public bool OffersNext => OffersState && _pane.NextState is not null;

    public string NextText => $"Next: {_pane.NextState?.Name}";

    /// <summary>Assign to me is a button while nobody has the item; else it is in More.</summary>
    public bool OffersAssign => OwnItem is { AssignedTo: null };

    /// <summary>Move to sprint is a button while the item can be moved; else it is in More, which says why it cannot.</summary>
    public bool OffersMove => OffersChanges && _pane.MoveToSprintAction.CanRun;

    /// <summary>It is this project's, so it can be changed and commented on.</summary>
    public bool OffersChanges => OwnItem is not null;

    /// <summary>The pane's own lines of More.</summary>
    public IReadOnlyList<MenuEntry> More => Item is null ? [] :
    [
        .. OffersChanges && !OffersAssign ? [MenuEntry.For(_pane.AssignToMeAction)] : Array.Empty<MenuEntry>(),
        .. OffersChanges && !OffersMove ? [MenuEntry.For(_pane.MoveToSprintAction)] : Array.Empty<MenuEntry>(),
        .. _pane.HasClaude ? [new MenuEntry("Send to Claude…", _pane.SendToClaudeCommand) { Name = WorkItemDetailViewModel.SendToClaudeAction }] : Array.Empty<MenuEntry>(),
        MenuEntry.For(_pane.CopyIdAction),
        MenuEntry.For(_pane.CopyLinkAction),
        MenuEntry.For(_pane.OpenAction),
    ];

    /// <summary>Under the row: that another project's item is read-only here, that Edit is reading it, or why the state cannot change.</summary>
    public string? Reason => _pane.OtherProjectNote ?? _pane.Editing.Preparing ?? _pane.StateUnavailableReason;

    /// <summary>What needs attention first: the item's fields say it is somewhere the live check does not find it. Else null.</summary>
    public PaneAttention? Attention => _pane.Environments.Disagreements is { Count: > 0 } all
        ? PaneAttention.Of(StatusKind.Waiting, [.. all.Select(d => d.Text), $"{(all.Count == 1 ? "Field" : "Fields")}: {string.Join(", ", all.Select(d => d.Field))}"])
        : null;

    // ---- The facts: the list's first, so they stand still while the others are read ----

    /// <summary>Its own sprint, with the days left while it runs; an iteration that is no sprint of the team as its row says it.</summary>
    public string? Sprint
    {
        get
        {
            if (Item is not { } item)
            {
                return null;
            }

            var sprint = _lists.TeamSprints.FirstOrDefault(s => string.Equals(s.Path, item.IterationPath, StringComparison.OrdinalIgnoreCase));
            return sprint is null ? _pane.Selected!.Sprint : SprintPhaseRules.WithDaysLeft(sprint, SprintPhaseRules.Today(_pane.Services?.Time ?? TimeProvider.System));
        }
    }

    /// <summary>The parent, a link on the pane's cursor; null without one.</summary>
    public CursorItem? Parent => _pane.ParentLinks is [var parent, ..] ? parent : null;

    public string? NoParent => Item is not null && Parent is null ? "None" : null;

    /// <summary>The parent's type and id, under its title; null when only its id is known, which is then the link itself.</summary>
    public string? ParentNote => _pane.Selected is { ParentTitle.Length: > 0 } row ? row.ParentLabel : null;

    public string? Priority => Facts?.Priority;

    /// <summary>What the team calls the estimate; <c>Estimate</c> when no column of its backlog names the field.</summary>
    public string EstimateLabel => Sizes?.EstimateName ?? "Estimate";

    public string? Estimate => Facts?.NumberOf(Sizes?.Estimate);

    public string RemainingLabel => Sizes?.RemainingName ?? "Remaining work";

    public string? Remaining => Facts?.NumberOf(Sizes?.Remaining);

    public string? Area => Facts?.Area;

    /// <summary><c>Robin Sample, 14 Nov</c>.</summary>
    public string? Created => Who(Facts?.CreatedBy, Facts?.CreatedAt is { } at ? Day(Local(at)) : null);

    public string? CreatedToolTip => Whole(Facts?.CreatedAt);

    /// <summary><c>Ivo Sample, 2d ago</c>.</summary>
    public string? Changed => Who(Facts?.ChangedBy, Facts?.ChangedAt is { } at ? TimeText.Ago(at, Now) : null);

    public string? ChangedToolTip => Whole(Facts?.ChangedAt);

    /// <summary>The other facts are being read: the grid keeps room for them.</summary>
    public bool IsReadingFacts => Facts is null && _pane.Details.IsLoading;

    // ---- The Overview ----

    /// <summary>The project the work item was read in.</summary>
    public ActiveConnection Connection => _lists.Connection;

    /// <summary>What the children are called (<see cref="WorkItemChild.Heading"/>).</summary>
    public string ChildrenHeading => WorkItemChild.Heading(_pane.Selected?.PaneData?.Children);

    /// <summary>The long description is shown whole; remembered on the item's row.</summary>
    public bool IsDescriptionOpen
    {
        get => _pane.Selected?.IsDescriptionOpen == true;
        set
        {
            if (_pane.Selected is { } row && row.IsDescriptionOpen != value)
            {
                row.IsDescriptionOpen = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Whether the table of changes is open under the environments; kept across selections, as the tab is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChangesToggle))]
    public partial bool AreChangesOpen { get; set; }

    public string ChangesToggle => AreChangesOpen ? "Hide the changes" : "Show the changes";

    [RelayCommand]
    private void ToggleChanges() => AreChangesOpen = !AreChangesOpen;

    public void Dispose()
    {
        _pane.Selection.KeptRead.PropertyChanged -= OnReadChanged;
        _pane.Details.PropertyChanged -= OnReadChanged;
        _pane.Environments.PropertyChanged -= OnEnvironmentsChanged;
    }

    /// <summary>Reads the team's settings unless they are known. A failed read is not tried again before F5: the facts show without the estimate.</summary>
    internal void StartSettings()
    {
        if (_settingsFailed || Settings.IsLoading || OwnItem is null || _pane.Services is not { } services || _pane.Backlog?.Sizes is not null)
        {
            return;
        }

        var connection = _lists.Connection;
        Settings.Start(ct => TeamBacklog.TryEnsureAsync(connection, services.Time, ct), read =>
        {
            _settingsFailed = read is null;
            _pane.ActionsChanged();
        }, "Could not read the team's backlog settings");
    }

    /// <summary>F5: settings that could not be read are read again.</summary>
    internal void ReadSettingsAgain()
    {
        _settingsFailed = false;
        StartSettings();
    }

    /// <summary>Another item, or what is known of it changed.</summary>
    internal void Refresh() => OnPropertyChanged(string.Empty);

    /// <summary>A list was read again, or could not be: what counts from now moves on with its rows' ages.</summary>
    internal void RefreshRead()
    {
        OnPropertyChanged(nameof(IsReadOld));
        OnPropertyChanged(nameof(Changed));
        OnPropertyChanged(nameof(Sprint));
    }

    /// <summary>What was read of the selected item; null leaves what an earlier read of the same item said.</summary>
    internal void Show(WorkItemRowViewModel? row, WorkItemFacts? facts)
    {
        if (row is not null && facts is not null)
        {
            _read = (row.Id, facts);
        }

        Refresh();
    }

    private void OnReadChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(IsReadOld));
        OnPropertyChanged(nameof(IsReadingFacts));
    }

    private void OnEnvironmentsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkItemEnvironmentsPane.Disagreements))
        {
            OnPropertyChanged(nameof(Attention));
        }
    }

    private static string? Who(string? name, string? when) =>
        string.Join(", ", new[] { name, when }.Where(t => !string.IsNullOrEmpty(t))) is { Length: > 0 } text ? text : null;

    private string Day(DateTimeOffset at) => at.ToString(at.Year == Local(Now).Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);

    private string? Whole(DateTimeOffset? at) => at is { } time ? Local(time).ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) : null;

    private DateTimeOffset Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, (_pane.Services?.Time ?? TimeProvider.System).LocalTimeZone);
}
