namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>Where a flowchart goes.</summary>
internal enum FlowWay
{
    Down,
    Up,
    Right,
    Left,
}

/// <summary>What a part looks like.</summary>
internal enum FlowShape
{
    Rectangle,
    Rounded,
    Stadium,
    Subroutine,
    Cylinder,
    Circle,
    DoubleCircle,
    Diamond,
    Hexagon,
    Parallelogram,
    ParallelogramAlt,
    Trapezoid,
    TrapezoidAlt,
    Asymmetric,
}

/// <summary>How a link is drawn. One that is hidden only keeps a distance.</summary>
internal enum FlowStyle
{
    Solid,
    Dotted,
    Thick,
    Hidden,
}

/// <summary>What a link starts or ends at, by its number among the parts or the groups.</summary>
internal readonly record struct FlowEnd(int Index, bool IsGroup);

/// <param name="Words">As the text writes them.</param>
/// <param name="In">The number of the group it is in, or null.</param>
internal sealed record FlowPart(string Id, FlowShape Shape, string Words, int? In);

/// <param name="Number">Its place among all groups of the text, which gives it its colour.</param>
/// <param name="In">The number of the group it is in, or null.</param>
internal sealed record FlowGroup(int Number, string? Id, string Words, int? In);

/// <param name="Length">Over how many rows it goes at least.</param>
internal sealed record FlowLink(FlowEnd From, FlowEnd To, FlowStyle Style, bool StartsWithHead, bool EndsWithHead, string Words, int Length)
{
    public bool IsSelf => From == To;
}

/// <summary>What a flowchart's text says: its parts and links in the order they are first named in.</summary>
internal sealed record Flow(FlowWay Direction, IReadOnlyList<FlowPart> Parts, IReadOnlyList<FlowGroup> Groups, IReadOnlyList<FlowLink> Links)
{
    /// <summary>Whether it goes down or up, so that what stands beside each other stands on a line of the page.</summary>
    public bool IsUpright => Direction is FlowWay.Down or FlowWay.Up;

    /// <summary>The groups around something, the innermost first.</summary>
    public IEnumerable<int> Around(FlowEnd end)
    {
        for (var group = end.IsGroup ? Groups[end.Index].In : Parts[end.Index].In; group is { } g; group = Groups[g].In)
        {
            yield return g;
        }
    }
}
