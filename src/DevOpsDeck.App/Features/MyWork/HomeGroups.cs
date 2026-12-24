using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.MyWork;

/// <summary>One project's rows in a <see cref="HomeGroup"/>: its own list and its own selection.</summary>
/// <param name="Project">The project.</param>
/// <param name="Rows">The panel's rows, which it updates in place.</param>
/// <param name="Selection">The panel's selection.</param>
/// <param name="Listed">How many of the rows the group counts.</param>
/// <param name="Name">What a screen reader calls the list.</param>
/// <param name="CanHide">Whether its rows are runs I can hide.</param>
public sealed record HomePart(HomeProject Project, IList Rows, IRowSelection Selection, Func<int> Listed, string Name, bool CanHide = false)
{
    /// <summary>The project's runs, whose rows can be hidden; for another kind of row not used.</summary>
    public PipelineRunPanel? Runs => Project.PipelineRuns;
}

/// <summary>A line of one project under a block's rows, or of all of them (<paramref name="Project"/> null).</summary>
/// <param name="Project">The project's name, or null.</param>
/// <param name="Text">What it says.</param>
/// <param name="IsError">Whether a read failed.</param>
/// <param name="ActionText">Its button's text, or null.</param>
/// <param name="Command">What the button does.</param>
public sealed record HomeNote(string? Project, string Text, bool IsError = false, string? ActionText = null, ICommand? Command = null)
{
    public bool HasAction => ActionText is not null;
}

/// <summary>
/// One group of rows of home while it shows several projects: a kind's rows, project by project, under one heading with
/// one count; or, without rows, what a block has to say (<see cref="Notes"/>).
/// </summary>
public sealed partial class HomeGroup(string key) : ObservableObject
{
    /// <summary>What it is, the same from one refresh to the next.</summary>
    public string Key { get; } = key;

    /// <summary>The block's own title above its first group (<c>My work items</c>), or null.</summary>
    [ObservableProperty]
    public partial string? Heading { get; set; }

    /// <summary>The group's title, or null for one of <see cref="Notes"/> alone.</summary>
    [ObservableProperty]
    public partial string? Title { get; set; }

    /// <summary>The number beside the title, or null while nothing of it was read.</summary>
    [ObservableProperty]
    public partial string? Count { get; set; }

    /// <summary>The project of a sprint's group, named beside its title; null for a group of several.</summary>
    [ObservableProperty]
    public partial string? Project { get; set; }

    /// <summary>What comes after the project's name (<c>5 days left</c>).</summary>
    [ObservableProperty]
    public partial string? After { get; set; }

    public ObservableCollection<HomePart> Parts { get; } = [];

    public ObservableCollection<HomeNote> Notes { get; } = [];
}

/// <summary>
/// The groups of home over several projects, in the order the page shows them: built from the projects' own panels, whose
/// rows and selections they are, so a refresh of one project moves nothing of another's. Holds no rows of its own.
/// </summary>
public sealed class HomeGroups
{
    public ObservableCollection<HomeGroup> All { get; } = [];

    /// <summary>Every row in the order shown, with the selection it belongs to.</summary>
    public IReadOnlyList<(IRowSelection Selection, object Row)> Rows() =>
        [.. All.SelectMany(g => g.Parts).SelectMany(p => p.Rows.Cast<object>().Select(row => (p.Selection, row)))];

    /// <summary>The selection of the first row shown, or null without rows.</summary>
    public IRowSelection? First => All.SelectMany(g => g.Parts).FirstOrDefault()?.Selection;

    /// <summary>
    /// Moves the selection by <paramref name="delta"/> rows as the page shows them, across kinds and projects; the page
    /// clears the other selections. Returns the row, or null without rows.
    /// </summary>
    public object? Move(int delta)
    {
        var rows = Rows();
        if (rows.Count == 0)
        {
            return null;
        }

        var at = -1;
        for (var i = 0; i < rows.Count && at < 0; i++)
        {
            at = ReferenceEquals(rows[i].Selection.SelectedItem, rows[i].Row) ? i : -1;
        }

        var next = at < 0 ? (delta >= 0 ? 0 : rows.Count - 1) : Math.Clamp(at + delta, 0, rows.Count - 1);
        rows[next].Selection.SelectRow(rows[next].Row);
        return rows[next].Row;
    }

    /// <summary>Brings the groups in line with what the panels of <paramref name="projects"/> hold now.</summary>
    /// <param name="blocks">The blocks in order.</param>
    /// <param name="projects">The projects shown, in order.</param>
    public void Show(IReadOnlyList<string> blocks, IReadOnlyList<HomeProject> projects)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(projects);
        var known = All.ToDictionary(g => g.Key);
        var shown = new List<HomeGroup>();
        foreach (var block in blocks)
        {
            shown.AddRange(block switch
            {
                HomeBlocks.Approvals => Approvals(Known, projects),
                HomeBlocks.PullRequests => PullRequests(Known, projects),
                HomeBlocks.Runs => Runs(Known, projects),
                _ => WorkItems(Known, projects),
            });
        }

        KeyedListDiffer.Apply(All, shown, g => g.Key);

        HomeGroup Known(string key) => known.GetValueOrDefault(key) ?? new HomeGroup(key);
    }

    private static IEnumerable<HomeGroup> Approvals(Func<string, HomeGroup> known, IReadOnlyList<HomeProject> projects)
    {
        var parts = projects.Where(p => p.Approvals is not null)
            .Select(p => new HomePart(p, p.Approvals!.Rows, p.Approvals.Detail.Selection, () => p.Approvals?.Rows.Listed ?? 0, $"Deploy approvals waiting for me, {p.Name}"));

        // Left out when none wait, as with one project.
        if (Group(known("approvals"), "Waiting for my approval", parts, unread: false) is { Parts.Count: > 0 } group)
        {
            yield return group;
        }

        if (Notes(known("approvals/notes"), projects.SelectMany(p => State("Approvals", p.Name, p.Approvals?.Error, p.Approvals?.IsUnread, p.Approvals?.Lists.IsRefreshing))) is { } notes)
        {
            yield return notes;
        }
    }

    private static IEnumerable<HomeGroup> PullRequests(Func<string, HomeGroup> known, IReadOnlyList<HomeProject> projects)
    {
        var with = projects.Where(p => p.PullRequests is not null).ToList();
        var unread = with.Any(p => p.PullRequests!.IsUnread);
        var failed = with.Any(p => p.PullRequests!.Error is not null);
        yield return Group(
            known("review"),
            "Needs my review",
            with.Select(p => new HomePart(p, p.PullRequests!.NeedsMyReview, p.PullRequests.Detail.Selection, () => p.PullRequests?.NeedsMyReview.Listed ?? 0, $"Needs my review, {p.Name}")),
            unread,
            unread || failed ? null : "Nothing waits for your review.");
        yield return Group(
            known("created"),
            "Created by me",
            with.Select(p => new HomePart(p, p.PullRequests!.CreatedByMe, p.PullRequests.Detail.Selection, () => p.PullRequests?.CreatedByMe.Listed ?? 0, $"Created by me, {p.Name}")),
            unread,
            unread || failed ? null : "You have no open pull requests.");
        if (Notes(known("pullrequests/notes"), with.SelectMany(p => State("Pull requests", p.Name, p.PullRequests!.Error, p.PullRequests.IsUnread, p.PullRequests.Lists.IsRefreshing))) is { } notes)
        {
            yield return notes;
        }
    }

    private static IEnumerable<HomeGroup> Runs(Func<string, HomeGroup> known, IReadOnlyList<HomeProject> projects)
    {
        var with = projects.Where(p => p.PipelineRuns is not null).ToList();
        (string Key, string Title, Func<PipelineRunPanel, IList> Rows, Func<PipelineRunPanel, int> Listed)[] groups =
        [
            ("running", "Running", r => r.Running, r => r.Running.Listed),
            ("failed", "Failed runs", r => r.Failed, r => r.FailedCount),
            ("rejected", "Rejected runs", r => r.Rejected, r => r.RejectedCount),
        ];
        foreach (var (key, title, rows, listed) in groups)
        {
            var parts = with.Select(p => new HomePart(p, rows(p.PipelineRuns!), p.PipelineRuns!.Detail.Selection, () => p.PipelineRuns is { } runs ? listed(runs) : 0, $"{title}, {p.Name}", CanHide: key != "running"));
            if (Group(known(key), title, parts, unread: false) is { Parts.Count: > 0 } group)
            {
                yield return group;
            }
        }

        List<HomeNote> notes = [];
        foreach (var project in with)
        {
            var runs = project.PipelineRuns!;
            notes.AddRange(State("Pipeline runs", project.Name, runs.Error, runs.IsUnread, runs.Lists.IsRefreshing));
            if (runs.HasHidden)
            {
                notes.Add(new HomeNote(project.Name, runs.HiddenText, ActionText: runs.ShowHiddenText, Command: runs.ToggleShowHiddenCommand));
            }

            if (runs.HasOlderNotRead)
            {
                notes.Add(new HomeNote(project.Name, "Older failed runs are not shown."));
            }
        }

        if (with.Count > 0 && with.All(p => p.PipelineRuns!.IsEmpty && p.PipelineRuns.Error is null))
        {
            notes.Add(new HomeNote(null, with[0].PipelineRuns!.EmptyText));
        }

        if (Notes(known("runs/notes"), notes) is { } said)
        {
            yield return said;
        }
    }

    private static IEnumerable<HomeGroup> WorkItems(Func<string, HomeGroup> known, IReadOnlyList<HomeProject> projects)
    {
        var with = projects.Where(p => p.WorkItems is not null).ToList();
        if (with.Count == 0)
        {
            yield break;
        }

        var heading = "My work items";
        foreach (var project in with)
        {
            foreach (var sprint in project.WorkItems!.Groups)
            {
                // Two projects may have a sprint of the same name, and one id is of one project only.
                var group = Group(
                    known($"sprint/{project.Connection.Key}/{sprint.SprintId:N}"),
                    sprint.Name,
                    [new HomePart(project, sprint.Rows, sprint.Detail.Selection, () => Number(sprint), $"{sprint.Title}, {project.Name}")],
                    unread: false,
                    sprint.IsEmpty ? "Nothing is assigned to you in this sprint." : null);
                (group.Heading, group.Project, group.After) = (heading, project.Name, sprint.AfterName);
                heading = null;
                yield return group;
            }
        }

        var notes = with.SelectMany(p =>
        {
            var items = p.WorkItems!;
            var state = State("Work items", p.Name, items.Error, items.IsUnread, items.Lists.IsRefreshing);
            return items.ShowNoSprints ? state.Append(new HomeNote(p.Name, items.NoSprintText)) : state;
        });
        if (Notes(known("workitems/notes"), notes) is { } said)
        {
            said.Heading = heading;
            yield return said;
        }

        static int Number(WorkItemSprintGroup sprint) => int.Parse(sprint.Count, CultureInfo.InvariantCulture);
    }

    private static HomeGroup Group(HomeGroup group, string title, IEnumerable<HomePart> parts, bool unread, string? empty = null)
    {
        List<HomePart> filled = [.. parts.Where(p => p.Rows.Count > 0)];
        KeyedListDiffer.Apply(group.Parts, filled, p => (object)p.Rows, _sameRows);
        var count = filled.Sum(p => p.Listed());
        group.Title = title;
        group.Count = unread && count == 0 ? null : count.ToString(CultureInfo.InvariantCulture);
        SetNotes(group, filled.Count == 0 && empty is not null ? [new HomeNote(null, empty)] : []);
        return group;
    }

    private static HomeGroup? Notes(HomeGroup group, IEnumerable<HomeNote> notes)
    {
        List<HomeNote> said = [.. notes];
        SetNotes(group, said);
        return said.Count == 0 ? null : group;
    }

    // A note that says the same stays, so its button keeps the keyboard focus.
    private static void SetNotes(HomeGroup group, IReadOnlyList<HomeNote> notes)
    {
        if (!group.Notes.SequenceEqual(notes))
        {
            group.Notes.Clear();
            foreach (var note in notes)
            {
                group.Notes.Add(note);
            }
        }
    }

    // What a list says when it has nothing to show for a reason: it failed, is being read, or waits for its turn among the
    // projects beside the first (which would else look as if nothing waited for me there).
    private static IEnumerable<HomeNote> State(string what, string project, string? error, bool? unread, bool? reading) =>
        error is not null ? [new HomeNote(project, error, IsError: true)]
        : unread != true ? []
        : reading == true ? [new HomeNote(project, $"{what}: reading…")]
        : [new HomeNote(project, $"{what}: not read yet, waiting for their turn")];

    // The same rows are the same part: its list on the page stays, with the keyboard focus in it.
    private static readonly IEqualityComparer<HomePart> _sameRows =
        EqualityComparer<HomePart>.Create((a, b) => ReferenceEquals(a?.Rows, b?.Rows), p => p.Rows.GetHashCode());
}
