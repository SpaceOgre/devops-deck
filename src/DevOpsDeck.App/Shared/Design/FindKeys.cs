using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// Which controls keep their own find keys: Ctrl+F and typed text (<c>/</c>) inside them are theirs, never the page's
/// filter box. A control marks itself with <see cref="HandlesFindProperty"/> (the pull request file tree: its filter box
/// and type-to-find; the pull request diff while a diff is shown); the diff (<see cref="DiffView"/>) and a find row
/// (<see cref="FindBox"/>) always count. The pages with a filter box and a pull request pane (Pull requests, Merge queue)
/// ask <see cref="IsWithin"/> first.
/// </summary>
public static class FindKeys
{
    public static readonly AttachedProperty<bool> HandlesFindProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("HandlesFind", typeof(FindKeys));

    public static bool GetHandlesFind(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(HandlesFindProperty);
    }

    public static void SetHandlesFind(Control control, bool value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(HandlesFindProperty, value);
    }

    /// <summary>Whether <paramref name="source"/> (a key's source) is in a control that keeps its own find keys, or is one.</summary>
    public static bool IsWithin(object? source) =>
        source is Visual visual
        && visual.GetSelfAndVisualAncestors().OfType<Control>().Any(c => c is DiffView or FindBox || GetHandlesFind(c));
}
