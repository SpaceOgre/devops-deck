using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>What is new in what an approval deploys: between which versions, and in words.</summary>
public static class ApprovalContentsRules
{
    /// <summary>The versions to compare: where the target is known, both sides are tags of the profile's versions, and the coming one is newer.</summary>
    public static IReadOnlyList<(string Running, string Coming)> PairsOf(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return [.. approval.Targets
            .Where(t => t is { HasContents: true, Change: ApprovalChange.Newer, Now.IsVersion: true, Comes.IsVersion: true })
            .Select(t => (t.Now!.Label, t.Comes!.Label))
            .Distinct()];
    }

    /// <summary><c>8 work items and 10 commits are new</c>.</summary>
    public static string TitleOf(ApprovalContents contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        var commits = contents.MayHaveMoreCommits ? $"at least {WordText.Count(contents.Commits, "commit")}" : WordText.Count(contents.Commits, "commit");
        var items = contents.Items.Count(i => i.IsNew);
        return contents.Commits == 0 ? "No commit is new"
            : items > 0 ? $"{WordText.Count(items, "work item")} and {commits} are new"
            : $"{WordText.Capital(commits)} {(contents.Commits == 1 && !contents.MayHaveMoreCommits ? "is" : "are")} new"
                + (contents.Problem is null && contents.AlreadyThere.Count == 0 ? ", linked to no work item" : string.Empty);
    }
}
