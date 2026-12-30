using DevOpsDeck.App.Features.Releases;

namespace DevOpsDeck.Phone.Team;

/// <summary>Where a part of a row's line of text goes: from the left, on which line, and how wide it may be.</summary>
public sealed record CalendarPlace(double X, int Line, double Width);

/// <summary>A row's line of text over its bar. A part that is not written has no place.</summary>
public sealed record CalendarLine(
    CalendarPlace Name, CalendarPlace? Version, CalendarPlace? Parts, CalendarPlace? Since, CalendarPlace? Note, int Lines);

/// <summary>A date under the calendar: which of the Mondays, and where it starts.</summary>
public sealed record CalendarDate(int Week, double X);

/// <summary>
/// How the desktop's calendar (<see cref="ReleaseCalendar"/>) goes on a narrow screen, in numbers: what of a row's line of
/// text is written where, and which dates are written under the bars.
/// </summary>
public static class CalendarFit
{
    /// <summary>
    /// The line of a row: its name, the version or branch, the parts note and since when at the left, and what waits or
    /// failed at the right. Where they do not fit, "since" is left out first, then the parts note goes to a line below, then
    /// what waits. The name and the version are only cut short, when they alone are too wide; what waits is never left out.
    /// A width of 0 says that there is nothing to write.
    /// </summary>
    public static CalendarLine Line(double width, double gap, double name, double version, double parts, double since, double note)
    {
        bool Fits(params double[] widths) => Sum(gap, widths) <= width;

        var partsBelow = false;
        var noteBelow = false;
        if (!Fits(name, version, parts, note))
        {
            partsBelow = parts > 0 && Fits(name, version, note);
            if (!partsBelow)
            {
                noteBelow = note > 0;
                partsBelow = parts > 0 && !Fits(name, version, parts);
            }
        }

        // The two names, cut short only when they are too wide beside each other: the longer one gives way first.
        if (!Fits(name, version))
        {
            var room = version > 0 ? width - gap : width;
            name = Math.Min(name, Math.Max(room / 2, room - version));
            version = version > 0 ? Math.Min(version, room - name) : 0;
        }

        var x = name;
        CalendarPlace? After(double wanted)
        {
            if (wanted <= 0)
            {
                return null;
            }

            var place = new CalendarPlace(x + gap, 0, wanted);
            x += gap + wanted;
            return place;
        }

        var versionPlace = After(version);
        var partsPlace = partsBelow ? null : After(parts);
        var sinceRoom = noteBelow || note <= 0 ? width - x : width - x - gap - note;
        var sincePlace = since > 0 && since + gap <= sinceRoom ? After(since) : null;

        var lines = 1;
        var used = 0.0;
        if (partsBelow)
        {
            partsPlace = new CalendarPlace(0, 1, Math.Min(parts, width));
            used = partsPlace.Width;
            lines = 2;
        }

        CalendarPlace? notePlace = null;
        if (note > 0)
        {
            var w = Math.Min(note, width);
            var line = 0;
            if (noteBelow)
            {
                line = used > 0 && used + gap + w <= width ? 1 : lines;
                lines = Math.Max(lines, line + 1);
            }

            notePlace = new CalendarPlace(width - w, line, w);
        }

        return new CalendarLine(new CalendarPlace(0, 0, name), versionPlace, partsPlace, sincePlace, notePlace, lines);
    }

    private static double Sum(double gap, double[] widths) => widths.Where(w => w > 0).Sum() + (gap * Math.Max(0, widths.Count(w => w > 0) - 1));

    /// <summary>
    /// The dates under the bars: every Monday, or every second or third one, by an even step, so that none touches the next.
    /// The last one is moved in so that it ends inside the width.
    /// </summary>
    /// <param name="at">Where each Monday is, from the left.</param>
    /// <param name="widths">How wide each one's date is.</param>
    /// <param name="width">The calendar's width.</param>
    /// <param name="gap">The least room between two dates.</param>
    public static IReadOnlyList<CalendarDate> Dates(IReadOnlyList<double> at, IReadOnlyList<double> widths, double width, double gap)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(widths);
        if (at.Count == 0)
        {
            return [];
        }

        var week = at.Count > 1 ? at[1] - at[0] : width;
        var step = week > 0 ? Math.Max(1, (int)Math.Ceiling((widths.Max() + gap) / week)) : at.Count;
        var dates = new List<CalendarDate>();
        var end = double.NegativeInfinity;
        for (var i = 0; i < at.Count; i += step)
        {
            var x = Math.Max(0, Math.Min(at[i], width - widths[i]));
            if (x >= end + gap && at[i] - x <= widths[i])
            {
                dates.Add(new CalendarDate(i, x));
                end = x + widths[i];
            }
        }

        return dates;
    }
}
