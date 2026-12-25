using System.Globalization;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// What the Pull requests page's filters mean (<see cref="PullRequestFilter"/>), applied in memory to the rows loaded:
/// a row shows when it matches every filter set. Names compare ignoring case; the text box's words must each appear in
/// the title or the id. Nothing here reads Azure DevOps: a filter never costs a request.
/// </summary>
public static class PullRequestFilterRules
{
    /// <summary>Whether <paramref name="row"/> matches <paramref name="filter"/>; a row not loaded yet does not.</summary>
    public static bool Matches(PullRequestFilter filter, PullRequestRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Snapshot is { } pr && Matches(filter, pr, row.Tags);
    }

    /// <summary>
    /// Whether <paramref name="pr"/> matches <paramref name="filter"/>. <paramref name="tags"/> are its tags when the list
    /// did not carry them (read for the selected row), else its own.
    /// </summary>
    public static bool Matches(PullRequestFilter filter, PullRequestSnapshot pr, IReadOnlyList<string>? tags = null)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pr);
        return Same(filter.Repository, pr.Repository)
            && Same(filter.Author, pr.Author)
            && (filter.Reviewer is null || pr.Reviewers.Any(r => Same(filter.Reviewer, r.Name)))
            && filter.Draft switch
            {
                DraftFilter.OnlyDrafts => pr.IsDraft,
                DraftFilter.NoDrafts => !pr.IsDraft,
                // Any, and a number from a saved view in the settings that names no filter: the arm for the rest stays.
                _ => true,
            }
            && (!filter.FlaggedByMe || pr.FlaggedByMe)
            && Same(filter.TargetBranch, pr.TargetBranch)
            && (filter.Tag is null || (pr.Tags ?? tags ?? []).Any(t => Same(filter.Tag, t)))
            && TextMatches(filter.Text, pr);
    }

    /// <summary>
    /// Whether every word of <paramref name="text"/> appears in the title (ignoring case) or the id (<c>4821</c>,
    /// <c>!4821</c> and <c>#4821</c> all find !4821); empty matches everything.
    /// </summary>
    public static bool TextMatches(string? text, PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var id = pr.Id.ToString(CultureInfo.InvariantCulture);
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bare = word.TrimStart('!', '#');
            var inId = bare.Length > 0 && id.Contains(bare, StringComparison.Ordinal);
            if (!inId && !pr.Title.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The filter's choices, from the rows loaded: each list distinct (ignoring case) and sorted.</summary>
    public static PullRequestFilterChoices Choices(IEnumerable<PullRequestRowViewModel> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var loaded = rows.Where(r => r.Snapshot is not null).ToList();
        return new PullRequestFilterChoices(
            Distinct(loaded.Select(r => r.Snapshot!.Repository)),
            Distinct(loaded.Select(r => r.Snapshot!.Author)),
            Distinct(loaded.SelectMany(r => r.Snapshot!.Reviewers.Select(v => v.Name))),
            Distinct(loaded.Select(r => r.Snapshot!.TargetBranch)),
            Distinct(loaded.SelectMany(r => r.Tags)));
    }

    /// <summary>The filter's chips, in the filter bar's order: <c>Repository: orders-api</c>.</summary>
    public static IReadOnlyList<(PullRequestFilterField Field, string Label)> Chips(PullRequestFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var chips = new List<(PullRequestFilterField, string)>();
        Add(PullRequestFilterField.Text, string.IsNullOrWhiteSpace(filter.Text) ? null : $"“{filter.Text.Trim()}”");
        Add(PullRequestFilterField.Repository, filter.Repository);
        Add(PullRequestFilterField.Author, filter.Author);
        Add(PullRequestFilterField.Reviewer, filter.Reviewer);
        Add(PullRequestFilterField.Draft, filter.Draft == DraftFilter.Any ? null : DraftText(filter.Draft));
        if (filter.FlaggedByMe)
        {
            chips.Add((PullRequestFilterField.FlaggedByMe, FlaggedByMeText));
        }

        Add(PullRequestFilterField.TargetBranch, filter.TargetBranch);
        Add(PullRequestFilterField.Tag, filter.Tag);
        if (filter.Abandoned)
        {
            chips.Add((PullRequestFilterField.Abandoned, AbandonedChipText));
        }

        return chips;

        void Add(PullRequestFilterField field, string? value)
        {
            if (value is not null)
            {
                chips.Add((field, $"{FieldName(field)}: {value}"));
            }
        }
    }

    /// <summary>The filter in one line, for the save dialog: <c>All active · Repository: orders-api · Draft: no drafts</c>.</summary>
    public static string Describe(PullRequestScope scope, PullRequestFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var parts = new List<string> { ScopeName(scope) };
        parts.AddRange(Chips(filter).Select(c => c.Label));
        if (filter.IsEmpty)
        {
            parts.Add("no filters");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>The "Flagged by me" filter's chip and box: only the pull requests I flagged.</summary>
    public const string FlaggedByMeText = "Flagged by me";

    /// <summary>The "Abandoned" tick's chip: the group it adds, with its window.</summary>
    public const string AbandonedChipText = "Abandoned (last 30 days)";

    /// <summary>A scope's name, as the switcher shows it.</summary>
    public static string ScopeName(PullRequestScope scope) => scope == PullRequestScope.AllActive ? "All active" : "Mine";

    /// <summary>A field's name as its chip and label show it.</summary>
    public static string FieldName(PullRequestFilterField field) => field switch
    {
        PullRequestFilterField.Repository => "Repository",
        PullRequestFilterField.Author => "Author",
        PullRequestFilterField.Reviewer => "Reviewer",
        PullRequestFilterField.Draft => "Draft",
        PullRequestFilterField.TargetBranch => "Target",
        PullRequestFilterField.Tag => "Tag",
        PullRequestFilterField.FlaggedByMe => FlaggedByMeText,
        PullRequestFilterField.Abandoned => "Abandoned",
        PullRequestFilterField.Text => "Text",
    };

    /// <summary>The draft filter in words: <c>only drafts</c>, <c>no drafts</c>, <c>any</c>.</summary>
    public static string DraftText(DraftFilter draft) => draft switch
    {
        DraftFilter.OnlyDrafts => "only drafts",
        DraftFilter.NoDrafts => "no drafts",
        // Any, and a number from a saved view in the settings that names no filter: the arm for the rest stays.
        _ => "any",
    };

    /// <summary>
    /// Reads a <c>filter:</c> action's <c>field=value</c> (<c>repository=orders-api</c>, <c>draft=only</c>,
    /// <c>text=retry</c>; the fields <c>repository</c>, <c>author</c>, <c>reviewer</c>, <c>draft</c> (<c>any</c>,
    /// <c>only</c>, <c>none</c>), <c>target</c>, <c>tag</c>, <c>text</c>, <c>flagged</c> and <c>abandoned</c> (both <c>yes</c>,
    /// <c>no</c>)) into
    /// <paramref name="filter"/>; false when it does not read. An empty value removes that filter.
    /// </summary>
    public static bool TryApply(string assignment, PullRequestFilter filter, out PullRequestFilter result)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(filter);
        result = filter;
        var equals = assignment.IndexOf('=', StringComparison.Ordinal);
        if (equals <= 0)
        {
            return false;
        }

        var value = assignment[(equals + 1)..].Trim();
        var set = value.Length == 0 ? null : value;
        switch (assignment[..equals].Trim().ToUpperInvariant())
        {
            case "REPOSITORY" or "REPO":
                result = filter with { Repository = set };
                return true;
            case "AUTHOR":
                result = filter with { Author = set };
                return true;
            case "REVIEWER":
                result = filter with { Reviewer = set };
                return true;
            case "TARGET" or "BRANCH":
                result = filter with { TargetBranch = set };
                return true;
            case "TAG":
                result = filter with { Tag = set };
                return true;
            case "TEXT":
                result = filter with { Text = set };
                return true;
            case "FLAGGED":
                if (YesNo(value) is not { } flagged)
                {
                    return false;
                }

                result = filter with { FlaggedByMe = flagged };
                return true;
            case "ABANDONED":
                if (YesNo(value) is not { } abandoned)
                {
                    return false;
                }

                result = filter with { Abandoned = abandoned };
                return true;
            case "DRAFT":
                DraftFilter? draft = value.ToUpperInvariant() switch
                {
                    "" or "ANY" => DraftFilter.Any,
                    "ONLY" or "YES" or "DRAFTS" => DraftFilter.OnlyDrafts,
                    "NONE" or "NO" => DraftFilter.NoDrafts,
                    _ => null,
                };
                if (draft is null)
                {
                    return false;
                }

                result = filter with { Draft = draft.Value };
                return true;
            default:
                return false;
        }
    }

    private static bool? YesNo(string value) => value.ToUpperInvariant() switch
    {
        "" or "NO" or "ANY" or "OFF" => false,
        "YES" or "ON" or "ME" => true,
        _ => null,
    };

    private static bool Same(string? wanted, string? actual) =>
        wanted is null || string.Equals(wanted, actual, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> Distinct(IEnumerable<string> values) =>
        [.. values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
}

/// <summary>One filter of the Pull requests page.</summary>
public enum PullRequestFilterField
{
    Text,
    Repository,
    Author,
    Reviewer,
    Draft,
    TargetBranch,
    Tag,
    FlaggedByMe,
    Abandoned,
}

/// <summary>What each filter can be set to: the values the rows loaded carry.</summary>
public sealed record PullRequestFilterChoices(
    IReadOnlyList<string> Repositories,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Reviewers,
    IReadOnlyList<string> TargetBranches,
    IReadOnlyList<string> Tags);
