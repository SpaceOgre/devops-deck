using System.Globalization;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// What the drawing library gets wrong that is put right in its drawing, as it is only a size or a date: the frame around a
/// line's words is too narrow for the app's typeface, the frames of a sequence are as wide as its actors and not as what is in
/// them, and a long Gantt chart's axis says "Jan, Jan, Mar".
/// </summary>
internal static class DiagramRepairs
{
    private const double Room = 8;

    /// <summary>Makes the frame around the words of a line as wide as they are.</summary>
    public static void Labels(XElement drawing)
    {
        const double Size = 12;
        foreach (var label in Of(drawing, "message").Concat(Of(drawing, "edge-label")))
        {
            foreach (var box in label.Elements().Where(e => e.Name.LocalName == "rect"))
            {
                if (box.ElementsAfterSelf().FirstOrDefault() is not { Name.LocalName: "text" } text)
                {
                    continue;
                }

                var lines = text.HasElements ? text.Elements() : [text];
                var more = lines.Max(l => DiagramPlaces.WidthOf(DiagramText.Shown(l.Value), Size)) + (2 * Room) - Number(box, "width");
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

    /// <summary>Makes each frame hold all that stands beside it, and a frame around a frame wider than that one.</summary>
    public static void Frames(XElement drawing)
    {
        var frames = Of(drawing, "block").Select(b => (Block: b, Box: b.Elements().First(e => e.Name.LocalName == "rect"))).OrderBy(f => Number(f.Box, "height")).ToList();
        if (frames.Count == 0)
        {
            return;
        }

        var held = Of(drawing, "note").Concat(Of(drawing, "message")).SelectMany(e => e.Elements().Where(r => r.Name.LocalName == "rect")).ToList();
        foreach (var (block, box) in frames)
        {
            var (left, width, top, bottom) = (Number(box, "x"), Number(box, "width"), Number(box, "y"), Number(box, "y") + Number(box, "height"));
            var inside = held.Where(h => h != box && Number(h, "y") >= top && Number(h, "y") + Number(h, "height") <= bottom + 2).ToList();
            held.Add(box);
            if (inside.Count == 0)
            {
                continue;
            }

            var (from, to) = (Math.Min(left, inside.Min(h => Number(h, "x")) - Room), Math.Max(left + width, inside.Max(h => Number(h, "x") + Number(h, "width")) + Room));
            Set(box, "x", from);
            Set(box, "width", to - from);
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

    /// <summary>Writes the day at each mark of an axis that has months only. <see cref="DiagramPlaces"/> sees that the bars are at their days.</summary>
    public static void Axis(XElement drawing)
    {
        var marks = Of(drawing, "gantt-axis").Elements().Where(e => e.Name.LocalName == "text").ToList();
        var tasks = Of(drawing, "gantt-task").Select(t => (From: Day(t, "start"), To: Day(t, "end"), Bar: t.Elements().FirstOrDefault(e => e.Name.LocalName == "rect"))).ToList();
        var longest = tasks.Where(t => t.Bar is not null).OrderByDescending(t => t.To - t.From).FirstOrDefault();
        if (longest.Bar is null || longest.To <= longest.From || !marks.TrueForAll(m => DateTime.TryParseExact(m.Value, "MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
        {
            return;
        }

        // A day is wider than a month: where there is no room, every second mark has one.
        var day = Number(longest.Bar, "width") / (longest.To - longest.From).TotalDays;
        var isTight = marks.Count > 1 && Number(marks[1], "x") - Number(marks[0], "x") < 90;
        foreach (var (i, mark) in marks.Index())
        {
            mark.Value = isTight && i % 2 > 0 ? string.Empty
                : longest.From.AddDays((Number(mark, "x") - Number(longest.Bar, "x")) / day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    private static IEnumerable<XElement> Of(XElement drawing, string name) => drawing.Descendants().Where(e => e.Attribute("class")?.Value.Split(' ').Contains(name) == true);

    private static DateTime Day(XElement task, string name) => DateTime.Parse(task.Attribute("data-" + name)!.Value, CultureInfo.InvariantCulture);

    private static double Number(XElement element, string name) => element.Attribute(name)?.Value is { } value ? DiagramPaint.Number(value) : 0;

    private static void Set(XElement element, string name, double value) => element.SetAttributeValue(name, value.ToString("R", CultureInfo.InvariantCulture));

    // Each point of the path, to the side.
    private static string Moved(string path, double by) => string.Join(' ', path.Split(' ').Select(p => p.IndexOf(',', StringComparison.Ordinal) is > 0 and var comma
        ? (char.IsAsciiLetter(p[0]) ? p[..1] : string.Empty) + (DiagramPaint.Number(p[..comma].TrimStart('M', 'L', 'Q')) + by).ToString("R", CultureInfo.InvariantCulture) + p[comma..]
        : p));
}
