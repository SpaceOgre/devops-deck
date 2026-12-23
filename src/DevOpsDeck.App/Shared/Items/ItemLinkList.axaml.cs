using Avalonia.Controls;
using Avalonia.Interactivity;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>Shows a <see cref="LinkCursor"/> of <see cref="ItemLink"/>s; a click opens the link beside, Ctrl+click in the browser.</summary>
public partial class ItemLinkList : UserControl
{
    public ItemLinkList() => InitializeComponent();

    private void OnLinkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is LinkCursor cursor && sender is LinkButton { DataContext: CursorItem item } button)
        {
            _ = button.IsBrowserGesture ? cursor.OpenInBrowserAsync(item) : cursor.OpenAsync(item);
        }
    }
}
