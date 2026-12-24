using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Draws a <see cref="DiagramPicture"/> with Avalonia's own drawing: as large as it is, or as wide as there is room when
/// that is less. With a <see cref="Scale"/> it is that many times its size and never fitted.
/// </summary>
public sealed class DiagramCanvas : Control
{
    public static readonly StyledProperty<DiagramPicture?> PictureProperty = AvaloniaProperty.Register<DiagramCanvas, DiagramPicture?>(nameof(Picture));

    public static readonly StyledProperty<double> ScaleProperty = AvaloniaProperty.Register<DiagramCanvas, double>(nameof(Scale), double.NaN);

    public static readonly StyledProperty<FontFamily> FontProperty = AvaloniaProperty.Register<DiagramCanvas, FontFamily>(nameof(Font), FontFamily.Default);

    public static readonly StyledProperty<FontFamily> MonoFontProperty = AvaloniaProperty.Register<DiagramCanvas, FontFamily>(nameof(MonoFont), FontFamily.Default);

    private List<Action<DrawingContext>>? _strokes;

    static DiagramCanvas()
    {
        AffectsMeasure<DiagramCanvas>(PictureProperty, ScaleProperty);
        AffectsRender<DiagramCanvas>(PictureProperty, ScaleProperty, FontProperty, MonoFontProperty);
    }

    public DiagramPicture? Picture
    {
        get => GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    /// <summary>How many times its own size; not a number (the default): its own size, or less to fit the width.</summary>
    public double Scale
    {
        get => GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    public FontFamily Font
    {
        get => GetValue(FontProperty);
        set => SetValue(FontProperty, value);
    }

    public FontFamily MonoFont
    {
        get => GetValue(MonoFontProperty);
        set => SetValue(MonoFontProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Picture is not { } picture)
        {
            return;
        }

        _strokes ??= [.. picture.Shapes.Select(Prepare)];
        var scale = double.IsNaN(Scale) ? Math.Min(1, Bounds.Width / picture.Width) : Scale;
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
        {
            foreach (var stroke in _strokes)
            {
                stroke(context);
            }
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == PictureProperty || change.Property == FontProperty || change.Property == MonoFontProperty)
        {
            _strokes = null;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Picture is not { } picture)
        {
            return default;
        }

        var scale = double.IsNaN(Scale) ? Math.Min(1, availableSize.Width / picture.Width) : Scale;
        return new Size(picture.Width * scale, picture.Height * scale);
    }

    // The control around it has the name and the text.
    protected override AutomationPeer OnCreateAutomationPeer() => new NoneAutomationPeer(this);

    private static ImmutableSolidColorBrush Brush(DiagramColour colour) => new(Color.FromRgb(colour.R, colour.G, colour.B));

    private Action<DrawingContext> Prepare(DiagramShape shape) => shape switch
    {
        DiagramOutline outline => Prepare(outline),
        DiagramWords words => Prepare(words),
        _ => _ => { }
        ,
    };

    private static Action<DrawingContext> Prepare(DiagramOutline outline)
    {
        var geometry = StreamGeometry.Parse(outline.Data);
        var fill = outline.Fill is { } colour ? Brush(colour) : null;
        var pen = outline.Pen is { } line
            ? new ImmutablePen(Brush(line.Colour), line.Width, line.Dashes.Count > 0 ? new ImmutableDashStyle(line.Dashes.Select(d => d / line.Width), 0) : null, line.IsRound ? PenLineCap.Round : PenLineCap.Flat)
            : null;
        var place = Matrix.CreateRotation(Matrix.ToRadians(outline.Turn)) * Matrix.CreateTranslation(outline.Offset.X, outline.Offset.Y);
        return context =>
        {
            using (context.PushTransform(place))
            {
                context.DrawGeometry(fill, pen, geometry);
            }
        };
    }

    private Action<DrawingContext> Prepare(DiagramWords words)
    {
        var typeface = new Typeface(words.IsMono ? MonoFont : Font, words.IsItalic ? FontStyle.Italic : FontStyle.Normal, (FontWeight)words.Weight);
        var text = new FormattedText(words.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, words.Size, Brush(words.Colour));
        if (words.IsUnderlined)
        {
            text.SetTextDecorations(TextDecorations.Underline);
        }

        var at = new Point(words.At.X - (text.WidthIncludingTrailingWhitespace * words.Anchor), words.At.Y - text.Baseline);
        return context => context.DrawText(text, at);
    }
}
