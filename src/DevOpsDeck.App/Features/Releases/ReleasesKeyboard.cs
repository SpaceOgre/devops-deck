using Avalonia.Input;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// The Releases page's keys for the router (<see cref="PaneKeys"/>): one kind of row, the version, whose one key is O
/// (open the tag in the browser); Ctrl+C and Ctrl+Shift+C are the router's (Copy id and Copy link).
/// </summary>
public static class ReleasesKeyboard
{
    /// <summary>The kind's keys: Enter is the router's (focus the detail pane).</summary>
    public static KeyKind Kind { get; } = new("version", ActionFor);

    /// <summary>The action a key starts, or null: the names <see cref="ReleaseDetailViewModel.StartAction"/> takes.</summary>
    public static string? ActionFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.O, KeyModifiers.None) => ReleaseActions.Open.Name,
        _ => null,
    };

    /// <summary>The page's keys now: the selected version and its kind.</summary>
    public static PaneKeyMap MapFor(ReleasesViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var subject = page.SubjectName;
        return new PaneKeyMap(subject, subject is null ? null : Kind, [Kind]);
    }
}
