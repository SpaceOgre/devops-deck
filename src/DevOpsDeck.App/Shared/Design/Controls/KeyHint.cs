using Avalonia;
using Avalonia.Controls.Primitives;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A keyboard shortcut shown as key chips: <c>Keys="Ctrl+K"</c> renders <c>[Ctrl] [K]</c>.
/// </summary>
public class KeyHint : TemplatedControl
{
    public static readonly StyledProperty<string?> KeysProperty =
        AvaloniaProperty.Register<KeyHint, string?>(nameof(Keys));

    public static readonly DirectProperty<KeyHint, IReadOnlyList<string>> PartsProperty =
        AvaloniaProperty.RegisterDirect<KeyHint, IReadOnlyList<string>>(nameof(Parts), o => o.Parts);

    private IReadOnlyList<string> _parts = [];

    public string? Keys
    {
        get => GetValue(KeysProperty);
        set => SetValue(KeysProperty, value);
    }

    /// <summary>The keys of <see cref="Keys"/>, one per chip.</summary>
    public IReadOnlyList<string> Parts
    {
        get => _parts;
        private set => SetAndRaise(PartsProperty, ref _parts, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KeysProperty)
        {
            Parts = KeyHintParser.Split(Keys);
        }
    }
}
