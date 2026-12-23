using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>A draft's card (<see cref="DraftRow"/>).</summary>
public partial class DraftCard : UserControl
{
    public static readonly StyledProperty<bool> IsInPlaceProperty = AvaloniaProperty.Register<DraftCard, bool>(nameof(IsInPlace));

    public static readonly StyledProperty<bool> IsInDiffProperty = AvaloniaProperty.Register<DraftCard, bool>(nameof(IsInDiff));

    public DraftCard()
    {
        InitializeComponent();
    }

    /// <summary>In its thread or under its line, so its heading does not say where it is.</summary>
    public bool IsInPlace
    {
        get => GetValue(IsInPlaceProperty);
        set => SetValue(IsInPlaceProperty, value);
    }

    /// <summary>In its file's diff: nothing to show there.</summary>
    public bool IsInDiff
    {
        get => GetValue(IsInDiffProperty);
        set => SetValue(IsInDiffProperty, value);
    }
}
