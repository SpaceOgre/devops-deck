using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>One project's list with its selection and detail pane, as a page of one project shows it alone and "All" beside the other projects'.</summary>
public interface IProjectPanel : INotifyPropertyChanged, IDisposable
{
    /// <summary>Raised after a whole refresh or a filter was applied and the selection was kept.</summary>
    event EventHandler? RowsChanged;

    ActiveConnection Connection { get; }

    /// <summary>The selection of its rows.</summary>
    IRowSelection Selection { get; }

    /// <summary>Whether the page is shown.</summary>
    bool IsPageVisible { get; set; }

    /// <summary>Whether the page shows it beside another project that comes first (<see cref="Sync.ProjectPace"/>).</summary>
    bool IsBeside { get; set; }

    void Refresh();

    Task WhenLoadedAsync();
}

/// <summary>
/// The panels of a page: the one of its project, or, on a page of all projects, one for each project that may be read, in
/// the projects' order. They come and go with the projects and share one selection: a row selected in one clears the others,
/// and the detail pane is that project's (<see cref="Showing"/>). The first project's lists keep their pace, the others' are
/// read as those beside.
/// </summary>
/// <typeparam name="TPanel">The slice's panel.</typeparam>
public sealed class ProjectPanels<TPanel> : ObservableObject, IDisposable
    where TPanel : class, IProjectPanel
{
    private readonly ConnectionService? _connections;
    private readonly SettingsStore? _settings;
    private readonly Func<ActiveConnection, bool> _isLeftOut = _ => false;
    private readonly Func<ActiveConnection, TPanel>? _create;
    private TPanel? _showing;
    private bool _isClearing;

    /// <summary>One project's panel, which selects its rows itself.</summary>
    public ProjectPanels(TPanel one)
    {
        ArgumentNullException.ThrowIfNull(one);
        Set([one]);
    }

    /// <summary>A panel for each project the app works with.</summary>
    /// <param name="connections">The projects.</param>
    /// <param name="settings">What Azure DevOps refused.</param>
    /// <param name="isLeftOut">Whether Azure DevOps refuses the list in a project: it is not read there.</param>
    /// <param name="create">Makes a project's panel, which must not select its first row by itself.</param>
    public ProjectPanels(ConnectionService connections, SettingsStore settings, Func<ActiveConnection, bool> isLeftOut, Func<ActiveConnection, TPanel> create)
    {
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _isLeftOut = isLeftOut ?? throw new ArgumentNullException(nameof(isLeftOut));
        _create = create ?? throw new ArgumentNullException(nameof(create));
        FollowProjects();
        _connections.ProjectsChanged += OnProjectsChanged;
        _settings.Changed += OnSettingsChanged;
    }

    /// <summary>Raised after a panel's rows changed, or the panels did.</summary>
    public event EventHandler? RowsChanged;

    /// <summary>Raised when anything a panel says of itself changed: it reads, it failed.</summary>
    public event EventHandler<PropertyChangedEventArgs>? StateChanged;

    /// <summary>Raised after another row was selected, or none.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Whether these are all projects', each row of which says its project.</summary>
    public bool IsOfAll => _create is not null;

    /// <summary>The panels, in the projects' order; never none.</summary>
    public IReadOnlyList<TPanel> All { get; private set; } = [];

    /// <summary>The projects Azure DevOps refuses the list in, by name.</summary>
    public IReadOnlyList<string> LeftOut { get; private set; } = [];

    /// <summary>The one selection over all of them.</summary>
    public JoinedSelection Selection { get; } = new();

    /// <summary>What a list that shows every row binds to: the one project's own selection, or that over all.</summary>
    public IRowSelection Rows => IsOfAll ? Selection : All[0].Selection;

    /// <summary>The panel whose row is selected, whose detail pane the page shows; without a selection the last one, else the first.</summary>
    public TPanel Showing => _showing!;

    public bool IsPageVisible
    {
        get;
        set
        {
            field = value;
            foreach (var panel in All)
            {
                panel.IsPageVisible = value;
            }
        }
    }

    /// <summary>The panel of <paramref name="project"/>, or null.</summary>
    public TPanel? Of(ActiveConnection? project) => All.FirstOrDefault(p => ReferenceEquals(p.Connection, project));

    /// <summary>What the pane of <c>next</c> takes over from the one shown before it: what the person chose for the pane, not for one row.</summary>
    public Action<TPanel, TPanel>? TakeOver { get; init; }

    /// <summary>Whether the person is in the detail pane: what it shows is theirs then, also when it was chosen for them.</summary>
    public Func<bool>? IsInPane { get; set; }

    /// <summary>
    /// On a page of all projects: <paramref name="first"/> gets the page's automatic choice until the user picks a row or goes
    /// into the detail pane (one project's panel chooses by itself).
    /// </summary>
    public void KeepSelection(IRowSelection? first)
    {
        if (IsOfAll && Selection is { HasSelection: true, IsPicked: false } && IsInPane?.Invoke() == true)
        {
            Selection.Claim();
        }

        if (IsOfAll && !Selection.IsPicked)
        {
            first?.SelectFirst();
        }
    }

    public void Refresh()
    {
        foreach (var panel in All)
        {
            panel.Refresh();
        }
    }

    public Task WhenLoadedAsync() => Task.WhenAll(All.Select(p => p.WhenLoadedAsync()));

    public void Dispose()
    {
        _connections?.ProjectsChanged -= OnProjectsChanged;
        _settings?.Changed -= OnSettingsChanged;
        Selection.Dispose();
        foreach (var panel in All)
        {
            Drop(panel);
        }
    }

    // What stays is not touched: its rows and its selection are the same.
    private void FollowProjects()
    {
        var projects = _connections!.Projects;
        List<ActiveConnection> wanted = [.. projects.Where(p => !_isLeftOut(p))];
        LeftOut = [.. projects.Except(wanted).Select(p => p.Project)];
        if (wanted.Count == 0)
        {
            // Left out everywhere: the window leaves the page, which until then has something to show.
            wanted.AddRange(All.Count > 0 ? [All[0].Connection] : projects.Take(1));
        }

        if (!wanted.SequenceEqual(All.Select(p => p.Connection)))
        {
            Set([.. wanted.Select(project => Of(project) ?? _create!(project))]);
        }
    }

    private void Set(IReadOnlyList<TPanel> panels)
    {
        var (before, added) = (All, panels.Except(All).ToList());
        All = panels;
        foreach (var (i, panel) in panels.Index())
        {
            // Its place among the others, before its first read asks for a turn.
            panel.IsBeside = i > 0;
        }

        foreach (var panel in added)
        {
            panel.RowsChanged += OnRowsChanged;
            panel.PropertyChanged += OnPanelChanged;
            panel.Selection.SelectionChanged += OnSelectionChanged;
            if (IsPageVisible)
            {
                panel.IsPageVisible = true;
            }
        }

        foreach (var gone in before.Except(panels))
        {
            Drop(gone);
        }

        Selection.Join([.. panels.Select(p => p.Selection)]);
        FollowSelection();
    }

    private void Drop(TPanel panel)
    {
        panel.RowsChanged -= OnRowsChanged;
        panel.PropertyChanged -= OnPanelChanged;
        panel.Selection.SelectionChanged -= OnSelectionChanged;
        panel.Dispose();
    }

    private void FollowSelection()
    {
        var showing = All.FirstOrDefault(p => p.Selection.HasSelection) ?? (_showing is { } last && All.Contains(last) ? last : All[0]);
        if (!ReferenceEquals(showing, _showing))
        {
            if (_showing is { } before)
            {
                TakeOver?.Invoke(before, showing);
            }

            _showing = showing;
            OnPropertyChanged(nameof(Showing));
        }
    }

    private void OnRowsChanged(object? sender, EventArgs e) => RowsChanged?.Invoke(this, e);

    private void OnPanelChanged(object? sender, PropertyChangedEventArgs e) => StateChanged?.Invoke(sender, e);

    // A row selected in one clears the others, which is part of the same change: it is said once, when it is done.
    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (_isClearing)
        {
            return;
        }

        _isClearing = true;
        try
        {
            if (sender is IRowSelection { HasSelection: true } selected)
            {
                foreach (var other in All.Where(p => !ReferenceEquals(p.Selection, selected)))
                {
                    other.Selection.Clear();
                }
            }
        }
        finally
        {
            _isClearing = false;
        }

        FollowSelection();
        Selection.Say();
        SelectionChanged?.Invoke(this, e);
    }

    private void OnProjectsChanged(object? sender, ActiveConnection? removed) => Follow();

    // What Azure DevOps refuses may have changed.
    private void OnSettingsChanged(object? sender, AppSettings settings) => Follow();

    private void Follow()
    {
        var (panels, leftOut) = (All, LeftOut);
        FollowProjects();
        if (!ReferenceEquals(panels, All) || !leftOut.SequenceEqual(LeftOut))
        {
            RowsChanged?.Invoke(this, EventArgs.Empty);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
