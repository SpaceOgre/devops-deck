using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>One level in the Backlog view's chooser, by the names the team's own process gives it.</summary>
public sealed partial class BacklogLevelOption(BacklogLevel level) : ObservableObject
{
    public BacklogLevel Level { get; } = level;

    public string Name => Level.Name;

    /// <summary>The type whose icon and colour stand for the level: the one a new item gets.</summary>
    public string Type => Level.DefaultType ?? Level.Types[0];

    public string IconKey => WorkItemRules.IconKey(Type);

    /// <summary>The type's colour, read when the chooser opens; null before.</summary>
    [ObservableProperty]
    public partial HexColour? Colour { get; internal set; }

    public override string ToString() => Name;
}

/// <summary>
/// Which level the Backlog view shows: the requirement level, with its sprints, or a portfolio level the team's
/// configuration has (features, epics, one of the team's own). Each level shown has a <see cref="BacklogBoard"/> of its own,
/// kept while the page lives, so its selection, a move still to be sent, its Undo and a started new item stay its own; only
/// the shown one's list is read. The level is remembered per team by its id; one the team no longer has or shows gives way
/// to the requirement level. No Avalonia types.
/// </summary>
public sealed partial class BacklogLevels : ObservableObject, IDisposable
{
    private readonly ActiveConnection _connection;
    private readonly AppServices _services;
    private readonly IItemOpener? _opener;
    private readonly string _team;
    private readonly List<BacklogBoard> _boards = [];

    public BacklogLevels(ActiveConnection connection, AppServices services, IItemOpener? opener)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(services);
        _connection = connection;
        _services = services;
        _opener = opener;
        _team = ChosenBacklogLevel.KeyOf(connection.CacheKey, connection.ProjectId, connection.TeamId);
        Requirement = BoardOf(null);
        Board = BoardOf(services.Settings.Current.SprintsOptions.LevelOf(_team));
    }

    /// <summary>The requirement level's board, whichever is shown: what the plan and Move to sprint are about.</summary>
    public BacklogBoard Requirement { get; }

    /// <summary>The shown level's board.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Selected), nameof(IsRequirement))]
    public partial BacklogBoard Board { get; private set; }

    /// <summary>Whether the requirement level is shown: the only one with sprints and children.</summary>
    public bool IsRequirement => Board.LevelId is null;

    /// <summary>The team's levels, highest first; empty until its settings are known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChoice), nameof(Selected))]
    public partial IReadOnlyList<BacklogLevelOption> Options { get; private set; } = [];

    /// <summary>Whether the team has more than one level to choose from.</summary>
    public bool HasChoice => Options.Count > 1;

    /// <summary>The level shown. The picker writes null while its options change: that chooses nothing.</summary>
    public BacklogLevelOption? Selected
    {
        get => Options.FirstOrDefault(o => IsShown(o.Level));
        set
        {
            if (value is not null)
            {
                Show(value.Level);
            }
        }
    }

    /// <summary>Whether the chooser is open. Opening it reads the colours of the levels' types not read today.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Completes when the colours last asked for are read (screenshots, tests).</summary>
    public Task ReadingColours { get; private set; } = Task.CompletedTask;

    /// <summary>Whether the list pane has room for the New button beside the filter; else it goes in the line below.</summary>
    [ObservableProperty]
    public partial bool IsWide { get; set; } = true;

    /// <summary>Raised when another row is selected on the shown level.</summary>
    public event EventHandler? SelectionChanged;

    public bool IsPageVisible
    {
        get;
        set
        {
            field = value;
            Board.IsPageVisible = value;
        }
    }

    public SprintsScope Scope
    {
        get;
        set
        {
            field = value;
            _boards.ForEach(b => b.Scope = value);
        }
    }

    public string? Text
    {
        get;
        set
        {
            field = value;
            _boards.ForEach(b => b.Text = value);
        }
    }

    /// <summary>Whether a move on any level is not yet accepted by Azure DevOps.</summary>
    public bool HasUnsentMove => _boards.Any(b => b.HasUnsentMove);

    /// <summary>What has not been accepted, in words.</summary>
    public string UnsentMoves => _boards.Find(b => b.HasUnsentMove) is { } board ? board.UnsentMoves : Board.UnsentMoves;

    /// <summary>Shows the level called <paramref name="name"/> (<c>--action level:&lt;name&gt;</c>); false when the team has none.</summary>
    public bool Show(string name)
    {
        Update();
        if (Options.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } option)
        {
            return false;
        }

        Show(option.Level);
        return true;
    }

    /// <summary>
    /// The levels as last read, for the chooser and the palette. A shown level the team no longer has gives way to the
    /// requirement level.
    /// </summary>
    public void Update()
    {
        if ((Board.Lists?.Value?.Backlog.Levels ?? TeamBacklog.Known(_connection)?.Levels) is not { } levels)
        {
            return;
        }

        // Sprints and Plan are about the requirement level, so it stays a choice also when the team hides it.
        var shown = levels.Where(l => l.IsRequirement || !l.IsHidden).ToList();
        if (!Options.Select(o => (o.Level.Id, o.Name, o.Type)).SequenceEqual(shown.Select(l => new BacklogLevelOption(l)).Select(o => (o.Level.Id, o.Name, o.Type))))
        {
            Options = [.. shown.Select(l => new BacklogLevelOption(l))];
        }

        if (Board.LevelId is not null && !shown.Exists(IsShown))
        {
            ShowBoard(null);
        }
    }

    /// <summary>Completes once the shown level is loaded, also when it gave way to the requirement level meanwhile.</summary>
    public async Task WhenLoadedAsync()
    {
        BacklogBoard board;
        do
        {
            board = Board;
            await board.WhenLoadedAsync();
        }
        while (!ReferenceEquals(board, Board));

        await ReadingColours;
        foreach (var each in _boards.ToList())
        {
            await each.WhenMovesSettledAsync();
        }

        await Board.StoryPrepared;
    }

    /// <summary>Sends every level's waiting move now; false when one failed.</summary>
    public async Task<bool> FlushMovesAsync()
    {
        var sent = true;
        foreach (var board in _boards.ToList())
        {
            sent &= await board.FlushMovesAsync();
        }

        return sent;
    }

    public void Dispose()
    {
        foreach (var board in _boards)
        {
            board.Detail.Selection.SelectionChanged -= OnSelectionChanged;
            board.RowsChanged -= OnRowsChanged;
            board.Dispose();
        }
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            ReadingColours = ReadColoursAsync(Options);
        }
    }

    private void Show(BacklogLevel level) => ShowBoard(level.IsRequirement ? null : level.Id);

    private void ShowBoard(string? levelId)
    {
        var next = BoardOf(levelId);
        if (ReferenceEquals(next, Board))
        {
            return;
        }

        // The one left sends its waiting move and gives its list back.
        Board.IsPageVisible = false;
        Board = next;
        _services.Settings.Update(s => s with { Sprints = s.SprintsOptions.WithLevel(_team, levelId) });
        next.IsPageVisible = IsPageVisible;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool IsShown(BacklogLevel level) =>
        level.IsRequirement ? IsRequirement : string.Equals(level.Id, Board.LevelId, StringComparison.OrdinalIgnoreCase);

    private BacklogBoard BoardOf(string? levelId)
    {
        if (_boards.Find(b => string.Equals(b.LevelId, levelId, StringComparison.OrdinalIgnoreCase)) is { } kept)
        {
            return kept;
        }

        var board = new BacklogBoard(_connection, _services, _opener, levelId) { Scope = Scope, Text = Text };
        board.Detail.Selection.SelectionChanged += OnSelectionChanged;
        board.RowsChanged += OnRowsChanged;
        _boards.Add(board);
        return board;
    }

    // Decoration: a type that cannot be read keeps the neutral icon.
    private async Task ReadColoursAsync(IReadOnlyList<BacklogLevelOption> options)
    {
        var states = WorkItemStatesCache.For(_connection, _services.Sync.Store, _services.Time);
        foreach (var option in options.Where(o => o.Colour is null))
        {
            try
            {
                option.Colour = HexColour.Parse((await states.GetAsync(option.Type, CancellationToken.None)).Color);
            }
            catch (AzureDevOps.AdoApiException)
            {
                // Asked again when the chooser opens next.
            }
        }
    }

    private void OnRowsChanged(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, Board))
        {
            Update();
        }
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, Board.Detail.Selection))
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
