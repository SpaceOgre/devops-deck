namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A side of a part, as it is seen.</summary>
internal enum FlowSide
{
    Top,
    Bottom,
    Left,
    Right,
}

/// <summary>How large the shapes of a flowchart are for their words, and where their edge is.</summary>
internal static class FlowShapes
{
    public const double Size = 14;
    public const int LineHeight = 18;
    public const double DoubleRing = 5;
    public const double CylinderCap = 7;

    // How far a slanted side goes in, and a frame inside a frame is from it.
    public const double Slant = 14;
    public const double Frame = 8;

    private const int Beside = 20;
    private const int Above = 12;
    private const int Narrowest = 64;

    /// <summary>The words of a part, broken where they get long. A word is never broken in itself.</summary>
    public static BrokenWords WordsOf(string words, double size, double most)
    {
        var widest = DiagramText.Lines(words).SelectMany(l => l.Split(' ')).Select(w => DiagramPlaces.WidthOf(w, size)).DefaultIfEmpty(0).Max();
        var least = Math.Ceiling(widest) + 1;
        var broken = BrokenWords.Of(words, Math.Max(most, least), size, isBold: false);

        // As narrow as it gets in as many lines, so that no word is alone in the last one.
        for (var width = broken.Width - 6; broken.Lines.Count > 1 && width >= least && BrokenWords.Of(words, width, size, isBold: false) is var narrow && narrow.Lines.Count == broken.Lines.Count; width -= 6)
        {
            broken = narrow;
        }

        return broken;
    }

    /// <summary>The least room a shape takes around its words: even numbers, so that its middle is a whole one.</summary>
    public static (int Width, int Height) SizeOf(FlowShape shape, BrokenWords words)
    {
        var (width, height) = (words.Width, (double)Math.Max(1, words.Lines.Count) * LineHeight);
        return shape switch
        {
            FlowShape.Rectangle or FlowShape.Rounded => Even(width + (2 * Beside), height + (2 * Above)),
            FlowShape.Stadium => Even(width + (2 * Beside) + 8, height + (2 * Above)),
            FlowShape.Subroutine => Even(width + (2 * Beside) + (2 * Frame), height + (2 * Above)),
            FlowShape.Cylinder => Even(width + (2 * Beside), height + (2 * Above) + (2 * CylinderCap)),
            FlowShape.Circle => Round(0),
            FlowShape.DoubleCircle => Round(2 * DoubleRing),

            // A corner of the words touches the edge when their shares of the width and the height make a whole.
            FlowShape.Diamond => Even(width + 16 + ((height + 10) * 1.6), height + 10 + ((width + 16) / 1.6)),
            FlowShape.Hexagon or FlowShape.Parallelogram or FlowShape.ParallelogramAlt or FlowShape.Trapezoid or FlowShape.TrapezoidAlt or FlowShape.Asymmetric =>
                Even(width + (2 * Beside) + (2 * Slant), height + (2 * Above)),
        };

        static (int, int) Even(double width, double height) => (Math.Max(Narrowest, 2 * (int)Math.Ceiling(width / 2)), 2 * (int)Math.Ceiling(height / 2));

        (int, int) Round(double more)
        {
            var across = 2 * (int)Math.Ceiling((Math.Sqrt((width * width) + (height * height)) + 22 + more) / 2);
            return (Math.Max(Narrowest, across), Math.Max(Narrowest, across));
        }
    }

    /// <summary>The size with room for lines that stand up to <paramref name="across"/> and <paramref name="upright"/> from its middle, along its width and its height.</summary>
    public static (int Width, int Height) WithRoom(FlowShape shape, (int Width, int Height) size, int across, int upright)
    {
        // Of a slanted or round side only the middle is near what the line comes from.
        var share = shape switch
        {
            FlowShape.Diamond => 0.5,
            FlowShape.Circle or FlowShape.DoubleCircle => 0.7,
            FlowShape.Rectangle or FlowShape.Rounded or FlowShape.Stadium or FlowShape.Subroutine or FlowShape.Cylinder or FlowShape.Hexagon
                or FlowShape.Parallelogram or FlowShape.ParallelogramAlt or FlowShape.Trapezoid or FlowShape.TrapezoidAlt or FlowShape.Asymmetric => 0.8,
        };
        var (width, height) = (Math.Max(size.Width, Needed(across)), Math.Max(size.Height, Needed(upright)));
        return shape is FlowShape.Circle or FlowShape.DoubleCircle ? (Math.Max(width, height), Math.Max(width, height)) : (width, height);

        int Needed(int from) => from == 0 ? 0 : 2 * (int)Math.Ceiling((from + 4) / share);
    }

    /// <summary>The corners of a shape with straight sides, around its middle; empty for the others.</summary>
    public static DiagramPoint[] CornersOf(FlowShape shape, double width, double height)
    {
        var (x, y) = (width / 2, height / 2);
        return shape switch
        {
            FlowShape.Diamond => [new(0, -y), new(x, 0), new(0, y), new(-x, 0)],
            FlowShape.Hexagon => [new(-x + Slant, -y), new(x - Slant, -y), new(x, 0), new(x - Slant, y), new(-x + Slant, y), new(-x, 0)],
            FlowShape.Parallelogram => [new(-x + Slant, -y), new(x, -y), new(x - Slant, y), new(-x, y)],
            FlowShape.ParallelogramAlt => [new(-x, -y), new(x - Slant, -y), new(x, y), new(-x + Slant, y)],
            FlowShape.Trapezoid => [new(-x + Slant, -y), new(x - Slant, -y), new(x, y), new(-x, y)],
            FlowShape.TrapezoidAlt => [new(-x, -y), new(x, -y), new(x - Slant, y), new(-x + Slant, y)],

            // A flag: the notch goes in at the left.
            FlowShape.Asymmetric => [new(-x, -y), new(x, -y), new(x, y), new(-x, y), new(-x + Slant, 0)],
            FlowShape.Rectangle or FlowShape.Rounded or FlowShape.Stadium or FlowShape.Subroutine or FlowShape.Cylinder or FlowShape.Circle or FlowShape.DoubleCircle => [],
        };
    }

    /// <summary>How round the corners of the others are.</summary>
    public static double RoundOf(FlowShape shape, double height) => shape switch
    {
        FlowShape.Rounded => 14,
        FlowShape.Stadium => height / 2,
        FlowShape.Rectangle or FlowShape.Subroutine => 8,
        FlowShape.Cylinder or FlowShape.Circle or FlowShape.DoubleCircle or FlowShape.Diamond or FlowShape.Hexagon or FlowShape.Parallelogram or FlowShape.ParallelogramAlt
            or FlowShape.Trapezoid or FlowShape.TrapezoidAlt or FlowShape.Asymmetric => 0,
    };

    /// <summary>How far inside the box around a shape its edge is, at a place beside the middle of a side.</summary>
    public static double Inset(FlowShape shape, double width, double height, FlowSide side, double at)
    {
        var isAcross = side is FlowSide.Top or FlowSide.Bottom;
        var (half, deep) = isAcross ? (width / 2, height / 2) : (height / 2, width / 2);
        if (shape is FlowShape.Circle or FlowShape.DoubleCircle)
        {
            return Bent(at, half, deep);
        }

        if (shape == FlowShape.Cylinder)
        {
            return isAcross ? Bent(at, half, CylinderCap) : 0;
        }

        var corners = CornersOf(shape, width, height);
        if (corners.Length == 0)
        {
            var round = Math.Min(RoundOf(shape, height), Math.Min(half, deep));
            return Bent(Math.Max(0, Math.Abs(at) - (half - round)), round, round);
        }

        // The outermost point of the edge there.
        var most = 0d;
        foreach (var (a, b) in corners.Zip(corners.Skip(1).Append(corners[0])))
        {
            var ((from, start), (to, end)) = side switch
            {
                FlowSide.Top => ((a.X, -a.Y), (b.X, -b.Y)),
                FlowSide.Bottom => ((a.X, a.Y), (b.X, b.Y)),
                FlowSide.Left => ((a.Y, -a.X), (b.Y, -b.X)),
                FlowSide.Right => ((a.Y, a.X), (b.Y, b.X)),
            };
            if (Math.Min(from, to) <= at && at <= Math.Max(from, to))
            {
                most = Math.Max(most, from == to ? Math.Max(start, end) : start + ((end - start) * (at - from) / (to - from)));
            }
        }

        return deep - most;

        static double Bent(double at, double half, double deep) => half <= 0 ? 0 : deep - (deep * Math.Sqrt(Math.Max(0, 1 - (at * at / (half * half)))));
    }

    public static string NameOf(FlowShape shape) => shape switch
    {
        FlowShape.Rectangle => "rectangle",
        FlowShape.Rounded => "rounded",
        FlowShape.Stadium => "stadium",
        FlowShape.Subroutine => "subroutine",
        FlowShape.Cylinder => "cylinder",
        FlowShape.Circle => "circle",
        FlowShape.DoubleCircle => "doublecircle",
        FlowShape.Diamond => "diamond",
        FlowShape.Hexagon => "hexagon",
        FlowShape.Parallelogram => "parallelogram",
        FlowShape.ParallelogramAlt => "parallelogramalt",
        FlowShape.Trapezoid => "trapezoid",
        FlowShape.TrapezoidAlt => "trapezoidalt",
        FlowShape.Asymmetric => "asymmetric",
    };
}
