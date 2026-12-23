using Avalonia.Input;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The deploy approval keys, for a page that shows an <see cref="ApprovalPanel"/>: A approves, X rejects, O
/// opens the run. j/k and the arrows move through the page's <c>ListKeyboard</c>.
/// </summary>
public static class ApprovalKeyboard
{
    /// <summary>The kind's keys for the router (<see cref="PaneKeys"/>): Enter is the router's (focus the detail pane).</summary>
    public static KeyKind Kind { get; } = new("deploy approval", ActionFor);

    /// <summary>The action a key starts, or null: the names <see cref="ApprovalDetailViewModel.StartAction"/> takes.</summary>
    public static string? ActionFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.A, KeyModifiers.None) => ApprovalActions.Approve.Name,
        (Key.X, KeyModifiers.None) => ApprovalActions.Reject.Name,
        (Key.O, KeyModifiers.None) => ApprovalActions.Open.Name,
        _ => null,
    };
}
