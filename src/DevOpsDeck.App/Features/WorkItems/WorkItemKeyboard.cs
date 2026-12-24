using Avalonia.Input;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The work item keys, for a page that shows a <see cref="WorkItemPanel"/>: T moves to the next state, M assigns to
/// me, Shift+T opens the tag picker, Shift+E edits it, O opens in the browser, N writes a comment, S moves a story to another sprint (the picker), 1 and 2 switch the pane's tabs (Overview, Discussion). j/k and the arrows move the selection through the page's <c>ListKeyboard</c>,
/// since the page may mix work items with other rows.
/// </summary>
public static class WorkItemKeyboard
{
    /// <summary>The kind's keys for the router (<see cref="PaneKeys"/>): Enter is the router's (focus the detail pane).</summary>
    public static KeyKind Kind { get; } = new("work item", ActionFor);

    /// <summary>The action a key starts, or null: the names <see cref="WorkItemDetailViewModel.StartAction"/> takes.</summary>
    public static string? ActionFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.T, KeyModifiers.None) => WorkItemActions.NextState.Name,
        (Key.T, KeyModifiers.Shift) => WorkItemActions.Tags.Name,
        (Key.E, KeyModifiers.Shift) => WorkItemActions.Edit.Name,
        (Key.M, KeyModifiers.None) => WorkItemActions.AssignToMe.Name,
        (Key.O, KeyModifiers.None) => WorkItemActions.Open.Name,
        (Key.N, KeyModifiers.None) => WorkItemActions.NewComment.Name,
        (Key.S, KeyModifiers.None) => WorkItemActions.MoveToSprint.Name,
        (Key.D1 or Key.NumPad1, KeyModifiers.None) => WorkItemTabs.ActionName(WorkItemTab.Overview),
        (Key.D2 or Key.NumPad2, KeyModifiers.None) => WorkItemTabs.ActionName(WorkItemTab.Discussion),
        _ => null,
    };
}
