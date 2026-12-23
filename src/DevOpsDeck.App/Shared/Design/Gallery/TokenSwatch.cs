using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>
/// Shows a colour token from the current theme: a fill (<see cref="BackgroundKey"/> alone), or a foreground on a
/// background with the contrast ratio computed from the live resources.
/// </summary>
public class TokenSwatch : TemplatedControl
{
    public static readonly StyledProperty<string?> BackgroundKeyProperty =
        AvaloniaProperty.Register<TokenSwatch, string?>(nameof(BackgroundKey));

    public static readonly StyledProperty<string?> ForegroundKeyProperty =
        AvaloniaProperty.Register<TokenSwatch, string?>(nameof(ForegroundKey));

    public static readonly DirectProperty<TokenSwatch, IBrush?> FillProperty =
        AvaloniaProperty.RegisterDirect<TokenSwatch, IBrush?>(nameof(Fill), o => o.Fill);

    public static readonly DirectProperty<TokenSwatch, IBrush?> InkProperty =
        AvaloniaProperty.RegisterDirect<TokenSwatch, IBrush?>(nameof(Ink), o => o.Ink);

    public static readonly DirectProperty<TokenSwatch, string> LabelProperty =
        AvaloniaProperty.RegisterDirect<TokenSwatch, string>(nameof(Label), o => o.Label);

    public static readonly DirectProperty<TokenSwatch, string> ValueProperty =
        AvaloniaProperty.RegisterDirect<TokenSwatch, string>(nameof(Value), o => o.Value);

    public static readonly DirectProperty<TokenSwatch, string> SampleProperty =
        AvaloniaProperty.RegisterDirect<TokenSwatch, string>(nameof(Sample), o => o.Sample);

    private IBrush? _fill;
    private IBrush? _ink;
    private string _label = string.Empty;
    private string _value = string.Empty;
    private string _sample = string.Empty;

    public TokenSwatch() => ActualThemeVariantChanged += (_, _) => Refresh();

    public string? BackgroundKey
    {
        get => GetValue(BackgroundKeyProperty);
        set => SetValue(BackgroundKeyProperty, value);
    }

    public string? ForegroundKey
    {
        get => GetValue(ForegroundKeyProperty);
        set => SetValue(ForegroundKeyProperty, value);
    }

    public IBrush? Fill
    {
        get => _fill;
        private set => SetAndRaise(FillProperty, ref _fill, value);
    }

    public IBrush? Ink
    {
        get => _ink;
        private set => SetAndRaise(InkProperty, ref _ink, value);
    }

    public string Label
    {
        get => _label;
        private set => SetAndRaise(LabelProperty, ref _label, value);
    }

    public string Value
    {
        get => _value;
        private set => SetAndRaise(ValueProperty, ref _value, value);
    }

    public string Sample
    {
        get => _sample;
        private set => SetAndRaise(SampleProperty, ref _sample, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BackgroundKeyProperty || change.Property == ForegroundKeyProperty)
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        var background = Find(BackgroundKey);
        var foreground = Find(ForegroundKey);
        Fill = background;
        Ink = foreground;
        Label = (ForegroundKey ?? BackgroundKey ?? string.Empty).Replace(".Foreground", string.Empty, StringComparison.Ordinal);

        if (background is null)
        {
            Value = string.Empty;
            Sample = string.Empty;
        }
        else if (foreground is null)
        {
            Value = Hex(background.Color);
            Sample = string.Empty;
        }
        else
        {
            var ratio = Contrast.Ratio(Rgb(foreground.Color), Rgb(background.Color));
            Value = $"{Hex(foreground.Color)} on {Hex(background.Color)}";
            Sample = string.Create(CultureInfo.InvariantCulture, $"Aa {ratio:0.00}:1");
        }
    }

    private ISolidColorBrush? Find(string? key) =>
        key is not null && this.TryFindResource(key, ActualThemeVariant, out var value) ? value as ISolidColorBrush : null;

    private static (byte R, byte G, byte B) Rgb(Color color) => (color.R, color.G, color.B);

    private static string Hex(Color color) =>
        color.A == 255 ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
}
