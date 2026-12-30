using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Diagrams;
using DevOpsDeck.PhoneUi.Controls;
using PhoneShell = DevOpsDeck.PhoneUi.Shell;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// The phone's own in place of the desktop's: a Mermaid diagram in a text, drawn as wide as the page at most, which a tap
/// opens large; or its text, with the reason. It is drawn when it is near what is in sight, and what is in sight stays where it
/// is when its height is known.
/// </summary>
internal sealed class DiagramView : Decorator
{
    /// <summary>
    /// The typeface the room for words was reckoned with, whatever the phone's own is: a wider one would write over the lines.
    /// It is read when the first diagram is drawn.
    /// </summary>
    internal static readonly FontFamily Font = new("avares://Avalonia.Fonts.Inter/Assets#Inter, $Default");

    internal static readonly FontFamily MonoFont = new("monospace");

    private static readonly TimeSpan _untilLifted = TimeSpan.FromMilliseconds(100);

    private readonly string _written;
    private readonly MarkdownView _host;
    private readonly Uri? _address;
    private readonly DiagramPainter _painter;
    private Rect _sight;
    private Drawn? _shown;
    private Drawn? _next;
    private IReadOnlyList<Visual> _around = [];

    public DiagramView(string written, MarkdownView host)
    {
        _written = written;
        _host = host;
        _address = MarkdownLinks.ToWeb(host.WebAddress);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Margin = new Thickness(0, Sizes.SmallGap);
        Child = Framed(new Border { Child = Ui.Small("Drawing the diagram…"), Padding = new Thickness(Sizes.IconGap) }.Token(MinHeightProperty, "Size.Diagram.Waiting"));
        _painter = new DiagramPainter(this, Show);
        EffectiveViewportChanged += (_, e) =>
        {
            _sight = e.EffectiveViewport;
            Dispatcher.UIThread.Post(Follow);
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // A screen under another one stays where it is, unseen.
        _around = [.. this.GetVisualAncestors()];
        foreach (var around in _around)
        {
            around.PropertyChanged += OnAroundChanged;
        }

        Dispatcher.UIThread.Post(Follow);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        foreach (var around in _around)
        {
            around.PropertyChanged -= OnAroundChanged;
        }

        _around = [];
        base.OnDetachedFromVisualTree(e);
    }

    private void OnAroundChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty)
        {
            Dispatcher.UIThread.Post(Follow);
        }
    }

    // One screen before it is in sight, and no longer than that: under another screen nothing is drawn, nor in another theme.
    private void Follow()
    {
        var ahead = TopLevel.GetTopLevel(this)?.Bounds.Height ?? 0;
        var isNear = IsEffectivelyVisible && _sight is { Width: > 0, Height: > 0 } && _sight.Inflate(new Thickness(0, ahead)).Intersects(new Rect(Bounds.Size));
        var wanted = isNear ? _written : null;
        if (_painter.Written != wanted)
        {
            _painter.Written = wanted;
        }
    }

    private void Show(Drawn drawn)
    {
        var isWaiting = _next is not null;
        _next = drawn;
        if (!isWaiting)
        {
            ShowNext();
        }
    }

    // Not while a finger rests on the page: what it is about to tap would be somewhere else.
    private void ShowNext()
    {
        if (PhoneShell.Current?.IsTouched == true)
        {
            DispatcherTimer.RunOnce(ShowNext, _untilLifted);
            return;
        }

        var drawn = _next!;
        _next = null;
        if (ReferenceEquals(drawn, _shown))
        {
            return;
        }

        _shown = drawn;
        var pane = _host.FindAncestorOfType<ScrollViewer>();
        var (top, before) = (pane is null ? 0 : this.TranslatePoint(default, pane)?.Y ?? 0, Bounds.Height);
        Child = Framed(drawn.Picture is { } picture ? Picture(picture) : AsText(drawn));
        if (pane is not null && top < 0 && before > 0)
        {
            // It begins above what is in sight: that stays where it is.
            UpdateLayout();
            pane.Offset = pane.Offset.WithY(pane.Offset.Y + Bounds.Height - before);
        }
    }

    private Control Picture(DiagramPicture picture)
    {
        var name = DiagramNames.Of(picture.Kind, picture.Title);
        var canvas = new DiagramCanvas { Picture = picture, Font = Font, MonoFont = MonoFont, HorizontalAlignment = HorizontalAlignment.Center };
        var hint = Ui.Small(DiagramCard.Opens);
        canvas.SizeChanged += (_, e) => hint.Text = DiagramCard.Hint(picture, e.NewSize.Width);
        var under = Ui.Column(Sizes.SmallGap, hint);
        if (picture.Lacks is { } lacks)
        {
            under.Children.Insert(0, Ui.Small(lacks));
        }

        var line = new Border { Child = under, Padding = new Thickness(Sizes.IconGap), BorderThickness = new Thickness(0, 1, 0, 0) }.Token(Border.BorderBrushProperty, "Border.Subtle");
        var drawing = Ui.Column(Sizes.Gap, canvas);
        drawing.Margin = new Thickness(Sizes.Gap, Sizes.IconGap);
        if (picture.Title is { } title)
        {
            drawing.Children.Insert(0, Ui.Text(title, bold: true));
        }

        var open = Ui.Flat(Ui.Column(0, drawing, line), () => PhoneShell.Current?.Navigation.Push(new DiagramScreen(_written, _address)), $"{name}, open it large");
        open.Padding = default;
        open.HorizontalAlignment = open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return open;
    }

    private Control AsText(Drawn drawn)
    {
        var written = Ui.Text(_written, TextSize.Small, "Text.Secondary", wrap: false).Token(TextBlock.FontFamilyProperty, "Font.Mono");
        written.TextTrimming = TextTrimming.None;
        var card = Ui.Column(Sizes.Gap, Ui.Column(0, Ui.Text(DiagramCard.KindOf(_written), bold: true), Ui.Small(DiagramCard.AsText(drawn.WhyNot))), new WideBlock(written, null));
        if (_address is { } address)
        {
            var open = Ui.Secondary("Open in browser", () => PhoneShell.Current?.OpenInBrowser(address));
            open.HorizontalAlignment = HorizontalAlignment.Stretch;
            card.Children.Add(open);
        }

        card.Margin = new Thickness(Sizes.IconGap);
        return card;
    }

    // The page's own surface behind it: the colours of a drawing are made for that one.
    private static Border Framed(Control content) =>
        new Border { Child = content, CornerRadius = new CornerRadius(Sizes.Radius), BorderThickness = new Thickness(1), ClipToBounds = true }
            .Token(Border.BackgroundProperty, "Surface.Panel").Token(Border.BorderBrushProperty, "Border.Default");
}
