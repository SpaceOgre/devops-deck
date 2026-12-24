using System.Globalization;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// The tasks of a Gantt chart read so far. The drawing library guesses a start for a date it cannot read and for a task after
/// one that is not there, so such a statement is not let through.
/// </summary>
internal sealed class GanttTasks
{
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private string _format = "yyyy-MM-dd";
    private bool _hasTask;

    /// <summary>Whether the statement's dates and names can be read.</summary>
    public bool Takes(Match statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (statement.Groups["format"] is { Success: true } format)
        {
            _format = format.Value.Trim().Replace('Y', 'y').Replace('D', 'd');
            return !_hasTask;
        }

        if (!statement.Groups["end"].Success)
        {
            return true;
        }

        var dates = statement.Groups["date"].Captures.Select(c => Read(c.Value)).ToList();
        var takes = (_hasTask || (statement.Groups["start"].Success && dates.Count > 0))
            && dates.TrueForAll(d => d is { Year: >= 1900 and <= 2200 })
            && (dates.Count < 2 || dates[0] <= dates[1])
            && statement.Groups["after"].Captures.All(c => _names.Contains(c.Value));
        _hasTask = true;
        _names.Add(statement.Groups["task"].Value);
        return takes;
    }

    private DateOnly? Read(string date) =>
        DateOnly.TryParseExact(date, _format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var read) ? read : null;
}
