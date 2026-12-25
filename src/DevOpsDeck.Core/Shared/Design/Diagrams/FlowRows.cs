namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>Which row each part of a flowchart is in, and which links go against its direction.</summary>
/// <param name="Parts">The row of each part.</param>
/// <param name="Groups">The first and the last row of each group.</param>
/// <param name="IsTurned">For each link whether it goes back.</param>
internal sealed record FlowRows(int[] Parts, (int First, int Last)[] Groups, bool[] IsTurned)
{
    /// <summary>
    /// The ways to give them rows that are worth trying: by the links alone, so that a group stands beside what its parts are
    /// linked with, and with each group in one piece, so that what follows it stands after all of it.
    /// </summary>
    public static IEnumerable<FlowRows> Of(Flow flow, CancellationToken cancellationToken)
    {
        if (new Making(flow).ByLinks(cancellationToken) is { } rows)
        {
            yield return rows;
        }

        if (flow.Groups.Count > 0)
        {
            yield return new Making(flow).ByGroups(cancellationToken);
        }
    }

    // The things to place: the parts, the start and the end of each group, and one before all of them.
    private sealed class Making
    {
        private readonly Flow _flow;
        private readonly List<FlowBond> _bonds = [];
        private readonly List<int>[] _after;
        private readonly bool[] _isTurned;

        public Making(Flow flow)
        {
            _flow = flow;
            _after = [.. Enumerable.Range(0, Count).Select(_ => new List<int>())];
            _isTurned = new bool[flow.Links.Count];
            for (var i = 0; i < Count - 1; i++)
            {
                _bonds.Add(new(Count - 1, i, 0, 0));
            }

            foreach (var (i, part) in flow.Parts.Index())
            {
                if (part.In is { } group)
                {
                    Bond(Start(group), i, 0, 0);
                    Bond(i, End(group), 0, 0);
                }
            }

            foreach (var (i, group) in flow.Groups.Index())
            {
                Bond(Start(i), End(i), 0, 1);
                if (group.In is { } outer)
                {
                    Bond(Start(outer), Start(i), 0, 0);
                    Bond(End(i), End(outer), 0, 0);
                }
            }
        }

        private int Count => _flow.Parts.Count + (2 * _flow.Groups.Count) + 1;

        // Links in the order of the text, one that would close a circle the other way round. Those of a group come first, as all
        // of it must be on one side. Null when that is not possible.
        public FlowRows? ByLinks(CancellationToken cancellationToken)
        {
            foreach (var (i, link) in _flow.Links.Index().Where(l => !l.Item.IsSelf).OrderBy(l => !l.Item.From.IsGroup && !l.Item.To.IsGroup))
            {
                var isTurned = Reaches(First(link.To), Last(link.From));
                var (from, to) = isTurned ? (link.To, link.From) : (link.From, link.To);
                if (isTurned && Reaches(First(to), Last(from)))
                {
                    return null;
                }

                _isTurned[i] = isTurned;
                Bond(Last(from), First(to), link.Length, link.Style == FlowStyle.Hidden ? 0 : 1);
            }

            return Rows(cancellationToken);
        }

        // Of two groups the one that more links leave from comes first, whatever stands before it in the text.
        public FlowRows ByGroups(CancellationToken cancellationToken)
        {
            var pairs = _flow.Links.Index().Where(l => !l.Item.IsSelf)
                .Select(l => (l.Index, Link: l.Item, Ends: Beside(l.Item)))
                .GroupBy(l => Key(l.Ends.From) < Key(l.Ends.To) ? l.Ends : (From: l.Ends.To, To: l.Ends.From))
                .Select(p =>
                {
                    var forward = p.Count(l => l.Ends == p.Key);
                    var isPlain = p.Key is { From.IsGroup: false, To.IsGroup: false };
                    var by = isPlain ? 0 : (2 * forward) - p.Count();
                    var isForward = by == 0 ? p.First().Ends == p.Key : by > 0;
                    return (Links: p, Ends: isForward ? p.Key : (From: p.Key.To, To: p.Key.From), Weight: isPlain ? 1 : Math.Abs(by));
                })
                .OrderByDescending(p => p.Weight);
            foreach (var (links, (from, to), _) in pairs)
            {
                var isTurned = Reaches(First(to), Last(from));
                var ends = isTurned ? (From: to, To: from) : (From: from, To: to);
                Bond(Last(ends.From), First(ends.To), 1, 0);
                foreach (var (i, link, own) in links)
                {
                    _isTurned[i] = own != ends;
                    Bond(Last(_isTurned[i] ? link.To : link.From), First(_isTurned[i] ? link.From : link.To), link.Length, link.Style == FlowStyle.Hidden ? 0 : 1);
                }
            }

            return Rows(cancellationToken);
        }

        private int Start(int group) => _flow.Parts.Count + (2 * group);

        private int End(int group) => Start(group) + 1;

        private int First(FlowEnd end) => end.IsGroup ? Start(end.Index) : end.Index;

        private int Last(FlowEnd end) => end.IsGroup ? End(end.Index) : end.Index;

        private int Key(FlowEnd end) => end.IsGroup ? Start(end.Index) : end.Index;

        private void Bond(int from, int to, int least, int pull)
        {
            _bonds.Add(new(from, to, least, pull));
            _after[from].Add(to);
        }

        private bool Reaches(int from, int to)
        {
            var seen = new bool[Count];
            var open = new Stack<int>([from]);
            while (open.TryPop(out var one))
            {
                if (one == to)
                {
                    return true;
                }

                if (!seen[one])
                {
                    seen[one] = true;
                    _after[one].ForEach(open.Push);
                }
            }

            return false;
        }

        // The two things a link is between that are in the same group: itself, or a group that holds it and not the other.
        private (FlowEnd From, FlowEnd To) Beside(FlowLink link)
        {
            var (from, to) = (_flow.Around(link.From).ToList(), _flow.Around(link.To).ToList());
            return (Outermost(link.From, from, to), Outermost(link.To, to, from));

            static FlowEnd Outermost(FlowEnd end, List<int> own, List<int> other) =>
                own.FindLast(g => !other.Contains(g)) is var group && own.Exists(g => !other.Contains(g)) ? new(group, true) : end;
        }

        private FlowRows Rows(CancellationToken cancellationToken)
        {
            var at = FlowSolver.Solve(Count, _bonds, cancellationToken);
            var least = at.SkipLast(1).Min();
            var groups = Enumerable.Repeat((First: int.MaxValue, Last: int.MinValue), _flow.Groups.Count).ToArray();
            var parts = _flow.Parts.Index().Select(p => (new FlowEnd(p.Index, false), Row: at[p.Index] - least));

            // An empty one takes a place of its own.
            var empty = _flow.Groups.Index().Where(g => !_flow.Parts.Any(p => p.In == g.Index) && !_flow.Groups.Any(o => o.In == g.Index)).Select(g => g.Index).ToList();
            foreach (var g in empty)
            {
                groups[g] = (at[Start(g)] - least, at[Start(g)] - least);
            }

            foreach (var (end, row) in parts.Concat(empty.Select(g => (new FlowEnd(g, true), groups[g].First))))
            {
                foreach (var g in _flow.Around(end))
                {
                    groups[g] = (Math.Min(groups[g].First, row), Math.Max(groups[g].Last, row));
                }
            }

            return new([.. at.Take(_flow.Parts.Count).Select(a => a - least)], groups, _isTurned);
        }
    }
}
