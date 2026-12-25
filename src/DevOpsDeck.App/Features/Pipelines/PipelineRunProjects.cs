using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The Runs view over all projects: one <see cref="ProjectPipelineRunPanel"/> per project with one scope, one window and one
/// filter for all, and the groups the page shows them in (<see cref="Groups"/>). Which pipelines are hidden stays each
/// project's own; the one picker lists them all, each with its project.
/// </summary>
public sealed partial class PipelineRunProjects : ObservableObject, IPipelineRunList, IDisposable
{
    private readonly ProjectPanels<ProjectPipelineRunPanel> _panels;
    private readonly TimeProvider _time;
    private bool _isSetting;

    /// <param name="panels">The projects' panels, which the page owns.</param>
    /// <param name="time">The app's clock.</param>
    public PipelineRunProjects(ProjectPanels<ProjectPipelineRunPanel> panels, TimeProvider time)
    {
        _panels = panels ?? throw new ArgumentNullException(nameof(panels));
        _time = time;

        // Both before either goes to the panels, which save the days they are given.
        _isSetting = true;
        (Scope, WindowDays) = (panels.Showing.Scope, panels.Showing.WindowDays);
        _isSetting = false;
        _panels.RowsChanged += OnRowsChanged;
        _panels.StateChanged += OnStateChanged;
        _panels.SelectionChanged += OnSelectionChanged;
        Picker.Changed += OnPickerChanged;
        ShowPicker();
        ShowRows();
        KeepSelection();
    }

    /// <inheritdoc />
    public event EventHandler? RowsChanged;

    /// <summary>The rows as the page shows them.</summary>
    public ProjectGroups Groups { get; } = new();

    [ObservableProperty]
    public partial PipelineRunScope Scope { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltered))]
    public partial PipelineRunFilter Filter { get; set; } = PipelineRunFilter.None;

    [ObservableProperty]
    public partial int WindowDays { get; private set; }

    /// <summary>Whether the hide picker is open; opening it reads every project's pipelines (each once a day).</summary>
    [ObservableProperty]
    public partial bool IsPickerOpen { get; set; }

    public bool IsFiltered => !Filter.IsEmpty;

    /// <summary>When the project read longest ago was read, or that one is being read.</summary>
    public string Status => TimeText.Status(
        _panels.All.Select(p => p.Lists?.Source.LastUpdated).Where(at => at is not null).Min(), _panels.All.Any(p => p.IsReading), _time);

    public CheckListItems Picker { get; } = new();

    public string PickerText => PipelineRunListRules.PickerText(Picker, HasHidden);

    public bool HasHidden => _panels.All.Any(p => p.HasHidden);

    public string? HiddenText => PipelineRunListRules.HiddenText(_panels.All.Sum(p => p.HiddenCount));

    public IReadOnlyList<PipelineRunSnapshot> ScopeRuns() => [.. _panels.All.SelectMany(p => p.ScopeRuns())];

    public bool SetWindow(int days)
    {
        if (!PipelineRunSettings.Windows.Contains(days))
        {
            return false;
        }

        WindowDays = days;
        return true;
    }

    [RelayCommand]
    public void Refresh() => _panels.Refresh();

    [RelayCommand]
    public void OpenPicker() => IsPickerOpen = true;

    [RelayCommand]
    public void ShowAllPipelines()
    {
        foreach (var panel in _panels.All)
        {
            panel.ShowAllPipelines();
        }
    }

    public void Dispose()
    {
        _panels.RowsChanged -= OnRowsChanged;
        _panels.StateChanged -= OnStateChanged;
        _panels.SelectionChanged -= OnSelectionChanged;
        Picker.Changed -= OnPickerChanged;
    }

    partial void OnScopeChanged(PipelineRunScope value) => SetAll();

    partial void OnFilterChanged(PipelineRunFilter value) => SetAll();

    partial void OnWindowDaysChanged(int value) => SetAll();

    partial void OnIsPickerOpenChanged(bool value)
    {
        foreach (var panel in _panels.All)
        {
            panel.IsPickerOpen = value;
        }
    }

    // The same on every project's panel, and only then the rows: a row chosen from one that is not filtered yet would go again.
    private void SetAll()
    {
        if (_isSetting)
        {
            return;
        }

        _isSetting = true;
        try
        {
            foreach (var panel in _panels.All)
            {
                (panel.Scope, panel.Filter, panel.WindowDays) = (Scope, Filter, WindowDays);
            }
        }
        finally
        {
            _isSetting = false;
        }

        OnRowsChanged(this, EventArgs.Empty);
    }

    // After a whole refresh of one project, a filter, or a project that came or went.
    private void OnRowsChanged(object? sender, EventArgs e)
    {
        if (_isSetting)
        {
            return;
        }

        if (_panels.All.Any(p => p.Scope != Scope || p.Filter != Filter || p.WindowDays != WindowDays))
        {
            // A project just added.
            SetAll();
            return;
        }

        ShowPicker();
        ShowRows();
        KeepSelection();
        OnPropertyChanged(nameof(Status));
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isSetting)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(ProjectPipelineRunPanel.PickerText):
                ShowPicker();
                break;
            case nameof(ProjectPipelineRunPanel.Error) or nameof(ProjectPipelineRunPanel.Status):
                ShowRows();
                OnPropertyChanged(nameof(Status));
                break;
        }
    }

    // A row kept in its place goes with the selection, and with it perhaps its project's last in the group. A row selected
    // takes the keyboard from a "Show more" row, also another project's.
    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (_panels.Selection.HasSelection)
        {
            foreach (var panel in _panels.All)
            {
                panel.StopAt(null);
            }
        }

        ShowRows();
    }

    private void KeepSelection()
    {
        if (!Groups.IsOnMore)
        {
            _panels.KeepSelection(Groups.First);
        }
    }

    private void ShowPicker()
    {
        Picker.Set(_panels.All.SelectMany(p => p.Picker.All.Select(i => ((object)(p.Connection.Key, (int)i.Key), $"{i.Text} · {p.Connection.Project}", i.IsChecked))));
        OnPropertyChanged(nameof(PickerText));
        OnPropertyChanged(nameof(HasHidden));
        OnPropertyChanged(nameof(HiddenText));
    }

    // Each project's unticked pipelines are its hidden ones.
    private void OnPickerChanged(object? sender, EventArgs e)
    {
        var ticks = Picker.All.Select(i => (Key: ((ProjectKey Project, int Id))i.Key, i.IsChecked)).ToList();
        foreach (var panel in _panels.All)
        {
            List<(int Id, bool IsShown)> own = [.. ticks.Where(t => t.Key.Project == panel.Connection.Key).Select(t => (t.Key.Id, t.IsChecked))];
            if (own.Any(t => t.IsShown == panel.Hidden.Contains(t.Id)))
            {
                panel.SetHidden(hidden => ProjectPipelineRunPanel.Unticked(hidden, own));
            }
        }
    }

    private void ShowRows() => Groups.Show(known =>
    [
        .. Rows(known("running"), "Running", p => p.Running, p => p.RunningTotal, p => p.RunningMore),
        .. Rows(known("completed"), "Completed", p => p.Completed, p => p.CompletedTotal, p => p.CompletedMore),
        .. ProjectGroups.Say(known("notes"), Notes()) is { } notes ? [notes] : Array.Empty<ProjectGroup>(),
    ]);

    // Left out while no project has any, as with one project.
    private IEnumerable<ProjectGroup> Rows(
        ProjectGroup group, string title, Func<ProjectPipelineRunPanel, RowGroup<PipelineRunRowViewModel>> rows, Func<ProjectPipelineRunPanel, int> total, Func<ProjectPipelineRunPanel, IMoreRow> more)
    {
        var parts = _panels.All.Select(p => new ProjectPart(p.Connection.Project, rows(p), p.Selection, () => total(p), $"{title} pipeline runs, {p.Connection.Project}") { More = more(p) });
        return ProjectGroups.Fill(group, title, parts, unread: false) is { Parts.Count: > 0 } filled ? [filled] : [];
    }

    private IEnumerable<ProjectNote> Notes()
    {
        var isNoMatch = IsFiltered && _panels.All.All(p => !p.HasRunning && !p.HasCompleted) && _panels.All.Any(p => p.NoMatchText is not null);
        if (isNoMatch)
        {
            yield return new ProjectNote(null, "No run matches the filters.");
        }

        foreach (var panel in _panels.All)
        {
            var project = panel.Connection.Project;
            foreach (var note in ProjectGroups.State("Pipeline runs", project, panel.Error, panel.IsUnread, panel.IsReading))
            {
                yield return note;
            }

            foreach (var text in new[] { panel.ReadingText, panel.HidingText, panel.EmptyText, panel.CutText })
            {
                if (text is not null)
                {
                    yield return new ProjectNote(project, text);
                }
            }
        }

        foreach (var project in _panels.LeftOut)
        {
            yield return ProjectGroups.Refused(project, "the pipeline runs");
        }
    }
}
