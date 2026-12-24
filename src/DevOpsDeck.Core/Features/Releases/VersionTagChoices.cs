using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>A version the dialog suggests for a branch.</summary>
/// <param name="Version">The version.</param>
/// <param name="Name">Its tag's name, by the profile's pattern.</param>
/// <param name="IsNext">Whether it is the one that comes next there; else the next major one.</param>
public sealed record VersionChoice(VersionNumber Version, string Name, bool IsNext);

/// <summary>Which versions a branch can be tagged with, what one would hold, and what is odd about a name that was typed.</summary>
public static class VersionTagChoices
{
    /// <summary>
    /// The versions suggested for <paramref name="branch"/>, the first one chosen: on the main branch the next minor and the next
    /// major, on a release branch its line's next patch. None for another branch, and none on main without a version to go on
    /// from: the person types one.
    /// </summary>
    public static IReadOnlyList<VersionChoice> For(string? branch, IReadOnlyCollection<VersionTag> tags, VersioningSettings versioning)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(versioning);
        VersionChoice Choice(VersionNumber version, bool isNext) => new(version, VersionNames.TagName(versioning.Tag, version), isNext);
        if (IsMain(branch, versioning))
        {
            return VersionRules.NextMinor(tags) is { } minor
                ? [Choice(minor.Start, true), Choice(new VersionNumber(minor.Major + 1, 0, 0), false)]
                : [];
        }

        return LineOf(branch, versioning) is { } line ? [Choice(VersionRules.NextPatch(tags, line), true)] : [];
    }

    /// <summary>
    /// What <paramref name="commitId"/> of <paramref name="branch"/> has that the last version there has not: since the newest
    /// <c>x.y.0</c> on main, since the line's newest version on a release branch (without one, the newest <c>x.y.0</c> below
    /// it). Null when there is no such version, or for another branch.
    /// </summary>
    public static VersionRange? Since(string? branch, string commitId, IReadOnlyCollection<VersionTag> tags, VersioningSettings versioning)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(versioning);
        if (IsMain(branch, versioning))
        {
            return VersionRanges.NextOnMain(tags, versioning) is { } main ? main with { To = RangeEnd.OfCommit(commitId) } : null;
        }

        if (LineOf(branch, versioning) is not { } line)
        {
            return null;
        }

        var last = VersionRules.OfLine(tags, line) is [var newest, ..] ? newest
            : tags.Where(t => t.Version.IsLineStart && t.Version.Line < line).MaxBy(t => t.Version);
        return last is null ? null : new VersionRange(RangeEnd.OfTag(last), RangeEnd.OfCommit(commitId), null);
    }

    /// <summary>
    /// What to know of <paramref name="name"/> on <paramref name="branch"/> before it is created: that Releases will not show it,
    /// that the branch is another line's, that a higher version is there already. Nothing here forbids it.
    /// </summary>
    public static IReadOnlyList<string> Notes(string? branch, string name, IReadOnlyCollection<VersionTag> tags, VersioningSettings versioning)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(versioning);
        if (VersionNames.TryParseTag(versioning.Tag, name) is not { } version)
        {
            return [$"{name} does not have the form {versioning.Tag}: the Releases page will not show it."];
        }

        var notes = new List<string>();
        if (LineOf(branch, versioning) is { } line && line != version.Line)
        {
            notes.Add($"{branch} is the branch of {line}, and {name} is a version of {version.Line}.");
        }

        if (VersionRules.OfLine(tags, version.Line) is [var ofLine, ..] && ofLine.Version > version)
        {
            notes.Add($"{name} is lower than {ofLine.Name}, which is there already.");
        }
        else if ((version.IsLineStart || IsMain(branch, versioning)) && tags.Where(t => t.Version.IsLineStart).MaxBy(t => t.Version) is { } newest && newest.Version > version)
        {
            notes.Add($"{name} is lower than {newest.Name}, the newest version.");
        }

        return notes;
    }

    /// <summary>
    /// The release branch that is there already for <paramref name="name"/>'s line while main is chosen: its version is then
    /// usually tagged on that one. Null when there is none.
    /// </summary>
    public static string? CutBranch(string? branch, string name, IEnumerable<string> branches, VersioningSettings versioning)
    {
        ArgumentNullException.ThrowIfNull(branches);
        return IsMain(branch, versioning) && VersionNames.TryParseTag(versioning.Tag, name) is { } version
            ? branches.FirstOrDefault(b => LineOf(b, versioning) == version.Line)
            : null;
    }

    /// <summary>The branches a version is usually tagged on, first: main, then the release branches with the newest line first, then the rest by name.</summary>
    public static IReadOnlyList<string> Order(IEnumerable<string> branches, VersioningSettings versioning)
    {
        ArgumentNullException.ThrowIfNull(branches);
        ArgumentNullException.ThrowIfNull(versioning);
        return
        [
            .. branches
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(b => IsMain(b, versioning))
                .ThenByDescending(b => LineOf(b, versioning))
                .ThenBy(b => b, StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>Whether it is the profile's main branch.</summary>
    public static bool IsMain(string? branch, VersioningSettings versioning) =>
        string.Equals(branch, (versioning ?? throw new ArgumentNullException(nameof(versioning))).MainBranchName, StringComparison.Ordinal);

    /// <summary>The line a release branch is for, or null for any other branch.</summary>
    public static VersionLine? LineOf(string? branch, VersioningSettings versioning) =>
        (versioning ?? throw new ArgumentNullException(nameof(versioning))).ReleaseBranch is not { Length: > 0 } pattern ? null
            : VersionNames.TryParseReleaseBranch(pattern, branch);
}
