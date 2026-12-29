using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.Phone.PullRequests;

/// <summary>Which tab of the Pull requests place is shown.</summary>
public enum PullTab
{
    /// <summary>Those that wait for my review, and mine.</summary>
    Mine,

    /// <summary>Every active one of the project.</summary>
    AllActive,
}

/// <summary>A choice of the Status group. Only what the lists' one answer says, never what needs the policies.</summary>
public enum PullStatus
{
    Draft,
    Conflicts,
    WaitsForAuthor,
}

/// <summary>One choice of a group: what it is called, whether it is the one chosen, and the filter a tap gives.</summary>
public sealed record PullFilterOption(string Label, bool IsChosen, PullFilter Gives);

/// <summary>A group of the sheet: its name and its choices, "Any" first.</summary>
public sealed record PullFilterGroup(string Name, IReadOnlyList<PullFilterOption> Options)
{
    /// <summary>How many choices besides "Any" a group shows before "More...": one more is shown rather than hidden behind it.</summary>
    public const int First = 3;

    /// <summary>The choices to show: all of them when <paramref name="all"/>, else the first few and the chosen one.</summary>
    public IReadOnlyList<PullFilterOption> Shown(bool all) =>
        all || Options.Count <= First + 2 ? Options
            : [.. Options.Take(First + 1), .. Options.Skip(First + 1).Where(o => o.IsChosen)];

    /// <summary>Whether <see cref="Shown"/> leaves some out.</summary>
    public bool HasMore(bool all) => Shown(all).Count < Options.Count;
}

/// <summary>A chosen filter as it stands above the list, and the filter without it.</summary>
public sealed record PullFilterChip(string Label, PullFilter Without);

/// <summary>
/// What the Pull requests place shows of its lists. One choice in each group, applied to what was read: choosing asks
/// Azure DevOps for nothing. What a choice means is the desktop's (<see cref="PullRequestFilterRules"/>); conflicts and
/// "waits for author" are read from the same answer. Never written to disk: it names people and branches.
/// </summary>
public sealed record PullFilter(PullStatus? Status = null, string? Repository = null, string? Author = null, string? Reviewer = null, string? Into = null)
{
    public static PullFilter None { get; } = new();

    public bool IsEmpty => this == None;

    public bool Matches(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var desktop = new PullRequestFilter(
            Repository, Author, Reviewer, Status == PullStatus.Draft ? DraftFilter.OnlyDrafts : DraftFilter.Any, Into);
        return PullRequestFilterRules.Matches(desktop, pr) && Status switch
        {
            PullStatus.Draft => true,
            PullStatus.Conflicts => pr.HasConflicts,
            PullStatus.WaitsForAuthor => PullRequestRules.WaitsForAuthor(pr),
            null => true,
        };
    }

    /// <summary>
    /// The sheet's groups, from the pull requests read for the tab. A choice that is no longer among them stays in its
    /// group. A group with nothing to choose is left out.
    /// </summary>
    /// <param name="read">What the tab read.</param>
    /// <param name="me">My name, for "Me" among the reviewers; null when not known.</param>
    public IReadOnlyList<PullFilterGroup> Groups(IReadOnlyCollection<PullRequestSnapshot> read, string? me)
    {
        ArgumentNullException.ThrowIfNull(read);
        var choices = PullRequestFilterRules.Choices(read, []);
        var mine = MineAmong(read, me);
        var statuses = new[] { PullStatus.Draft, PullStatus.Conflicts, PullStatus.WaitsForAuthor }
            .Where(s => Status == s || read.Any(pr => new PullFilter(s).Matches(pr)))
            .ToList();
        // I am first among the reviewers.
        var reviewers = With(choices.Reviewers, Reviewer).OrderByDescending(r => Same(r, mine)).ToList();

        return
        [
            .. new[]
            {
                Group("Status", statuses, Status is null, s => StatusName(s), s => Status == s, this with { Status = null }, s => this with { Status = s }),
                Group("Repository", With(choices.Repositories, Repository), Repository is null, v => v, v => Same(Repository, v), this with { Repository = null }, v => this with { Repository = v }),
                Group("Created by", With(choices.Authors, Author), Author is null, v => v, v => Same(Author, v), this with { Author = null }, v => this with { Author = v }),
                Group("Reviewer", reviewers, Reviewer is null, v => Same(v, mine) ? "Me" : v, v => Same(Reviewer, v), this with { Reviewer = null }, v => this with { Reviewer = v }),
                Group("Into", With(choices.TargetBranches, Into), Into is null, v => v, v => Same(Into, v), this with { Into = null }, v => this with { Into = v }),
            }.OfType<PullFilterGroup>(),
        ];
    }

    /// <summary>What is chosen, in the sheet's order; a tap on one takes it away.</summary>
    public IReadOnlyList<PullFilterChip> Chips(IReadOnlyCollection<PullRequestSnapshot> read, string? me)
    {
        ArgumentNullException.ThrowIfNull(read);
        var mine = MineAmong(read, me);
        List<PullFilterChip> chips = [];
        if (Status is { } status)
        {
            chips.Add(new(StatusName(status), this with { Status = null }));
        }

        if (Repository is { } repository)
        {
            chips.Add(new(repository, this with { Repository = null }));
        }

        if (Author is { } author)
        {
            chips.Add(new(author, this with { Author = null }));
        }

        // A name alone would read as the one who created it.
        if (Reviewer is { } reviewer)
        {
            chips.Add(new($"Reviewer: {(Same(reviewer, mine) ? "Me" : reviewer)}", this with { Reviewer = null }));
        }

        if (Into is { } into)
        {
            chips.Add(new($"Into {into}", this with { Into = null }));
        }

        return chips;
    }

    public static string StatusName(PullStatus status) => status switch
    {
        PullStatus.Draft => "Draft",
        PullStatus.Conflicts => "Conflicts",
        PullStatus.WaitsForAuthor => "Waits for author",
    };

    // My name as the lists write it, else as the phone knows it.
    private static string? MineAmong(IEnumerable<PullRequestSnapshot> read, string? me) =>
        read.SelectMany(pr => pr.Reviewers).FirstOrDefault(r => r.IsMe)?.Name ?? me;

    private static bool Same(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> With(IReadOnlyList<string> values, string? chosen) =>
        chosen is null || values.Contains(chosen, StringComparer.OrdinalIgnoreCase) ? values : [.. values, chosen];

    private static PullFilterGroup? Group<T>(
        string name, IReadOnlyList<T> values, bool isAny, Func<T, string> label, Func<T, bool> isChosen, PullFilter any, Func<T, PullFilter> gives) =>
        values.Count == 0
            ? null
            : new(name, [new PullFilterOption("Any", isAny, any), .. values.Select(v => new PullFilterOption(label(v), isChosen(v), gives(v)))]);
}

/// <summary>Each project's tab and filter, kept while the app runs and no longer.</summary>
public sealed class PullChoices
{
    private readonly Dictionary<Guid, PullFilter> _filters = [];
    private readonly Dictionary<Guid, PullTab> _tabs = [];

    public PullFilter FilterOf(Guid project) => _filters.GetValueOrDefault(project) ?? PullFilter.None;

    public PullTab TabOf(Guid project) => _tabs.GetValueOrDefault(project);

    public void Keep(Guid project, PullFilter filter) => _filters[project] = filter;

    public void Keep(Guid project, PullTab tab) => _tabs[project] = tab;

    public void Clear()
    {
        _filters.Clear();
        _tabs.Clear();
    }
}
