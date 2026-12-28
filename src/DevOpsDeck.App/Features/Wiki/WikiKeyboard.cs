using Avalonia.Input;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A wiki page's keys for the router (<see cref="PaneKeys"/>): E edits it, N makes one below it, O opens it in the browser, W changes its width, T hides or shows "On this page". Copying is the router's.</summary>
public static class WikiKeyboard
{
    public static KeyKind Kind { get; } = new("wiki page", ActionFor);

    /// <summary>The action a key starts, or null.</summary>
    public static string? ActionFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.E, KeyModifiers.None) => WikiActions.Edit.Name,
        (Key.N, KeyModifiers.None) => WikiActions.NewSubPage.Name,
        (Key.O, KeyModifiers.None) => WikiActions.Open.Name,
        (Key.W, KeyModifiers.None) => WikiActions.WidthName,
        (Key.T, KeyModifiers.None) => WikiActions.OutlineName,
        _ => null,
    };

    /// <summary>The page's keys now.</summary>
    public static PaneKeyMap MapFor(WikiViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!page.HasList)
        {
            // The editor: its keys are its own, and of the router's only the side pane's.
            return new PaneKeyMap(page.SubjectName, null, []) { NoList = true };
        }

        var subject = page.SubjectName;
        return new PaneKeyMap(subject, subject is null ? null : Kind, [Kind]);
    }
}
