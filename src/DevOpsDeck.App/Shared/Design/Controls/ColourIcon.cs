using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// An outline icon (as <see cref="GlyphIcon"/>) in a colour that comes from data (<see cref="Colour"/>, a work item
/// type's colour from Azure DevOps). The colour is made readable on the current theme's surfaces by
/// <see cref="IconColour.Readable"/> (3:1 against each, keeping the hue); without a colour, or when none can be made
/// readable, it is drawn in <see cref="TemplatedControl.Foreground"/> (a neutral token).
/// </summary>
public class ColourIcon : TemplatedControl
{
    /// <summary>The surfaces an icon may sit on: rows (with hover and selection), panels and the detail pane.</summary>
    public static readonly IReadOnlyList<string> SurfaceKeys =
        ["Surface.App", "Surface.Panel", "Surface.Raised", "Surface.Hover", "Surface.Selected"];

    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<ColourIcon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<HexColour?> ColourProperty =
        AvaloniaProperty.Register<ColourIcon, HexColour?>(nameof(Colour));

    public static readonly DirectProperty<ColourIcon, IBrush?> StrokeProperty =
        AvaloniaProperty.RegisterDirect<ColourIcon, IBrush?>(nameof(Stroke), o => o.Stroke);

    private IBrush? _stroke;

    public ColourIcon() => ActualThemeVariantChanged += (_, _) => UpdateStroke();

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>The colour from data; null draws the icon in <see cref="TemplatedControl.Foreground"/>.</summary>
    public HexColour? Colour
    {
        get => GetValue(ColourProperty);
        set => SetValue(ColourProperty, value);
    }

    /// <summary>What the outline is drawn in: the readable colour, else the foreground.</summary>
    public IBrush? Stroke
    {
        get => _stroke;
        private set => SetAndRaise(StrokeProperty, ref _stroke, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateStroke();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColourProperty
            || change.Property == ForegroundProperty)
        {
            UpdateStroke();
        }
    }

    private void UpdateStroke()
    {
        var surfaces = new List<HexColour>();
        foreach (var key in SurfaceKeys)
        {
            if (this.TryFindResource(key, ActualThemeVariant, out var value) && value is ISolidColorBrush brush)
            {
                surfaces.Add(new HexColour(brush.Color.R, brush.Color.G, brush.Color.B, brush.Color.A));
            }
        }

        Stroke = IconColour.Readable(Colour, surfaces) is { } readable
            ? new ImmutableSolidColorBrush(Color.FromArgb(readable.A, readable.R, readable.G, readable.B))
            : Foreground;
    }
}
