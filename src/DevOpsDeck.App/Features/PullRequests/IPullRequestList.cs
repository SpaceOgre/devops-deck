using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// What the Pull requests page's views, filter bar and toolbar work on: one project's list (<see cref="PullRequestPanel"/>)
/// or all projects' together (<see cref="PullRequestProjects"/>).
/// </summary>
public interface IPullRequestList : INotifyPropertyChanged
{
    /// <summary>Raised after a refresh or a filter changed the rows.</summary>
    event EventHandler? RowsChanged;

    PullRequestScope Scope { get; set; }

    PullRequestFilter Filter { get; set; }

    /// <summary>The rows the filter's choices come from.</summary>
    IReadOnlyList<PullRequestRowViewModel> ChoiceRows();

    /// <summary>What the "Abandoned" chip adds; null without that group.</summary>
    string? AbandonedCue { get; }

    /// <summary>"Updated 09:41", or "Loading…".</summary>
    string Status { get; }

    IRelayCommand RefreshCommand { get; }

    /// <summary>Whether a group can be folded.</summary>
    bool ShowsFoldControls { get; }

    IRelayCommand ExpandAllGroupsCommand { get; }

    IRelayCommand CollapseAllGroupsCommand { get; }
}
