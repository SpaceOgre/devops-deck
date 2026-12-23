using Avalonia.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The Deployments page's keys for the router (<see cref="PaneKeys"/>): one selection across the approvals waiting for me
/// and the deploy targets, so the selected kind's keys are the ones asked; a key of the other kind is refused with a
/// notice. A deploy target's own key now is O (its current run in the browser); Ctrl+C and Ctrl+Shift+C are the router's
/// copy keys. Deploy, Redeploy and Roll back have no key on purpose:
/// each opens a dialog that writes to a deploy pipeline, and a single stray key should not start one; they are buttons,
/// palette commands and <c>--action</c> names.
/// </summary>
public static class DeploymentsKeyboard
{
    /// <summary>The deploy target kind's keys: Enter is the router's (focus the detail pane).</summary>
    public static KeyKind Kind { get; } = new("deploy target", ActionFor);

    /// <summary>Every kind of row the page shows, in the page's order.</summary>
    public static IReadOnlyList<KeyKind> Kinds { get; } = [ApprovalKeyboard.Kind, Kind];

    /// <summary>The page's keys now: the selection and its kind.</summary>
    public static PaneKeyMap MapFor(DeploymentsViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var kind = page.ShowsApproval ? ApprovalKeyboard.Kind : page.ShowsTarget ? Kind : null;
        return new PaneKeyMap(kind is null ? null : page.SubjectName, kind, Kinds);
    }

    /// <summary>The action a key starts, or null: the names <see cref="DeploymentTargetDetailViewModel.StartAction"/> takes.</summary>
    public static string? ActionFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.O, KeyModifiers.None) => DeploymentActions.Open.Name,
        _ => null,
    };
}
