using Avalonia.Controls;

namespace DevOpsDeck.App.Shell.SidePane;

/// <summary>
/// The views of the item tabs on screen, built once per tab from the shell's view map. A tab moved between the side pane
/// and the main area keeps its view, and with it what only the view knows (scroll places, an open menu's row); so do the
/// tabs going back shows again. Every other tab's view goes when it is no longer shown, and is built anew.
/// </summary>
internal sealed class ItemViews(ViewLocator views)
{
    private readonly Dictionary<object, Control> _views = new(ReferenceEqualityComparer.Instance);

    /// <summary>The view of <paramref name="content"/> (a slice's detail view model), or null for none.</summary>
    public Control? For(object? content)
    {
        if (content is null)
        {
            return null;
        }

        if (!_views.TryGetValue(content, out var view))
        {
            view = views.Build(content)!;
            view.DataContext = content;
            _views.Add(content, view);
        }

        return view;
    }

    /// <summary>Forgets every view but those of <paramref name="contents"/>.</summary>
    public void Keep(IEnumerable<object?> contents)
    {
        var kept = contents.OfType<object>().ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var gone in _views.Keys.Where(k => !kept.Contains(k)).ToList())
        {
            _views.Remove(gone, out var view);
            view!.DataContext = null;
        }
    }
}
