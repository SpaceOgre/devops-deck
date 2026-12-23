using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The top of a place: its name, a line under it, and the search, which every place has.</summary>
internal static class PlaceHeader
{
    internal static Control Build(Shell shell, string title, Control? under = null, bool withSettings = false)
    {
        var name = Ui.Text(title, TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(name, 1);
        return Around(shell, Ui.Padded(under is null ? name : Ui.Column(2, name, under), Sizes.IconGap), withSettings);
    }

    internal static Control Around(Shell shell, Control words, bool withSettings = false)
    {
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(words);
        var buttons = Ui.Row(0, Ui.Flat(Ui.Icon("Icon.Search", Sizes.BarIcon), () => shell.Navigation.Push(new SearchScreen()), "Search"));
        if (withSettings)
        {
            buttons.Children.Add(Ui.Flat(Ui.Icon("Icon.Settings", Sizes.BarIcon), () => shell.Navigation.Push(new SettingsScreen()), "Settings"));
        }

        buttons.VerticalAlignment = VerticalAlignment.Top;
        buttons.Margin = new Thickness(0, Sizes.SmallGap, Sizes.SmallGap, 0);
        top.Children.Add(buttons.At(column: 1));
        return top;
    }
}
