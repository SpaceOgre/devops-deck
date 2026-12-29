using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>The desktop's rows under <see cref="PullRequestFilterRules"/>: a row has its pull request and the tags read for it.</summary>
internal static class PullRequestRowFilter
{
    /// <summary>Whether <paramref name="row"/> matches <paramref name="filter"/>; a row not loaded yet does not.</summary>
    public static bool Matches(PullRequestFilter filter, PullRequestRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Snapshot is { } pr && PullRequestFilterRules.Matches(filter, pr, row.Tags);
    }

    /// <summary>The filter's choices, from the rows loaded.</summary>
    public static PullRequestFilterChoices Choices(IEnumerable<PullRequestRowViewModel> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var loaded = rows.Where(r => r.Snapshot is not null).ToList();
        return PullRequestFilterRules.Choices([.. loaded.Select(r => r.Snapshot!)], loaded.SelectMany(r => r.Tags));
    }
}
