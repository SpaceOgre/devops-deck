using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What the Runs view's toolbar, switchers and filter bar work on: one project's runs (<see cref="ProjectPipelineRunPanel"/>)
/// or all projects' together (<see cref="PipelineRunProjects"/>).
/// </summary>
public interface IPipelineRunList : INotifyPropertyChanged
{
    /// <summary>Raised after a refresh, a filter or the scope changed the rows.</summary>
    event EventHandler? RowsChanged;

    PipelineRunScope Scope { get; set; }

    PipelineRunFilter Filter { get; set; }

    bool IsFiltered { get; }

    int WindowDays { get; }

    bool SetWindow(int days);

    /// <summary>The runs the filter's choices come from.</summary>
    IReadOnlyList<PipelineRunSnapshot> ScopeRuns();

    /// <summary>"Updated 09:41", or "Loading…".</summary>
    string Status { get; }

    IRelayCommand RefreshCommand { get; }

    /// <summary>The hide picker's items: every pipeline known, ticked when shown.</summary>
    CheckListItems Picker { get; }

    string PickerText { get; }

    bool IsPickerOpen { get; set; }

    bool HasHidden { get; }

    /// <summary><c>3 pipelines hidden</c>; null when none.</summary>
    string? HiddenText { get; }

    IRelayCommand OpenPickerCommand { get; }

    IRelayCommand ShowAllPipelinesCommand { get; }
}
