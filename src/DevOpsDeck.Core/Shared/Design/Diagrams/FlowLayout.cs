using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Places a flowchart: its parts in rows (<see cref="FlowRows"/>), what is in each row in an order (<see cref="FlowTree"/>,
/// <see cref="FlowOrder"/>), all of it apart (<see cref="FlowAcross"/>, <see cref="FlowAlong"/>), and the links in lanes and on
/// tracks of their own (<see cref="FlowTracks"/>). Everything is worked out as if it went down, and turned at the end.
/// </summary>
internal sealed class FlowLayout
{
    private const int Margin = 16;
    private const double HeadingSize = 14;

    private readonly Flow _flow;
    private readonly FlowTree _tree;
    private readonly FlowSizes _sizes;
    private readonly FlowAlong _along;
    private readonly int _crossings;
    private readonly int _before;
    private readonly int _across;

    private FlowLayout(Flow flow, FlowRows rows, double[] headings, CancellationToken cancellationToken)
    {
        _flow = flow;
        _tree = new(flow, rows);
        _crossings = FlowOrder.Settle(_tree, cancellationToken);
        _sizes = new(flow, _tree);
        FlowAcross.Settle(flow, _tree, headings, cancellationToken);
        _along = new(flow, _tree, headings);
        var ends = _tree.Whole.Leaves.Select(l => (Start: l.At - l.Before, End: l.At + l.After)).Concat(_tree.Whole.Boxes.Select(b => (b.Start, b.End))).ToList();
        _before = ends.Min(e => e.Start);
        _across = ends.Max(e => e.End) - _before;
    }

    // What makes a chart hard to follow: crossings most, then turns, long ways and a size that must be made small to fit a page.
    private double Cost
    {
        get
        {
            var lines = _flow.Links.Index().Where(l => _tree.Links[l.Index].Count > 0).Select(l => Points(l.Index)).ToList();
            var length = lines.Sum(l => l.Zip(l.Skip(1), (a, b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y)).Sum());
            var (width, height) = Size;
            return (_crossings * 120) + (lines.Sum(l => l.Count - 2) * 15) + (length * 0.3) + width + (height * 0.6) + (Math.Max(0, width - 900) * 1.5);
        }
    }

    private (double Width, double Height) Size => _flow.IsUpright ? (_across + (2 * Margin), _along.End + (2 * Margin)) : (_along.End + (2 * Margin), _across + (2 * Margin));

    public static XElement Draw(Flow flow, DiagramColours colours, CancellationToken cancellationToken)
    {
        var headings = flow.Groups.Select(g => DiagramPlaces.WidthOf(HeadingOf(g), HeadingSize, isBold: true)).ToArray();
        var best = FlowRows.Of(flow, cancellationToken).Select(r => new FlowLayout(flow, r, headings, cancellationToken)).MinBy(l => l.Cost)!;
        return best.Draw(colours);
    }

    private static string HeadingOf(FlowGroup group) => string.Join(' ', DiagramText.Lines(group.Words));

    // From across and along to a place in the drawing.
    private DiagramPoint At(double across, double along) => _flow.Direction switch
    {
        FlowWay.Down => new(across - _before + Margin, along + Margin),
        FlowWay.Up => new(across - _before + Margin, _along.End - along + Margin),
        FlowWay.Right => new(along + Margin, across - _before + Margin),
        FlowWay.Left => new(_along.End - along + Margin, across - _before + Margin),
    };

    // The side of a part that the rows after it are at, or those before.
    private FlowSide SideOf(bool isAfter) => (_flow.Direction, isAfter) switch
    {
        (FlowWay.Down, true) or (FlowWay.Up, false) => FlowSide.Bottom,
        (FlowWay.Down, false) or (FlowWay.Up, true) => FlowSide.Top,
        (FlowWay.Right, true) or (FlowWay.Left, false) => FlowSide.Right,
        (FlowWay.Right, false) or (FlowWay.Left, true) => FlowSide.Left,
    };

    // Where the edge of a part is, or of the group a link ends at.
    private double EdgeOf(FlowLeaf leaf, int shift, bool isAfter)
    {
        if (leaf.Room == FlowRoom.Edge)
        {
            var (start, end) = _along.EndsOf(leaf.In!);
            return isAfter ? end : start;
        }

        var (width, height) = _sizes.Boxes[leaf.Number];
        var edge = (leaf.Length / 2d) - FlowShapes.Inset(_flow.Parts[leaf.Number].Shape, width, height, SideOf(isAfter), shift);
        return _along.Middle(leaf.First) + (isAfter ? edge : -edge);
    }

    // A link from its start to its end, by its corners.
    private List<DiagramPoint> Points(int link)
    {
        var pieces = _tree.Links[link];
        var points = new List<(double Across, double Along)> { (pieces[0].From, EdgeOf(pieces[0].Upper, pieces[0].UpperShift, isAfter: true)) };
        points.AddRange(pieces.SelectMany(_along.Bends).Select(b => ((double)b.Across, (double)b.Along)));
        points.Add((pieces[^1].To, EdgeOf(pieces[^1].Lower, pieces[^1].LowerShift, isAfter: false)));
        if (_tree.IsTurned(link))
        {
            points.Reverse();
        }

        return [.. points.Select(p => At(p.Across, p.Along))];
    }

    private XElement Draw(DiagramColours colours)
    {
        var drawing = new FlowDrawing(colours);
        foreach (var box in _tree.Whole.Boxes)
        {
            var (start, end) = _along.EndsOf(box);
            var (one, other) = (At(box.Start, start), At(box.End, end));
            var group = _flow.Groups[box.Group!.Value];
            drawing.Group(group.Id ?? HeadingOf(group), HeadingOf(group), box.Group.Value, Math.Min(one.X, other.X), Math.Min(one.Y, other.Y), Math.Max(one.X, other.X), Math.Max(one.Y, other.Y));
        }

        foreach (var (i, link) in _flow.Links.Index().Where(l => _tree.Links[l.Index].Count > 0))
        {
            drawing.Link(link, NameOf(link.From), NameOf(link.To), Points(i), _sizes.Links[i]);
        }

        foreach (var words in _tree.Whole.Leaves.Where(l => l.Room == FlowRoom.Words))
        {
            var link = _flow.Links[words.Number];
            drawing.Words(NameOf(link.From), NameOf(link.To), _sizes.Links[words.Number], At(words.At, _along.Middle(words.First)));
        }

        foreach (var leaf in _tree.Parts)
        {
            var part = _flow.Parts[leaf.Number];
            var middle = _along.Middle(leaf.First);
            foreach (var loop in _sizes.Loops[leaf.Number])
            {
                Loop(leaf, middle, loop);
            }

            drawing.Part(part, _sizes.Parts[leaf.Number], At(leaf.At, middle), _sizes.Boxes[leaf.Number]);
        }

        var (width, height) = Size;
        return drawing.Whole(width, height);

        void Loop(FlowLeaf leaf, double middle, FlowLoop loop)
        {
            var link = _flow.Links[loop.Link];
            var (width, height) = _sizes.Boxes[leaf.Number];
            var half = (_flow.IsUpright ? width : height) / 2d;
            var side = _flow.IsUpright ? FlowSide.Right : FlowSide.Bottom;
            var isMirrored = _flow.Direction is FlowWay.Up or FlowWay.Left;
            var away = leaf.At + half + loop.Out;
            drawing.Link(link, NameOf(link.From), NameOf(link.To), [At(Edge(-loop.Half), middle - loop.Half), At(away, middle - loop.Half), At(away, middle + loop.Half), At(Edge(loop.Half), middle + loop.Half)], loop.Words);
            if (link.Words.Length > 0)
            {
                drawing.Words(NameOf(link.From), NameOf(link.To), loop.Words, At(away, middle));
            }

            double Edge(int at) => leaf.At + half - FlowShapes.Inset(_flow.Parts[leaf.Number].Shape, width, height, side, isMirrored ? -at : at);
        }
    }

    private string NameOf(FlowEnd end) => end.IsGroup ? _flow.Groups[end.Index].Id! : _flow.Parts[end.Index].Id;
}
