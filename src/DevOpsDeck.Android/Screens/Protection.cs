using Avalonia.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The switch "Ask for fingerprint" with what it is for, in connecting and in Settings.</summary>
internal static class Protection
{
    internal static Control Fingerprint(Shell shell, Phone.PhoneApp app) =>
        Ui.Switch(LockWords.Ask, LockWords.Under(app.Settings.AskFingerprint), app.Settings.AskFingerprint, () => _ = ToggleAsync(shell, app));

    // Asked once before it is on: a phone whose question does not work would close the app for good.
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
        else if (await PhoneUi.Fingerprint.AskAsync(activity, "Ask when DevOpsDeck opens"))
        {
            app.Set(s => s with { AskFingerprint = true });
        }
    }
}
