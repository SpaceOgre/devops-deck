using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// The Releases page's list: one <see cref="ReleaseGroup"/> per shown sprint (<see cref="ReleaseSprints"/>,
/// <see cref="ReleaseGroups"/>) from the release data (<see cref="ReleaseLists"/>) and, when the profile has deploy targets,
/// the deployments (<see cref="DeploymentLists"/>, the Deployments slice's public contract) for the cells. Both are leased
/// only while the page is shown (<see cref="IsPageVisible"/>). A refresh of either updates the groups and rows in place by
/// key and keeps the selection. Earlier and later sprints open on demand (<see cref="ShowEarlier"/>,
/// <see cref="ShowLater"/>) from the data already read, and are put away again together (<see cref="HideEarlier"/>,
/// <see cref="HideLater"/>): neither reads anything. What was opened, and which groups show
/// all their versions (or the hotfixes without a deploy run), is kept by sprint id for the page's life. The head over the
/// list (<see cref="Head"/>) is worked out from the sprints shown by themselves, so what is opened never changes it.
/// Everything one refresh works out (the relevant sprints, phases, days left, the calendar, slipped releases, "not yet")
/// comes from one reading of the clock. With deploy
/// targets, no group is shown until they are read too (or failed), so a slipped release never pops in above the rows and
/// moves the selection. No Avalonia types.
/// </summary>
public sealed partial class ReleaseBoard : ObservableObject, IReleaseDetailHost, IDisposable
{
    private readonly SyncEngine _sync;
    private readonly HashSet<Guid> _opened = [];
    private readonly HashSet<Guid> _expanded = [];
    private readonly HashSet<Guid> _quiet = [];
    private HashSet<Guid> _drawn = [];
    private ShownSprints _shown = new([], 0, 0);
    private ConnectionShared<ReleaseLists>.Lease? _lease;
    private ConnectionShared<DeploymentLists>.Lease? _deployments;
    private readonly SettingsStore _settings;
    private readonly TagContext _tagging;
    private string? _tagged;

    /// <param name="connection">The active connection (its profile has <c>versioning</c>).</param>
    /// <param name="services">The app's services.</param>
    /// <param name="opener">Opens the pane's links beside; null: in the browser.</param>
    public ReleaseBoard(ActiveConnection connection, AppServices services, IItemOpener? opener = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Opener = opener;
        _sync = services.Sync;
        _settings = services.Settings;
        Environments = ReleaseAttempts.Environments(connection.Profile);
        Headers = [.. Environments.Select(e => new EnvironmentHeader(e, EnvironmentTone.Of(connection.Profile, e), EnvironmentTone.ColourOf(connection.Profile, e)))];
        _tagging = new TagContext(
            services.Actions, services.Launcher, services.DeployTargets, () => services.Connection.Now(connection), services.Connection.TokenAccess, services.Sync.Time,
            opening => services.DialogOpening = opening);
        Detail = new ReleaseDetailViewModel(this, services.Actions, services.Launcher, services.Clipboard, VisibleRows, _tagging);
        Head = new ReleaseHeadViewModel(services.Settings, Headers);
        Head.PropertyChanged += OnHeadPropertyChanged;
    }

    /// <summary>Raised after the groups' rows changed and the selection was kept.</summary>
    public event EventHandler? RowsChanged;

    public ActiveConnection Connection { get; }

    public IItemOpener? Opener { get; }

    public ReleaseDetailViewModel Detail { get; }

    /// <summary>What stands over the list: what comes next, and the calendar.</summary>
    public ReleaseHeadViewModel Head { get; }

    /// <summary>The relevant sprints, in order releasing, test, development.</summary>
    public ObservableCollection<ReleaseGroup> Groups { get; } = [];

    /// <summary>The environments where "now" is not said (<see cref="EnvironmentHistory.IsNowUnknown"/>).</summary>
    public IReadOnlySet<string> NowUnknown { get; private set; } = FrozenSet<string>.Empty;

    /// <summary>The environments a row has a cell for, in promotion order (none without deploy targets).</summary>
    public IReadOnlyList<string> Environments { get; }

    /// <summary>The cells' column headers: each environment's name in its badge tone.</summary>
    public IReadOnlyList<EnvironmentHeader> Headers { get; }

    /// <summary>The release data while the page is shown; null while it is hidden.</summary>
    public ReleaseLists? Lists => _lease?.Value;

    /// <summary>The deploy targets while the page is shown and the profile has some; else null.</summary>
    public DeploymentLists? TargetLists => _deployments?.Value;

    /// <summary>What the runs read say of the versions' deployments (empty without deploy targets).</summary>
    public VersionDeployments Deployments { get; private set; } = VersionDeployments.None;

    /// <summary>The one line in place of the groups when no tag matches the pattern, else null.</summary>
    public string? NoTagsText => Lists?.Value is { Tags.Count: 0 } && Connection.Profile.Versioning is { } versioning
        ? $"No version tag matches {versioning.Tag} on {versioning.Repository}."
        : null;

    /// <summary>The line when the tag list stopped at its cap, else null.</summary>
    public string? CutText => Lists?.Value?.MayHaveMoreTags == true
        ? "The repository has more tags than were read; the oldest are not shown."
        : null;

    /// <summary>Whether the data has loaded and no sprint is shown (none running or releasing, none opened).</summary>
    public bool ShowNoSprints => Lists?.Value is not null && !IsWaitingForDeployments && Groups.Count == 0;

    public string NoSprintText => SprintRhythm.Of(Connection.Profile).NoSprintText;

    /// <summary>Whether the groups wait for the deploy targets' first value (they are needed, not read, and not failed).</summary>
    public bool IsWaitingForDeployments => _deployments is not null && TargetLists is { Value: null, Error: null };

    /// <summary>
    /// What the page cannot tell about production (<see cref="ProductionAttempts.Why"/>: no environment marked production,
    /// none with a deployment read, or some not checked), once the deployments are read, or that they are refused; else null.
    /// </summary>
    [ObservableProperty]
    public partial string? ProductionText { get; private set; }

    /// <summary>Since when the runs read cover every environment the cells show, or null when some has none read.</summary>
    public DateTimeOffset? RunsReadSince { get; private set; }

    /// <summary>How many dated sprints start before the first one shown.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowEarlierCommand))]
    [NotifyPropertyChangedFor(nameof(CanShowEarlier))]
    public partial int MoreEarlier { get; private set; }

    /// <summary>How many dated sprints start after the last one shown.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowLaterCommand))]
    [NotifyPropertyChangedFor(nameof(CanShowLater))]
    public partial int MoreLater { get; private set; }

    /// <summary>What puts the opened earlier sprints away (<see cref="ShownSprints.HideEarlierText"/>), or null when none is open.</summary>
    [ObservableProperty]
    public partial string? HideEarlierText { get; private set; }

    /// <summary>The same for the later ones.</summary>
    [ObservableProperty]
    public partial string? HideLaterText { get; private set; }

    /// <summary>Whether an earlier sprint can be opened.</summary>
    public bool CanShowEarlier => MoreEarlier > 0;

    /// <summary>Whether a later sprint can be opened.</summary>
    public bool CanShowLater => MoreLater > 0;

    /// <summary>The release data's error, else the deployments' (the cells then show the last ones read).</summary>
    public string? Error => Lists?.Error ?? (TargetLists?.Error is { } error ? $"Could not read the deployments: {error}" : null);

    /// <summary>Whether the last read of either failed (<see cref="IReleaseDetailHost"/>).</summary>
    public bool IsReadFailed => Error is not null;

    public string Status => Lists?.Status ?? string.Empty;

    /// <summary>
    /// Whether the page is shown: shown, the board holds a lease on the release data and (with deploy targets) on the
    /// deployments; hidden, it gives them back, so they stop unless another page holds one.
    /// </summary>
    public bool IsPageVisible
    {
        get => _lease is not null;
        set
        {
            if (value && _lease is null)
            {
                _lease = ReleaseLists.Acquire(Connection, _sync);
                _lease.IsPageVisible = true;
                _lease.Value.Changed += OnListsChanged;
                _lease.Value.PropertyChanged += OnSourcePropertyChanged;
                FollowDeployments(_settings.Current);
                _settings.Changed += OnSettingsChanged;
                Apply(contents: true);
            }
            else if (!value && _lease is { } lease)
            {
                lease.Value.Changed -= OnListsChanged;
                lease.Value.PropertyChanged -= OnSourcePropertyChanged;
                _lease = null;
                lease.Dispose();
                _settings.Changed -= OnSettingsChanged;
                ReleaseDeployments();
            }

            OnPropertyChanged(nameof(Lists));
            OnPropertyChanged(nameof(Error));
            OnPropertyChanged(nameof(Status));
        }
    }

    // The page needs the deploy targets, and Azure DevOps refuses the runs they are read from.
    private bool AreDeploymentsLeftOut(AppSettings settings) =>
        ReleaseAttempts.NeedsDeployments(Connection) && DeploymentsFeature.IsLeftOut(settings, Connection.Key);

    // Holds the lease on the deploy targets while the page needs them and they may be read. Whether that changed.
    private bool FollowDeployments(AppSettings settings)
    {
        var wanted = ReleaseAttempts.NeedsDeployments(Connection) && !DeploymentsFeature.IsLeftOut(settings, Connection.Key);
        if (wanted == _deployments is not null)
        {
            return false;
        }

        if (!wanted)
        {
            ReleaseDeployments();
            return true;
        }

        _deployments = DeploymentLists.Acquire(Connection, _sync);
        _deployments.IsPageVisible = true;
        _deployments.Value.TargetsChanged += OnTargetsChanged;
        _deployments.Value.PropertyChanged += OnSourcePropertyChanged;
        return true;
    }

    private void ReleaseDeployments()
    {
        if (_deployments is { } deployments)
        {
            deployments.Value.TargetsChanged -= OnTargetsChanged;
            deployments.Value.PropertyChanged -= OnSourcePropertyChanged;
            _deployments = null;
            deployments.Dispose();
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (FollowDeployments(settings))
        {
            Apply(contents: true);
            OnPropertyChanged(nameof(Error));
        }
    }

    /// <summary>The rows in the order the page shows them, for j/k.</summary>
    public IReadOnlyList<ReleaseRowViewModel> VisibleRows() => [.. Groups.SelectMany(g => g.Rows.Concat(g.HotfixRows))];

    /// <summary>Opens the nearest sprint not shown before the first relevant one; reads nothing (the sprints and tags are already read).</summary>
    [RelayCommand(CanExecute = nameof(CanShowEarlier))]
    public void ShowEarlier()
    {
        // Worked out again first, so the sprint opened is the nearest one by today's clock, not by the last refresh's.
        Apply(contents: false);
        if (_shown.NextEarlier is { } id && _opened.Add(id))
        {
            Apply(contents: false);
        }
    }

    /// <summary>Opens the nearest sprint not shown after the last relevant one; reads nothing.</summary>
    [RelayCommand(CanExecute = nameof(CanShowLater))]
    public void ShowLater()
    {
        // Worked out again first, so the sprint opened is the nearest one by today's clock, not by the last refresh's.
        Apply(contents: false);
        if (_shown.NextLater is { } id && _opened.Add(id))
        {
            Apply(contents: false);
        }
    }

    /// <summary>Puts away every sprint opened before the relevant ones, and nothing else.</summary>
    [RelayCommand]
    public void HideEarlier() => Hide(shown => shown.OpenedEarlier);

    /// <summary>Puts away every sprint opened after the relevant ones, and nothing else.</summary>
    [RelayCommand]
    public void HideLater() => Hide(shown => shown.OpenedLater);

    private void Hide(Func<ShownSprints, OpenedSprints> side)
    {
        // Worked out again first, as for opening one: which side a sprint is on goes by today's clock.
        Apply(contents: false);
        _opened.ExceptWith(side(_shown).Ids);
        Apply(contents: false);
    }

    /// <summary>Shows every version of a sprint's group, until <see cref="ShowFewerOf"/> (also after the group goes and comes back).</summary>
    public void ShowAllOf(Guid sprintId)
    {
        if (_expanded.Add(sprintId))
        {
            Apply(contents: false);
        }
    }

    /// <summary>Shows only the newest versions of a sprint's group again.</summary>
    public void ShowFewerOf(Guid sprintId)
    {
        if (_expanded.Remove(sprintId))
        {
            Apply(contents: false);
        }
    }

    /// <summary>Shows a sprint's hotfixes without a deploy run, or folds them into their one line again.</summary>
    public void ToggleQuietOf(Guid sprintId)
    {
        if (!_quiet.Remove(sprintId))
        {
            _quiet.Add(sprintId);
        }

        Apply(contents: false);
    }

    /// <summary>Whether a sprint's group shows its hotfixes without a deploy run.</summary>
    public bool ShowsQuiet(Guid sprintId) => _quiet.Contains(sprintId);

    /// <summary>
    /// Shows the group that holds a version behind its "Show N older" (so <c>select-version</c> and a link can select it);
    /// false when no group holds it.
    /// </summary>
    public bool Reveal(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Groups.FirstOrDefault(g => g.Holds(name)) is not { } group)
        {
            return false;
        }

        if (group.HoldsQuiet(name))
        {
            _quiet.Add(group.SprintId);
            Apply(contents: false);
        }

        ShowAllOf(group.SprintId);
        return true;
    }

    /// <summary>Whether a sprint's group shows all its versions.</summary>
    public bool ShowsAll(Guid sprintId) => _expanded.Contains(sprintId);

    [RelayCommand]
    public void Refresh()
    {
        Lists?.RefreshAll();
        TargetLists?.RefreshNow();
    }

    /// <summary>Completes once the release data and the deployments have loaded (at once while the page is hidden).</summary>
    public Task WhenLoadedAsync() => Task.WhenAll(Lists?.WhenLoadedAsync() ?? Task.CompletedTask, TargetLists?.WhenLoadedAsync() ?? Task.CompletedTask);

    public void Dispose()
    {
        IsPageVisible = false;
        Detail.Dispose();
    }

    /// <summary>"New tag…": the dialog on the main branch, with the version that comes next there.</summary>
    [RelayCommand]
    private async Task NewTagAsync()
    {
        // The one it was made for, also when another is chosen while the dialog is prepared.
        var connection = Connection;
        if (await TagVersion.CreateAsync(_tagging, connection, Lists, null, ShowTagged) is { } request)
        {
            await _tagging.Actions.RunAsync(request.On(connection));
        }
    }

    /// <inheritdoc />
    public void ShowTagged(string? name)
    {
        _tagged = name;
        Refresh();
    }

    /// <summary>Selects a version's row, also one behind its group's "Show N older"; false when the page does not have it.</summary>
    public bool Select(string name)
    {
        ReleaseRowViewModel? Row() => VisibleRows().FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        if ((Row() ?? (Reveal(name) ? Row() : null)) is not { } row)
        {
            return false;
        }

        Detail.Selection.SelectRow(row);
        return true;
    }

    // The version that was just tagged, once the tags that were read have it.
    private void SelectTagged(ReleaseData data)
    {
        if (_tagged is { } name && data.Tags.Any(t => t.Name == name))
        {
            _tagged = null;
            Select(name);
        }
    }

    // The groups follow the release data and the deployments, updated in place by key.
    private void Apply(bool contents)
    {
        if (Lists is not { Value: { } data } lists || Connection.Profile.Versioning is not { } versioning)
        {
            return;
        }

        if (IsWaitingForDeployments)
        {
            OnPropertyChanged(nameof(ShowNoSprints));
            return;
        }

        Deployments = VersionDeployments.Of(TargetLists?.Targets ?? [], Connection.Profile);
        var deploymentsRead = TargetLists?.Value is not null;
        var coverage = Deployments.Coverage!;
        RunsReadSince = Environments.Count > 0 && Environments.All(e => coverage.SinceOf(e) is not null)
            ? Environments.Max(e => coverage.SinceOf(e)!.Value)
            : null;
        var production = deploymentsRead ? ProductionAttempts.Of(Connection.Profile, Environments, Deployments.Attempts) : null;
        ProductionText = AreDeploymentsLeftOut(_settings.Current)
            ? "Where each version is deployed is not known: Azure DevOps refused to show the runs."
            : production?.Why;

        // One reading of the clock for everything below.
        var local = _sync.Time.GetLocalNow();
        var now = local.ToUniversalTime();
        var today = DateOnly.FromDateTime(local.DateTime);
        var rhythm = SprintRhythm.Of(Connection.Profile);
        var shown = _shown = ReleaseSprints.Shown(
            lists.SprintDates,
            SprintPhaseRules.Relevant(data.Sprints, today, rhythm),
            lists.SprintVersions,
            data.Tags,
            production,
            today,
            rhythm.ReleasingDays ?? 0,
            _opened);
        // The head is drawn from the sprints the page shows by itself.
        var own = _opened.Count == 0 ? shown : ReleaseSprints.Shown(
            lists.SprintDates,
            SprintPhaseRules.Relevant(data.Sprints, today, rhythm),
            lists.SprintVersions,
            data.Tags,
            production,
            today,
            rhythm.ReleasingDays ?? 0);
        var ownSections = ReleaseGroups.Build(
            own.Sprints, lists.SprintVersions, data.Tags, Environments, Deployments, versioning, deploymentsRead, production, now);
        var counted = ReleaseAttempts.Counted(Connection.Profile).Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _drawn = [.. ownSections.Select(s => s.Sprint.Sprint.Id)];
        List<TargetDeployments> targets = [.. (TargetLists?.Targets ?? []).Where(t => counted.Contains(t.Target.Key))];
        NowUnknown = targets.Where(EnvironmentHistory.IsNowUnknown).Select(t => t.Target.Environment).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Head.Update(
            ReleaseHead.Of(
                ownSections, versioning, today, Connection.Profile.IsProduction, Connection.Profile.EnvironmentList.Any(e => e.Production)),
            ReleaseCalendar.Of(ownSections, Environments, targets, versioning, now, _sync.Time.LocalTimeZone));
        MoreEarlier = shown.MoreEarlier;
        MoreLater = shown.MoreLater;
        HideEarlierText = shown.HideEarlierText;
        HideLaterText = shown.HideLaterText;
        var sections = ReleaseGroups.Build(
            shown.Sprints, lists.SprintVersions, data.Tags, Environments, Deployments, versioning, deploymentsRead, production, now);
        KeyedListDiffer.ApplyRows(
            Groups,
            sections,
            group => group.SprintId,
            section => section.Sprint.Sprint.Id,
            id => new ReleaseGroup(id, Detail, Headers, this),
            (group, section) => group.Update(section, versioning, today));
        ShowDates();
        foreach (var row in VisibleRows())
        {
            row.RecordFetch(lists.Source.LastUpdated);
            row.RecordFetch(TargetLists?.Source.LastUpdated);
        }

        OnPropertyChanged(nameof(NoTagsText));
        OnPropertyChanged(nameof(CutText));
        OnPropertyChanged(nameof(ShowNoSprints));
        Detail.Selection.Keep();
        if (contents)
        {
            Detail.RefreshContents();
        }
        else
        {
            Detail.RefreshEnvironments();
        }

        SelectTagged(data);
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    // A sprint's dates are on its group only where the calendar over the list does not draw them.
    private void ShowDates()
    {
        foreach (var group in Groups)
        {
            group.ShowsDates = Head.IsFolded || !_drawn.Contains(group.SprintId);
        }
    }

    private void OnHeadPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReleaseHeadViewModel.IsFolded))
        {
            ShowDates();
        }
    }

    private void OnListsChanged(object? sender, EventArgs e) => Apply(contents: true);

    private void OnTargetsChanged(object? sender, EventArgs e) => Apply(contents: false);

    private void OnSourcePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
        Detail.Top.RefreshRead();

        // The deploy targets failed before their first value: show the groups without cells rather than wait.
        if (e.PropertyName == nameof(DeploymentLists.Error) && sender == TargetLists && TargetLists is { Value: null, Error: not null } && Groups.Count == 0)
        {
            Apply(contents: true);
        }
    }
}

/// <summary>A cells column's header: the environment's name in its badge tone.</summary>
/// <param name="Name">The environment.</param>
/// <param name="Tone">Its tone (<see cref="EnvironmentTone"/>).</param>
/// <param name="Colour">The profile's colour for an environment without a token (a dot beside the badge), else null.</param>
public sealed record EnvironmentHeader(string Name, BadgeTone Tone, HexColour? Colour = null)
{
    public bool HasColour => Colour is not null;
}

/// <summary>
/// One shown sprint on the Releases page: its header (<c>Sprint 23 · v2.8</c>, its phase, days left and the cells'
/// environments), the line under it where the calendar does not draw the sprint (freeze and expected Prod, with ISO
/// weeks), a slipped release's note, its version rows and its hotfixes on older lines, each diffed in place by key, the
/// newest <see cref="ReleaseGroups.ShownTags"/> of each until "Show N older". Hotfixes on older lines that no deploy run
/// went out from are folded into one line.
/// </summary>
public sealed partial class ReleaseGroup(Guid sprintId, ReleaseDetailViewModel detail, IReadOnlyList<EnvironmentHeader> headers, ReleaseBoard? board = null) : ObservableObject
{
    private ReleaseSection? _section;
    private Shared.Profiles.VersioningSettings? _versioning;
    private bool _showsAll;
    private DateOnly _today;

    public Guid SprintId { get; } = sprintId;

    /// <summary>The selection every group's list binds to.</summary>
    public ReleaseDetailViewModel Detail { get; } = detail;

    public IReadOnlyList<EnvironmentHeader> Headers { get; } = headers;

    /// <summary>Whether the header names the environments: only over rows with cells.</summary>
    [ObservableProperty]
    public partial bool HasHeaders { get; private set; }

    /// <summary>The line's tags (the newest <see cref="ReleaseGroups.ShownTags"/> until all are shown), then the next version.</summary>
    public ObservableCollection<ReleaseRowViewModel> Rows { get; } = [];

    /// <summary>Patches of older lines tagged during the sprint (the newest <see cref="ReleaseGroups.ShownTags"/> until all are shown).</summary>
    public ObservableCollection<ReleaseRowViewModel> HotfixRows { get; } = [];

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The header's words: <c>Sprint 24 · v2.9 expected</c>.</summary>
    [ObservableProperty]
    public partial string Heading { get; private set; } = string.Empty;

    /// <summary>The phase, in its colour; null without one.</summary>
    [ObservableProperty]
    public partial string? PhaseText { get; private set; }

    /// <summary>Which colour <see cref="PhaseText"/> has; null: none (ended and planned).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDevelopment), nameof(IsTest), nameof(IsRelease))]
    public partial CalendarPhase? Phase { get; private set; }

    public bool IsDevelopment => Phase == CalendarPhase.Development;

    public bool IsTest => Phase == CalendarPhase.Test;

    public bool IsRelease => Phase == CalendarPhase.Release;

    [ObservableProperty]
    public partial string? DaysLeftText { get; private set; }

    [ObservableProperty]
    public partial string? DatesLine { get; private set; }

    /// <summary>Whether <see cref="DatesLine"/> shows: the calendar does not draw the sprint, or is folded away.</summary>
    [ObservableProperty]
    public partial bool ShowsDates { get; set; }

    [ObservableProperty]
    public partial string? EmptyText { get; private set; }

    /// <summary>A slipped release's line, else null.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    [ObservableProperty]
    public partial bool HasHotfixes { get; private set; }

    /// <summary>The line that opens or folds the hotfixes without a deploy run; null without any.</summary>
    [ObservableProperty]
    public partial string? QuietText { get; private set; }

    /// <summary>How many rows "Show N older" would add (0: nothing hidden).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMore), nameof(HasMoreOrFewer), nameof(MoreText))]
    public partial int Hidden { get; private set; }

    public bool HasMore => Hidden > 0;

    /// <summary>Whether the older rows are shown and can be hidden again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMoreOrFewer), nameof(MoreText))]
    public partial bool HasFewer { get; private set; }

    /// <summary>Whether the button under the rows is there: one button for both, so it keeps the focus.</summary>
    public bool HasMoreOrFewer => HasMore || HasFewer;

    /// <summary><c>Show 4 older versions</c>, and once they are shown <c>Show fewer versions</c>.</summary>
    public string MoreText => HasFewer ? ReleaseGroups.FewerText : ReleaseGroups.OlderText(Hidden);

    /// <summary>Whether every row is shown (after "Show N older", until "Show fewer"; kept by the board for the sprint, so it outlives this group).</summary>
    public bool ShowsAll => _showsAll || board?.ShowsAll(SprintId) == true;

    /// <summary>Shows the older versions, or hides them again once they are shown.</summary>
    [RelayCommand]
    public void ShowMoreOrFewer()
    {
        if (board is not null)
        {
            if (HasFewer)
            {
                board.ShowFewerOf(SprintId);
            }
            else
            {
                board.ShowAllOf(SprintId);
            }

            return;
        }

        _showsAll = !HasFewer;
        if (_section is { } section && _versioning is { } versioning)
        {
            ApplyRows(section, versioning);
        }
    }

    /// <summary>Opens the hotfixes without a deploy run, or folds them again.</summary>
    [RelayCommand]
    public void ToggleQuiet() => board?.ToggleQuietOf(SprintId);

    /// <summary>Whether <paramref name="name"/> is a hotfix without a deploy run that is folded away.</summary>
    public bool HoldsQuiet(string name) =>
        _section is { } section && board?.ShowsQuiet(SprintId) != true
        && section.Hotfixes.Any(e => IsQuiet(e) && string.Equals(e.Tag!.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a row of the group, shown or behind "Show N older", is the version <paramref name="name"/>.</summary>
    public bool Holds(string name) =>
        _section is { } section && section.Entries.Concat(section.Hotfixes).Any(e =>
            e.Tag is { } tag && string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase));

    public void Update(ReleaseSection section, Shared.Profiles.VersioningSettings versioning, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(section);
        _section = section;
        _versioning = versioning;
        Title = ReleaseGroups.Title(section, versioning);
        DatesLine = ReleaseGroups.DatesLine(section);
        Heading = section.Version?.Line is { } line
            ? $"{section.Sprint.Sprint.Name} · {ReleaseGroups.LineName(versioning, line)}{(section.Version.IsExpected ? " expected" : string.Empty)}"
            : section.Sprint.Sprint.Name;
        PhaseText = section.Sprint.PhaseName;
        Phase = section.Sprint.Phase switch
        {
            ReleasePhase.Development => CalendarPhase.Development,
            ReleasePhase.Test or ReleasePhase.NotOnProduction => CalendarPhase.Test,
            ReleasePhase.Releasing => CalendarPhase.Release,
            ReleasePhase.Running or ReleasePhase.Ended or ReleasePhase.Planned => null,
        };
        DaysLeftText = section.Sprint.DaysLeftText;
        Note = section.Note;
        _today = today;
        ApplyRows(section, versioning);
        HasHeaders = Headers.Count > 0 && section.Entries.Concat(section.Hotfixes).Any(e => e.Cells.Count > 0);
        EmptyText = ReleaseGroups.EmptyText(section, versioning);
    }

    private void ApplyRows(ReleaseSection section, Shared.Profiles.VersioningSettings versioning)
    {
        var sprint = section.Sprint.Sprint.Name;
        var tags = section.Entries.Where(e => e.Tag is not null).ToList();
        var next = section.Entries.Where(e => e.Tag is null);
        var selected = Detail.Selected?.Key;
        var shownTags = ShowsAll ? tags : Newest(tags, selected);
        var loud = section.Hotfixes.Where(e => !IsQuiet(e)).ToList();
        var quiet = section.Hotfixes.Where(IsQuiet).ToList();
        var shownLoud = ShowsAll ? loud : Newest(loud, selected);
        var showsQuiet = board?.ShowsQuiet(SprintId) == true;
        var shownHotfixes = section.Hotfixes.Where(e => IsQuiet(e) ? showsQuiet || e.Key == selected : shownLoud.Contains(e)).ToList();
        Hidden = tags.Count - shownTags.Count + loud.Count - shownLoud.Count;
        HasFewer = ShowsAll && (tags.Count > ReleaseGroups.ShownTags || loud.Count > ReleaseGroups.ShownTags);
        var newest = tags.Count > 0 ? tags[0].Key : null;
        Diff(Rows, [.. shownTags, .. next], section, versioning, newest);
        Diff(HotfixRows, shownHotfixes, section, versioning, null);
        HasHotfixes = HotfixRows.Count > 0;
        QuietText = quiet.Count switch
        {
            0 => null,
            1 when showsQuiet => "Hide the hotfix without a deploy run",
            _ when showsQuiet => "Hide the hotfixes without a deploy run",
            1 => $"Show {quiet[0].Tag!.Name}, no deploy run",
            var count => $"Show {count} hotfixes on older lines, no deploy run",
        };
    }

    // A hotfix on an older line that the runs read say no deploy run went out from.
    private static bool IsQuiet(ReleaseEntry entry) => entry is { Tag: not null, RunNews: RunNews.Never };

    // The newest ShownTags, and the selected row when it is older (a new tag never pushes the selection out of sight).
    private static List<ReleaseEntry> Newest(IReadOnlyList<ReleaseEntry> entries, string? selected) =>
        [.. entries.Where((e, i) => i < ReleaseGroups.ShownTags || e.Key == selected)];

    private void Diff(
        ObservableCollection<ReleaseRowViewModel> rows, IReadOnlyList<ReleaseEntry> entries, ReleaseSection section, Shared.Profiles.VersioningSettings versioning, string? newest) =>
        KeyedListDiffer.ApplyRows(
            rows,
            entries,
            row => row.Key,
            entry => entry.Key,
            key => new ReleaseRowViewModel(key),
            (row, entry) =>
            {
                var edge = ReleaseRowMarks.Edge(entry, section, entry.Key == newest, environment => board?.Connection.Profile.IsProduction(environment) == true);
                row.Update(entry, section.Sprint.Sprint.Name, versioning, new ReleaseRowContext(
                    edge, ReleaseRowMarks.Metadata(entry, edge, section, _today), Headers, board?.NowUnknown ?? FrozenSet<string>.Empty));
            });
}
