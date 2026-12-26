using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Places a git graph: a lane for each branch, and each commit after the one before it in the text. Everything is worked out as
/// if it went to the right, along the lanes and across them, and turned at the end.
/// <para>
/// No word lies on another or on a line, as each has a place of its own: the words of a commit begin where its lane is free, a line
/// between lanes crosses where all of them are, and one that must pass other commits of its lane has a track between two lanes.
/// </para>
/// </summary>
internal sealed class GitLayout
{
    private const int Margin = 16;

    // Between the words of two commits, and between lines beside each other.
    private const int Gap = 18;
    private const int Beside = 10;

    // From one commit to the next on another lane, at least: enough to see which came first.
    private const int Step = 32;

    private readonly GitGraph _graph;
    private readonly GitSizes[] _sizes;
    private readonly BrokenWords[] _names;

    // Along: where each commit is, where the lines that leave it turn, and where the one that comes to it does.
    private readonly double[] _along;
    private readonly double[] _turnsTo;
    private readonly Dictionary<(int From, int To, GitTie Tie), double> _turnsFrom = [];
    private readonly double _start;
    private readonly double _length;

    // Across: each lane, and the tracks after it.
    private readonly double[] _lanes;
    private readonly Dictionary<(int From, int To), (int After, int Track)> _tracks = [];
    private readonly double[] _firstTrack;
    private readonly double _breadth;

    private GitLayout(GitGraph graph, CancellationToken cancellationToken)
    {
        _graph = graph;
        _sizes = [.. graph.Commits.Select(c => new GitSizes(c, IsUpright))];
        _names = [.. graph.Lanes.Select(l => GitSizes.Break(l, isName: true))];
        _along = new double[graph.Commits.Count];
        _turnsTo = new double[graph.Commits.Count];
        _start = !graph.ShowsLanes ? 0 : _names.Max(n => IsUpright ? GitSizes.NameOf(n).Height : GitSizes.NameOf(n).Width);
        _length = Along(cancellationToken);
        _lanes = new double[graph.Lanes.Count];
        _firstTrack = new double[graph.Lanes.Count];
        _breadth = Across(cancellationToken);
    }

    private bool IsUpright => _graph.Way is not GitWay.Right;

    public static XElement Draw(GitGraph graph, DiagramColours colours, CancellationToken cancellationToken)
    {
        var layout = new GitLayout(graph, cancellationToken);
        var drawing = new GitDrawing(colours);
        layout.Draw(drawing, cancellationToken);
        return layout.IsUpright ? drawing.Whole(layout._breadth + (2 * Margin), layout._length + (2 * Margin)) : drawing.Whole(layout._length + (2 * Margin), layout._breadth + (2 * Margin));
    }

    // A line along the lane it starts on would run over the commits that lane has before the one it goes to.
    private List<(int From, int To, GitTie Tie)> Detours()
    {
        // The next commit on the same lane, or none.
        var next = new int[_graph.Commits.Count];
        var last = new Dictionary<int, int>();
        for (var i = next.Length - 1; i >= 0; i--)
        {
            next[i] = last.GetValueOrDefault(_graph.Commits[i].Lane, int.MaxValue);
            last[_graph.Commits[i].Lane] = i;
        }

        return [.. _graph.Commits.SelectMany((c, i) => c.Links.Where(l => l.Tie is GitTie.Merge or GitTie.CherryPick && next[l.From] < i).Select(l => (l.From, i, l.Tie)))];
    }

    private double Along(CancellationToken cancellationToken)
    {
        var forks = _graph.Commits.SelectMany((c, i) => c.Links.Where(l => l.Tie == GitTie.Fork).Select(l => (l.From, To: i, l.Tie)));

        // Of the lines that leave a commit the one that goes farthest turns first, so that none crosses another.
        var leaving = Detours().Concat(forks).ToLookup(l => l.From);

        // From where each lane is free: a commit waits for what is on its own lane, and a line for that of each lane it crosses.
        var free = Enumerable.Repeat(_start + (_graph.ShowsLanes ? Gap : 0), _graph.Lanes.Count).ToArray();
        var last = double.MinValue;
        foreach (var (i, commit) in _graph.Commits.Index())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var from = commit.Links.Where(l => l.Tie is GitTie.Merge or GitTie.CherryPick).Select(l => _graph.Commits[l.From].Lane).ToList();
            if (from.Count > 0)
            {
                var crossed = Between(from.Append(commit.Lane));
                _turnsTo[i] = crossed.Max();
                crossed.Fill(_turnsTo[i] + Beside);
            }

            // Never before the one before it, on whatever lane: along is the order in time.
            _along[i] = Math.Max(free[commit.Lane] + _sizes[i].Along, last + Step);
            last = _along[i];
            var at = _along[i] + _sizes[i].Along;
            foreach (var line in leaving[i].OrderByDescending(l => l.Tie == GitTie.Fork ? Math.Abs(_graph.Commits[l.To].Lane - commit.Lane) : 0))
            {
                var crossed = Between(line.Tie == GitTie.Fork ? [commit.Lane, _graph.Commits[line.To].Lane] : [commit.Lane]);
                at = Math.Max(at + Beside, crossed.Max());
                _turnsFrom[line] = at;
                crossed.Fill(at + Gap);
            }

            Between([commit.Lane]).Fill(at + Gap);
        }

        return free.Max();

        // Down and up the words are beside their lanes, and each commit has a row of its own.
        Span<double> Between(IEnumerable<int> lanes) => IsUpright ? free : free.AsSpan(lanes.Min()..(lanes.Max() + 1));
    }

    private double Across(CancellationToken cancellationToken)
    {
        // How far the last line on each track goes.
        var ends = _graph.Lanes.Select(_ => new List<double>()).ToArray();
        foreach (var line in Detours().OrderBy(l => _turnsFrom[l]))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (from, to) = (_graph.Commits[line.From].Lane, _graph.Commits[line.To].Lane);
            var after = to > from ? from : from - 1;
            var track = ends[after].FindIndex(e => e + Beside < _turnsFrom[line]);
            if (track < 0)
            {
                track = ends[after].Count;
                ends[after].Add(0);
            }

            ends[after][track] = _turnsTo[line.To];
            _tracks[(line.From, line.To)] = (after, track);
        }

        var at = 0d;
        for (var i = 0; i < _lanes.Length; i++)
        {
            var name = !_graph.ShowsLanes ? 0 : (IsUpright ? GitSizes.NameOf(_names[i]).Width : GitSizes.NameOf(_names[i]).Height) / 2;
            var own = _sizes.Where((_, c) => _graph.Commits[c].Lane == i).ToList();
            _lanes[i] = at + own.Select(s => s.Before).Append(name).Append(GitSizes.Dot).Max();
            _firstTrack[i] = _lanes[i] + own.Select(s => s.After).Append(name).Append(GitSizes.Dot).Max() + Beside;
            at = _firstTrack[i] + (ends[i].Count * Beside);
        }

        return at - Beside;
    }

    private void Draw(GitDrawing drawing, CancellationToken cancellationToken)
    {
        foreach (var (i, name) in _names.Index().Where(_ => _graph.ShowsLanes))
        {
            var (width, height) = GitSizes.NameOf(name);
            drawing.Lane(i, [At(_start, _lanes[i]), At(_length, _lanes[i])]);

            // To the right they begin at one line, as they are read.
            drawing.Name(i, name, At(IsUpright ? _start - (height / 2) : width / 2, _lanes[i]));
        }

        foreach (var (i, commit) in _graph.Commits.Index())
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var link in commit.Links)
            {
                // In the colour of the branch it comes from, or of the one that it starts.
                drawing.Link(link, i, link.Tie is GitTie.Merge or GitTie.CherryPick ? _graph.Commits[link.From].Lane : commit.Lane, [.. Way(link, i).Select(p => At(p.Along, p.Across))]);
            }

            drawing.Commit(i, commit, _graph.Lanes[commit.Lane], _sizes[i], At(_along[i], _lanes[commit.Lane]), IsUpright);
        }
    }

    private IEnumerable<(double Along, double Across)> Way(GitLink link, int to)
    {
        var (from, start, end) = (link.From, _lanes[_graph.Commits[link.From].Lane], _lanes[_graph.Commits[to].Lane]);
        yield return (_along[from], start);
        if (_turnsFrom.TryGetValue((from, to, link.Tie), out var turn))
        {
            var across = _tracks.TryGetValue((from, to), out var track) && link.Tie != GitTie.Fork ? _firstTrack[track.After] + (track.Track * Beside) : end;
            yield return (turn, start);
            yield return (turn, across);
            if (link.Tie != GitTie.Fork)
            {
                yield return (_turnsTo[to], across);
                yield return (_turnsTo[to], end);
            }
        }
        else if (link.Tie != GitTie.Lane)
        {
            yield return (_turnsTo[to], start);
            yield return (_turnsTo[to], end);
        }

        yield return (_along[to], end);
    }

    // From along and across to a place in the drawing.
    private DiagramPoint At(double along, double across) => _graph.Way switch
    {
        GitWay.Right => new(Margin + along, Margin + across),
        GitWay.Down => new(Margin + across, Margin + along),
        GitWay.Up => new(Margin + across, Margin + _length - along),
    };
}
