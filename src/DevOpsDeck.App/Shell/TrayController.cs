using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The tray icon's rules, with no Avalonia type. The icon shows while the close button keeps the app running in the tray
/// (<see cref="WindowSettings.KeepsRunningInTray"/>) and only then: with Exit chosen, closing the window ends the app, so an
/// icon would only add clutter. A click on it shows the window; its menu is Open DevOpsDeck, Pause notifications for 1 hour
/// (or, while paused, "Paused until 10:30 · Resume"; off while notifications are off) and Exit. It follows the settings and
/// the pause as they change, and redraws itself when a pause ends.
/// </summary>
public sealed class TrayController : IDisposable
{
    public const string OpenText = "Open DevOpsDeck";
    public const string PauseText = "Pause notifications for 1 hour";
    public const string ExitText = "Exit";

    private readonly ITrayIcon _icon;
    private readonly SettingsStore _settings;
    private readonly NotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly Action _showWindow;
    private readonly Action _exit;
    private ITimer? _pauseEnds;
    private bool _started;
    private bool _disposed;

    /// <param name="icon">The icon.</param>
    /// <param name="settings">The settings (the close button's choice, notifications on or off).</param>
    /// <param name="notifications">The service holding the pause.</param>
    /// <param name="time">The clock the pause runs on.</param>
    /// <param name="post">Runs an action on the UI thread (a pause ends on a timer thread).</param>
    /// <param name="showWindow">Shows and focuses the window.</param>
    /// <param name="exit">Quits the app.</param>
    public TrayController(
        ITrayIcon icon,
        SettingsStore settings,
        NotificationService notifications,
        TimeProvider time,
        Action<Action> post,
        Action showWindow,
        Action exit)
    {
        _icon = icon ?? throw new ArgumentNullException(nameof(icon));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _post = post ?? throw new ArgumentNullException(nameof(post));
        _showWindow = showWindow ?? throw new ArgumentNullException(nameof(showWindow));
        _exit = exit ?? throw new ArgumentNullException(nameof(exit));
    }

    /// <summary>Whether the icon is shown now.</summary>
    public bool IsShown { get; private set; }

    /// <summary>What the icon shows now, or null while hidden.</summary>
    public TrayState? State { get; private set; }

    /// <summary>Follows the settings and the pause from now on, and shows the icon when the setting asks for it.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            return;
        }

        _started = true;
        _settings.Changed += OnSettingsChanged;
        _notifications.StatusChanged += OnStatusChanged;
        _icon.Clicked += OnClicked;
        Update();
    }

    /// <summary>Shows, updates or hides the icon from the settings and the pause as they are now.</summary>
    public void Update()
    {
        if (_disposed)
        {
            return;
        }

        _pauseEnds?.Dispose();
        _pauseEnds = null;
        if (!_settings.Current.WindowOptions.KeepsRunningInTray)
        {
            if (IsShown)
            {
                _icon.Hide();
            }

            IsShown = false;
            State = null;
            return;
        }

        var paused = _notifications.PausedUntil;
        var enabled = _settings.Current.NotificationOptions.Enabled;
        var pause = paused is { } until
            ? new TrayMenuItem($"Paused until {_notifications.LocalTime(until)} · Resume", _notifications.Resume)
            : new TrayMenuItem(PauseText, _notifications.Pause, enabled);
        State = new TrayState(
            paused is { } p ? $"DevOpsDeck · notifications paused until {_notifications.LocalTime(p)}" : "DevOpsDeck",
            [new TrayMenuItem(OpenText, _showWindow), pause, TrayMenuItem.Separator, new TrayMenuItem(ExitText, _exit)]);
        _icon.Show(State);
        IsShown = true;
        if (paused is { } end)
        {
            // Redraws the menu when the pause ends (the service itself needs no timer: it compares with the clock).
            var wait = end - _time.GetUtcNow();
            _pauseEnds = _time.CreateTimer(_ => _post(Update), null, wait > TimeSpan.Zero ? wait : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pauseEnds?.Dispose();
        if (_started)
        {
            _settings.Changed -= OnSettingsChanged;
            _notifications.StatusChanged -= OnStatusChanged;
            _icon.Clicked -= OnClicked;
        }

        _icon.Dispose();
        IsShown = false;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings) => Update();

    private void OnStatusChanged(object? sender, EventArgs e) => Update();

    private void OnClicked(object? sender, EventArgs e) => _showWindow();
}
