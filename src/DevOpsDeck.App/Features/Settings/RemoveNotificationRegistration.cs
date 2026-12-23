using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Removes what the app registered with Windows for notifications, through the action pipeline: turns "Notify me" off,
/// clears the app's notifications from the notification centre, and deletes its keys under HKCU and its icon file.
/// Nothing is sent to Azure DevOps. Turning notifications on again registers anew. <c>--unregister</c> does the same
/// without a window.
/// </summary>
public static class RemoveNotificationRegistration
{
    /// <summary>The <c>--action</c> name on the Settings page.</summary>
    public const string ActionName = "remove-notification-registration";

    public const string Title = "Remove the notification registration?";

    public const string Description =
        "Notify me is turned off, the app's notifications leave the notification centre, and what DevOpsDeck registered "
        + "with Windows for them is deleted, with the choices you made for it in Windows Settings. No notification shows "
        + "until you turn Notify me on again, which registers the app again. Nothing is sent to Azure DevOps.";

    /// <summary>Only where something registers (Windows, not fixture mode).</summary>
    public static ActionAvailability Check(NotificationService? notifications) =>
        notifications is { CanRemoveRegistration: true }
            ? ActionAvailability.Available
            : ActionAvailability.Unavailable("Nothing is registered with the operating system here.");

    public static ActionRequest Create(NotificationService notifications)
    {
        ArgumentNullException.ThrowIfNull(notifications);
        var keys = string.Join('\n', NotificationRegistration.KeysOf(ToastIdentity.App).Select(k => $@"HKEY_CURRENT_USER\{k}"));
        return ActionRequest.ForLocalChoice(
            Title,
            Description,
            null,
            "Remove the registration",
            cancellation =>
            {
                notifications.RemoveRegistration();
                return Task.CompletedTask;
            },
            "Removing the registration…",
            "Removed the notification registration. Notify me is off; turning it on registers DevOpsDeck again.",
            "Turned off: Notify me\n"
                + "Cleared: DevOpsDeck's notifications in the notification centre\n"
                + $"Deleted from the registry:\n{keys}\n"
                + $"Deleted from the data folder: {NotificationIcon.FileName}\n\n"
                + "Nothing is sent to Azure DevOps.") with
        {
            Name = ActionName,
        };
    }
}
