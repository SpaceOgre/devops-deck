using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The Pull requests page's list over all projects: one <see cref="PullRequestPanel"/> per project with one scope, one filter
/// and one "Other" for all, and the groups the page shows them in (<see cref="Groups"/>), each row in its own project's panel.
/// </summary>
public sealed partial class PullRequestProjects : ObservableObject, IPullRequestList, IDisposable
{
    private readonly ProjectPanels<PullRequestPanel> _panels;
    private readonly TimeProvider _time;
    private bool _isSetting;

    /// <param name="panels">The projects' panels, which the page owns.</param>
    /// <param name="time">The app's clock.</param>
    public PullRequestProjects(ProjectPanels<PullRequestPanel> panels, TimeProvider time)
    {
        _panels = panels ?? throw new ArgumentNullException(nameof(panels));
        _time = time;
        _panels.RowsChanged += OnRowsChanged;
        _panels.StateChanged += OnStateChanged;
        _panels.SelectionChanged += OnSelectionChanged;
        ShowRows();
        KeepSelection();
    }

    /// <inheritdoc />
    public event EventHandler? RowsChanged;

    /// <summary>The rows as the page shows them.</summary>
    public ProjectGroups Groups { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsFoldControls), nameof(Status))]
    public partial PullRequestScope Scope { get; set; }

    [ObservableProperty]
    public partial PullRequestFilter Filter { get; set; } = PullRequestFilter.None;

    /// <summary>Whether "Other" is open, in every project.</summary>
    [ObservableProperty]
    public partial bool IsOtherExpanded { get; set; }

    public bool ShowsFoldControls => Scope == PullRequestScope.Mine;

    /// <summary>When the project read longest ago was read, or that one is being read.</summary>
    public string Status => TimeText.Status(
        _panels.All.Select(p => p.ShownAt).Where(at => at is not null).Min(), _panels.All.Any(p => p.IsReading), _time);

    public string? AbandonedCue => _panels.All.Select(p => p.AbandonedLists).OfType<AbandonedPullRequestLists>().ToList() is { Count: > 0 } lists && Filter.Abandoned
        ? AbandonedText.Cue(lists, _panels.All.Sum(p => p.Abandoned.Listed))
        : null;

    public IReadOnlyList<PullRequestRowViewModel> ChoiceRows() => [.. _panels.All.SelectMany(p => p.ChoiceRows())];

    [RelayCommand]
    public void Refresh() => _panels.Refresh();

    [RelayCommand]
    public void ExpandAllGroups() => IsOtherExpanded = ShowsFoldControls;

    [RelayCommand]
    public void CollapseAllGroups() => IsOtherExpanded = false;

    [RelayCommand]
    public void ToggleOther() => IsOtherExpanded = !IsOtherExpanded;

    public void Dispose()
    {
        _panels.RowsChanged -= OnRowsChanged;
        _panels.StateChanged -= OnStateChanged;
        _panels.SelectionChanged -= OnSelectionChanged;
    }

    partial void OnScopeChanged(PullRequestScope value) => SetAll();

    partial void OnFilterChanged(PullRequestFilter value) => SetAll();

    partial void OnIsOtherExpandedChanged(bool value) => SetAll();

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
                (panel.Scope, panel.Filter, panel.IsOtherExpanded) = (Scope, Filter, IsOtherExpanded);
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

        if (_panels.All.Any(p => p.Scope != Scope || p.Filter != Filter || p.IsOtherExpanded != IsOtherExpanded))
        {
            // A project just added.
            SetAll();
            return;
        }

        ShowRows();
        KeepSelection();
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(AbandonedCue));
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_isSetting)
        {
            return;
        }

        if (e.PropertyName == nameof(PullRequestPanel.IsOtherExpanded) && sender is PullRequestPanel panel)
        {
            // Opened in one project, for a row there.
            IsOtherExpanded = panel.IsOtherExpanded;
            return;
        }

        if (e.PropertyName is nameof(PullRequestPanel.Error) or nameof(PullRequestPanel.Status) or nameof(PullRequestPanel.AbandonedNote) or nameof(PullRequestPanel.AllActiveCutText))
        {
            ShowRows();
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(AbandonedCue));
        }
    }

    // A row kept in its place goes with the selection, and with it perhaps its project's last in the group.
    private void OnSelectionChanged(object? sender, EventArgs e) => ShowRows();

    private void KeepSelection() => _panels.KeepSelection(Groups.First);

    private void ShowRows() => Groups.Show(known =>
    [
        .. Scope == PullRequestScope.AllActive ? AllActive(known) : Mine(known),
        .. Filter.Abandoned ? Abandoned(known) : [],
        .. ProjectGroups.Say(known("notes"), Notes()) is { } notes ? [notes] : Array.Empty<ProjectGroup>(),
    ]);

    private IEnumerable<ProjectGroup> Mine(Func<string, ProjectGroup> known)
    {
        yield return Rows(known("review"), "Needs my review", p => p.NeedsMyReview, "Nothing waits for your review.");
        yield return Rows(known("created"), "Created by me", p => p.CreatedByMe, "You have no open pull requests.");
        var other = known("other");
        (other.Fold, other.IsOpen) = (ToggleOtherCommand, IsOtherExpanded);
        yield return Rows(other, "Other: drafts and already voted", p => p.Other, null);
    }

    private IEnumerable<ProjectGroup> AllActive(Func<string, ProjectGroup> known) =>
        [Rows(known("active"), "All active", p => p.AllActive, "Your projects have no active pull requests.")];

    private IEnumerable<ProjectGroup> Abandoned(Func<string, ProjectGroup> known)
    {
        var group = Rows(known("abandoned"), Scope == PullRequestScope.AllActive ? "Abandoned in the projects" : "Abandoned", p => p.Abandoned, null);
        yield return group;
        var notes = _panels.All.SelectMany(p => p.AbandonedError is { } error
            ? [new ProjectNote(p.Connection.Project, error, IsError: true)]
            : p.AbandonedNote is { } note ? [new ProjectNote(p.Connection.Project, note)] : Array.Empty<ProjectNote>());
        if (ProjectGroups.Say(known("abandoned/notes"), notes) is { } said)
        {
            yield return said;
        }
    }

    private ProjectGroup Rows(ProjectGroup group, string title, Func<PullRequestPanel, RowGroup<PullRequestRowViewModel>> rows, string? empty)
    {
        // Also one that failed before it was ever read: 0 would say that there is none.
        var unread = _panels.All.Any(p => p.ShownAt is null);
        return ProjectGroups.Fill(
            group,
            title,
            _panels.All.Select(p => new ProjectPart(p.Connection.Project, rows(p), p.Selection, () => rows(p).Listed, $"{title}, {p.Connection.Project}")),
            unread,
            unread || Filter.Narrows || _panels.LeftOut.Count > 0 || _panels.All.Any(p => p.Error is not null) ? null : empty);
    }

    private IEnumerable<ProjectNote> Notes()
    {
        if (Filter.Narrows && _panels.All.All(p => p.ShownCount == 0) && _panels.All.Any(p => p.ScopeRows().Count > 0))
        {
            yield return new ProjectNote(null, "No pull request matches the filters.");
        }

        foreach (var panel in _panels.All)
        {
            var project = panel.Connection.Project;
            foreach (var note in ProjectGroups.State("Pull requests", project, panel.Error, panel.IsUnread, panel.IsReading))
            {
                yield return note;
            }

            if (panel.AllActiveCutText is { } cut)
            {
                yield return new ProjectNote(project, cut);
            }
        }

        foreach (var project in _panels.LeftOut)
        {
            yield return ProjectGroups.Refused(project, "the pull requests");
        }
    }
}
