using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// One of a few choices beside each other, each with how much waits in it (home's projects): its text, then the number in
/// the waiting colour, nothing when there is none. The chosen one has a fill and an outline.
/// </summary>
[PseudoClasses(":selected")]
public class CountPill : Button
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<CountPill, string?>(nameof(Text));

    public static readonly StyledProperty<string?> CountProperty =
        AvaloniaProperty.Register<CountPill, string?>(nameof(Count));

    public static readonly StyledProperty<bool> IsSelectedProperty =
        AvaloniaProperty.Register<CountPill, bool>(nameof(IsSelected));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The number, or a text in its place (<c>…</c>); null or empty for none.</summary>
    public string? Count
    {
        get => GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    public bool IsSelected
    {
        get => GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(CountPill);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsSelectedProperty)
        {
            PseudoClasses.Set(":selected", IsSelected);
        }
    }
}
