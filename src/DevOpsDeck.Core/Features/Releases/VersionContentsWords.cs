using System.Globalization;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>What a version holds, in words.</summary>
/// <param name="Summary">How many work items and commits: <c>7 work items · 23 commits</c>.</param>
/// <param name="Unlinked">How many of its commits are linked to no work item, or null.</param>
/// <param name="Note">What is left out or not known, or null.</param>
/// <param name="ReleasedEarlier">The work items an earlier version had already, or null.</param>
/// <param name="EarlierPatches">What the earlier patches brought (<see cref="VersionContentsRules.EarlierText"/>), or null.</param>
public sealed record VersionContentsWords(string Summary, string? Unlinked, string? Note, string? ReleasedEarlier, string? EarlierPatches)
{
    public static VersionContentsWords Of(VersionContents contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        var items = contents.WorkItemCount;
        var commits = contents.MayHaveMoreCommits ? $"{Number(contents.CommitCount)}+ commits" : WordText.Count(contents.CommitCount, "commit");
        var more = contents.MayHaveMoreCommits
            ? $"The range holds more than {Number(LoadVersionContents.MaxCommits)} commits: these are the work items of the first {Number(LoadVersionContents.MaxCommits)}, and it may have more."
            : null;
        return new(
            // Without the repository's id no work item was read: 0 of them would say more than is known.
            items == 0 && contents.Note is not null ? commits : $"{WordText.Count(items, "work item")} · {commits}",
            contents.UnlinkedCommits == 0 || (items == 0 && contents.UnlinkedCommits == contents.CommitCount) ? null
                : $"{WordText.Count(contents.UnlinkedCommits, "commit")} {(contents.UnlinkedCommits == 1 ? "is" : "are")} linked to no work item.",
            contents.Note is null && more is null
                ? items == 0 && contents.CommitCount > 0 && contents.ReleasedEarlier.Count == 0 ? "None of its commits is linked to a work item." : null
                : string.Join(' ', new[] { contents.Note, more }.OfType<string>()),
            contents.ReleasedEarlier.Count == 0 ? null : string.Join("; ", contents.ReleasedEarlier.Select(e =>
                $"Released earlier in {e.Tag.Name}: {string.Join(", ", e.WorkItemIds.Select(Number))}")),
            VersionContentsRules.EarlierText(contents));
    }

    /// <summary>Why there is nothing to read for a version without a range.</summary>
    /// <param name="name">The version.</param>
    /// <param name="next">The version when it is not tagged yet, else null.</param>
    public static string Nothing(string name, NextVersion? next) => next is not null
        ? $"Nothing to read yet: {name} has no commits to count until {next.After ?? "the version before it"} is tagged."
        : $"{name} is the first version: there is no earlier one to compare it with.";

    /// <summary>The state of the work item that leads <paramref name="group"/>, and whether the version has it itself.</summary>
    public static string HeadText(ContentsGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return group.IsLinked ? group.Head.State : $"{group.Head.State} · not in this version itself";
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
