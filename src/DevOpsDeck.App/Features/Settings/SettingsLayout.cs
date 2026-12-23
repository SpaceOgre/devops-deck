namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// When the Settings page folds its menu into a button: when the page beside it would get less than a detail pane's
/// minimum, and on the two wide pages (Edit as JSON, the Deployments form) already when they would get less than their
/// full width.
/// </summary>
/// <param name="Menu">The menu's width (<c>Size.SideMenu</c>).</param>
/// <param name="PageMin">The least a page takes (<c>Size.DetailPane.Min</c>).</param>
/// <param name="WidePage">What a wide page takes in full: its widest content and its margins.</param>
public readonly record struct SettingsLayout(double Menu, double PageMin, double WidePage)
{
    /// <summary>The narrowest view that shows the menu.</summary>
    public double MenuFrom(bool isWidePage) => Menu + (isWidePage ? WidePage : PageMin);

    public bool Folds(double width, bool isWidePage) => width < MenuFrom(isWidePage);
}
