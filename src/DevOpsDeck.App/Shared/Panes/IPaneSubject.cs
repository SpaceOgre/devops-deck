using System.ComponentModel;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>
/// A page's selected row as a tab names it: in a narrow window the side pane's first tab is the list's selection
/// (<c>SidePaneViewModel.Selection</c>), drawn like an item tab. The rows of every kind a page shows implement it (pull
/// request, work item, pipeline run, deploy approval), so the tab follows the selection and its data as they change
/// (<see cref="INotifyPropertyChanged"/>: any change is read again). Holds no Avalonia types.
/// </summary>
public interface IPaneSubject : INotifyPropertyChanged
{
    /// <summary>
    /// The item it is, as a link names it (<c>workitem:4102</c>): a link to the selection focuses the detail pane instead of
    /// opening it beside.
    /// </summary>
    Items.ItemRef Ref { get; }

    /// <summary>The selection as the footer and the notices name it (<c>!4821</c>, <c>Task 4102</c>).</summary>
    string SubjectName { get; }

    /// <summary>The id as people write it, the tab's label (<c>!4821</c>, <c>4102</c>, <c>9117</c>).</summary>
    string ShortLabel { get; }

    /// <summary>Its title.</summary>
    string? Title { get; }

    /// <summary>The kind's icon in <c>Icons.axaml</c> (a work item's type's).</summary>
    string IconKey { get; }

    /// <summary>The icon's colour from data (a work item type's), or null.</summary>
    HexColour? IconColour { get; }

    /// <summary>Its state as a status colour (the row's dot).</summary>
    StatusKind Status { get; }
}
