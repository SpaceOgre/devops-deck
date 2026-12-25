namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>What takes room in a flowchart, in one row or in several that follow each other. All of it stands on one line, its axis.</summary>
internal abstract class FlowItem
{
    public FlowBox? In { get; set; }

    public int First { get; set; }

    public int Last { get; set; }

    public bool IsIn(int row) => First <= row && row <= Last;
}

/// <summary>A group, or what holds the whole chart (<see cref="Group"/> null). Its items stand in one order, the same in each row.</summary>
internal sealed class FlowBox(int? group) : FlowItem
{
    public int? Group => group;

    public List<FlowItem> Items { get; set; } = [];

    /// <summary>Where it starts and ends across the rows.</summary>
    public int Start { get; set; }

    public int End { get; set; }

    public IEnumerable<FlowBox> Boxes => Items.OfType<FlowBox>().SelectMany(b => b.Boxes.Prepend(b));

    public IEnumerable<FlowLeaf> Leaves => Items.SelectMany(i => i is FlowBox box ? box.Leaves : [(FlowLeaf)i]);
}

/// <summary>What a <see cref="FlowLeaf"/> keeps room for.</summary>
internal enum FlowRoom
{
    Part,

    /// <summary>A link's words.</summary>
    Words,

    /// <summary>A link that passes the row.</summary>
    Lane,

    /// <summary>A link that ends at the group around it.</summary>
    Edge,

    /// <summary>A group without anything in it.</summary>
    Nothing,
}

/// <param name="number">Which part, or which link.</param>
internal sealed class FlowLeaf(FlowRoom room, int number) : FlowItem
{
    public FlowRoom Room => room;

    public int Number => number;

    /// <summary>How far it reaches from its axis to either side, and how long it is along the chart.</summary>
    public int Before { get; set; }

    public int After { get; set; }

    public int Length { get; set; }

    /// <summary>Where its axis is.</summary>
    public int At { get; set; }
}

/// <summary>A piece of a link from one row to the next, and how far beside the axes of the two it starts and ends.</summary>
internal sealed class FlowPiece(int link, FlowLeaf upper, FlowLeaf lower)
{
    public int Link => link;

    public FlowLeaf Upper => upper;

    public FlowLeaf Lower => lower;

    public int UpperShift { get; set; }

    public int LowerShift { get; set; }

    public int From => upper.At + UpperShift;

    public int To => lower.At + LowerShift;
}

/// <summary>
/// A flowchart whose parts have rows, as boxes in boxes. A link with words gets a row for them between two of parts, and one
/// that passes rows gets a lane there, straight and of its own: so nothing else can stand where a link or its words go. The
/// words and lanes are in the groups the link is in at that row, so a group's box is passed only by its own links.
/// </summary>
internal sealed class FlowTree
{
    public const int LaneHalf = 5;

    private readonly Flow _flow;
    private readonly FlowRows _rows;
    private readonly FlowBox[] _groups;

    // For each row of parts the row here, and that of the words after it if it has some.
    private readonly int[] _partRow;
    private readonly int[] _wordRow;

    public FlowTree(Flow flow, FlowRows rows)
    {
        (_flow, _rows) = (flow, rows);
        var last = rows.Parts.Concat(rows.Groups.Select(g => g.Last)).DefaultIfEmpty(0).Max();
        var hasWords = new bool[last + 1];
        foreach (var (i, link) in flow.Links.Index().Where(l => HasWords(l.Item)))
        {
            hasWords[WordsAfter(i)] = true;
        }

        (_partRow, _wordRow) = (new int[last + 1], new int[last + 1]);
        for (var row = 0; row <= last; row++)
        {
            _partRow[row] = Count++;
            _wordRow[row] = hasWords[row] ? Count++ : -1;
        }

        Whole = new(null) { First = 0, Last = Count - 1 };
        _groups = [.. rows.Groups.Select((g, i) => new FlowBox(i) { First = _partRow[g.First], Last = _partRow[g.Last] })];
        Parts = [.. rows.Parts.Select((row, i) => new FlowLeaf(FlowRoom.Part, i) { First = _partRow[row], Last = _partRow[row] })];
        Fill();
        Links = [.. flow.Links.Select((l, i) => l.IsSelf || l.Style == FlowStyle.Hidden ? [] : Chain(i, l))];
    }

    public FlowBox Whole { get; }

    /// <summary>How many rows there are.</summary>
    public int Count { get; }

    public FlowLeaf[] Parts { get; }

    /// <summary>The pieces of each link, from the upper row to the lower one.</summary>
    public List<FlowPiece>[] Links { get; }

    public IEnumerable<FlowPiece> Pieces => Links.SelectMany(l => l);

    public bool IsTurned(int link) => _rows.IsTurned[link];

    /// <summary>Whether a piece's upper or lower end is the start of its link, where links with one look leave together.</summary>
    public bool IsStart(FlowPiece piece, bool isUpper) => isUpper ? !IsTurned(piece.Link) && piece == Links[piece.Link][0] : IsTurned(piece.Link) && piece == Links[piece.Link][^1];

    private static bool HasWords(FlowLink link) => link.Words.Length > 0 && link is { IsSelf: false, Style: not FlowStyle.Hidden };

    private (int First, int Last) RowsOf(FlowEnd end) => end.IsGroup ? _rows.Groups[end.Index] : (_rows.Parts[end.Index], _rows.Parts[end.Index]);

    // The words stand near the start of their link, so those of links from one part stand beside each other.
    private int WordsAfter(int link)
    {
        var (from, to) = (RowsOf(_flow.Links[link].From), RowsOf(_flow.Links[link].To));
        return _rows.IsTurned[link] ? from.First - 1 : from.Last;
    }

    // In the order the text first names them, a group with the first of its parts.
    private void Fill()
    {
        var firsts = Enumerable.Repeat(int.MaxValue, _groups.Length).ToArray();
        foreach (var (i, part) in _flow.Parts.Index())
        {
            foreach (var group in _flow.Around(new(i, false)))
            {
                firsts[group] = Math.Min(firsts[group], i);
            }
        }

        var all = Parts.Select((p, i) => (Item: (FlowItem)p, First: i, In: _flow.Parts[i].In))
            .Concat(_groups.Select((g, i) => (Item: (FlowItem)g, First: firsts[i], _flow.Groups[i].In)));
        foreach (var (item, _, group) in all.OrderBy(a => a.First))
        {
            Add(BoxOf(group), item);
        }

        foreach (var box in _groups.Where(g => g.Items.Count == 0))
        {
            Add(box, new FlowLeaf(FlowRoom.Nothing, 0) { First = box.First, Last = box.Last, Before = 8, After = 8, Length = 16 });
        }
    }

    private FlowBox BoxOf(int? group) => group is { } g ? _groups[g] : Whole;

    private static void Add(FlowBox box, FlowItem item)
    {
        item.In = box;
        box.Items.Add(item);
    }

    private List<FlowPiece> Chain(int number, FlowLink link)
    {
        var (above, below) = _rows.IsTurned[number] ? (link.To, link.From) : (link.From, link.To);
        var chain = new List<FlowLeaf> { End(above, isAbove: true) };
        var end = End(below, isAbove: false);
        var words = HasWords(link) ? _wordRow[WordsAfter(number)] : -1;
        var (upper, lower) = (_flow.Around(above).ToList(), _flow.Around(below).ToList());
        for (var row = chain[0].Last + 1; row < end.First; row++)
        {
            var box = Holds(row);
            if (row != words && chain[^1] is { Room: FlowRoom.Lane } lane && lane.In == box)
            {
                lane.Last = row;
                continue;
            }

            var leaf = new FlowLeaf(row == words ? FlowRoom.Words : FlowRoom.Lane, number) { First = row, Last = row, Before = LaneHalf, After = LaneHalf };

            // At first after what it comes from.
            FlowItem? before = chain[^1];
            while (before is not null && before.In != box)
            {
                before = before.In;
            }

            leaf.In = box;
            box.Items.Insert(before is null ? box.Items.Count : box.Items.IndexOf(before) + 1, leaf);
            chain.Add(leaf);
        }

        chain.Add(end);
        return [.. chain.Zip(chain.Skip(1), (a, b) => new FlowPiece(number, a, b))];

        // The innermost group around either end that is there in the row.
        FlowBox Holds(int row) => BoxOf(upper.Concat(lower).Select(g => (int?)g).FirstOrDefault(g => _groups[g!.Value].IsIn(row)));

        FlowLeaf End(FlowEnd at, bool isAbove)
        {
            if (!at.IsGroup)
            {
                return Parts[at.Index];
            }

            var group = _groups[at.Index];
            var row = isAbove ? group.Last : group.First;
            var leaf = new FlowLeaf(FlowRoom.Edge, number) { First = row, Last = row, Before = LaneHalf, After = LaneHalf };
            Add(group, leaf);
            return leaf;
        }
    }
}
