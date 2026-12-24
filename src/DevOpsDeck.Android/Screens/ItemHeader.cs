using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The bar over an item: back, what it is, share and open in the browser.</summary>
internal static class ItemHeader
{
    /// <param name="shell">The shell.</param>
    /// <param name="title">What it is, in a line that is cut at the end.</param>
    /// <param name="shareTitle">What a share calls it.</param>
    /// <param name="address">Its page in the browser; null while it is not known: the two buttons are off.</param>
    internal static Control Build(Shell shell, string title, string shareTitle, Uri? address) =>
        Build(shell, Ui.Text(title, colour: "Text.Secondary", wrap: false), shareTitle, address);

    /// <param name="shell">The shell.</param>
    /// <param name="name">What it is, in one line.</param>
    /// <param name="shareTitle">What a share calls it.</param>
    /// <param name="address">Its page in the browser; null while it is not known: the two buttons are off.</param>
    /// <param name="first">A button of the screen's own, before the two.</param>
    internal static Control Build(Shell shell, Control name, string shareTitle, Uri? address, Control? first = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), Margin = new Thickness(Sizes.SmallGap, Sizes.SmallGap) };
        grid.Children.Add(Ui.Flat(Ui.Icon("Icon.Back", Sizes.BarIcon, "Text.Primary"), shell.Back, "Back"));
        name.Margin = new Thickness(Sizes.SmallGap, 0);
        grid.Children.Add(name.At(column: 1));
        var share = Ui.Flat(Ui.Icon("Icon.Phone.Share", Sizes.BarIcon), () => MainActivity.Current?.Share(shareTitle, address!), "Share the link");
        var open = Ui.Flat(Ui.Icon("Icon.External", Sizes.BarIcon), () => shell.OpenInBrowser(address!), "Open in the browser");
        share.IsVisible = open.IsVisible = address is not null;
        if (first is not null)
        {
            grid.Children.Add(first.At(column: 2));
        }

        grid.Children.Add(share.At(column: 3));
        grid.Children.Add(open.At(column: 4));
        return grid;
    }
}
