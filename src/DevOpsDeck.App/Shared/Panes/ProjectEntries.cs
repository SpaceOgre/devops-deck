using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>A project's panel whose list is one scroll of headings, rows and notices, with a filter box.</summary>
public interface IEntriesPanel : IProjectPanel
{
    /// <summary>Its headings, rows and notices, in scroll order.</summary>
    ReadOnlyObservableCollection<object> Entries { get; }

    string Filter { get; set; }

    /// <summary>Why its list could not be read, or null; raised as changed with <see cref="Status"/>.</summary>
    string? Problem { get; }

    string Status { get; }

    /// <summary>When its list was read; null: never.</summary>
    DateTimeOffset? ReadAt { get; }

    bool IsReading { get; }
}

/// <summary>A line among the entries: something a list says, of <paramref name="Project"/> when several are shown.</summary>
public sealed record EntriesNotice(string Text, string? Project = null, bool IsError = false);

/// <summary>
/// The entries of a view that a page shows for its project, or for all of them one after the other (their headings name the
/// project), with one filter and one selection.
/// </summary>
/// <typeparam name="TPanel">The slice's panel.</typeparam>
public sealed class ProjectEntries<TPanel> : ObservableObject, IDisposable
    where TPanel : class, IEntriesPanel
{
    private readonly ProjectPanels<TPanel> _panels;
    private readonly ObservableCollection<object> _joined = [];
    private readonly ReadOnlyObservableCollection<object> _entries;
    private readonly string _what;
    private readonly TimeProvider _time;
    private bool _isSetting;

    // The page's own: a project that comes, also as the first, gets it.
    private string _filter;

    /// <param name="panels">The page's panels, disposed with this.</param>
    /// <param name="what">What the list is of, as a sentence begins (<c>Pipelines</c>).</param>
    /// <param name="time">The app's clock.</param>
    public ProjectEntries(ProjectPanels<TPanel> panels, string what, TimeProvider time)
    {
        _panels = panels ?? throw new ArgumentNullException(nameof(panels));
        (_what, _time, _entries, _filter) = (what, time, new(_joined), panels.All[0].Filter);
        RefreshCommand = new RelayCommand(_panels.Refresh);
        _panels.RowsChanged += OnRowsChanged;
        _panels.StateChanged += OnStateChanged;
        if (_panels.IsOfAll)
        {
            Join();
            _panels.KeepSelection(_panels.Selection.First);
        }
    }

    public ProjectPanels<TPanel> Panels => _panels;

    /// <summary>What the list shows.</summary>
    public ReadOnlyObservableCollection<object> Entries => _panels.IsOfAll ? _entries : One.Entries;

    /// <summary>What the list's selection is bound to.</summary>
    public IRowSelection Rows => _panels.Rows;

    /// <summary>The filter box, the same for every project.</summary>
    public string Filter
    {
        get => _filter;
        set
        {
            _filter = value ?? string.Empty;
            _isSetting = true;
            try
            {
                foreach (var panel in _panels.All)
                {
                    panel.Filter = _filter;
                }
            }
            finally
            {
                _isSetting = false;
            }

            OnRowsChanged(this, EventArgs.Empty);
            OnPropertyChanged(nameof(Filter));
        }
    }

    /// <summary>Why the one project's list could not be read; over several each says so in its own line.</summary>
    public string? Error => _panels.IsOfAll ? null : One.Problem;

    public string Status => _panels.IsOfAll
        ? TimeText.Status(_panels.All.Select(p => p.ReadAt).Where(at => at is not null).Min(), _panels.All.Any(p => p.IsReading), _time)
        : One.Status;

    public IRelayCommand RefreshCommand { get; }

    private TPanel One => _panels.All[0];

    /// <summary>Moves the selection by <paramref name="delta"/> rows, across the projects; returns the new row.</summary>
    public object? Move(int delta) => RowSelection.Move([.. _panels.All.Select(p => p.Selection)], delta);

    public void Dispose()
    {
        _panels.RowsChanged -= OnRowsChanged;
        _panels.StateChanged -= OnStateChanged;
        _panels.Dispose();
    }

    private void OnRowsChanged(object? sender, EventArgs e)
    {
        if (_isSetting || !_panels.IsOfAll)
        {
            return;
        }

        if (_panels.All.Any(p => p.Filter != _filter))
        {
            // A project just added.
            Filter = _filter;
            return;
        }

        Join();
        _panels.KeepSelection(_panels.Selection.First);
        OnPropertyChanged(nameof(Status));
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IEntriesPanel.Filter) when !_isSetting:
                if (sender is TPanel panel)
                {
                    Filter = panel.Filter;
                }

                break;
            case nameof(IEntriesPanel.Status):
                if (_panels.IsOfAll)
                {
                    Join();
                }

                OnPropertyChanged(nameof(Error));
                OnPropertyChanged(nameof(Status));
                break;
        }
    }

    private void Join()
    {
        List<object> entries = [];
        var isTokenTold = false;
        foreach (var panel in _panels.All)
        {
            entries.AddRange(panel.Entries);
            var state = ProjectGroups.State(_what, panel.Connection.Project, panel.Problem, panel.ReadAt is null, panel.IsReading);
            entries.AddRange(ProjectGroups.TokenOnce(state, ref isTokenTold).Select(n => new EntriesNotice(n.Text, n.Project, n.IsError)));
        }

        entries.AddRange(_panels.LeftOut.Select(p => ProjectGroups.Refused(p, $"the {_what.ToLowerInvariant()}")).Select(n => new EntriesNotice(n.Text, n.Project)));
        KeyedListDiffer.Apply(_joined, entries, entry => entry);
    }
}
