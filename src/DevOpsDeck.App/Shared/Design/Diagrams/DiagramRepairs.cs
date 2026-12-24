using System.Globalization;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// What the drawing library gets wrong that is put right in its drawing, as it is only a size, a date or room for a word: the
/// frame around a line's words is too narrow for the app's typeface, a note is as high as one line, the frames of a sequence are
/// as wide as its actors and not as what is in them, a Gantt chart's long names run under its bars, a long title runs under what
/// the colours mean, and a long chart's axis says "Jan, Jan, Mar". What is still wrong after it shows as text
/// (<see cref="DiagramLegible"/>, <see cref="DiagramPlaces"/>).
/// </summary>
internal static class DiagramRepairs
{
    private const double Room = 8;
    private const double Small = 12;
    private const double Normal = 14;
    private const double TitleSize = 18;

    /// <summary>Puts all of it right.</summary>
    public static void All(XElement drawing)
    {
        Labels(drawing);
        Notes(drawing);
        Frames(drawing);
        Legend(drawing);
        People(drawing);
        Slices(drawing);
        Names(drawing);
        Axis(drawing);
    }

    // The frame around the words of a line, and around a commit's tag, is as wide as they are.
    private static void Labels(XElement drawing)
    {
        foreach (var label in Of(drawing, "message").Concat(Of(drawing, "edge-label")).Concat(Of(drawing, "commit")))
        {
            foreach (var box in label.Elements().Where(e => e.Name.LocalName == "rect"))
            {
                if (box.ElementsAfterSelf().FirstOrDefault() is not { Name.LocalName: "text" } text)
                {
                    continue;
                }

                var lines = text.HasElements ? text.Elements() : [text];
                var more = lines.Max(l => DiagramPlaces.WidthOf(DiagramText.Shown(l.Value), Small, text.Attribute("font-weight")?.Value == "600")) + (2 * Room) - Number(box, "width");
                if (more <= 0)
                {
                    continue;
                }

                // Beside a line back to where it starts it grows away from it.
                var isBeside = label.Attribute("data-from")?.Value is { } from && from == label.Attribute("data-to")?.Value;
                Set(box, "width", Number(box, "width") + more);
                if (!isBeside)
                {
                    Set(box, "x", Number(box, "x") - (more / 2));
                    continue;
                }

                foreach (var part in lines.Append(text).Distinct())
                {
                    Set(part, "x", Number(part, "x") + (more / 2));
                }
            }
        }
    }

    // A note holds all its lines, which stand around its middle.
    private static void Notes(XElement drawing)
    {
        const double Line = 15.6;
        foreach (var note in Of(drawing, "note").Where(n => n.Elements().Any(e => e.Name.LocalName == "rect")))
        {
            var lines = note.Elements().Where(e => e.Name.LocalName == "text").Sum(t => Math.Max(1, t.Elements().Count(s => s.Attribute("dy") is not null)));
            foreach (var box in note.Elements().Where(e => e.Name.LocalName == "rect"))
            {
                var more = (lines * Line) + 6 - Number(box, "height");
                if (more > 0)
                {
                    Set(box, "height", Number(box, "height") + more);
                    Set(box, "y", Number(box, "y") - (more / 2));
                }
            }
        }
    }

    // Each frame holds all that stands beside it and its own headings, and a frame around a frame is wider than that one.
    private static void Frames(XElement drawing)
    {
        var frames = Of(drawing, "block").Select(b => (Block: b, Box: b.Elements().First(e => e.Name.LocalName == "rect"))).OrderBy(f => Number(f.Box, "height")).ToList();
        if (frames.Count == 0)
        {
            return;
        }

        var notes = Of(drawing, "note").Select(n => n.Elements().First(r => r.Name.LocalName == "rect")).ToList();
        var bars = Of(drawing, "activation").Where(e => e.Name.LocalName == "rect").ToList();
        var held = Of(drawing, "note").Concat(Of(drawing, "message")).SelectMany(e => e.Elements().Where(r => r.Name.LocalName == "rect")).ToList();
        foreach (var (block, box) in frames)
        {
            var (left, width, top, bottom) = (Number(box, "x"), Number(box, "width"), Number(box, "y"), Number(box, "y") + Number(box, "height"));
            var inside = held.Where(h => h != box && Number(h, "y") >= top && Number(h, "y") + Number(h, "height") <= bottom + 2).ToList();
            held.Add(box);
            var from = Math.Min(inside.Select(h => Number(h, "x") - Room).Append(left).Min(), left - Hidden(block, top, bars));
            var to = Math.Max(inside.Select(h => Number(h, "x") + Number(h, "width") + Room).Append(left + width).Max(), Headings(block, from, from - left, bars));
            Set(box, "x", from);
            Set(box, "width", to - from);

            // A note after its end begins a little above it and ends below it, where there is nothing but room.
            var last = Of(drawing, "message").Select(Bottom).Where(y => y <= bottom).DefaultIfEmpty(bottom).Max();
            if (notes.Where(n => Number(n, "y") + Number(n, "height") > bottom + 2).Select(n => Number(n, "y") - 3).Where(y => y < bottom && y >= last + 4).DefaultIfEmpty(bottom).Min() is var end && end < bottom)
            {
                Set(box, "height", end - top);
            }
            foreach (var part in block.Elements().Where(e => e.Name.LocalName == "line"))
            {
                Set(part, "x1", from);
                Set(part, "x2", to);
            }

            // Its type stands in its corner.
            if (from < left && block.Elements().FirstOrDefault(e => e.Name.LocalName == "path") is { } corner)
            {
                var text = block.Elements().First(e => e.Name.LocalName == "text");
                corner.SetAttributeValue("d", Moved(corner.Attribute("d")!.Value, from - left));
                Set(text, "x", Number(text, "x") + from - left);
            }
        }
    }

    // How far the bar of who is at work lies on a block's type.
    private static double Hidden(XElement block, double top, List<XElement> bars)
    {
        var type = block.Elements().First(e => e.Name.LocalName == "text");
        var half = DiagramPlaces.WidthOf(DiagramText.Shown(type.Value), Small, isBold: true) / 2;
        return bars.Where(b => Number(b, "y") < top + 20 && Number(b, "y") + Number(b, "height") > top && Math.Abs(Number(b, "x") + (Number(b, "width") / 2) - Number(type, "x")) < half + (Number(b, "width") / 2))
            .Select(b => Number(type, "x") + half + 2 - Number(b, "x")).DefaultIfEmpty(0).Max();
    }

    // Puts a block's headings beside its type and between the bars of who is at work. Gives how far to the right they reach.
    private static double Headings(XElement block, double left, double moved, List<XElement> bars)
    {
        var tab = block.Elements().FirstOrDefault(e => e.Name.LocalName == "path")?.Attribute("d")?.Value.Split(' ').Select(p => p.IndexOf(',', StringComparison.Ordinal) is > 0 and var comma ? DiagramPaint.Number(p[..comma].TrimStart('M', 'L', 'Q')) : left).Max() + moved ?? left;
        var right = left;
        foreach (var (i, text) in block.Elements().Where(e => e.Name.LocalName == "text").Skip(1).Index())
        {
            // The heading of the first part stands beside the type, if it has one: the others are below a line.
            var width = DiagramPlaces.WidthOf(DiagramText.Shown(text.Value), Normal, isBold: true);
            var isFirst = i == 0 && !text.ElementsBeforeSelf().Any(e => e.Name.LocalName == "line");
            var from = Math.Max(Number(text, "x") - (width / 2), (isFirst ? tab : left) + Room);
            foreach (var bar in bars.Where(b => Number(b, "y") < Number(text, "y") + Room && Number(b, "y") + Number(b, "height") > Number(text, "y") - Room).OrderBy(b => Number(b, "x")))
            {
                if (Number(bar, "x") < from + width && Number(bar, "x") + Number(bar, "width") > from)
                {
                    from = Number(bar, "x") + Number(bar, "width") + 4;
                }
            }

            Set(text, "x", from + (width / 2));
            right = Math.Max(right, from + width + Room);
        }

        return right;
    }

    private static double Bottom(XElement message) => message.Elements().Max(e => e.Name.LocalName switch
    {
        "line" => Math.Max(Number(e, "y1"), Number(e, "y2")),
        "rect" => Number(e, "y") + Number(e, "height"),
        "polyline" => (e.Attribute("points")?.Value ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => DiagramPaint.Number(p[(p.IndexOf(',', StringComparison.Ordinal) + 1)..])).DefaultIfEmpty(0).Max(),
        "path" => DiagramPath.Read(e.Attribute("d")?.Value ?? string.Empty).Select(p => p.Y).DefaultIfEmpty(0).Max(),
        _ => 0,
    });

    // What the colours mean stands beside a long title.
    private static void Legend(XElement drawing)
    {
        var legend = Of(drawing, "legend").Elements().ToList();
        var ends = Of(drawing, "diagram-title").Elements().Where(e => e.Name.LocalName == "text").Select(t => Number(t, "x") + DiagramPlaces.WidthOf(DiagramText.Shown(t.Value), TitleSize, isBold: true)).ToList();
        if (legend.Count > 0 && ends.Count > 0 && ends.Max() + (2 * Room) - legend.Min(e => Number(e, "x")) is > 0 and var more)
        {
            legend.ForEach(e => Shift(e, more));
        }
    }

    // Two of the colours for the people of a journey are nearly the same: one of them becomes another.
    private static void People(XElement drawing)
    {
        foreach (var fill in Of(drawing, "legend").Elements().Concat(Of(drawing, "actor-dot")).Attributes("fill").Where(f => f.Value == "#86bcb6"))
        {
            fill.Value = "#edc948";
        }
    }

    // How much a slice is stands after its name.
    private static void Slices(XElement drawing)
    {
        if (!Of(drawing, "pie-slice").Any())
        {
            return;
        }

        var texts = drawing.Elements().SelectMany(e => e.Name.LocalName == "text" ? [e] : Has(e, "diagram-title") ? [] : e.Elements().Where(t => t.Name.LocalName == "text")).ToList();
        foreach (var (name, value) in texts.Zip(texts.Skip(1)).Where(t => t.First.Attribute("y")?.Value == t.Second.Attribute("y")?.Value && Number(t.First, "x") < Number(t.Second, "x")))
        {
            Set(value, "x", Math.Max(Number(value, "x"), Number(name, "x") + DiagramPlaces.WidthOf(DiagramText.Shown(name.Value), Normal) + Room));
        }
    }

    // A Gantt chart's names stand before its first day.
    private static void Names(XElement drawing)
    {
        var axis = Of(drawing, "gantt-axis").Elements().ToList();
        if (axis.Count == 0)
        {
            return;
        }

        var first = axis.Where(e => e.Name.LocalName == "line").Min(e => Number(e, "x1"));
        var tasks = Of(drawing, "gantt-task").Elements().ToList();
        var more = tasks.Where(t => t.Name.LocalName == "text" && Number(t, "x") < first).Select(t => Number(t, "x") + DiagramPlaces.WidthOf(DiagramText.Shown(t.Value), Normal) + Room - first).DefaultIfEmpty(0).Max();
        if (more <= 0)
        {
            return;
        }

        // A bar's ring starts a little before it.
        foreach (var part in axis.Concat(tasks.Where(t => t.Name.LocalName != "text" || Number(t, "x") >= first)))
        {
            Shift(part, more);
        }

        foreach (var line in Of(drawing, "gantt-section").Elements().Where(e => e.Name.LocalName == "line"))
        {
            Set(line, "x2", Number(line, "x2") + more);
        }

        foreach (var panel in Of(drawing, "plot-panel"))
        {
            Set(panel, "width", Number(panel, "width") + more);
        }
    }

    // Writes the day at each mark of an axis that has months only. DiagramPlaces sees that the bars are at their days.
    private static void Axis(XElement drawing)
    {
        var marks = Of(drawing, "gantt-axis").Elements().Where(e => e.Name.LocalName == "text").ToList();
        if (DayScale.Of([.. Of(drawing, "gantt-task").Select(Task)]) is not { } scale || !marks.TrueForAll(m => DateTime.TryParseExact(m.Value, "MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
        {
            return;
        }

        // A day is wider than a month: where there is no room, every second mark has one.
        var isTight = marks.Count > 1 && Number(marks[1], "x") - Number(marks[0], "x") < 90;
        foreach (var (i, mark) in marks.Index())
        {
            mark.Value = isTight && i % 2 > 0 ? string.Empty : scale.DayAt(Number(mark, "x")).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    private static PlacedTask Task(XElement task)
    {
        var (from, to) = (Day(task, "start"), Day(task, "end"));
        if (task.Elements().FirstOrDefault(e => e.Name.LocalName == "rect") is { } bar)
        {
            return new(from, to, Number(bar, "x"), Number(bar, "x") + Number(bar, "width"), false);
        }

        var points = task.Elements().First(e => e.Name.LocalName == "polygon").Attribute("points")!.Value.Split(' ').Select(p => DiagramPaint.Number(p[..p.IndexOf(',', StringComparison.Ordinal)])).ToList();
        return new(from, to, points.Min(), points.Max(), true);
    }

    private static IEnumerable<XElement> Of(XElement drawing, string name) => drawing.Descendants().Where(e => Has(e, name));

    private static bool Has(XElement element, string name) => element.Attribute("class")?.Value.Split(' ').Contains(name) == true;

    private static DateTime Day(XElement task, string name) => DateTime.Parse(task.Attribute("data-" + name)!.Value, CultureInfo.InvariantCulture);

    private static double Number(XElement element, string name) => element.Attribute(name)?.Value is { } value ? DiagramPaint.Number(value) : 0;

    private static void Set(XElement element, string name, double value) => element.SetAttributeValue(name, value.ToString("R", CultureInfo.InvariantCulture));

    // To the side, whatever it is drawn as.
    private static void Shift(XElement part, double by)
    {
        foreach (var name in (string[])["x", "x1", "x2", "cx"])
        {
            if (part.Attribute(name) is not null)
            {
                Set(part, name, Number(part, name) + by);
            }
        }

        foreach (var span in part.Elements())
        {
            Shift(span, by);
        }

        if (part.Attribute("points") is { } points)
        {
            points.Value = Moved(points.Value, by);
        }
    }

    // Each point of the path, to the side.
    private static string Moved(string path, double by) => string.Join(' ', path.Split(' ').Select(p => p.IndexOf(',', StringComparison.Ordinal) is > 0 and var comma
        ? (char.IsAsciiLetter(p[0]) ? p[..1] : string.Empty) + (DiagramPaint.Number(p[..comma].TrimStart('M', 'L', 'Q')) + by).ToString("R", CultureInfo.InvariantCulture) + p[comma..]
        : p));
}
