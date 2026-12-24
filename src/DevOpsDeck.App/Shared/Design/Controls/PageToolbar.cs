using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.Primitives;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The bar above a page's list pane: the page's title, its sync status (<c>Updated 09:41</c>) and a Refresh button
/// with its F5 key hint. A page with more than one view gives <see cref="Views"/>: its tabs then stand where the title
/// was (the title is the tab list's accessible name), and when the pane is narrow the status goes first, then Refresh
/// becomes its icon (<see cref="ToolbarViewsPanel"/>).
/// </summary>
public class PageToolbar : TemplatedControl
{
    /// <summary>The page's own button between the status and Refresh, for a page without views; null for none.</summary>
    public static readonly StyledProperty<object?> ExtraProperty =
        AvaloniaProperty.Register<PageToolbar, object?>(nameof(Extra));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<PageToolbar, string?>(nameof(Title));

    public static readonly StyledProperty<string?> StatusProperty =
        AvaloniaProperty.Register<PageToolbar, string?>(nameof(Status));

    public static readonly StyledProperty<ICommand?> RefreshCommandProperty =
        AvaloniaProperty.Register<PageToolbar, ICommand?>(nameof(RefreshCommand));

    public static readonly StyledProperty<PageViews?> ViewsProperty =
        AvaloniaProperty.Register<PageToolbar, PageViews?>(nameof(Views));

    /// <summary>The page's views as tabs in the title's place; null for a page with one view.</summary>
    public PageViews? Views
    {
        get => GetValue(ViewsProperty);
        set => SetValue(ViewsProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    public ICommand? RefreshCommand
    {
        get => GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    public object? Extra
    {
        get => GetValue(ExtraProperty);
        set => SetValue(ExtraProperty, value);
    }
}
