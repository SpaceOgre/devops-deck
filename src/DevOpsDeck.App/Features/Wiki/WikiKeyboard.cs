using Avalonia.Input;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A wiki page's keys for the router (<see cref="PaneKeys"/>): O opens it in the browser. Copying is the router's.</summary>
public static class WikiKeyboard
{
    public static KeyKind Kind { get; } = new("wiki page", ActionFor);

    /// <summary>The action a key starts, or null.</summary>
    public static string? ActionFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.O, KeyModifiers.None) => WikiActions.Open.Name,
        _ => null,
    };

    /// <summary>The page's keys now.</summary>
    public static PaneKeyMap MapFor(WikiViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var subject = page.SubjectName;
        return new PaneKeyMap(subject, subject is null ? null : Kind, [Kind]);
    }
}
