namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>One row in a gallery list: the row and the state it is drawn in (selected, focused, hovered).</summary>
public sealed record PullRequestRowSample(PullRequestRowViewModel Row, bool IsSelected, bool IsFocused, bool IsHovered);

/// <summary>The rows in a list pane of one width.</summary>
public sealed record PullRequestRowWidth(string Label, double Width, IReadOnlyList<PullRequestRowSample> Samples);

/// <summary>
/// The gallery's "Pull request rows" section: <see cref="PullRequestRow"/> with the invented pull requests of
/// <see cref="PullRequestRowSamples"/>, in a list pane at its narrowest, its default and wide, the first row selected
/// with the keyboard's focus and the second hovered.
/// </summary>
public sealed class PullRequestRowGalleryViewModel
{
    /// <summary>The list pane widths shown: <c>Size.ListPane.Min</c>, <c>Size.ListPane</c> and a wide pane.</summary>
    public static readonly IReadOnlyList<(string Label, double Width)> PaneWidths =
    [
        ("Narrowest list pane · 360 px", 360),
        ("Default list pane · 560 px", 560),
        ("Wide list pane · 900 px", 900),
    ];

    public IReadOnlyList<PullRequestRowWidth> Widths { get; } =
        [.. PaneWidths.Select(w => new PullRequestRowWidth(w.Label, w.Width, Samples()))];

    // The first row selected with the keyboard's focus, the second hovered, the rest at rest.
    private static IReadOnlyList<PullRequestRowSample> Samples() =>
        [.. PullRequestRowSamples.Rows().Select((row, i) => new PullRequestRowSample(row, IsSelected: i == 0, IsFocused: i == 0, IsHovered: i == 1))];
}
