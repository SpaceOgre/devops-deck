using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A wiki page being read. "On this page" shows from two headings, in a pane of <c>Size.PageOutline.PaneMin</c>.</summary>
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
        PlaceOutline();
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

        PlaceOutline();
    }

    private void OnPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WikiPageViewModel.HasHeadings))
        {
            PlaceOutline();
        }
    }

    private void PlaceOutline()
    {
        var shows = _page?.HasHeadings == true && this.TryFindResource("Size.PageOutline.PaneMin", out var min) && min is double least && Bounds.Width >= least;
        Outline.IsVisible = shows;
        OutlineRoom.IsVisible = shows;
    }

    private void OnTextShown(object? sender, EventArgs e) => Scroll.Offset = default;

    private void OnPicturesAgain(object? sender, EventArgs e) => Text.RenderAgain();

    // The text is laid out first: it may have been given a moment ago.
    private void OnGoToHeading(object? sender, int index) =>
        Dispatcher.UIThread.Post(() => Text.ScrollToHeading(index), DispatcherPriority.Loaded);
}
