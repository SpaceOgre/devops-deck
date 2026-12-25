namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Puts the items of each box of a <see cref="FlowTree"/> in the order with the fewest crossings that a fixed number of tries
/// finds: first by where each item's links lead, over and over, then by moving one item at a time. The order of the text
/// stays where another is no better.
/// </summary>
internal sealed class FlowOrder
{
    // How much is looked at in all; a chart within the limits of DiagramStatements.Most has a few hundred things in its rows.
    private const int MostWork = 1_500_000;
    private const int Sweeps = 12;

    private readonly FlowTree _tree;
    private readonly FlowBox[] _boxes;
    private readonly List<FlowPiece>[] _pieces;
    private readonly ILookup<FlowLeaf, FlowPiece> _above;
    private readonly ILookup<FlowLeaf, FlowPiece> _below;

    // For each row where each item is in it: a leaf by one number, a box by those of its two sides.
    private readonly Dictionary<FlowItem, int[]> _places = [];
    private readonly List<(FlowItem Item, int[] Places)> _passing;
    private readonly int[] _length;

    // Between each row and the next: how many crossings, and how far the links lead aside.
    private readonly (int Crossings, double Aside)[] _costs;
    private int _work;

    private FlowOrder(FlowTree tree)
    {
        _tree = tree;
        _boxes = [.. tree.Whole.Boxes.Prepend(tree.Whole)];
        _pieces = [.. Enumerable.Range(0, tree.Count).Select(_ => new List<FlowPiece>())];
        foreach (var piece in tree.Pieces)
        {
            _pieces[piece.Upper.Last].Add(piece);
        }

        _above = tree.Pieces.ToLookup(p => p.Lower);
        _below = tree.Pieces.ToLookup(p => p.Upper);
        _length = new int[tree.Count];
        _costs = new (int, double)[tree.Count];
        foreach (var item in _boxes.SelectMany(b => b.Items))
        {
            _places[item] = new int[(item.Last - item.First + 1) * 2];
        }

        _passing = [.. _places.Where(p => p.Key.Last > p.Key.First).Select(p => (p.Key, p.Value))];
    }

    /// <summary>Orders the tree and says how many crossings are left.</summary>
    public static int Settle(FlowTree tree, CancellationToken cancellationToken)
    {
        var order = new FlowOrder(tree);
        var best = order.Move(cancellationToken);
        var kept = order.Items();
        if (best.Crossings > 0)
        {
            order.Sweep(cancellationToken);
            order._work = 0;
            var other = order.Move(cancellationToken);
            if (other.Crossings < best.Crossings)
            {
                return other.Crossings;
            }

            order.Take(kept);
        }

        return best.Crossings;
    }

    /// <summary>For each item where it stands in each of its rows: two numbers a row, those of its two sides for a box.</summary>
    public static Dictionary<FlowItem, int[]> PlacesOf(FlowTree tree)
    {
        var order = new FlowOrder(tree);
        order.Place();
        return order._places;
    }

    private List<FlowItem>[] Items() => [.. _boxes.Select(b => b.Items.ToList())];

    private void Take(List<FlowItem>[] items)
    {
        foreach (var (box, own) in _boxes.Zip(items))
        {
            box.Items = [.. own];
        }
    }

    private void Place() => Place(0, _tree.Count - 1);

    // A box counts as two lines, one at each side: a link that passes over it crosses both.
    private void Place(int first, int last)
    {
        Array.Clear(_length, first, last - first + 1);
        Walk(_tree.Whole);

        void Walk(FlowBox box)
        {
            foreach (var item in box.Items)
            {
                var (start, end) = (Math.Max(first, item.First), Math.Min(last, item.Last));
                if (start > end)
                {
                    continue;
                }

                var places = _places[item];
                for (var row = start; row <= end; row++)
                {
                    places[(row - item.First) * 2] = _length[row]++;
                }

                if (item is FlowBox inner)
                {
                    Walk(inner);
                    for (var row = start; row <= end; row++)
                    {
                        places[((row - item.First) * 2) + 1] = _length[row]++;
                    }
                }
            }
        }
    }

    private int At(FlowItem item, int row) => _places[item][(row - item.First) * 2];

    private (int Crossings, double Aside) Cost() => Cost(0, _tree.Count - 1);

    // Crossings first; how far the links lead aside decides between two orders with as many. Only what has moved in these rows
    // is looked at: the order in the others is as it was.
    private (int Crossings, double Aside) Cost(int first, int last)
    {
        Place(first, last);
        for (var row = Math.Max(0, first - 1); row <= Math.Min(last, _tree.Count - 2); row++)
        {
            var aside = 0d;
            var lines = _pieces[row].Select(p => (From: At(p.Upper, row), To: At(p.Lower, row + 1))).ToList();
            foreach (var (from, to) in lines)
            {
                aside += Math.Abs(from - to - ((_length[row] - _length[row + 1]) / 2d));
            }

            foreach (var (item, places) in _passing.Where(p => p.Item.First <= row && p.Item.Last > row))
            {
                var at = (row - item.First) * 2;
                lines.Add((places[at], places[at + 2]));
                if (item is FlowBox)
                {
                    lines.Add((places[at + 1], places[at + 3]));
                }
            }

            _costs[row] = (Crossings(lines, _length[row + 1]), aside);
            _work += lines.Count + 1;
        }

        var sum = (Crossings: 0, Aside: 0d);
        foreach (var (crossings, aside) in _costs)
        {
            sum = (sum.Crossings + crossings, sum.Aside + aside);
        }

        return sum;
    }

    // For each line how many before it at the top end after it below, counted in a Fenwick tree.
    private static int Crossings(List<(int From, int To)> lines, int length)
    {
        lines.Sort();
        var counts = new int[length + 1];
        var crossings = 0;
        for (var i = 0; i < lines.Count;)
        {
            var next = i;
            for (; next < lines.Count && lines[next].From == lines[i].From; next++)
            {
                crossings += i;
                for (var at = lines[next].To + 1; at > 0; at -= at & -at)
                {
                    crossings -= counts[at];
                }
            }

            for (; i < next; i++)
            {
                for (var at = lines[i].To + 1; at <= length; at += at & -at)
                {
                    counts[at]++;
                }
            }
        }

        return crossings;
    }

    // Down and up in turns: the items of a row go where the middle of their links in the row before is.
    private void Sweep(CancellationToken cancellationToken)
    {
        var best = Cost();
        var kept = Items();
        for (var sweep = 0; sweep < Sweeps; sweep++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isDown = sweep % 2 == 0;
            for (var i = 0; i < _tree.Count; i++)
            {
                Place();
                Sort(_tree.Whole, isDown ? i : _tree.Count - 1 - i, isDown);
            }

            var cost = Cost();
            if (cost.CompareTo(best) < 0)
            {
                (best, kept) = (cost, Items());
            }
        }

        Take(kept);
    }

    // Sorts what is in the row and leaves the rest where it is; gives the mean of where it wants to be.
    private (double Sum, int Count) Sort(FlowBox box, int row, bool isDown)
    {
        var there = box.Items.Index().Where(i => i.Item.IsIn(row)).ToList();
        var wants = there.Select(i => i.Item is FlowBox inner ? Sort(inner, row, isDown) : (Sum: Wish((FlowLeaf)i.Item, row, isDown), Count: 1)).ToList();
        foreach (var (slot, item) in there.Zip(there.Zip(wants).OrderBy(w => w.Second.Sum / Math.Max(1, w.Second.Count)).Select(w => w.First.Item)))
        {
            box.Items[slot.Index] = item;
        }

        return (wants.Sum(w => w.Sum), wants.Sum(w => w.Count));
    }

    private double Wish(FlowLeaf leaf, int row, bool isDown)
    {
        var links = isDown ? leaf.First == row ? _above[leaf] : [] : leaf.Last == row ? _below[leaf] : [];
        return links.Select(p => isDown ? Share(p.Upper, row - 1) : Share(p.Lower, row + 1)).DefaultIfEmpty(Share(leaf, row)).Average();

        double Share(FlowLeaf one, int at) => (At(one, at) + 0.5) / _length[at];
    }

    // Takes each item to each other place in its box, and leaves it where the cost is least.
    private (int Crossings, double Aside) Move(CancellationToken cancellationToken)
    {
        var best = Cost();
        for (var isBetter = true; isBetter && _work < MostWork;)
        {
            isBetter = false;
            foreach (var box in _boxes)
            {
                foreach (var item in box.Items.ToList())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var from = box.Items.IndexOf(item);
                    var place = from;
                    for (var to = 0; to < box.Items.Count && _work < MostWork; to++)
                    {
                        if (to == from)
                        {
                            continue;
                        }

                        box.Items.Remove(item);
                        box.Items.Insert(to, item);
                        var cost = Cost(item.First, item.Last);
                        if (cost.Crossings < best.Crossings || (cost.Crossings == best.Crossings && cost.Aside < best.Aside - 0.01))
                        {
                            (best, place, isBetter) = (cost, to, true);
                        }
                    }

                    box.Items.Remove(item);
                    box.Items.Insert(place, item);
                    Cost(item.First, item.Last);
                }
            }
        }

        return best;
    }
}
