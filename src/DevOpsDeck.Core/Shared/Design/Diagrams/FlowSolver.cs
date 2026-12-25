namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>That <paramref name="To"/> is at least <paramref name="Least"/> after <paramref name="From"/>, and how strongly the two are pulled together.</summary>
internal readonly record struct FlowBond(int From, int To, int Least, int Pull);

/// <summary>
/// Finds places on a line that keep every <see cref="FlowBond"/> and have the least pull times distance: the network simplex
/// method of Gansner, Koutsofios, North and Vo, "A technique for drawing directed graphs" (1993). It gives a flowchart's parts
/// their rows and their places in a row. Each turn begins and ends with places that keep all bonds, so it can stop after any of them.
/// </summary>
internal sealed class FlowSolver
{
    private readonly int _count;
    private readonly FlowBond[] _bonds;
    private readonly int[] _at;

    // The bonds that hold all of it together, one fewer than there are things, each exactly as long as its least.
    private readonly List<int> _tree = [];
    private readonly bool[] _isInTree;

    // How the tree hangs from the first thing: the bond above each, and all below one between its two numbers.
    private readonly int[] _above;
    private readonly int[] _first;
    private readonly int[] _last;
    private readonly long[] _pull;
    private readonly int[] _order;

    // What pulls at each thing, and the tree's bonds at each: the first, and after each the next, two places for each bond.
    private readonly long[] _own;
    private readonly int[] _start;
    private readonly int[] _next;

    private FlowSolver(int count, List<FlowBond> bonds)
    {
        _count = count;
        _bonds = [.. bonds];
        _at = new int[count];
        _isInTree = new bool[_bonds.Length];
        (_above, _first, _last, _pull) = (new int[count], new int[count], new int[count], new long[count]);
        (_order, _own, _start, _next) = (new int[count], new long[count], new int[count], new int[count * 2]);
        foreach (var bond in _bonds)
        {
            _own[bond.From] += bond.Pull;
            _own[bond.To] -= bond.Pull;
        }
    }

    /// <summary>The places, the least of them 0. The bonds must hold everything together and lead nowhere in a circle.</summary>
    public static int[] Solve(int count, List<FlowBond> bonds, CancellationToken cancellationToken)
    {
        var solver = new FlowSolver(count, bonds);
        solver.Start();
        solver.Hold(cancellationToken);
        solver.Improve(cancellationToken);
        var least = solver._at.DefaultIfEmpty(0).Min();
        return [.. solver._at.Select(a => a - least)];
    }

    private int Slack(int bond) => _at[_bonds[bond].To] - _at[_bonds[bond].From] - _bonds[bond].Least;

    // Everything as early as its bonds allow.
    private void Start()
    {
        var waits = new int[_count];
        foreach (var bond in _bonds)
        {
            waits[bond.To]++;
        }

        var after = _bonds.ToLookup(b => b.From);
        var ready = new Queue<int>(Enumerable.Range(0, _count).Where(i => waits[i] == 0));
        var placed = 0;
        while (ready.TryDequeue(out var one))
        {
            placed++;
            foreach (var bond in after[one])
            {
                _at[bond.To] = Math.Max(_at[bond.To], _at[one] + bond.Least);
                if (--waits[bond.To] == 0)
                {
                    ready.Enqueue(bond.To);
                }
            }
        }

        if (placed < _count)
        {
            throw new InvalidOperationException("The bonds lead in a circle.");
        }
    }

    // Grows the tree from the first thing by all bonds that are as short as they can be; when there is none, what is not reached
    // moves until the nearest is.
    private void Hold(CancellationToken cancellationToken)
    {
        var isHeld = new bool[_count];
        var bonds = _bonds.Index().SelectMany(b => ((int, int)[])[(b.Item.From, b.Index), (b.Item.To, b.Index)]).ToLookup(b => b.Item1, b => b.Item2);
        var reached = new Queue<int>([0]);
        isHeld[0] = true;
        while (_tree.Count < _count - 1)
        {
            cancellationToken.ThrowIfCancellationRequested();
            while (reached.TryDequeue(out var one))
            {
                foreach (var bond in bonds[one])
                {
                    if (Slack(bond) == 0)
                    {
                        Take(bond);
                    }
                }
            }

            var nearest = -1;
            for (var i = 0; i < _bonds.Length; i++)
            {
                if (isHeld[_bonds[i].From] != isHeld[_bonds[i].To] && (nearest < 0 || Slack(i) < Slack(nearest)))
                {
                    nearest = i;
                }
            }

            if (nearest >= 0)
            {
                var by = isHeld[_bonds[nearest].From] ? Slack(nearest) : -Slack(nearest);
                for (var i = 0; i < _count; i++)
                {
                    _at[i] += isHeld[i] ? by : 0;
                }

                Take(nearest);
            }
        }

        void Take(int bond)
        {
            var (from, to) = (_bonds[bond].From, _bonds[bond].To);
            if (isHeld[from] != isHeld[to])
            {
                reached.Enqueue(isHeld[from] ? to : from);
                isHeld[from] = isHeld[to] = true;
                _isInTree[bond] = true;
                _tree.Add(bond);
            }
        }
    }

    // A bond of the tree whose two sides would be better apart gives way to the first that stops them.
    private void Improve(CancellationToken cancellationToken)
    {
        var next = 0;
        for (var turns = 20 + (_count * 8); turns > 0; turns--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Hang();
            var leaves = -1;
            for (var i = 0; i < _tree.Count && leaves < 0; i++)
            {
                var slot = (next + i) % _tree.Count;
                if (Gain(_tree[slot]) < 0)
                {
                    leaves = slot;
                }
            }

            if (leaves < 0)
            {
                return;
            }

            // Two sides: what hangs below the bond, and the rest.
            var old = _bonds[_tree[leaves]];
            var isLowerFirst = _above[old.From] == _tree[leaves];
            var below = isLowerFirst ? old.From : old.To;
            var enters = -1;
            for (var i = 0; i < _bonds.Length; i++)
            {
                if (!_isInTree[i] && IsBelow(_bonds[i].To, below) == isLowerFirst && IsBelow(_bonds[i].From, below) != isLowerFirst && (enters < 0 || Slack(i) < Slack(enters)))
                {
                    enters = i;
                }
            }

            if (enters < 0)
            {
                return;
            }

            var by = isLowerFirst ? -Slack(enters) : Slack(enters);
            for (var i = 0; by != 0 && i < _count; i++)
            {
                _at[i] += IsBelow(i, below) ? by : 0;
            }

            (_isInTree[_tree[leaves]], _isInTree[enters]) = (false, true);
            _tree[leaves] = enters;
            next = leaves + 1;
        }
    }

    private bool IsBelow(int one, int top) => _first[one] >= _first[top] && _first[one] <= _last[top];

    // What a step longer costs: the pulls from the bond's start to its end, less those the other way. Those inside a side cancel out.
    private long Gain(int bond) => _above[_bonds[bond].From] == bond ? _pull[_bonds[bond].From] : -_pull[_bonds[bond].To];

    private void Hang()
    {
        Array.Fill(_start, -1);
        for (var i = 0; i < _tree.Count; i++)
        {
            Tie(_bonds[_tree[i]].From, i * 2);
            Tie(_bonds[_tree[i]].To, (i * 2) + 1);
        }

        Array.Copy(_own, _pull, _count);
        _above[0] = -1;
        var count = 0;
        var open = new Stack<int>([0]);
        while (open.TryPop(out var one))
        {
            _first[one] = _last[one] = count;
            _order[count++] = one;
            for (var tie = _start[one]; tie >= 0; tie = _next[tie])
            {
                var bond = _tree[tie / 2];
                if (bond != _above[one])
                {
                    var other = _bonds[bond].From == one ? _bonds[bond].To : _bonds[bond].From;
                    _above[other] = bond;
                    open.Push(other);
                }
            }
        }

        for (var i = count - 1; i > 0; i--)
        {
            var one = _order[i];
            var bond = _bonds[_above[one]];
            var top = bond.From == one ? bond.To : bond.From;
            _pull[top] += _pull[one];
            _last[top] = Math.Max(_last[top], _last[one]);
        }

        void Tie(int one, int tie) => (_next[tie], _start[one]) = (_start[one], tie);
    }
}
