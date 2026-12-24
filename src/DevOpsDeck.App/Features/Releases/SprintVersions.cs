using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// Which version line each sprint releases, when the profile says one minor version per sprint
/// (<c>versioning.perSprint</c>). Plain functions; the rules:
/// <list type="bullet">
/// <item>A sprint's version is the <c>x.y.0</c> tag dated from <c>freezeWindowDays[0]</c> to <c>freezeWindowDays[1]</c>
/// days around its freeze (both ends included). When several fit, the one nearest the freeze; each tag goes to one sprint
/// only (the nearest pairs are taken first; on a tie the earlier tag, then the earlier sprint).</item>
/// <item>A sprint without one takes a <b>derived</b> version, shown as expected: one minor above the nearest earlier sprint
/// (in freeze order) that has a tag, one more per sprint between; with none earlier, one minor below the nearest later one,
/// per sprint between. A derived minor below 0 gives no version.</item>
/// <item>Tags without a date are not placed (their date was not read); a tag that is not <c>x.y.0</c> never is.</item>
/// </list>
/// </summary>
public static class SprintVersions
{
    /// <summary>
    /// Every dated sprint (<see cref="ReleaseDates.Of"/>) with its line, in freeze order; empty when
    /// <paramref name="versioning"/> is null or not per sprint.
    /// </summary>
    public static IReadOnlyList<SprintVersion> Assign(
        IReadOnlyList<SprintDates> sprints,
        IEnumerable<VersionTag> tags,
        VersioningSettings? versioning)
    {
        ArgumentNullException.ThrowIfNull(sprints);
        ArgumentNullException.ThrowIfNull(tags);
        if (versioning is not { PerSprint: true })
        {
            return [];
        }

        var (before, after) = versioning.FreezeWindow;
        var ordered = sprints.OrderBy(s => s.Freeze).ThenBy(s => s.Start).ToList();
        var starts = tags.Where(t => t.Version.IsLineStart && t.Day is not null).ToList();

        var pairs = new List<(int Sprint, VersionTag Tag, int Distance)>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var freeze = ordered[i].Freeze;
            foreach (var tag in starts)
            {
                var offset = tag.Day!.Value.DayNumber - freeze.DayNumber;
                if (offset >= before && offset <= after)
                {
                    pairs.Add((i, tag, Math.Abs(offset)));
                }
            }
        }

        var anchored = new VersionTag?[ordered.Count];
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (sprint, tag, _) in pairs
            .OrderBy(p => p.Distance)
            .ThenBy(p => p.Tag.Date)
            .ThenBy(p => p.Sprint))
        {
            if (anchored[sprint] is null && taken.Add(tag.Name))
            {
                anchored[sprint] = tag;
            }
        }

        var result = new List<SprintVersion>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            if (anchored[i] is { } tag)
            {
                result.Add(new SprintVersion(ordered[i], tag.Version.Line, tag, IsExpected: false));
                continue;
            }

            result.Add(new SprintVersion(ordered[i], Derive(anchored, i), null, IsExpected: true));
        }

        return result;
    }

    /// <summary>
    /// The sprint whose version a change merged into main on <paramref name="mergedOn"/> goes out with, when no
    /// <c>x.y.0</c> tag carries it yet: the first sprint (in freeze order) whose freeze is after that day and whose line is
    /// still expected (not tagged); null when none is (no sprint ahead, no line could be
    /// worked out, or the profile has no release rhythm, so that no freeze is known).
    /// </summary>
    public static SprintVersion? NextFreezeAfter(IReadOnlyList<SprintVersion> versions, DateOnly mergedOn)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions
            .Where(v => v.IsExpected && v.Line is not null && v.Dates.KnownFreeze > mergedOn)
            .OrderBy(v => v.Dates.Freeze)
            .FirstOrDefault();
    }

    private static VersionLine? Derive(VersionTag?[] anchored, int index)
    {
        for (var earlier = index - 1; earlier >= 0; earlier--)
        {
            if (anchored[earlier] is { } tag)
            {
                return new VersionLine(tag.Version.Major, tag.Version.Minor + (index - earlier));
            }
        }

        for (var later = index + 1; later < anchored.Length; later++)
        {
            if (anchored[later] is { } tag)
            {
                var minor = tag.Version.Minor - (later - index);
                return minor >= 0 ? new VersionLine(tag.Version.Major, minor) : null;
            }
        }

        return null;
    }
}

/// <summary>A sprint and the version line it releases. Part of the slice's public contract.</summary>
/// <param name="Dates">The sprint with its freeze and expected Prod day.</param>
/// <param name="Line">Its line, or null when none could be worked out (no tag anywhere, or a derived minor below 0).</param>
/// <param name="Tag">The <c>x.y.0</c> tag that anchors it, or null for a derived line.</param>
/// <param name="IsExpected">Whether the line is derived (shown as "expected") rather than tagged.</param>
public sealed record SprintVersion(SprintDates Dates, VersionLine? Line, VersionTag? Tag, bool IsExpected);
