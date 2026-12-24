using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DevOpsDeck.App.Features.Deployments;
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

    /// <summary>
    /// A deployment to <paramref name="app"/>'s target on an environment: finished (or started) on that day of December (0 and
    /// below: of November) at 09:00, its run queued an hour before.
    /// </summary>
    public static VersionDeployment Ran(string environment, string tag, int run, DeployStageState state, int day, DeployStop? stop = null, string app = "api", string? parts = null)
    {
        var at = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero).AddDays(day - 1);
        var version = Tag(tag).Version;
        return new VersionDeployment(new DeployTarget(app, environment, [50], app), version, ReleaseAttempts.StateOf(state)!.Value, new Deployment(
            run, $"{run}", 50, "orders-api deploy", state, at, at.AddHours(-1), tag, version, null, 1, null, "Alex Example", null, null, environment, null, stop, parts is null ? null : [parts]));
    }

    /// <summary>
    /// The targets these deployments went to, by app, each with its real state but for what its runs did: an environment
    /// where runs were <paramref name="missed"/>, and a target (its key) with a run that could not be read.
    /// </summary>
    public static IReadOnlyList<TargetDeployments> Targets(IReadOnlyList<VersionDeployment> given, string? missed = null, string? unread = null) =>
    [
        .. given.Select(d => d.Target).DistinctBy(t => t.Key).OrderBy(t => t.App, StringComparer.Ordinal).Select(target =>
        {
            Deployment[] all = [.. given.Where(d => d.IsTo(target.Key)).Select(d => d.Deployment).OrderByDescending(d => d.Time)];
            Deployment[] successes = [.. all.Where(d => d.State == DeployStageState.Succeeded)];
            return new TargetDeployments(
                target, null, all, target.Environment == missed ? null : successes.FirstOrDefault(), [], null, successes, [], [], RollbackPolicy.Allowed, 10,
                target.Key == unread ? [new UnknownRun(99, "no")] : []);
        }),
    ];

    /// <summary>A 40 hex digit id derived from <paramref name="text"/>.</summary>
    public static string Id(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..40];
}
