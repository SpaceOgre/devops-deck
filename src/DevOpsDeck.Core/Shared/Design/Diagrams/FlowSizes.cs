namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A line from a part back to itself: where it leaves and comes back along the part's side, and how far out it goes.</summary>
internal sealed record FlowLoop(int Link, BrokenWords Words, int Half, int Out);

/// <summary>
/// The words of a flowchart in their lines, how much room each thing takes, and at which place of a part's side each link
/// starts and ends. Links that look the same leave a part together; each arrives at a place of its own.
/// </summary>
internal sealed class FlowSizes
{
    public const double Small = 12;
    public const int SmallLine = 16;

    // How far links at one side of a part are from each other, at least and at most: an arrow's head is 9 wide.
    private const int Between = 12;
    private const int Wide = 24;

    private readonly Flow _flow;
    private readonly FlowTree _tree;

    public FlowSizes(Flow flow, FlowTree tree)
    {
        (_flow, _tree) = (flow, tree);
        Parts = [.. flow.Parts.Select(p => FlowShapes.WordsOf(p.Words, FlowShapes.Size, 200))];
        Links = [.. flow.Links.Select(l => FlowShapes.WordsOf(l.Words, Small, 130))];
        Boxes = new (int, int)[flow.Parts.Count];
        Loops = [.. flow.Parts.Select((_, i) => LoopsOf(i))];
        foreach (var leaf in tree.Links.SelectMany(l => l.Select(p => p.Upper).Skip(1)).Where(l => l.Room == FlowRoom.Words))
        {
            var (width, height) = LabelOf(Links[leaf.Number]);
            leaf.Length = flow.IsUpright ? height : width;
            leaf.Before = leaf.After = (flow.IsUpright ? width : height) / 2;
        }

        Ports();
    }

    public BrokenWords[] Parts { get; }

    public BrokenWords[] Links { get; }

    /// <summary>How wide and high each part is.</summary>
    public (int Width, int Height)[] Boxes { get; }

    public List<FlowLoop>[] Loops { get; }

    /// <summary>The frame around a link's words.</summary>
    public static (int Width, int Height) LabelOf(BrokenWords words) => (2 * (int)Math.Ceiling((words.Width / 2) + 10), (words.Lines.Count * SmallLine) + 6);

    private List<FlowLoop> LoopsOf(int part)
    {
        var loops = new List<FlowLoop>();
        var (half, reach) = (0, 0);
        foreach (var (i, link) in _flow.Links.Index().Where(l => l.Item.IsSelf && l.Item.Style != FlowStyle.Hidden && l.Item.From.Index == part && !l.Item.From.IsGroup))
        {
            var (width, height) = link.Words.Length == 0 ? (0, 4) : LabelOf(Links[i]);
            var (along, across) = _flow.IsUpright ? (height, width) : (width, height);

            // Each around the one before, and wide enough that the line is seen beside its words.
            half = Math.Max(half + 8, (along / 2) + 7);
            loops.Add(new(i, Links[i], half, reach + Math.Max(22, (across / 2) + 10)));
            reach = loops[^1].Out + (across / 2);
        }

        return loops;
    }

    private void Ports()
    {
        var places = FlowOrder.PlacesOf(_tree);
        var (above, below) = (_tree.Pieces.ToLookup(p => p.Lower), _tree.Pieces.ToLookup(p => p.Upper));
        foreach (var (i, leaf) in _tree.Parts.Index())
        {
            var upper = Groups(above[leaf], isAbove: true);
            var lower = Groups(below[leaf], isAbove: false);
            var across = (Math.Max(upper.Count, lower.Count) - 1) * Between / 2;
            var along = Loops[i] is [.., var last] ? last.Half : 0;
            var shape = _flow.Parts[i].Shape;
            var size = FlowShapes.SizeOf(shape, Parts[i]);
            Boxes[i] = _flow.IsUpright ? FlowShapes.WithRoom(shape, size, across, along) : FlowShapes.WithRoom(shape, size, along, across);
            var (width, height) = Boxes[i];
            leaf.Length = _flow.IsUpright ? height : width;
            leaf.Before = leaf.After = (_flow.IsUpright ? width : height) / 2;
            Spread(upper, leaf.Before, isAbove: true);
            Spread(lower, leaf.Before, isAbove: false);
            if (Loops[i] is [.., var outer])
            {
                var (labelWidth, labelHeight) = outer.Words.Lines.Count == 0 || _flow.Links[outer.Link].Words.Length == 0 ? (0, 4) : LabelOf(outer.Words);
                leaf.After += outer.Out + ((_flow.IsUpright ? labelWidth : labelHeight) / 2);
            }
        }

        // Over the middle half of the side.
        static void Spread(List<List<FlowPiece>> groups, int half, bool isAbove)
        {
            var between = groups.Count < 2 ? 0 : Math.Clamp(half / (groups.Count - 1) / 2 * 2, Between, Wide);
            foreach (var (i, piece) in groups.Index().SelectMany(g => g.Item.Select(p => (g.Index, p))))
            {
                var shift = (i * between) - ((groups.Count - 1) * between / 2);
                (piece.UpperShift, piece.LowerShift) = isAbove ? (piece.UpperShift, shift) : (shift, piece.LowerShift);
            }
        }

        // Those that share a place, in the order of where they lead.
        List<List<FlowPiece>> Groups(IEnumerable<FlowPiece> pieces, bool isAbove)
        {
            var twins = new Dictionary<(FlowLeaf, FlowStyle, bool), int>();
            var groups = pieces
                .GroupBy(p => _tree.IsStart(p, isUpper: !isAbove) ? (Link: -1, _flow.Links[p.Link].Style, _flow.Links[p.Link].StartsWithHead, Twin: Twin(p)) : (p.Link, default, default, 0))
                .Select(g => (Pieces: g.ToList(), Place: g.Average(p => Place(isAbove ? p.Upper : p.Lower)), Link: g.Min(p => p.Link)))
                .OrderBy(g => g.Place).ThenBy(g => g.Link).Select(g => g.Pieces).ToList();
            return groups;

            // Two links between the same two parts are two lines.
            int Twin(FlowPiece piece)
            {
                var key = (isAbove ? piece.Upper : piece.Lower, _flow.Links[piece.Link].Style, _flow.Links[piece.Link].StartsWithHead);
                return key.Item1.Room == FlowRoom.Part ? twins[key] = twins.GetValueOrDefault(key, -1) + 1 : 0;
            }

            double Place(FlowLeaf leaf) => places[leaf][isAbove ? (leaf.Last - leaf.First) * 2 : 0];
        }
    }
}
