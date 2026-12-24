using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>Shows a <see cref="LinkCursor"/> of <see cref="ItemLink"/>s; a click opens the link beside, Ctrl+click in the browser.</summary>
public partial class ItemLinkList : UserControl
{
    /// <summary>The cursor's links it shows; null: all of them. A pane with links in more than one place has a list for each.</summary>
    public static readonly StyledProperty<IReadOnlyList<CursorItem>?> OnlyProperty =
        AvaloniaProperty.Register<ItemLinkList, IReadOnlyList<CursorItem>?>(nameof(Only));

    public ItemLinkList() => InitializeComponent();

    public IReadOnlyList<CursorItem>? Only
    {
        get => GetValue(OnlyProperty);
        set => SetValue(OnlyProperty, value);
    }

    private void OnLinkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is LinkCursor cursor && sender is LinkButton { DataContext: CursorItem item } button)
        {
            _ = button.IsBrowserGesture ? cursor.OpenInBrowserAsync(item) : cursor.OpenAsync(item);
        }
    }
}
