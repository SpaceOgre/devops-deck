namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// The side pane's width the user chose by dragging its divider (<c>sidePaneWidth</c> in settings), one for the window.
/// The shell's side pane view reads and saves it; <c>PaneLayout</c> keeps it within the side pane's minimum and what the
/// list and the detail pane leave.
/// </summary>
public sealed class SidePaneWidth(SettingsStore settings)
{
    private readonly SettingsStore _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    /// <summary>The saved width, or null for the default (<c>Size.SidePane</c>, 440).</summary>
    public double? Value => _settings.Current.SidePaneWidth;

    /// <summary>Saves the width after a drag, rounded to whole pixels; a width that is not a positive number is ignored.</summary>
    public void Save(double width)
    {
        if (double.IsFinite(width) && width > 0)
        {
            var rounded = Math.Round(width);
            _settings.Update(s => s with { SidePaneWidth = rounded });
        }
    }
}
