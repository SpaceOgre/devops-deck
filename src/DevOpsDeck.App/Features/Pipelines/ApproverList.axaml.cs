using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>An approval's approvers, one line each with its dot (<see cref="ApproverRow"/>).</summary>
public partial class ApproverList : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<ApproverRow>?> ItemsProperty =
        AvaloniaProperty.Register<ApproverList, IReadOnlyList<ApproverRow>?>(nameof(Items));

    public ApproverList() => InitializeComponent();

    /// <summary>The approvers, already in order.</summary>
    public IReadOnlyList<ApproverRow>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }
}
