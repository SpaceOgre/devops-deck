using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// One of the outline icons from <c>Icons.axaml</c> (<c>Data="{StaticResource Icon.Search}"</c>), stroked in
/// the current <see cref="TemplatedControl.Foreground"/> at <c>Size.Icon</c> unless Width/Height say otherwise.
/// </summary>
public class GlyphIcon : TemplatedControl
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<GlyphIcon, Geometry?>(nameof(Data));

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }
}
