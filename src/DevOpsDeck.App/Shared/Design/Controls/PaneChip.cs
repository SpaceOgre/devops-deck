using Avalonia;
using Avalonia.Controls.Primitives;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The footer's subject chip: which pane has the focus and what its keys act on (<c>Detail · !4821</c>), outlined in
/// <c>FocusRing</c> like the focus frame. The hints after it are that pane's keys.
/// </summary>
public class PaneChip : TemplatedControl
{
    public static readonly StyledProperty<string?> PaneProperty =
        AvaloniaProperty.Register<PaneChip, string?>(nameof(Pane));

    public static readonly StyledProperty<string?> SubjectProperty =
        AvaloniaProperty.Register<PaneChip, string?>(nameof(Subject));

    /// <summary>The focused pane: <c>List</c>, <c>Detail</c>.</summary>
    public string? Pane
    {
        get => GetValue(PaneProperty);
        set => SetValue(PaneProperty, value);
    }

    /// <summary>What its keys act on: <c>!4821</c>, <c>Task 4102</c>.</summary>
    public string? Subject
    {
        get => GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }
}
