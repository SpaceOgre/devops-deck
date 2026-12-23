using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Sprints;

using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>Invented tags and sprints for the release rules' tests.</summary>
internal static class Sample
{
    public const string Pattern = "v{major}.{minor}.{patch}";

    /// <summary>A tag named <paramref name="name"/> (<c>v2.8.0</c>), dated <paramref name="day"/> (<c>2026-12-14</c>) at 08:00 UTC, or undated.</summary>
    public static VersionTag Tag(string name, string? day = null, bool annotated = false)
    {
        var version = VersionNames.TryParseTag(Pattern, name) ?? throw new ArgumentException("Not a version tag.", nameof(name));
        var commit = Id("commit " + name);
        return new VersionTag(
            name,
            version,
            annotated ? Id("tag " + name) : commit,
            commit,
            annotated,
            day is null ? null : new DateTimeOffset(DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture), new TimeOnly(8, 0), TimeSpan.Zero));
    }

    /// <summary>A sprint from <paramref name="start"/> to <paramref name="finish"/> (<c>yyyy-MM-dd</c>, either may be null).</summary>
    public static Sprint Sprint(string name, string? start, string? finish) => new(
        Guid.NewGuid(),
        name,
        @"Sample Project\" + name,
        start is null ? null : new DateTimeOffset(Day(start), TimeOnly.MinValue, TimeSpan.Zero),
        finish is null ? null : new DateTimeOffset(Day(finish), TimeOnly.MinValue, TimeSpan.Zero));

    public static DateOnly Day(string value) => DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A 40 hex digit id derived from <paramref name="text"/>.</summary>
    public static string Id(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..40];
}
