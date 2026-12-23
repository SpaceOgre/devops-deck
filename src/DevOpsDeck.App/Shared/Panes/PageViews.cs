using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>
/// The views of a page that has more than one (<see cref="IPanePage.Views"/>): the page's toolbar draws them as tabs in
/// the title's place (<c>PageToolbar.Views</c>) and Ctrl+1 to Ctrl+3 choose one from any pane (<see cref="PaneKeys"/>).
/// The page's own state is the truth: it shows a view in <c>show</c> and marks it with <see cref="Select"/>. Holds no
/// Avalonia types.
/// </summary>
public sealed class PageViews
{
    /// <summary>The most views a page can have: there is a key for each.</summary>
    public const int Max = 3;

    private readonly PaneFocus _panes;
    private readonly Action<int> _show;

    /// <param name="panes">The window's pane focus: choosing a view moves it to the list's rows.</param>
    /// <param name="show">Shows the view with this index (from 0).</param>
    /// <param name="names">The views' names, in order; at most <see cref="Max"/>.</param>
    public PageViews(PaneFocus panes, Action<int> show, params IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(panes);
        ArgumentNullException.ThrowIfNull(show);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(names.Count, Max);
        _panes = panes;
        _show = show;
        Tabs = [.. names.Select((name, i) => new PageViewTab(
            name,
            i + 1,
            new RelayCommand(() => Choose(i + 1)),
            new RelayCommand(() => Choose(i + 1, withoutRing: true))))];
    }

    public IReadOnlyList<PageViewTab> Tabs { get; }

    /// <summary>Marks the view with this index (from 0) as the one shown.</summary>
    public void Select(int index)
    {
        for (var i = 0; i < Tabs.Count; i++)
        {
            Tabs[i].IsSelected = i == index;
        }
    }

    /// <summary>
    /// Shows view <paramref name="number"/> (from 1, as its key) and moves the focus to the list's selected row, so the
    /// list keys work at once (also when it is the view already shown); false when there is no such view.
    /// </summary>
    /// <param name="number">1 for the first view.</param>
    /// <param name="withoutRing">No key chose it (a click on the tab): the row shows no focus ring.</param>
    public bool Choose(int number, bool withoutRing = false)
    {
        if (number < 1 || number > Tabs.Count)
        {
            return false;
        }

        _show(number - 1);
        _panes.FocusRows(withoutRing);
        return true;
    }
}

/// <summary>One view's tab.</summary>
public sealed partial class PageViewTab(string name, int number, ICommand command, ICommand clickCommand) : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>The key that chooses the view (<c>Ctrl+2</c>), named in the tab's tooltip.</summary>
    public string Shortcut { get; } = $"Ctrl+{number}";

    /// <summary>Chooses the view from the keyboard (Enter or Space on the tab): the row it focuses shows the ring.</summary>
    public ICommand Command { get; } = command;

    /// <summary>Chooses the view by a pointer click on the tab: no focus ring.</summary>
    public ICommand ClickCommand { get; } = clickCommand;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>A short count or text beside the name (<c>4 not sent</c>); null or empty for none.</summary>
    [ObservableProperty]
    public partial string? Badge { get; set; }
}
