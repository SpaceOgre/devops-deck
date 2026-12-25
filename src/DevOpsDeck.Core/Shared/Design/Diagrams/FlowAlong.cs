namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Says how far along the chart each row, each track between two rows and the ends of each group are. Between two rows are,
/// in this order, the ends of groups, the tracks, and the starts of groups: so a line goes aside outside of every edge.
/// </summary>
internal sealed class FlowAlong
{
    /// <summary>How high the heading of a group is.</summary>
    public const int Heading = 28;

    private const int Inside = 16;
    private const int Between = 11;

    // The way of a line before it goes aside and after it: an arrow's head is 10 long.
    private const int Stem = 12;
    private const int Head = 20;
    private const int Least = 40;

    private readonly Flow _flow;
    private readonly FlowTree _tree;
    private readonly FlowTracks[] _tracks;
    private readonly int[] _length;
    private readonly int[] _start;
    private readonly int[] _track;

    // How far the starts and the ends of the groups of a row are from it.
    private readonly Dictionary<FlowBox, (int Before, int After)> _around = [];

    public FlowAlong(Flow flow, FlowTree tree, double[] headings)
    {
        (_flow, _tree) = (flow, tree);
        (_length, _start, _track) = (new int[tree.Count], new int[tree.Count], new int[tree.Count]);
        foreach (var leaf in tree.Whole.Leaves)
        {
            _length[leaf.First] = Math.Max(_length[leaf.First], leaf.Length);
        }

        Around(tree.Whole);
        _tracks = [.. Enumerable.Range(0, tree.Count - 1).Select(TracksAfter)];
        Place();

        // A heading beside which the rows go on may be longer than they are.
        foreach (var box in flow.IsUpright ? [] : tree.Whole.Boxes.OrderBy(b => b.Last - b.First).ToList())
        {
            var (start, end) = EndsOf(box);
            var lacks = (int)Math.Ceiling(headings[box.Group!.Value]) + 24 - (end - start);
            var rows = box.Last - box.First + 1;
            for (var row = box.First; lacks > 0 && row <= box.Last; row++)
            {
                _length[row] += (lacks + rows - 1) / rows;
            }

            Place();
        }
    }

    /// <summary>How long the whole of it is.</summary>
    public int End { get; private set; }

    /// <summary>The middle of a row.</summary>
    public double Middle(int row) => _start[row] + (_length[row] / 2d);

    public (int Start, int End) EndsOf(FlowBox box) => (_start[box.First] - _around[box].Before, _start[box.Last] + _length[box.Last] + _around[box].After);

    /// <summary>Where a piece turns between its two rows: beside and along.</summary>
    public IEnumerable<(int Across, int Along)> Bends(FlowPiece piece) =>
        _tracks[piece.Upper.Last].Bends(piece).Select(b => (b.At, _track[piece.Upper.Last] + (b.Track * Between)));

    private void Around(FlowBox box)
    {
        var (before, after) = (0, 0);
        foreach (var inner in box.Items.OfType<FlowBox>())
        {
            Around(inner);
            before = Math.Max(before, inner.First == box.First ? _around[inner].Before : 0);
            after = Math.Max(after, inner.Last == box.Last ? _around[inner].After : 0);
        }

        _around[box] = box.Group is null ? (before, after)
            : (before + Inside + (_flow.Direction == FlowWay.Down ? Heading : 0), after + Inside + (_flow.Direction == FlowWay.Up ? Heading : 0));
    }

    private FlowTracks TracksAfter(int row)
    {
        var bundles = _tree.Pieces.Where(p => p.Upper.Last == row)
            .GroupBy(p => _tree.IsStart(p, isUpper: true) ? ((object)p.Upper, p.UpperShift) : _tree.IsStart(p, isUpper: false) ? (p.Lower, p.LowerShift) : (p, 0))
            .Select(g => g.ToList()).ToList();
        return FlowTracks.Of(bundles, _tree.Whole.Boxes.Where(b => b.IsIn(row) && b.IsIn(row + 1)).SelectMany(b => (int[])[b.Start, b.End]));
    }

    private void Place()
    {
        var at = _tree.Whole.Boxes.Where(b => b.First == 0).Select(b => _around[b].Before).DefaultIfEmpty(0).Max();
        for (var row = 0; row < _tree.Count; row++)
        {
            _start[row] = at;
            at += _length[row] + _tree.Whole.Boxes.Where(b => b.Last == row).Select(b => _around[b].After).DefaultIfEmpty(0).Max();
            if (row < _tree.Count - 1)
            {
                // Links with a head at their upper end need as much room there as below.
                var pieces = _tree.Pieces.Where(p => p.Upper.Last == row).ToList();
                var stem = pieces.Exists(HasHeadAbove) ? Head : Stem;
                var tracks = Math.Max(0, _tracks[row].Count - 1) * Between;
                var least = _tree.Whole.Leaves.Any(l => l.First <= row + 1 && l.Last >= row && l.Room == FlowRoom.Words) ? stem + Head : Least;
                var room = Math.Max(least, stem + tracks + Head);
                _track[row] = at + stem + ((room - stem - tracks - Head) / 2);
                at += room + _tree.Whole.Boxes.Where(b => b.First == row + 1).Select(b => _around[b].Before).DefaultIfEmpty(0).Max();
            }
        }

        End = at;
    }

    private bool HasHeadAbove(FlowPiece piece)
    {
        var link = _flow.Links[piece.Link];
        return piece == _tree.Links[piece.Link][0] && (_tree.IsTurned(piece.Link) ? link.EndsWithHead : link.StartsWithHead);
    }
}
