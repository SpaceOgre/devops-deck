using Avalonia.Controls;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The switch "Ask for fingerprint", in connecting and in Settings.</summary>
internal static class Protection
{
    internal static Control Fingerprint(Shell shell, Phone.PhoneApp app, string when) =>
        Ui.Switch("Ask for fingerprint", when, app.Settings.AskFingerprint, () => _ = ToggleAsync(shell, app));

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
        else if (await PhoneUi.Fingerprint.AskAsync(activity, "Ask each time DevOpsDeck opens"))
        {
            app.Set(s => s with { AskFingerprint = true });
        }
    }
}
