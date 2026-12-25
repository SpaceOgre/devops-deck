namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Takes a chart apart into the pieces that no link and no group holds together, and puts their drawings beside and below each
/// other. Each is placed by itself: a part without links is then not carried along at the side of a long chart.
/// </summary>
internal static class FlowPacking
{
    // About what a page shows without making it smaller; a wider piece makes it wider.
    private const double Wide = 640;
    private const double Apart = 32;

    /// <summary>The pieces, in the order of the text, each a chart with numbers of its own.</summary>
    public static List<Flow> Apiece(Flow flow)
    {
        // Every thing leads to another of its piece, or is its last: the parts, then the groups.
        var leads = Enumerable.Range(0, flow.Parts.Count + flow.Groups.Count).ToArray();
        foreach (var (i, part) in flow.Parts.Index())
        {
            Join(i, part.In);
        }

        foreach (var (i, group) in flow.Groups.Index())
        {
            Join(flow.Parts.Count + i, group.In);
        }

        foreach (var link in flow.Links)
        {
            leads[Last(Number(link.From))] = Last(Number(link.To));
        }

        var pieces = Enumerable.Range(0, leads.Length).GroupBy(Last).Select(p => p.ToList()).ToList();
        if (pieces.Count < 2)
        {
            return [flow];
        }

        var (inPiece, links) = (new int[leads.Length], flow.Links.ToLookup(l => Last(Number(l.From))));
        foreach (var piece in pieces)
        {
            var parts = piece.Count(n => n < flow.Parts.Count);
            foreach (var (i, number) in piece.Index())
            {
                inPiece[number] = i < parts ? i : i - parts;
            }
        }

        return [.. pieces.Select(p => new Flow(
            flow.Direction,
            [.. p.Where(n => n < flow.Parts.Count).Select(n => flow.Parts[n]).Select(o => o with { In = In(o.In) })],
            [.. p.Where(n => n >= flow.Parts.Count).Select(n => flow.Groups[n - flow.Parts.Count]).Select(g => g with { In = In(g.In) })],
            [.. links[Last(p[0])].Select(l => l with { From = End(l.From), To = End(l.To) })]))];

        void Join(int one, int? group)
        {
            if (group is { } g)
            {
                leads[Last(one)] = Last(flow.Parts.Count + g);
            }
        }

        int Last(int one)
        {
            while (leads[one] != one)
            {
                // Half the way for the next time.
                one = leads[one] = leads[leads[one]];
            }

            return one;
        }

        int Number(FlowEnd end) => end.IsGroup ? flow.Parts.Count + end.Index : end.Index;
        int? In(int? group) => group is { } g ? inPiece[flow.Parts.Count + g] : null;
        FlowEnd End(FlowEnd end) => end with { Index = inPiece[Number(end)] };
    }

    /// <summary>
    /// Where each piece begins, and how large all of it is. Those that go on in rows stand in the order of the text, below each
    /// other when the chart goes to the side; single ones follow, in rows and in the room that is left below a lower piece.
    /// </summary>
    public static (List<(double X, double Y)> At, double Width, double Height) Place(FlowWay way, IReadOnlyList<(double Width, double Height, bool IsSingle)> pieces)
    {
        var isUpright = way is FlowWay.Down or FlowWay.Up;
        var most = Math.Max(Wide, pieces.Max(p => p.Width));
        var at = new (double X, double Y)[pieces.Count];
        var columns = new List<Column>();
        var (top, height, right) = (0d, 0d, 0d);
        foreach (var (i, piece) in pieces.Index().OrderBy(p => p.Item.IsSingle))
        {
            // In room that is there, but not after a chart that goes to the side: it would look like the next of its parts.
            if (columns.Find(c => c.Width >= piece.Width && c.End + Apart + piece.Height <= c.Floor) is { } column)
            {
                at[i] = (column.Left, column.End + Apart);
                column.End += Apart + piece.Height;
                continue;
            }

            if (right > 0 && (right + piece.Width > most || !(isUpright || (piece.IsSingle && columns[^1].IsSingle))))
            {
                Close();
            }

            at[i] = (right, top);
            columns.Add(new(right, piece.Width, piece.IsSingle) { End = top + piece.Height });
            right += piece.Width + Apart;
            height = Math.Max(height, piece.Height);
        }

        Close();
        var (width, whole) = (pieces.Index().Max(p => at[p.Index].X + p.Item.Width), top - Apart);
        return ([.. at.Zip(pieces, (a, p) => (way == FlowWay.Left ? width - a.X - p.Width : a.X, way == FlowWay.Up ? whole - a.Y - p.Height : a.Y))], width, whole);

        // The next row of pieces: how far down there is room in this one is known now.
        void Close()
        {
            foreach (var column in columns.Where(c => c.Floor == 0))
            {
                column.Floor = isUpright ? top + height : -1;
            }

            (top, height, right) = (top + height + Apart, 0, 0);
        }
    }

    private sealed class Column(double left, double width, bool isSingle)
    {
        public double Left => left;

        public double Width => width;

        public bool IsSingle => isSingle;

        public double End { get; set; }

        /// <summary>Where its row of pieces ends; 0 until that is known.</summary>
        public double Floor { get; set; }
    }
}
