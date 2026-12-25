using System.Globalization;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What the "Abandoned" group and its chip say of the list they show.</summary>
internal static class AbandonedText
{
    /// <summary>
    /// The group's line under its rows: loading, empty, cut at <see cref="LoadPullRequests.MaxAbandoned"/>, or null. Says
    /// the window, so "nothing" is not read as "never".
    /// </summary>
    /// <param name="lists">The list.</param>
    /// <param name="listed">How many of its rows match the filter.</param>
    /// <param name="isFiltered">Whether a filter narrows the rows.</param>
    public static string? Note(AbandonedPullRequestLists lists, int listed, bool isFiltered)
    {
        if (lists.Source.LastUpdated is null)
        {
            return lists.Error is null ? "Loading the pull requests abandoned in the last 30 days…" : null;
        }

        if (lists.Rows.Count == 0)
        {
            return lists.WholeProject
                ? "No pull request was abandoned in the project in the last 30 days."
                : "None of yours or those you review was abandoned in the last 30 days.";
        }

        if (listed == 0 && isFiltered)
        {
            return "No abandoned pull request matches the filters.";
        }

        return lists.MayHaveMore
            ? $"Showing the newest {lists.Rows.Count.ToString(CultureInfo.InvariantCulture)} abandoned in the last 30 days; older ones may be left out."
            : null;
    }

    /// <summary>
    /// What the chip adds: the group is last and may be below the fold, so the chip says that it is there and how many it
    /// shows ("2 at the end"), or why it shows none yet.
    /// </summary>
    /// <param name="lists">The lists, one for each project shown.</param>
    /// <param name="listed">How many rows match the filter, in all of them.</param>
    public static string Cue(IReadOnlyList<AbandonedPullRequestLists> lists, int listed)
    {
        var missing = lists.Where(l => !l.IsApplied).ToList();
        return listed > 0 ? $"{listed.ToString(CultureInfo.InvariantCulture)} at the end"
            : missing.Count == 0 ? "none"
            : missing.Any(l => l.Error is null) ? "loading…"
            : "could not load";
    }
}
