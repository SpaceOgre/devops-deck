using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Logging;

namespace DevOpsDeck.App.Shared.Notifications;

/// <summary>One notification as the notifier shows it: the text chosen by the setting, and what a click opens.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Key">Its tag: a later notification with the same key replaces it.</param>
/// <param name="Title">The title line.</param>
/// <param name="Body">The body line.</param>
/// <param name="Item">What a click opens beside the page, or null.</param>
/// <param name="PageKey">The page a click opens when there is no item (a summary), or null.</param>
/// <param name="Connection">The connection it was found on (<c>ActiveConnection.CacheKey</c>); a click on another one opens nothing.</param>
/// <param name="Count">How many events it stands for.</param>
/// <param name="ExpiresAt">When the notification centre should drop it (a day after it was shown).</param>
public sealed record NotificationToast(
    NotificationKind Kind,
    string Key,
    string Title,
    string Body,
    ItemRef? Item,
    string? PageKey,
    string Connection,
    int Count,
    DateTimeOffset ExpiresAt)
{
    /// <summary>The id of the project it was found in: a click opens the item there, whichever project is the first by then.</summary>
    public Guid? Project { get; init; }

    /// <summary>The same for another project than the first, else null: its summary then does not replace the first one's.</summary>
    public Guid? OtherProject { get; init; }

    /// <summary>The test notification of Settings: shown like any other, opens nothing.</summary>
    public bool IsTest { get; init; }
}

/// <summary>Where the notifier stands: whether it shows anything outside the app, and in words what is missing.</summary>
/// <param name="ShowsNative">Whether notifications reach the operating system (none do in this version).</param>
/// <param name="Text">The status line Settings shows.</param>
public sealed record NotifierStatus(bool ShowsNative, string Text);

/// <summary>
/// Shows notifications: <see cref="WindowsToastNotifier"/> on Windows, <see cref="LogNotifier"/> elsewhere and in fixture
/// mode (the kind and count in the log, and in fixture mode the text on stderr), a recording one in tests.
/// </summary>
public interface INotifier
{
    /// <summary>Where the notifier stands, as last read (<see cref="RefreshStatus"/> reads it again).</summary>
    NotifierStatus Status { get; }

    void Show(NotificationToast toast);

    /// <summary>Reads again what the platform says (Windows' setting for the app), for the Notifications page.</summary>
    void RefreshStatus();

    /// <summary>Removes every notification the app showed from the notification centre (notifications turned off, another organisation).</summary>
    void Clear();
}

/// <summary>
/// The notifier where there is no native one (macOS and Linux for now, and fixture mode): one log line per notification,
/// by kind and count only (never a title, an id or text), and in fixture mode the whole text on stderr ("Fixture mode:
/// would notify …"), as the other fixture launchers print what they would do. Nothing is shown outside the app.
/// </summary>
public sealed class LogNotifier(IAppLog log, TextWriter? console = null) : INotifier
{
    public NotifierStatus Status { get; } = new(
        false,
        console is null
            ? "Nothing shows outside the app on this system yet: each notification's kind is noted in the log only."
            : "Fixture mode: notifications are printed to the console, nothing shows outside the app.");

    public void Show(NotificationToast toast)
    {
        ArgumentNullException.ThrowIfNull(toast);
        var what = toast.IsTest ? "test" : NotificationKinds.Name(toast.Kind);
        log.Info("notifications", $"Would notify ({what}), {toast.Count} {(toast.Count == 1 ? "event" : "events")}; nothing native is shown yet.");
        console?.WriteLine($"Fixture mode: would notify {toast.Title} · {toast.Body}{(toast.Item is { } item ? $" (opens {item})" : toast.PageKey is { } page ? $" (opens the {page} page)" : string.Empty)}");
    }

    public void RefreshStatus()
    {
    }

    public void Clear()
    {
    }
}
