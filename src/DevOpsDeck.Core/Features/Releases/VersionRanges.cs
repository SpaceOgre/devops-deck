using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// Which commits make up a version: plain functions over the version tags.
/// <list type="bullet">
/// <item><c>x.y.0</c>: from the previous <c>x.y.0</c> (the highest line start below it) to it;</item>
/// <item>a patch: from the previous tag of its line (the highest below it, <c>x.y.0</c> at least) to it;</item>
/// <item>not yet tagged: the main branch since the newest <c>x.y.0</c>, or a line's release branch since its newest tag.</item>
/// </list>
/// The first version (no earlier one) has no range: its contents are not read. An <c>x.y.0</c> also leaves out what an
/// older line's patch released during its window (from the previous <c>x.y.0</c>'s date to its own, or to now for the
/// main branch): <see cref="EarlierWindow"/> gives those patches, whose own ranges are read too.
/// </summary>
public static class VersionRanges
{
    /// <summary>The range of <paramref name="version"/>'s tag among <paramref name="tags"/>, or null for the first version or an unknown tag.</summary>
    public static VersionRange? Of(VersionNumber version, IReadOnlyCollection<VersionTag> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var tag = tags.FirstOrDefault(t => t.Version == version);
        if (tag is null)
        {
            return null;
        }

        var previous = version.IsLineStart
            ? tags.Where(t => t.Version.IsLineStart && t.Version < version).MaxBy(t => t.Version)
            : tags.Where(t => t.Version.Line == version.Line && t.Version < version).MaxBy(t => t.Version);
        return previous is null ? null : new VersionRange(RangeEnd.OfTag(previous), RangeEnd.OfTag(tag), version);
    }

    /// <summary>What the main branch has since the newest <c>x.y.0</c> (the next line's contents so far), or null without one.</summary>
    public static VersionRange? NextOnMain(IReadOnlyCollection<VersionTag> tags, VersioningSettings versioning)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(versioning);
        var newest = tags.Where(t => t.Version.IsLineStart).MaxBy(t => t.Version);
        return newest is null
            ? null
            : new VersionRange(RangeEnd.OfTag(newest), RangeEnd.OfBranch(versioning.MainBranchName), null, IsMain: true);
    }

    /// <summary>
    /// What <paramref name="line"/>'s release branch has since the line's newest tag (its next patch so far), or null when
    /// the profile names no release branch or the line has no tag.
    /// </summary>
    public static VersionRange? NextOnReleaseBranch(VersionLine line, IReadOnlyCollection<VersionTag> tags, VersioningSettings versioning)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(versioning);
        if (string.IsNullOrWhiteSpace(versioning.ReleaseBranch))
        {
            return null;
        }

        var newest = tags.Where(t => t.Version.Line == line).MaxBy(t => t.Version);
        return newest is null
            ? null
            : new VersionRange(RangeEnd.OfTag(newest), RangeEnd.OfBranch(VersionNames.ReleaseBranch(versioning.ReleaseBranch, line)), null);
    }

    /// <summary>
    /// The window an <c>x.y.0</c> (or the main branch's next range) collects older lines' patches in, and the patches in
    /// it, oldest first: from its start tag's time (excluded) to its end tag's (included), or to <paramref name="now"/> for
    /// the main branch. Consecutive <c>x.y.0</c>s' windows meet, so a dated patch falls in exactly one. The one rule both
    /// the contents (ports) and the Releases page's "Hotfixes on older lines" use. Not a window (<see cref="PatchWindow.None"/>)
    /// for a patch's range or a release branch's; not known (<see cref="PatchWindow.Unknown"/>) when a start or end tag has no
    /// date read. Older lines' patches with no date read, of a line that has a dated tag, could be in it: they are counted
    /// (<see cref="PatchWindow.Undated"/>), never placed.
    /// </summary>
    public static PatchWindow EarlierWindow(VersionRange range, IReadOnlyCollection<VersionTag> tags, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(tags);
        if (range.From.Tag is not { } start || !start.Version.IsLineStart)
        {
            return PatchWindow.None;
        }

        VersionLine below;
        if (range.To.Tag is { } end)
        {
            if (!end.Version.IsLineStart)
            {
                return PatchWindow.None;
            }

            below = end.Version.Line;
        }
        else if (range.IsMain)
        {
            below = new VersionLine(start.Version.Major, start.Version.Minor + 1);
        }
        else
        {
            return PatchWindow.None;
        }

        var undatedEnd = start.Date is null ? start : range.To.Tag is { Date: null } e ? e : null;
        if (undatedEnd is not null)
        {
            return new PatchWindow(null, null, [], 0, $"{undatedEnd.Name} has no date read");
        }

        var from = start.Date!.Value;
        var to = range.To.Tag?.Date ?? now;
        var older = tags.Where(t => !t.Version.IsLineStart && t.Version.Line < below).ToList();
        var datedLines = tags.Where(t => t.Date is not null).Select(t => t.Version.Line).ToHashSet();
        return new PatchWindow(
            from,
            to,
            [.. older.Where(t => t.Date is { } date && date > from && date <= to).OrderBy(t => t.Date)],
            older.Count(t => t.Date is null && datedLines.Contains(t.Version.Line)),
            null);
    }

}

/// <summary>An <c>x.y.0</c>'s window for older lines' patches (<see cref="VersionRanges.EarlierWindow"/>).</summary>
/// <param name="From">The start tag's time (excluded), or null when there is no window or it is not known.</param>
/// <param name="To">The end tag's time, or now for the main branch (included), or null.</param>
/// <param name="Patches">The older lines' patches tagged in it, oldest first.</param>
/// <param name="Undated">Older lines' patches with no date read that could be in it (not placed, not checked).</param>
/// <param name="Unknown">Why the window is not known (<c>v2.6.0 has no date read</c>), or null.</param>
public sealed record PatchWindow(DateTimeOffset? From, DateTimeOffset? To, IReadOnlyList<VersionTag> Patches, int Undated, string? Unknown)
{
    /// <summary>Not an <c>x.y.0</c>'s range: no window.</summary>
    public static PatchWindow None { get; } = new(null, null, [], 0, null);

    /// <summary>Whether it is a window whose dates are known.</summary>
    public bool IsKnown => From is not null;
}

/// <summary>One end of a range: a tag (by its commit), a branch, or a commit of its own.</summary>
/// <param name="Tag">The tag, or null for another end.</param>
/// <param name="Branch">The branch's short name (<c>main</c>), or null for another end.</param>
/// <param name="Commit">The commit's id, for an end that is neither.</param>
public sealed record RangeEnd(VersionTag? Tag, string? Branch, string? Commit = null)
{
    /// <summary>A tag's end: its commit, so a moved tag never changes what a kept range means.</summary>
    public static RangeEnd OfTag(VersionTag tag) => new(tag ?? throw new ArgumentNullException(nameof(tag)), null);

    /// <summary>A branch's end, by its short name.</summary>
    public static RangeEnd OfBranch(string branch) =>
        new(null, string.IsNullOrWhiteSpace(branch) ? throw new ArgumentException("A branch needs a name.", nameof(branch)) : branch);

    /// <summary>A commit's end: what a tag that does not exist yet would have.</summary>
    public static RangeEnd OfCommit(string commitId) =>
        new(null, null, string.IsNullOrWhiteSpace(commitId) ? throw new ArgumentException("A commit needs an id.", nameof(commitId)) : commitId);

    /// <summary>What the commits batch is sent: the tag's commit or the commit itself, else the branch.</summary>
    public GitVersionDescriptor Descriptor => (Tag?.CommitId ?? Commit) is { } commit
        ? GitVersionDescriptor.Commit(commit)
        : GitVersionDescriptor.Branch(Branch!);

    /// <summary>The tag's name, the branch's or the commit's id, for the page.</summary>
    public string Name => Tag?.Name ?? Branch ?? Commit!;

    /// <summary>For a key: what it stands for now, so a commit's end and a tag's on it are the same.</summary>
    internal string KeyPart => Tag?.CommitId ?? Commit ?? "branch:" + Branch;
}

/// <summary>The commits from one end to the other: what <see cref="From"/> lacks and <see cref="To"/> has.</summary>
/// <param name="From">The older end.</param>
/// <param name="To">The newer end.</param>
/// <param name="Version">The version it makes up, or null for a branch's next range.</param>
/// <param name="IsMain">Whether it is the main branch's next range (<see cref="VersionRanges.NextOnMain"/>): the coming
/// <c>x.y.0</c>, which collects older lines' patches up to now. A release branch's next range does not, even from an
/// <c>x.y.0</c>.</param>
public sealed record VersionRange(RangeEnd From, RangeEnd To, VersionNumber? Version, bool IsMain = false)
{
    /// <summary>Whether both ends are tags: such a range never changes, so its contents are kept for the run.</summary>
    public bool IsFixed => From.Tag is not null && To.Tag is not null;

    /// <summary>A key for the run's memory: both ends' commits or names.</summary>
    public string Key => $"{From.KeyPart}..{To.KeyPart}";
}
