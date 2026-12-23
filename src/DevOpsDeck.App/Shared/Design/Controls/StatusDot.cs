using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A status in its colour: an 8 px dot, or with <see cref="ShowGlyph"/> the 16 px status icon, which also
/// tells the statuses apart by shape for anyone who cannot rely on colour.
/// </summary>
public class StatusDot : TemplatedControl
{
    public static readonly StyledProperty<StatusKind> StatusProperty =
        AvaloniaProperty.Register<StatusDot, StatusKind>(nameof(Status));

    public static readonly StyledProperty<bool> ShowGlyphProperty =
        AvaloniaProperty.Register<StatusDot, bool>(nameof(ShowGlyph));

    public StatusDot()
    {
        ToneClasses.Apply(PseudoClasses, Status);
        PseudoClasses.Set(":glyph", ShowGlyph);
    }

    public StatusKind Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    public bool ShowGlyph
    {
        get => GetValue(ShowGlyphProperty);
        set => SetValue(ShowGlyphProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StatusProperty)
        {
            ToneClasses.Apply(PseudoClasses, Status);
        }
        else if (change.Property == ShowGlyphProperty)
        {
            PseudoClasses.Set(":glyph", ShowGlyph);
        }
    }
}
