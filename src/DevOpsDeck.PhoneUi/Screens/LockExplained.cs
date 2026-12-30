using Avalonia.Automation;
using Avalonia.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>"How the lock and the token work": a row that opens its text under it, and closes it again.</summary>
internal sealed class LockExplained : StackPanel
{
    private readonly Shell _shell;
    private readonly Phone.PhoneApp _app;

    internal LockExplained(Shell shell, Phone.PhoneApp app)
    {
        _shell = shell;
        _app = app;
        Draw(isOpen: false);
    }

    private void Draw(bool isOpen)
    {
        Children.Clear();
        Children.Add(Ui.Setting(LockWords.How, null, Ui.Text("?", colour: "Text.Accent", bold: true), $"{LockWords.How}, {(isOpen ? "shown" : "show")}", () => Draw(!isOpen)));
        if (!isOpen)
        {
            return;
        }

        var words = Ui.Column(Sizes.Gap);
        words.Children.AddRange(LockWords.Explained(Host.App.Environment.Os).Select(p => Ui.Small(p, "Text.Secondary")));
        if (_app.TokenPage is { } page)
        {
            words.Children.Add(Ui.Small(page.AbsoluteUri, "Text.Secondary"));
            words.Children.Add(Ui.Wrapped(Ui.Secondary("Open it in the browser", () => _shell.OpenInBrowser(page), icon: "Icon.External")));
        }

        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        Children.Add(Ui.Padded(words, Sizes.IconGap, Sizes.IconGap));
    }
}
