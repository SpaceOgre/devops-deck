using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Shared.Items;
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
        var share = Ui.Flat(Ui.Icon("Icon.Phone.Share", Sizes.BarIcon), () => Share(shell, shareTitle, address!), "Share the link");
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

    /// <summary>
    /// What an item is, with its id as a button that copies the number. The id is measured first, so it is whole, and the
    /// rest of the line is cut.
    /// </summary>
    /// <param name="shell">The shell.</param>
    /// <param name="shown">The id as the bar writes it: <c>!4809</c>, <c>4102</c>, <c>#9117</c>.</param>
    /// <param name="id">The number that is copied.</param>
    /// <param name="rest">What else the line says.</param>
    /// <param name="isIdFirst">Whether the id stands before the rest.</param>
    /// <param name="size">The id's text size.</param>
    internal static Control WithId(Shell shell, string shown, int id, Control rest, bool isIdFirst, string size = TextSize.Base)
    {
        var number = CopiedId.Of(id);
        var content = Ui.Row(Sizes.SmallGap, Ui.Text(shown, size, "Text.Secondary", wrap: false), Ui.Icon("Icon.Copy", Sizes.SmallIcon));
        var copy = Ui.Flat(content, () => Copy(shell, number), $"Copy {number}");

        // The bar is no higher with large text.
        copy.Padding = new Thickness(Sizes.SmallGap, 0);
        DockPanel.SetDock(copy, isIdFirst ? Dock.Left : Dock.Right);
        rest.VerticalAlignment = VerticalAlignment.Center;
        return new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, HorizontalSpacing = Sizes.SmallGap, Children = { copy, rest } };
    }

    private static void Share(Shell shell, string title, Uri address)
    {
        if (Host.Device.Texts.Share(title, address.AbsoluteUri) is { } why)
        {
            shell.Notice(why);
        }
    }

    // The system itself says that it was copied.
    private static void Copy(Shell shell, string number)
    {
        if (!Host.Device.Texts.Copy("Id", number))
        {
            shell.Notice(CopiedId.Failed);
        }
    }
}
