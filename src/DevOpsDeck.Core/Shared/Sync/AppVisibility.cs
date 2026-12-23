namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// Whether the main window can be seen, and whether the machine saves power. The shell sets
/// <see cref="IsWindowVisible"/> (minimised or hidden to the tray means not visible); sync sources stop polling while it
/// is false, except those a notification kind leases, which poll every <see cref="SyncSchedule.HiddenInterval"/> (doubled
/// while <see cref="IsBatterySaverOn"/>), and catch up when it turns true.
/// </summary>
public sealed class AppVisibility
{
    private bool _isWindowVisible = true;

    public event EventHandler? Changed;

    public bool IsWindowVisible
    {
        get => _isWindowVisible;
        set
        {
            if (_isWindowVisible != value)
            {
                _isWindowVisible = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// Reads whether Windows' battery saver is on (<see cref="PowerStatus.IsBatterySaverOn"/> in the app, false by default);
    /// read each time a source works out its next wait while the window cannot be seen.
    /// </summary>
    public Func<bool> BatterySaver { get; set; } = static () => false;

    /// <summary>Whether battery saver is on now.</summary>
    public bool IsBatterySaverOn => BatterySaver();
}
