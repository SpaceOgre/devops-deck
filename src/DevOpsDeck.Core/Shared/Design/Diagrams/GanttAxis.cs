using System.Globalization;
using System.Text;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// A day as a Gantt chart's "axisFormat" writes it, as Mermaid does: with English names, weeks from Monday (%W), from
/// Sunday (%U) or by ISO 8601 (%V). Only the forms of <see cref="Specifiers"/>; a format with another is not followed.
/// </summary>
internal static class GanttAxis
{
    /// <summary>The letters that may follow a "%".</summary>
    public const string Specifiers = "YymdebBaAjWUV";

    /// <summary><paramref name="day"/> written as <paramref name="format"/> asks.</summary>
    public static string Written(DateTime day, string format)
    {
        var words = new StringBuilder();
        for (var i = 0; i < format.Length; i++)
        {
            if (format[i] == '%' && i + 1 < format.Length && Specifiers.Contains(format[i + 1]))
            {
                words.Append(Part(day, format[++i]));
            }
            else
            {
                words.Append(format[i]);
            }
        }

        return words.ToString();
    }

    private static string Part(DateTime day, char specifier) => specifier switch
    {
        'Y' => Invariant(day, "yyyy"),
        'y' => Invariant(day, "yy"),
        'm' => Invariant(day, "MM"),
        'd' => Invariant(day, "dd"),
        'e' => day.Day.ToString(CultureInfo.InvariantCulture).PadLeft(2),
        'b' => Invariant(day, "MMM"),
        'B' => Invariant(day, "MMMM"),
        'a' => Invariant(day, "ddd"),
        'A' => Invariant(day, "dddd"),
        'j' => day.DayOfYear.ToString("000", CultureInfo.InvariantCulture),

        // The first Monday (Sunday) of a year starts its week 1; the days before it are in week 0.
        'W' => Two((day.DayOfYear + 6 - (((int)day.DayOfWeek + 6) % 7)) / 7),
        'U' => Two((day.DayOfYear + 6 - (int)day.DayOfWeek) / 7),
        _ => Two(ISOWeek.GetWeekOfYear(day)),
    };

    private static string Invariant(DateTime day, string form) => day.ToString(form, CultureInfo.InvariantCulture);

    private static string Two(int number) => number.ToString("00", CultureInfo.InvariantCulture);
}
