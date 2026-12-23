namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// The list pane's width the user chose by dragging the divider (<c>listPaneWidth</c> in settings), shared by every
/// page with a list and a detail pane. The view's <c>ListPaneSplitter</c> reads and saves it.
/// </summary>
public sealed class ListPaneWidth(SettingsStore settings)
{
    private readonly SettingsStore _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    /// <summary>The saved width, or null for the default (<c>Size.ListPane</c>).</summary>
    public double? Value => _settings.Current.ListPaneWidth;

    /// <summary>Saves the width after a drag, rounded to whole pixels; a width that is not a positive number is ignored.</summary>
    public void Save(double width)
    {
        if (double.IsFinite(width) && width > 0)
        {
            var rounded = Math.Round(width);
            _settings.Update(s => s with { ListPaneWidth = rounded });
        }
    }
}
