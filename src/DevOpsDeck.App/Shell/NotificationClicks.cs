using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Notifications;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// Where a click on a toast lands, on the UI thread, once the window is in front: the arguments Windows handed the
/// activator are read as untrusted text (<see cref="NotificationActivation.TryParse"/>), and what they ask for is opened
/// through <see cref="NotificationService.Open(NotificationActivation)"/>. A click that arrives before the app is ready
/// (a click that started it: <c>-ToastActivated</c>) waits until the first page has loaded with the saved connection,
/// then opens; only the last such click is kept. Holds no Avalonia type.
/// </summary>
public sealed class NotificationClicks(NotificationService service, IAppLog log)
{
    private NotificationActivation? _pending;

    /// <summary>Whether the first page has loaded, so a click opens at once.</summary>
    public bool IsReady { get; private set; }

    /// <summary>The click waiting for <see cref="Ready"/>, if any.</summary>
    public NotificationActivation? Pending => _pending;

    /// <summary>A click's arguments; false when they are refused (nothing opens).</summary>
    public bool Receive(string? arguments)
    {
        if (!NotificationActivation.TryParse(arguments, out var activation))
        {
            log.Warning("notifications", "A notification's click carried arguments the app does not accept; it opened nothing.");
            return false;
        }

        log.Info("notifications", $"A notification was clicked ({(activation.Kind is { } kind ? NotificationKinds.Name(kind) : NotificationActivation.TestKind)}).");
        if (!IsReady)
        {
            _pending = activation;
            return true;
        }

        _ = service.Open(activation);
        return true;
    }

    /// <summary>The first page has loaded: opens the click that started the app, if any.</summary>
    public void Ready()
    {
        if (IsReady)
        {
            return;
        }

        IsReady = true;
        if (_pending is { } activation)
        {
            _pending = null;
            _ = service.Open(activation);
        }
    }
}
