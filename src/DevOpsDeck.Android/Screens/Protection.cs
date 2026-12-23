using Avalonia.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The switch "Ask for fingerprint" with what it is for, in connecting and in Settings.</summary>
internal static class Protection
{
    internal static Control Fingerprint(Shell shell, Phone.PhoneApp app) =>
        Ui.Switch(LockWords.Ask, LockWords.Under(app.Settings.AskFingerprint), app.Settings.AskFingerprint, () => _ = ToggleAsync(shell, app));

    private static async Task ToggleAsync(Shell shell, Phone.PhoneApp app)
    {
        if (app.Settings.AskFingerprint)
        {
            app.Set(s => s with { AskFingerprint = false });
        }
        else if (MainActivity.Current is not { } activity || !PhoneUi.Fingerprint.IsPossible(activity))
        {
            shell.Notice("Set a fingerprint or a screen lock in Android's settings first.");
        }
        else
        {
            await app.TurnLockOnAsync(() => PhoneUi.Fingerprint.AskAsync(activity, "Ask when DevOpsDeck opens"));
        }
    }
}
