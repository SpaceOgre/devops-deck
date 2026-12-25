using System.Globalization;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// A Gantt chart, with the day each task starts and ends. The drawing library guesses a start for a date it cannot read and
/// for a task after one that is not there, so such a statement is not let through.
/// </summary>
internal sealed class SaidTasks : DiagramSaid
{
    private readonly Dictionary<string, DateTime> _ends = new(StringComparer.Ordinal);
    private string _format = "yyyy-MM-dd";
    private DateTime? _last;
    private int _count;
    private string? _axisFormat;

    public override string? AxisFormat => _axisFormat;

    public override bool Takes(Match statement)
    {
        TakeHeader(statement);
        if (statement.Groups["format"] is { Success: true } format)
        {
            _format = format.Value.Trim().Replace('Y', 'y').Replace('D', 'd');
            return _count == 0;
        }

        // The last one counts; one the app cannot follow is said below the drawing instead.
        if (statement.Groups["written"] is { Success: true } written)
        {
            _axisFormat = written.Value.Trim();
        }
        else if (statement.Value.StartsWith("axisFormat", StringComparison.Ordinal))
        {
            _axisFormat = null;
        }

        if (Words(statement, "section") is { } section)
        {
            // The drawing has it in capitals.
            Facts.Add("gantt-section", section.ToUpperInvariant());
            return true;
        }

        return !statement.Groups["end"].Success || Task(statement);
    }

    private bool Task(Match statement)
    {
        var dates = new Queue<DateTime?>(statement.Groups["date"].Captures.Select(c => Read(c.Value)));
        var after = statement.Groups["after"].Captures.Select(c => _ends.TryGetValue(c.Value, out var end) ? end : (DateTime?)null).ToList();
        if (dates.Contains(null) || after.Contains(null))
        {
            return false;
        }

        if ((after.Count > 0 ? after.Max() : statement.Groups["start"].Success ? dates.Dequeue() : _last) is not { } start)
        {
            return false;
        }

        var ends = statement.Groups["length"] is { Success: true } length
            ? Add(start, double.Parse(length.Value, CultureInfo.InvariantCulture), statement.Groups["unit"].Value)
            : dates.Dequeue()!.Value;
        var tags = statement.Groups["tag"].Captures.Select(c => c.Value).ToList();
        var (isCritical, isDone, isActive) = (tags.Contains("crit"), tags.Contains("done"), tags.Contains("active"));

        // The same twice, or one that is both over and under way, has no honest picture.
        if (tags.Distinct().Count() != tags.Count || (isDone && isActive))
        {
            return false;
        }

        var name = statement.Groups["task"] is { Success: true } task ? task.Value : null;
        if (name is not null)
        {
            _ends[name] = ends;
        }

        _last = ends;
        Facts.Add("gantt-task", $"{++_count}", name, Written(start), Written(ends),
            isCritical ? "critical" : isDone ? "done" : isActive ? "active" : "planned", tags.Contains("milestone") ? "true" : null,
            isDone ? "done" : null, isActive ? "active" : null, Words(statement, "t"));
        return start <= ends;
    }

    private DateTime? Read(string date) =>
        DateTime.TryParseExact(date, _format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var read) && read.Year is >= 1900 and <= 2200 ? read : null;

    private static DateTime Add(DateTime start, double length, string unit) => unit switch
    {
        "d" => start.AddDays(length),
        "w" => start.AddDays(length * 7),
        "M" => start.AddMonths((int)length),
        _ => start.AddYears((int)length),
    };

    // As the library writes it: the hour only where there is one.
    private static string Written(DateTime day) => day.ToString(day.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
}
