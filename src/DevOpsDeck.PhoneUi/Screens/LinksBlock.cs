using Avalonia.Automation;
using Avalonia.Controls;
using DevOpsDeck.Phone.Links;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>Links from other apps in Settings: whether Android gives them to the app, the way to its page, and what to do when it does not.</summary>
internal sealed class LinksBlock : StackPanel
{
    private readonly StackPanel _explained = new();

    internal LinksBlock(Shell shell, LinkSetup? setup)
    {
        var (under, button) = (LinkSetup.Under(setup), LinkSetup.Button(setup));
        void Open()
        {
            if (MainActivity.Current is not { } activity || !LinkState.OpenPage(activity))
            {
                shell.Notice("This phone has no page for that. Look for DevOpsDeck under Apps in Android's settings.");
            }
        }

        var isOn = setup is { IsOn: true };
        var open = isOn || setup is null ? Ui.Secondary(button, Open) : Ui.Primary(button, Open);
        var row = Ui.Setting(LinkWords.Title, isOn ? under : $"{under}\n{LinkWords.Steps}", open.Named($"{button}: {LinkWords.Title}"), LinkWords.Title, null);
        Children.Add(row);
        Children.Add(_explained);
        Explain(isOpen: false);
    }

    private void Explain(bool isOpen)
    {
        _explained.Children.Clear();
        _explained.Children.Add(Ui.Setting(
            LinkWords.How, null, Ui.Text("?", colour: "Text.Accent", bold: true), $"{LinkWords.How}, {(isOpen ? "shown" : "show")}", () => Explain(!isOpen)));
        if (isOpen)
        {
            var words = Ui.Column(Sizes.Gap);
            words.Children.AddRange(LinkWords.Explained.Select(p => Ui.Small(p, "Text.Secondary")));
            AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
            _explained.Children.Add(Ui.Padded(words, Sizes.IconGap, Sizes.IconGap));
        }
    }
}
