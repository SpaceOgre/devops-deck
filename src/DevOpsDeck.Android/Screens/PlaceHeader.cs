using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The top of a place: its name, a line under it, the search and Settings, which every place has.</summary>
internal static class PlaceHeader
{
    internal static Control Build(Shell shell, Place place, PlaceLineView line)
    {
        var name = Title(Navigation.NameOf(place));
        AutomationProperties.SetHeadingLevel(name, 1);
        return Around(shell, Words(name, line));
    }

    /// <summary>A place's title: one line, also in the largest text, so that every place begins at the same height.</summary>
    internal static TextBlock Title(string text) => Ui.Text(text, TextSize.Place, bold: true, wrap: false);

    /// <summary>The title and the line under it, where they are in every place.</summary>
    internal static Border Words(Control title, PlaceLineView line) =>
        new() { Child = Ui.Column(2, title, line), Padding = new Thickness(Sizes.Edge, Sizes.IconGap, Sizes.Gap, Sizes.Gap) };

    internal static Control Around(Shell shell, Control words)
    {
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(words);
        var buttons = Ui.Row(
            0,
            Ui.Flat(Ui.Icon("Icon.Search", Sizes.BarIcon), () => shell.Navigation.Push(new SearchScreen()), "Search"),
            Ui.Flat(Ui.Icon("Icon.Settings", Sizes.BarIcon), () => shell.Navigation.Push(new SettingsScreen()), "Settings"));
        buttons.VerticalAlignment = VerticalAlignment.Top;
        buttons.Margin = new Thickness(0, Sizes.SmallGap, Sizes.SmallGap, 0);
        top.Children.Add(buttons.At(column: 1));
        return top;
    }
}
