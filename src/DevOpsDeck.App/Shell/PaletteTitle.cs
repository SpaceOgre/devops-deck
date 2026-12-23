using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace DevOpsDeck.App.Shell;

/// <summary>A palette row's title: a <see cref="TextBlock"/> of <see cref="Segments"/>, those that matched emphasised.</summary>
public sealed class PaletteTitle : TextBlock
{
    public static readonly StyledProperty<IReadOnlyList<PaletteSegment>?> SegmentsProperty =
        AvaloniaProperty.Register<PaletteTitle, IReadOnlyList<PaletteSegment>?>(nameof(Segments));

    public IReadOnlyList<PaletteSegment>? Segments
    {
        get => GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SegmentsProperty)
        {
            return;
        }

        var inlines = Inlines ??= [];
        inlines.Clear();
        foreach (var segment in Segments ?? [])
        {
            var run = new Run(segment.Text);
            if (segment.IsMatch)
            {
                run.FontWeight = FontWeight.Bold;
            }

            inlines.Add(run);
        }
    }
}
