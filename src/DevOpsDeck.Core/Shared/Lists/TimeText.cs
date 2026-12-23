namespace DevOpsDeck.App.Shared.Lists;

/// <summary>
/// The times a list shows, the same on every slice: a row's short age and the page's "Updated 09:41" status. Local
/// time comes from the <see cref="TimeProvider"/>'s time zone, so tests and fixture mode decide it.
/// </summary>
public static class TimeText
{
    /// <summary>A short age: <c>now</c>, <c>45m</c>, <c>5h</c>, <c>3d</c>, <c>6w</c>.</summary>
    public static string Age(TimeSpan age) => age switch
    {
        { TotalMinutes: < 1 } => "now",
        { TotalHours: < 1 } => $"{(int)age.TotalMinutes}m",
        { TotalDays: < 1 } => $"{(int)age.TotalHours}h",
        { TotalDays: < 14 } => $"{(int)age.TotalDays}d",
        _ => $"{(int)(age.TotalDays / 7)}w",
    };

    /// <summary>The age of <paramref name="since"/> at <paramref name="now"/>, or nothing without a time.</summary>
    public static string Age(DateTimeOffset? since, DateTimeOffset now) =>
        since is { } time ? Age(now - time) : string.Empty;

    /// <summary>The age in a sentence: <c>2h ago</c>, <c>just now</c>.</summary>
    public static string Ago(DateTimeOffset at, DateTimeOffset now) => Age(now - at) is var age && age == "now" ? "just now" : $"{age} ago";

    /// <summary>
    /// A list's status: <c>Updated 09:41</c> (in <paramref name="time"/>'s local time zone) once it has data,
    /// <c>Loading…</c> while the first read runs, else nothing.
    /// </summary>
    public static string Status(DateTimeOffset? updated, bool isRefreshing, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return updated is { } at
            ? $"Updated {TimeZoneInfo.ConvertTime(at, time.LocalTimeZone):HH:mm}"
            : isRefreshing ? "Loading…" : string.Empty;
    }
}
