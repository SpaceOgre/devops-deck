using Avalonia.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The switch "Ask for fingerprint" with what it is for, in connecting and in Settings.</summary>
internal static class Protection
{
    internal static Control Fingerprint(Shell shell, Phone.PhoneApp app) =>
        !Host.Device.Lock.IsOnThisPhone ? Ui.Padded(Ui.Small(Host.Device.Lock.NotPossible, "Text.Secondary"), Sizes.IconGap, Sizes.Edge) : Ui.Switch(LockWords.Ask(app.Environment.Os), LockWords.Under(app.Settings.AskFingerprint, app.Environment.Os), app.Settings.AskFingerprint, () => _ = ToggleAsync(shell, app));

    private static async Task ToggleAsync(Shell shell, Phone.PhoneApp app)
    {
        if (app.Settings.AskFingerprint)
        {
            app.Set(s => s with { AskFingerprint = false });
        }
        else if (!Host.Device.Lock.IsPossible)
        {
            shell.Notice(Host.Device.Lock.NotPossible);
        }
        else
        {
            await app.TurnLockOnAsync(() => Host.Device.Lock.AskAsync("Ask when DevOpsDeck opens"));
        }
    }
}
