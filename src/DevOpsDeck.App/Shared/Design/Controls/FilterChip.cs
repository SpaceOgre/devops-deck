using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// An active filter, shown as a removable chip: its text (<c>Repository: orders-api</c>) and a close mark. The whole
/// chip is a button (Enter, Space or a click) whose <see cref="Button.Command"/> removes the filter; its tooltip says so.
/// Neutral surfaces only (a filter is not a status); hover, pressed and the focus ring as other buttons.
/// </summary>
public class FilterChip : Button
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<FilterChip, string?>(nameof(Text));

    /// <summary>What the filter is: <c>Repository: orders-api</c>.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public static readonly StyledProperty<bool> IsRemovableProperty =
        AvaloniaProperty.Register<FilterChip, bool>(nameof(IsRemovable), defaultValue: true);

    /// <summary>
    /// Whether a click removes what the chip says (the default: the close mark shows). False for a chip that opens what
    /// it summarises instead (the Pipelines page's "3 pipelines hidden" opens the pipelines picker): no close mark, and
    /// the view gives its own tooltip.
    /// </summary>
    public bool IsRemovable
    {
        get => GetValue(IsRemovableProperty);
        set => SetValue(IsRemovableProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(FilterChip);
}
