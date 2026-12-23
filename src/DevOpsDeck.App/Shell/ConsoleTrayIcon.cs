namespace DevOpsDeck.App.Shell;

/// <summary>
/// The tray icon in fixture mode: nothing real shows (agents run several fixture instances at once); what would show is
/// printed to stderr ("Fixture mode: would show the tray icon …") when it changes, as the other fixture services do.
/// </summary>
internal sealed class ConsoleTrayIcon(TextWriter output) : ITrayIcon
{
    private string? _shown;

    public event EventHandler? Clicked
    {
        add { }
        remove { }
    }

    public void Show(TrayState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var menu = string.Join(" | ", state.Menu.Where(m => !m.IsSeparator).Select(m => m.IsEnabled ? m.Header : $"({m.Header})"));
        var text = $"Fixture mode: would show the tray icon \"{state.ToolTip}\" with the menu {menu}";
        if (text != _shown)
        {
            _shown = text;
            output.WriteLine(text);
        }
    }

    public void Hide()
    {
        if (_shown is not null)
        {
            _shown = null;
            output.WriteLine("Fixture mode: would remove the tray icon");
        }
    }

    public void Dispose() => Hide();
}
