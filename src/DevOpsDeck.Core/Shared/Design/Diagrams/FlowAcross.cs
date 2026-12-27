namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Says where in their rows the items of a <see cref="FlowTree"/> stand: in their order, apart from each other, a box around
/// all of its own, and with as many links straight as can be.
/// </summary>
internal sealed class FlowAcross
{
    // The room in a box beside what is in it, and that of its heading when the rows go to the side.
    public const int Inside = 18;

    private readonly Flow _flow;
    private readonly FlowTree _tree;
    private readonly List<FlowBond> _apart = [];
    private readonly Dictionary<FlowLeaf, int> _leaves = [];
    private readonly Dictionary<FlowBox, int> _boxes = [];
    private readonly int _count;

    private FlowAcross(Flow flow, FlowTree tree)
    {
        (_flow, _tree) = (flow, tree);
        foreach (var leaf in tree.Whole.Leaves)
        {
            _leaves[leaf] = _count++;
        }

        foreach (var box in tree.Whole.Boxes)
        {
            _boxes[box] = _count;
            _count += 2;
        }
    }

    /// <param name="headings">How wide each group's heading is.</param>
    public static void Settle(Flow flow, FlowTree tree, double[] headings, CancellationToken cancellationToken)
    {
        var across = new FlowAcross(flow, tree);
        across.Apart(headings, cancellationToken);
        across.Solve(cancellationToken);
        across.Centre(cancellationToken);
    }

    private static int Before(FlowItem item) => item is FlowLeaf leaf ? leaf.Before : 0;

    private static int After(FlowItem item) => item is FlowLeaf leaf ? leaf.After : 0;

    private int StartOf(FlowItem item) => item switch
    {
        FlowBox box => _boxes[box],
        FlowLeaf leaf => _leaves[leaf],
    };

    private int EndOf(FlowItem item) => item switch
    {
        FlowBox box => _boxes[box] + 1,
        FlowLeaf leaf => _leaves[leaf],
    };

    // The room between two things beside each other: less for a line, which has no edge of its own.
    private int Gap(FlowItem one, FlowItem other)
    {
        var (left, right) = (one as FlowLeaf, other as FlowLeaf);
        return left is null || right is null ? (IsLine(left ?? right) ? 9 : 20)
            : IsLine(left) && IsLine(right) ? 4
            : IsLine(left) || IsLine(right) ? 13
            : left.Room == FlowRoom.Words || right.Room == FlowRoom.Words ? 16
            : _flow.IsUpright ? 32 : 24;

        static bool IsLine(FlowLeaf? leaf) => leaf?.Room is FlowRoom.Lane or FlowRoom.Edge;
    }

    private void Apart(double[] headings, CancellationToken cancellationToken)
    {
        foreach (var box in _tree.Whole.Boxes.Prepend(_tree.Whole))
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var row = box.First; row <= box.Last; row++)
            {
                FlowItem? before = null;
                foreach (var item in box.Items.Where(i => i.IsIn(row)))
                {
                    if (before is not null)
                    {
                        _apart.Add(new(EndOf(before), StartOf(item), After(before) + Gap(before, item) + Before(item), 0));
                    }

                    before = item;
                }
            }

            if (box.Group is { } group)
            {
                foreach (var item in box.Items)
                {
                    _apart.Add(new(_boxes[box], StartOf(item), (_flow.IsUpright ? 0 : FlowAlong.Heading) + Inside + Before(item), 0));
                    _apart.Add(new(EndOf(item), _boxes[box] + 1, After(item) + Inside, 0));
                }

                _apart.Add(new(_boxes[box], _boxes[box] + 1, _flow.IsUpright ? (int)Math.Ceiling(headings[group]) + 24 : 0, 1));
            }
        }

        // Rows after each other share many.
        var once = _apart.Distinct().ToList();
        _apart.Clear();
        _apart.AddRange(once);
    }

    private void Solve(CancellationToken cancellationToken)
    {
        var bonds = _apart.ToList();
        var next = _count;
        foreach (var piece in _tree.Pieces)
        {
            // A thing before both ends of the piece, pulled by each: what is left between it and one of them is how far the two are apart.
            bonds.Add(new(next, _leaves[piece.Upper], -piece.UpperShift, Pull(piece)));
            bonds.Add(new(next++, _leaves[piece.Lower], -piece.LowerShift, Pull(piece)));
        }

        for (var i = 0; i < _count; i++)
        {
            bonds.Add(new(next, i, 0, 0));
        }

        var at = FlowSolver.Solve(next + 1, bonds, cancellationToken);
        foreach (var (leaf, i) in _leaves)
        {
            leaf.At = at[i];
        }

        foreach (var (box, i) in _boxes)
        {
            (box.Start, box.End) = (at[i], at[i + 1]);
        }
    }

    // The longer a link, the more it matters that it is straight. Of a link with words the part after them does first.
    private static int Pull(FlowPiece piece) => (piece.Upper.Room == FlowRoom.Part, piece.Lower.Room == FlowRoom.Part) switch
    {
        (true, true) => 2,
        (false, false) => 8,
        (true, false) => 4,
        (false, true) => 5,
    };

    // Of places that are as good, the middle one: a part between the two it leads to. What hangs on one straight line moves together.
    private void Centre(CancellationToken cancellationToken)
    {
        var (above, below) = (_tree.Pieces.ToLookup(p => p.Lower), _tree.Pieces.ToLookup(p => p.Upper));
        var blocks = new List<List<FlowLeaf>>();
        var isDone = new HashSet<FlowLeaf>();
        foreach (var leaf in _leaves.Keys.OrderBy(l => l.First))
        {
            var block = new List<FlowLeaf>();
            for (var one = leaf; one is not null && isDone.Add(one);)
            {
                block.Add(one);
                one = below[one].ToList() is [var piece] && piece.From == piece.To && above[piece.Lower].Count() == 1 ? piece.Lower : null;
            }

            if (block.Count > 0)
            {
                blocks.Add(block);
            }
        }

        var (before, after) = (_apart.ToLookup(b => b.To), _apart.ToLookup(b => b.From));
        var at = new int[_count];
        foreach (var (leaf, i) in _leaves)
        {
            at[i] = leaf.At;
        }

        foreach (var (box, i) in _boxes)
        {
            (at[i], at[i + 1]) = (box.Start, box.End);
        }

        for (var turn = 0; turn < 8; turn++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var block in turn % 2 == 0 ? Enumerable.Reverse(blocks) : blocks)
            {
                var own = block.Select(l => _leaves[l]).ToHashSet();
                var wishes = block.SelectMany(l => below[l].Where(p => !own.Contains(_leaves[p.Lower])).Select(p => (By: p.To - p.From, Pull: Pull(p), IsBelow: true))
                    .Concat(above[l].Where(p => !own.Contains(_leaves[p.Upper])).Select(p => (By: p.From - p.To, Pull: Pull(p), IsBelow: false)))).OrderBy(w => w.By).ToList();
                if (wishes.Count == 0)
                {
                    continue;
                }

                // One with several on one side stands in the middle of those, unless its only link on the other is straight.
                var (many, one) = wishes.Count(w => w.IsBelow) > 1 ? (true, wishes.Count(w => !w.IsBelow)) : (false, wishes.Count(w => w.IsBelow));
                if (one == 1 && wishes.Count > 2 && wishes.Find(w => w.IsBelow != many).By != 0)
                {
                    wishes.RemoveAll(w => w.IsBelow != many);
                }

                // Between the two middle ones all is as good: the middle for two on one side, and for one above and one below in
                // line with the one this turn goes to, so that one of the two links is straight.
                var half = wishes.Sum(w => w.Pull) / 2d;
                var (sum, wished) = (0, wishes[^1].By);
                foreach (var (i, wish) in wishes.Index())
                {
                    sum += wish.Pull;
                    if (sum >= half)
                    {
                        var other = sum == half && i + 1 < wishes.Count ? wishes[i + 1] : wish;
                        wished = wish.IsBelow == other.IsBelow ? (wish.By + other.By) / 2 : wish.IsBelow == (turn % 2 == 0) ? wish.By : other.By;
                        break;
                    }
                }

                var least = own.SelectMany(i => before[i]).Where(b => !own.Contains(b.From)).Select(b => at[b.From] + b.Least - at[b.To]).DefaultIfEmpty(-100_000).Max();
                var most = own.SelectMany(i => after[i]).Where(b => !own.Contains(b.To)).Select(b => at[b.To] - b.Least - at[b.From]).DefaultIfEmpty(100_000).Min();
                var by = Math.Clamp(wished, least, Math.Max(least, most));
                foreach (var leaf in by == 0 ? [] : block)
                {
                    leaf.At += by;
                    at[_leaves[leaf]] += by;
                }
            }
        }
    }
}
