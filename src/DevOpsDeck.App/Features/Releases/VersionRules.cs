using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// Version tags in order: plain functions, part of the slice's public contract. Reading a version from a name is
/// <see cref="VersionNames"/> (shared with the Deployments slice).
/// </summary>
public static class VersionRules
{
    /// <summary>Newest first: the highest version first.</summary>
    public static IReadOnlyList<VersionTag> NewestFirst(IEnumerable<VersionTag> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return [.. tags.OrderByDescending(t => t.Version)];
    }

    /// <summary>The tags of <paramref name="line"/>, newest patch first.</summary>
    public static IReadOnlyList<VersionTag> OfLine(IEnumerable<VersionTag> tags, VersionLine line)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return [.. tags.Where(t => t.Version.Line == line).OrderByDescending(t => t.Version)];
    }

    /// <summary>
    /// The patch a fix on <paramref name="line"/>'s release branch goes out with: one above the line's highest tag
    /// (<c>2.7.2</c> after <c>v2.7.1</c>), or the line's <c>x.y.0</c> when it has no tag yet: a fix merged into a release
    /// branch before its first tag goes out with that first release.
    /// </summary>
    public static VersionNumber NextPatch(IEnumerable<VersionTag> tags, VersionLine line)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var ofLine = OfLine(tags, line);
        return ofLine.Count > 0
            ? ofLine[0].Version with { Patch = ofLine[0].Version.Patch + 1 }
            : new VersionNumber(line.Major, line.Minor, 0);
    }

    /// <summary>
    /// The minor version main goes out with next when no sprint says (<c>versioning.perSprint</c> off): one minor above
    /// the highest line that has an <c>x.y.0</c> tag, or null without any.
    /// </summary>
    public static VersionLine? NextMinor(IEnumerable<VersionTag> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return tags.Where(t => t.Version.IsLineStart).Select(t => (VersionLine?)t.Version.Line).Max() is { } line
            ? new VersionLine(line.Major, line.Minor + 1)
            : null;
    }
}
