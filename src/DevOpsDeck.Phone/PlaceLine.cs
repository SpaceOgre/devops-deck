namespace DevOpsDeck.Phone;

/// <summary>
/// The one line under a place's title: what is shown (<c>19 days left, to 1 Jan</c>), when there is more to say than its
/// title does, and when it was read (<c>Updated 10:30</c>). It is one line at every width and text size, so that what is
/// under it begins at the same height in every place.
/// </summary>
/// <param name="About">What is shown, or null.</param>
/// <param name="Read">When it was read, or why there is no time.</param>
public sealed record PlaceLine(string? About, string Read)
{
    /// <summary>What <see cref="Read"/> is written as: after <see cref="About"/>, with a dot between them.</summary>
    public string ReadAfter => About is null ? Read : $" · {Read}";

    /// <summary>All of it, for a screen reader, also what has no room.</summary>
    public string Spoken => About is null ? Read : $"{About}, {Read}";

    /// <summary>
    /// How wide the two are in <paramref name="room"/>. When they do not both fit, the time goes, whole; what is shown is
    /// cut only when it does not fit alone. A time that stands alone is cut.
    /// </summary>
    /// <param name="room">What they have together.</param>
    /// <param name="about">The width of what is shown, 0 without any.</param>
    /// <param name="read">The width of the time, with what is between them.</param>
    public static (double About, double Read) Share(double room, double about, double read)
    {
        room = Math.Max(0, room);
        return about + read <= room ? (about, read)
            : about > 0 ? (Math.Min(about, room), 0)
            : (0, room);
    }

    /// <summary><c>Updated 10:30</c>, else whether it is being read.</summary>
    internal static string ReadText(DateTimeOffset? at, bool isReading, TimeProvider time) =>
        at is { } read ? $"Updated {Trouble.Clock(read, time)}" : isReading ? "Reading" : "Not read yet";
}
