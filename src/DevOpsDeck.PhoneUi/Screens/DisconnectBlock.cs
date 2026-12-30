using Avalonia.Automation;
using Avalonia.Controls;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>"Disconnect and remove everything", which asks once more in its place.</summary>
internal sealed class DisconnectBlock : StackPanel
{
    private const string Red = "Status.Failed.Foreground";

    private readonly Phone.PhoneApp _app;

    internal DisconnectBlock(Phone.PhoneApp app)
    {
        _app = app;
        if (app.IsDisconnecting)
        {
            Wait();
        }
        else
        {
            Offer();
        }
    }

    private void Offer()
    {
        Children.Clear();
        Children.Add(Ui.Setting("Disconnect and remove everything", "the token, all that was read, and comments and texts that are not sent, on this phone", null, "Disconnect and remove everything from this phone", Ask, Red));
    }

    private void Disconnect()
    {
        _app.Disconnect();
        if (_app.IsDisconnecting)
        {
            Wait();
        }
    }

    private void Wait()
    {
        Children.Clear();
        var words = Ui.Text("Your answer to an approval is on its way. Everything is removed as soon as that has ended.");
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        Children.Add(Ui.Padded(words, Sizes.IconGap, Sizes.IconGap));
    }

    private void Ask()
    {
        Children.Clear();
        var words = Ui.Text("Remove the token, the lists, the comments and texts that are not sent and the settings from this phone? The token itself still works until you revoke it in Azure DevOps.");
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        Children.Add(Ui.Padded(
            Ui.Column(Sizes.IconGap, words, Ui.Wrapped(Ui.Secondary("Remove everything", Disconnect, Red), Ui.Secondary("Keep it", Offer))), Sizes.IconGap, Sizes.IconGap));
    }
}
