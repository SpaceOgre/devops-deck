using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// A wiki page being read. "On this page" shows from two headings, in a pane of <c>Size.PageOutline.PaneMin</c>, unless hidden.
/// Full width takes the header, the text and the outline to the pane's edges; the place read stays where it was.
/// </summary>
public partial class WikiPageView : UserControl
{
    private WikiPageViewModel? _page;

    public WikiPageView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(VisualRoot is not null ? DataContext as WikiPageViewModel : null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as WikiPageViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Follow(null);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        PlaceLayout();
    }

    private void Follow(WikiPageViewModel? page)
    {
        if (_page is { } old)
        {
            old.TextShown -= OnTextShown;
            old.PicturesAgain -= OnPicturesAgain;
            old.GoToHeading -= OnGoToHeading;
            old.PropertyChanged -= OnPageChanged;
        }

        _page = page;
        if (page is not null)
        {
            page.TextShown += OnTextShown;
            page.PicturesAgain += OnPicturesAgain;
            page.GoToHeading += OnGoToHeading;
            page.PropertyChanged += OnPageChanged;
            if (page.TakeWaitingHeading() is { } heading)
            {
                OnGoToHeading(page, heading);
            }
        }

        PlaceLayout();
    }

    private void OnPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WikiPageViewModel.HasHeadings))
        {
            ApplyLayout();
        }
        else if (e.PropertyName is nameof(WikiPageViewModel.IsFullWidth) or nameof(WikiPageViewModel.IsOutlineHidden))
        {
            var restore = Text.KeepPlace();
            ApplyLayout();
            restore();
        }
    }

    // The pane has a size now: the page is told what it has room for.
    private void PlaceLayout()
    {
        if (_page is { } page && Bounds.Width > 0)
        {
            page.HasOutlineRoom = this.TryFindResource("Size.PageOutline.PaneMin", out var min) && min is double least && Bounds.Width >= least;
            var header = Head.Child?.Margin ?? default;
            page.IsWiderThanReadable = this.TryFindResource("Size.PaneContent.Max", out var max) && max is double readable && Bounds.Width > readable + header.Left + header.Right;
        }

        ApplyLayout();
    }

    private void ApplyLayout()
    {
        foreach (var width in (ReadableWidth[])[Head, BodyWidth, OutlineWidth])
        {
            if (_page?.IsFullWidth == true)
            {
                width.MaxContentWidth = double.PositiveInfinity;
            }
            else
            {
                width.ClearValue(ReadableWidth.MaxContentWidthProperty);
            }
        }

        var shows = _page?.ShowsOutline == true;
        Outline.IsVisible = shows;
        OutlineRoom.IsVisible = shows;
    }

    private void OnTextShown(object? sender, EventArgs e) => Scroll.Offset = default;

    private void OnPicturesAgain(object? sender, EventArgs e) => Text.RenderAgain();

    // The text is laid out first: it may have been given a moment ago.
    private void OnGoToHeading(object? sender, int index) =>
        Dispatcher.UIThread.Post(() => Text.ScrollToHeading(index), DispatcherPriority.Loaded);
}
