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

    // Before each row and after it: the room for the starts and the ends of groups. After it: that for the tracks, and how far
    // down in that the first is.
    private readonly (int Starts, int Ends, int Tracks, int First)[] _rooms;

    public FlowAlong(Flow flow, FlowTree tree, double[] headings, CancellationToken cancellationToken)
    {
        (_flow, _tree) = (flow, tree);
        (_length, _start, _track) = (new int[tree.Count], new int[tree.Count], new int[tree.Count]);
        var hasWords = new bool[tree.Count];
        foreach (var leaf in tree.Whole.Leaves)
        {
            _length[leaf.First] = Math.Max(_length[leaf.First], leaf.Length);
            hasWords[leaf.First] |= leaf.Room == FlowRoom.Words;
        }

        Around(tree.Whole);
        var (boxes, pieces) = (tree.Whole.Boxes.ToList(), tree.Pieces.ToLookup(p => p.Upper.Last));
        _tracks = new FlowTracks[tree.Count - 1];
        _rooms = new (int, int, int, int)[tree.Count];
        foreach (var box in boxes)
        {
            _rooms[box.First].Starts = Math.Max(_rooms[box.First].Starts, _around[box].Before);
            _rooms[box.Last].Ends = Math.Max(_rooms[box.Last].Ends, _around[box].After);
        }

        for (var row = 0; row < _tracks.Length; row++)
        {
            _tracks[row] = TracksAfter(row, pieces[row], boxes, cancellationToken);

            // Links with a head at their upper end need as much room there as below.
            var stem = pieces[row].Any(HasHeadAbove) ? Head : Stem;
            var tracks = Math.Max(0, _tracks[row].Count - 1) * Between;
            var room = Math.Max(hasWords[row] || hasWords[row + 1] ? stem + Head : Least, stem + tracks + Head);
            (_rooms[row].Tracks, _rooms[row].First) = (room, stem + ((room - stem - tracks - Head) / 2));
        }

        Place();

        // A heading beside which the rows go on may be longer than they are.
        foreach (var box in boxes.Where(_ => !flow.IsUpright).OrderBy(b => b.Last - b.First))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (start, end) = EndsOf(box);
            var lacks = (int)Math.Ceiling(headings[box.Group!.Value]) + 24 - (end - start);
            var rows = box.Last - box.First + 1;
            if (lacks > 0)
            {
                for (var row = box.First; row <= box.Last; row++)
                {
                    _length[row] += (lacks + rows - 1) / rows;
                }

                Place();
            }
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

    private FlowTracks TracksAfter(int row, IEnumerable<FlowPiece> pieces, List<FlowBox> boxes, CancellationToken cancellationToken)
    {
        var bundles = pieces
            .GroupBy(p => _tree.IsStart(p, isUpper: true) ? ((object)p.Upper, p.UpperShift) : _tree.IsStart(p, isUpper: false) ? (p.Lower, p.LowerShift) : (p, 0))
            .Select(g => g.ToList()).ToList();
        return FlowTracks.Of(bundles, boxes.Where(b => b.IsIn(row) && b.IsIn(row + 1)).SelectMany(b => (int[])[b.Start, b.End]), cancellationToken);
    }

    private void Place()
    {
        var at = 0;
        for (var row = 0; row < _tree.Count; row++)
        {
            _start[row] = at += _rooms[row].Starts;
            at += _length[row] + _rooms[row].Ends;
            _track[row] = at + _rooms[row].First;
            at += _rooms[row].Tracks;
        }

        End = at;
    }

    private bool HasHeadAbove(FlowPiece piece)
    {
        var link = _flow.Links[piece.Link];
        return piece == _tree.Links[piece.Link][0] && (_tree.IsTurned(piece.Link) ? link.EndsWithHead : link.StartsWithHead);
    }
}
