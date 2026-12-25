using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Settings › Pages: the rail's pages and home's blocks, each with a switch and Move up and Move down, the page the app
/// starts on (shown on General), and Reset to default. Everything is saved at once in <c>settings.json</c>; the shell follows the settings.
/// </summary>
public sealed partial class PagesViewModel : ObservableObject
{
    /// <summary><c>--action page:&lt;key&gt;:on|off|up|down|anyway|leave-out</c>.</summary>
    public const string PageActionPrefix = "page:";

    /// <summary><c>--action block:&lt;key&gt;:on|off|up|down|anyway|leave-out</c> (a block of home).</summary>
    public const string BlockActionPrefix = "block:";

    /// <summary><c>--action start:&lt;key&gt;</c> sets "Start on".</summary>
    public const string StartActionPrefix = "start:";

    /// <summary><c>--action reset-pages</c> is "Reset to default".</summary>
    public const string ResetActionName = "reset-pages";

    /// <summary><c>--action check-access</c> is "Check again".</summary>
    public const string CheckActionName = "check-access";

    private readonly AppServices _services;
    private readonly FeatureRegistry _registry;
    private bool _reading;

    public PagesViewModel(AppServices services, FeatureRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(registry);
        _services = services;
        _registry = registry;
        Access = services.Access;
        Read();
    }

    /// <summary>What Azure DevOps refuses, and its "Check again".</summary>
    public AccessKeeper Access { get; }

    /// <summary>Whether anything is refused, left out or shown anyway: "Check again" is there.</summary>
    [ObservableProperty]
    public partial bool HasRefusals { get; private set; }

    /// <summary>What Azure DevOps refused, also what no row on this tab shows, and when it is asked again.</summary>
    [ObservableProperty]
    public partial string RefusedText { get; private set; } = string.Empty;

    [RelayCommand]
    public void CheckAgain() => _ = Access.CheckAsync();

    /// <summary>Raised after a row's own Move button or key moved it, so the view keeps the focus on that row.</summary>
    public event EventHandler<RowMovedEventArgs>? RowMoved;

    /// <summary>Every page the user can order, in their order.</summary>
    public ObservableCollection<PlaceRow> Pages { get; } = [];

    /// <summary>Home's blocks, in the user's order.</summary>
    public ObservableCollection<PlaceRow> Blocks { get; } = [];

    /// <summary>The pages that exist and are on: what the app can start on.</summary>
    public ObservableCollection<StartChoice> StartChoices { get; } = [];

    /// <summary>The page the app starts on (the first that is on when the chosen one is not).</summary>
    [ObservableProperty]
    public partial StartChoice? SelectedStart { get; set; }

    public bool HasStartChoices => StartChoices.Count > 0;

    /// <summary>The line under "Start on": what happens with every page off, else null.</summary>
    public string? StartNote => HasStartChoices ? null : "Every page is off: the app starts on Settings.";

    [RelayCommand]
    public void Reset() => _ = _services.Settings.Update(s => s with
    {
        Pages = null,
        MergeQueue = s.MergeQueueOptions with { ShowPage = true },
        PipelineRuns = s.PipelineRunOptions with { FailedRunDays = PipelineRunSettings.DefaultFailedRunDays },
    });

    /// <summary>Reads the rows again from the settings and the connection, updating them in place.</summary>
    public void Read()
    {
        var settings = _services.Settings.Current;
        IReadOnlyList<ActiveConnection> projects = _services.Connection.Projects;
        _reading = true;
        try
        {
            var pages = _registry.OrderedPages().Where(p => p.IsListed).ToList();
            Sync(Pages, [.. pages.Select(p => p.Key)], key =>
            {
                var page = _registry.FindPage(key)!;
                return new PlaceRow(key, page.Title, page.IconKey, SetPage, (row, delta) => MovePage(row.Key, delta), OnMoved);
            });
            foreach (var row in Pages)
            {
                var page = _registry.FindPage(row.Key)!;
                List<ActiveConnection> having = [.. projects.Where(page.AvailableFor)];
                var needs = page.Needs ?? "something this connection does not have";
                row.IsAvailable = projects.Count == 0 ? page.AvailableFor(null) : having.Count > 0;
                row.IsOn = page.SwitchedOnIn(settings);
                row.Note = !row.IsAvailable ? $"Needs {needs}."
                    : having.Count < projects.Count ? $"Not in {WordText.Join([.. projects.Except(having).Select(p => p.Project)])}: needs {needs}."
                    : null;
                ReadAccess(row, AccessSettings.PageKey(page.Key), page.Area, having);
            }

            Sync(Blocks, HomeBlocks.Ordered(settings.PageOptions), key =>
            {
                var block = HomeBlocks.All.First(b => b.Key == key);
                var runs = key == HomeBlocks.Runs;
                return new PlaceRow(key, block.Title, block.IconKey, SetBlock, (row, delta) => MoveBlock(row.Key, delta), OnMoved)
                {
                    RunDayChoices = runs ? RunDays : [],
                    SetRunDays = runs ? SetRunDays : null,
                };
            });
            foreach (var row in Blocks)
            {
                row.IsAvailable = true;
                row.IsOn = !settings.PageOptions.IsBlockOff(row.Key);
                row.Note = null;
                ReadAccess(row, AccessSettings.BlockKey(row.Key), HomeBlocks.All.First(b => b.Key == row.Key).Area, projects);
                if (row.HasRunDays)
                {
                    row.SelectedRunDays = row.RunDayChoices.First(c => c.Days == settings.PipelineRunOptions.FailedDays);
                }
            }

            var refused = projects.Select(p => (p.Project, Access.Of(p).Areas)).Where(p => p.Areas.Count > 0).ToList();
            HasRefusals = refused.Count > 0;
            RefusedText = HasRefusals
                ? $"Azure DevOps refused to show {WordText.Join([.. refused.Select(p => WordText.Join([.. p.Areas.Select(a => a.Refused)]) + (projects.Count > 1 ? $" in {p.Project}" : string.Empty))])}. It is asked again at each start, so new access shows by itself."
                : string.Empty;
            var choices = _registry.OrderedPages().Where(p => p.IsListed && (projects.Count == 0 ? _registry.IsAvailable(p, null) : projects.Any(of => _registry.IsAvailable(p, of)))).Select(p => new StartChoice(p.Key, p.Title)).ToList();
            if (!choices.SequenceEqual(StartChoices))
            {
                StartChoices.Clear();
                foreach (var choice in choices)
                {
                    StartChoices.Add(choice);
                }

                OnPropertyChanged(nameof(HasStartChoices));
                OnPropertyChanged(nameof(StartNote));
            }

            // The page chosen, also while the project shown does not have it.
            var start = _registry.StartPage(_services.Shown.Connection);
            SelectedStart = StartChoices.FirstOrDefault(c => string.Equals(c.Key, settings.PageOptions.Start, StringComparison.OrdinalIgnoreCase))
                ?? StartChoices.FirstOrDefault(c => c.Key == start);

            // The drop-down forgets its selection while its items change: announce it again.
            OnPropertyChanged(nameof(SelectedStart));
        }
        finally
        {
            _reading = false;
        }
    }

    // Says why a row the user has on is left out, or that it shows although it is refused, and in which of several projects.
    // The switch stays the user's own. The button is for every project that refuses it.
    private void ReadAccess(PlaceRow row, string place, AccessArea? area, IReadOnlyList<ActiveConnection> having)
    {
        var refused = !row.IsOn ? [] : having.Select(p => (Project: p, At: Access.Of(p).RefusedAt(area))).Where(p => p.At is not null).ToList();
        var leftOut = refused.Where(p => !Access.Of(p.Project).IsShownAnyway(place)).ToList();
        row.IsLeftOut = leftOut.Count > 0;
        row.IsShownAnyway = refused.Count > 0 && leftOut.Count == 0;
        row.HasSwitch = leftOut.Count == 0 || leftOut.Count < having.Count;
        row.ShowAnyway = shown =>
        {
            foreach (var (project, _) in refused)
            {
                Access.ShowAnyway(project.Key, place, shown);
            }
        };

        var told = row.IsLeftOut ? leftOut : refused;
        if (told.Count > 0)
        {
            var where = _services.Connection.Projects.Count > 1 ? $" in {WordText.Join([.. told.Select(p => p.Project.Project)])}" : string.Empty;
            var why = $"Azure DevOps refused to show {area!.Refused}{where} ({Access.TimeOf(told.Max(p => p.At!.Value))})";
            var missing = row.Note is { } note ? $"{note} " : string.Empty;
            row.Note = missing + (row.IsLeftOut ? $"Left out: {why}" : $"Shown anyway: {why}");
        }
    }

    /// <summary>The <c>--action</c> names of the tab; false for another name, an unknown key or a change that cannot be made.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (string.Equals(name, ResetActionName, StringComparison.OrdinalIgnoreCase))
        {
            Reset();
            return true;
        }

        if (string.Equals(name, CheckActionName, StringComparison.OrdinalIgnoreCase))
        {
            CheckAgain();
            return HasRefusals;
        }

        if (name.StartsWith(StartActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var choice = StartChoices.FirstOrDefault(c => string.Equals(c.Key, name[StartActionPrefix.Length..], StringComparison.OrdinalIgnoreCase));
            if (choice is null)
            {
                return false;
            }

            SetStart(choice.Key);
            return true;
        }

        var parts = name.Split(':');
        if (parts.Length != 3)
        {
            return false;
        }

        var rows = string.Equals(parts[0] + ":", PageActionPrefix, StringComparison.OrdinalIgnoreCase) ? Pages
            : string.Equals(parts[0] + ":", BlockActionPrefix, StringComparison.OrdinalIgnoreCase) ? Blocks
            : null;
        if (rows?.FirstOrDefault(r => string.Equals(r.Key, parts[1], StringComparison.OrdinalIgnoreCase)) is not { } row)
        {
            return false;
        }

        switch (parts[2].ToUpperInvariant())
        {
            case "ON" or "OFF" when row.IsAvailable:
                row.IsOn = string.Equals(parts[2], "on", StringComparison.OrdinalIgnoreCase);
                return true;
            case "ANYWAY" when row.IsLeftOut:
                row.ShowAnywayNow();
                return true;
            case "LEAVE-OUT" when row.IsShownAnyway:
                row.LeaveOut();
                return true;
            case "UP" when row.CanMoveUp:
                row.MoveUp();
                return true;
            case "DOWN" when row.CanMoveDown:
                row.MoveDown();
                return true;
            default:
                return false;
        }
    }

    public static bool IsAction(string name) =>
        name is not null && (name.StartsWith(PageActionPrefix, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(BlockActionPrefix, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(StartActionPrefix, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, CheckActionName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, ResetActionName, StringComparison.OrdinalIgnoreCase));

    partial void OnSelectedStartChanged(StartChoice? value)
    {
        if (!_reading && value is not null)
        {
            SetStart(value.Key);
        }
    }

    private static IReadOnlyList<RunDaysChoice> RunDays { get; } =
    [
        .. PipelineRunSettings.FailedRunChoices.Select(days => new RunDaysChoice(days, days switch
        {
            1 => "1 day",
            PipelineRunSettings.MaxFailedRunDays => $"Until I hide them (at most {days} days)",
            _ => $"{days} days",
        })),
    ];

    private void SetRunDays(int days)
    {
        if (!_reading && _services.Settings.Current.PipelineRunOptions.FailedDays != days)
        {
            _ = _services.Settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { FailedRunDays = days } });
        }
    }

    private void SetStart(string key) => _ = _services.Settings.Update(s => s with { Pages = s.PageOptions with { Start = key } });

    private void SetPage(PlaceRow row, bool on)
    {
        var page = _registry.FindPage(row.Key)!;
        if (!_reading && page.SwitchedOnIn(_services.Settings.Current) != on)
        {
            _ = _services.Settings.Update(s => page.Switched(s, on));
        }
    }

    private void SetBlock(PlaceRow row, bool on)
    {
        if (!_reading && _services.Settings.Current.PageOptions.IsBlockOff(row.Key) == on)
        {
            _ = _services.Settings.Update(s => s with { Pages = s.PageOptions.WithBlock(row.Key, on) });
        }
    }

    private void MovePage(string key, int delta)
    {
        IReadOnlyList<string> order = [.. Pages.Select(r => r.Key)];
        _ = _services.Settings.Update(s => s with { Pages = s.PageOptions with { Order = PageLayoutSettings.Move(order, key, delta) } });
    }

    private void MoveBlock(string key, int delta)
    {
        IReadOnlyList<string> order = [.. Blocks.Select(r => r.Key)];
        _ = _services.Settings.Update(s => s with { Pages = s.PageOptions with { Blocks = PageLayoutSettings.Move(order, key, delta) } });
    }

    private void OnMoved(PlaceRow row, int delta)
    {
        // The view model reads on the settings' change too; a page without a listener still has the new order.
        Read();
        RowMoved?.Invoke(this, new RowMovedEventArgs(row, delta));
    }

    // Rows are moved, never rebuilt, so the focus and the containers stay with their row.
    private static void Sync(ObservableCollection<PlaceRow> rows, IReadOnlyList<string> keys, Func<string, PlaceRow> create)
    {
        KeyedListDiffer.Apply(rows, keys, row => row.Key, key => key, create, (_, _) => { });
        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].CanMoveUp = i > 0;
            rows[i].CanMoveDown = i < rows.Count - 1;
        }
    }
}

/// <summary>One choice of "Show failed runs for".</summary>
public sealed record RunDaysChoice(int Days, string Title);

/// <summary>One page "Start on" offers.</summary>
public sealed record StartChoice(string Key, string Title);

/// <summary>A row the user moved, and which way (-1 up, 1 down).</summary>
public sealed class RowMovedEventArgs(PlaceRow row, int delta) : EventArgs
{
    public PlaceRow Row { get; } = row;

    public int Delta { get; } = delta;
}

/// <summary>A page or a block of home in Settings › Pages.</summary>
public sealed partial class PlaceRow : ObservableObject
{
    private readonly Action<PlaceRow, bool> _switched;
    private readonly Action<PlaceRow, int> _move;
    private readonly Action<PlaceRow, int> _moved;

    public PlaceRow(string key, string title, string iconKey, Action<PlaceRow, bool> switched, Action<PlaceRow, int> move, Action<PlaceRow, int> moved)
    {
        Key = key;
        Title = title;
        IconKey = iconKey;
        _switched = switched;
        _move = move;
        _moved = moved;
    }

    public string Key { get; }

    public string Title { get; }

    public string IconKey { get; }

    /// <summary>The switch: whether the page or block shows.</summary>
    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>False for a page the connection does not have: greyed, with <see cref="Note"/> saying what it needs.</summary>
    [ObservableProperty]
    public partial bool IsAvailable { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string? Note { get; set; }

    public bool HasNote => Note is not null;

    /// <summary>Whether the switch shows: not for what is left out in every project, where "Show anyway" stands.</summary>
    [ObservableProperty]
    public partial bool HasSwitch { get; set; } = true;

    /// <summary>On, and left out all the same in at least one project: Azure DevOps refused it there. "Show anyway" shows.</summary>
    [ObservableProperty]
    public partial bool IsLeftOut { get; set; }

    /// <summary>Refused, and shown because the user asked for it: "Leave out" undoes that.</summary>
    [ObservableProperty]
    public partial bool IsShownAnyway { get; set; }

    internal Action<bool>? ShowAnyway { get; set; }

    [RelayCommand]
    public void ShowAnywayNow() => ShowAnyway?.Invoke(true);

    [RelayCommand]
    public void LeaveOut() => ShowAnyway?.Invoke(false);

    /// <summary>"Show failed runs for", on the pipeline runs block only; empty on every other row.</summary>
    public IReadOnlyList<RunDaysChoice> RunDayChoices { get; init; } = [];

    public bool HasRunDays => RunDayChoices.Count > 0;

    [ObservableProperty]
    public partial RunDaysChoice? SelectedRunDays { get; set; }

    internal Action<int>? SetRunDays { get; init; }

    partial void OnSelectedRunDaysChanged(RunDaysChoice? value)
    {
        if (value is not null)
        {
            SetRunDays?.Invoke(value.Days);
        }
    }

    [ObservableProperty]
    public partial bool CanMoveUp { get; set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; set; }

    [RelayCommand]
    public void MoveUp() => Move(-1);

    [RelayCommand]
    public void MoveDown() => Move(1);

    private void Move(int delta)
    {
        _move(this, delta);
        _moved(this, delta);
    }

    partial void OnIsOnChanged(bool value) => _switched(this, value);
}
