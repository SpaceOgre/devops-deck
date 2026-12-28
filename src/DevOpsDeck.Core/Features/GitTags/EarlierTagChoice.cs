using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>The earlier tags that a new one is compared with, by their names alone (docs/agents/tags.md, "When no name is typed").</summary>
/// <param name="Alike">The tags named like it, the highest first: what they started is what the dialog says, and whose targets it lists.</param>
/// <param name="Judged">Those, and the others that have to show too that a tag starts nothing before no name is asked for.</param>
public sealed record EarlierTagChoice(IReadOnlyList<string> Alike, IReadOnlyList<string> Judged)
{
    /// <summary>
    /// For a version of <paramref name="versionPattern"/>, the tags like it are the other versions, and the nearest one below
    /// it is judged too: a hotfix is compared with its own line. Any other name is compared with <see cref="TagsAlike"/>'s.
    /// When fewer than <see cref="TagReads.EarlierTags"/> are like it, the highest versions fill up to that many, then the
    /// other tags as they are listed. The new name itself is never one of them.
    /// </summary>
    /// <param name="name">The new tag's name.</param>
    /// <param name="tags">The repository's tags, as listed.</param>
    /// <param name="versionPattern">The profile's version tags (<c>v{major}.{minor}.{patch}</c>), or null.</param>
    public static EarlierTagChoice Of(string name, IEnumerable<string> tags, string? versionPattern)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(tags);
        VersionNumber? VersionOf(string tag) => versionPattern is null ? null : VersionNames.TryParseTag(versionPattern, tag);
        var others = tags.Where(t => !string.Equals(t, name, StringComparison.OrdinalIgnoreCase)).ToList();
        var versions = others.Where(t => VersionOf(t) is not null).OrderByDescending(VersionOf).ToList();
        var own = VersionOf(name);
        List<string> alike = [.. (own is null ? TagsAlike.Of(name, others) : versions).Take(TagReads.EarlierTags)];
        var judged = new List<string>(alike);
        if (own is { } version && versions.FirstOrDefault(t => VersionOf(t)!.Value.CompareTo(version) < 0) is { } below && !judged.Contains(below))
        {
            judged.Add(below);
        }

        if (alike.Count < TagReads.EarlierTags)
        {
            judged.AddRange(versions.Concat(others).Distinct(StringComparer.Ordinal).Except(judged, StringComparer.Ordinal)
                .Take(Math.Max(0, TagReads.EarlierTags - judged.Count)).ToList());
        }

        return new(alike, judged);
    }

    /// <summary>Whether both compare with the same tags, so that what was read of the one holds for the other.</summary>
    public bool Same(EarlierTagChoice? other) => other is not null && Alike.SequenceEqual(other.Alike) && Judged.SequenceEqual(other.Judged);
}
