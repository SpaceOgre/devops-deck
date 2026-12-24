using System.Globalization;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>Reads a path as the drawing library writes it: <c>M L H V C Q A Z</c>, all absolute.</summary>
internal static class DiagramPath
{
    private const int Pieces = 12;

    /// <summary>The path as straight pieces. Anything else in it is refused.</summary>
    public static List<DiagramPoint> Read(string data)
    {
        var points = new List<DiagramPoint>();
        var at = default(DiagramPoint);
        var start = at;
        var i = 0;
        while (Skip(data, ref i))
        {
            var command = data[i++];
            if (command == 'Z')
            {
                points.Add(at = start);
                continue;
            }

            do
            {
                switch (command)
                {
                    case 'M':
                        at = start = Point();
                        points.Add(at);
                        command = 'L';
                        break;
                    case 'L':
                        points.Add(at = Point());
                        break;
                    case 'H':
                        points.Add(at = at with { X = Number(data, ref i) });
                        break;
                    case 'V':
                        points.Add(at = at with { Y = Number(data, ref i) });
                        break;
                    case 'Q':
                        var (q1, q2) = (Point(), Point());
                        Curve(points, at, Towards(at, q1, 2 / 3d), Towards(q2, q1, 2 / 3d), q2);
                        at = q2;
                        break;
                    case 'C':
                        var (c1, c2, c3) = (Point(), Point(), Point());
                        Curve(points, at, c1, c2, c3);
                        at = c3;
                        break;
                    case 'A':
                        var (rx, ry) = (Number(data, ref i), Number(data, ref i));
                        _ = Number(data, ref i);
                        var (large, sweep) = (Number(data, ref i) != 0, Number(data, ref i) != 0);
                        var end = Point();
                        Arc(points, at, end, rx, ry, large, sweep);
                        at = end;
                        break;
                    default:
                        throw new DiagramNotDrawnException(DiagramSvg.Unknown);
                }
            }
            while (Skip(data, ref i) && !char.IsAsciiLetter(data[i]));
        }

        return points;

        DiagramPoint Point() => new(Number(data, ref i), Number(data, ref i));
    }

    /// <summary>Whether <paramref name="p"/> is inside the closed outline <paramref name="points"/>.</summary>
    public static bool Holds(IReadOnlyList<DiagramPoint> points, DiagramPoint p)
    {
        var inside = false;
        for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
        {
            var (a, b) = (points[i], points[j]);
            if (a.Y > p.Y != b.Y > p.Y && p.X < ((b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static DiagramPoint Towards(DiagramPoint a, DiagramPoint b, double part) => new(a.X + ((b.X - a.X) * part), a.Y + ((b.Y - a.Y) * part));

    private static void Curve(List<DiagramPoint> points, DiagramPoint a, DiagramPoint b, DiagramPoint c, DiagramPoint d)
    {
        for (var n = 1; n <= Pieces; n++)
        {
            var t = n / (double)Pieces;
            var u = 1 - t;
            points.Add(new(
                (u * u * u * a.X) + (3 * u * u * t * b.X) + (3 * u * t * t * c.X) + (t * t * t * d.X),
                (u * u * u * a.Y) + (3 * u * u * t * b.Y) + (3 * u * t * t * c.Y) + (t * t * t * d.Y)));
        }
    }

    // SVG 1.1, F.6.5: from two ends to a centre and two angles. No arc of the library is turned.
    private static void Arc(List<DiagramPoint> points, DiagramPoint a, DiagramPoint b, double rx, double ry, bool large, bool sweep)
    {
        if (rx <= 0 || ry <= 0 || a == b)
        {
            points.Add(b);
            return;
        }

        var (x, y) = ((a.X - b.X) / 2 / rx, (a.Y - b.Y) / 2 / ry);
        var length = (x * x) + (y * y);
        if (length > 1)
        {
            var scale = Math.Sqrt(length);
            (rx, ry, x, y, length) = (rx * scale, ry * scale, x / scale, y / scale, 1);
        }

        var factor = Math.Sqrt((1 - length) / length) * (large == sweep ? -1 : 1);
        var (cx, cy) = (factor * y, -factor * x);
        var from = Math.Atan2(y - cy, x - cx);
        var turn = Math.Atan2(-y - cy, -x - cx) - from;
        turn += sweep && turn < 0 ? 2 * Math.PI : !sweep && turn > 0 ? -2 * Math.PI : 0;
        var centre = new DiagramPoint((cx * rx) + ((a.X + b.X) / 2), (cy * ry) + ((a.Y + b.Y) / 2));
        var pieces = Math.Max(2, (int)Math.Ceiling(Math.Abs(turn) / Math.PI * 2 * Pieces));
        for (var n = 1; n <= pieces; n++)
        {
            var angle = from + (turn * n / pieces);
            points.Add(new(centre.X + (rx * Math.Cos(angle)), centre.Y + (ry * Math.Sin(angle))));
        }
    }

    private static bool Skip(string data, ref int i)
    {
        while (i < data.Length && data[i] is ' ' or ',' or '\n' or '\r' or '\t')
        {
            i++;
        }

        return i < data.Length;
    }

    private static double Number(string data, ref int i)
    {
        Skip(data, ref i);
        var start = i;
        while (i < data.Length && (char.IsAsciiDigit(data[i]) || data[i] is '.' or 'e' or 'E' || (data[i] is '-' or '+' && (i == start || data[i - 1] is 'e' or 'E'))))
        {
            i++;
        }

        return double.TryParse(data.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : throw new DiagramNotDrawnException(DiagramSvg.Unknown);
    }
}
