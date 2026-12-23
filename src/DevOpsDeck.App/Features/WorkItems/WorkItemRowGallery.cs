namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>One row in a gallery list: the row and the state it is drawn in (selected, focused, hovered).</summary>
public sealed record WorkItemRowSample(WorkItemRowViewModel Row, bool IsSelected, bool IsFocused, bool IsHovered);

/// <summary>The rows in a list pane of one width.</summary>
public sealed record WorkItemRowWidth(string Label, double Width, IReadOnlyList<WorkItemRowSample> Samples);

/// <summary>
/// The gallery's "Work item rows" section: <see cref="WorkItemRow"/> with the invented work items of
/// <see cref="WorkItemRowSamples"/> (a story with its children, a story not mine, a task with only its state), in a list
/// pane at the same three widths as the pull request rows, the first row selected with the keyboard's focus and the
/// second hovered.
/// </summary>
public sealed class WorkItemRowGalleryViewModel
{
    /// <summary>The list pane widths shown: <c>Size.ListPane.Min</c>, <c>Size.ListPane</c> and a wide pane.</summary>
    public static readonly IReadOnlyList<(string Label, double Width)> PaneWidths =
    [
        ("Narrowest list pane · 360 px", 360),
        ("Default list pane · 560 px", 560),
        ("Wide list pane · 900 px", 900),
    ];

    public IReadOnlyList<WorkItemRowWidth> Widths { get; } =
        [.. PaneWidths.Select(w => new WorkItemRowWidth(w.Label, w.Width, Samples()))];

    private static IReadOnlyList<WorkItemRowSample> Samples() =>
        [.. WorkItemRowSamples.Rows().Select((sample, i) => new WorkItemRowSample(sample.Row, IsSelected: i == 0, IsFocused: i == 0, IsHovered: i == 1))];
}
