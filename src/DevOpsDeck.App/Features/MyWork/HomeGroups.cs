using System.Collections;
using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.MyWork;

/// <summary>One project's runs in a group of home, whose rows can be hidden and brought back.</summary>
public sealed record HomeRunsPart(PipelineRunPanel Runs, string Project, IList Rows, Func<int> Listed, string Name)
    : ProjectPart(Project, Rows, Runs.Detail.Selection, Listed, Name);

/// <summary>The groups of home over several projects, in the order the page shows them, built from the panels of its <see cref="HomeProject"/>s.</summary>
public sealed class HomeGroups : ProjectGroups
{
    /// <summary>Brings the groups in line with what the panels of <paramref name="projects"/> hold now.</summary>
    /// <param name="blocks">The blocks in order.</param>
    /// <param name="projects">The projects shown, in order.</param>
    public void Show(IReadOnlyList<string> blocks, IReadOnlyList<HomeProject> projects)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(projects);
        Show(known => blocks.SelectMany(block => block switch
        {
            HomeBlocks.Approvals => Approvals(known, projects),
            HomeBlocks.PullRequests => PullRequests(known, projects),
            HomeBlocks.Runs => Runs(known, projects),
            _ => WorkItems(known, projects),
        }));
    }

    private static IEnumerable<ProjectGroup> Approvals(Func<string, ProjectGroup> known, IReadOnlyList<HomeProject> projects)
    {
        var parts = projects.Where(p => p.Approvals is not null)
            .Select(p => new ProjectPart(p.Name, p.Approvals!.Rows, p.Approvals.Detail.Selection, () => p.Approvals?.Rows.Listed ?? 0, $"Deploy approvals waiting for me, {p.Name}"));

        // Left out when none wait, as with one project.
        if (Fill(known("approvals"), "Waiting for my approval", parts, unread: false) is { Parts.Count: > 0 } group)
        {
            yield return group;
        }

        if (Say(known("approvals/notes"), projects.SelectMany(p => State("Approvals", p.Name, p.Approvals?.Error, p.Approvals?.IsUnread, p.Approvals?.Lists.IsRefreshing))) is { } notes)
        {
            yield return notes;
        }
    }

    private static IEnumerable<ProjectGroup> PullRequests(Func<string, ProjectGroup> known, IReadOnlyList<HomeProject> projects)
    {
        var with = projects.Where(p => p.PullRequests is not null).ToList();
        var unread = with.Any(p => p.PullRequests!.ShownAt is null);
        var failed = with.Any(p => p.PullRequests!.Error is not null);
        yield return Fill(
            known("review"),
            "Needs my review",
            with.Select(p => new ProjectPart(p.Name, p.PullRequests!.NeedsMyReview, p.PullRequests.Detail.Selection, () => p.PullRequests?.NeedsMyReview.Listed ?? 0, $"Needs my review, {p.Name}")),
            unread,
            unread || failed ? null : "Nothing waits for your review.");
        yield return Fill(
            known("created"),
            "Created by me",
            with.Select(p => new ProjectPart(p.Name, p.PullRequests!.CreatedByMe, p.PullRequests.Detail.Selection, () => p.PullRequests?.CreatedByMe.Listed ?? 0, $"Created by me, {p.Name}")),
            unread,
            unread || failed ? null : "You have no open pull requests.");
        if (Say(known("pullrequests/notes"), with.SelectMany(p => State("Pull requests", p.Name, p.PullRequests!.Error, p.PullRequests.IsUnread, p.PullRequests.Lists.IsRefreshing))) is { } notes)
        {
            yield return notes;
        }
    }

    private static IEnumerable<ProjectGroup> Runs(Func<string, ProjectGroup> known, IReadOnlyList<HomeProject> projects)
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
            var parts = with.Select(p => new HomeRunsPart(p.PipelineRuns!, p.Name, rows(p.PipelineRuns!), () => p.PipelineRuns is { } runs ? listed(runs) : 0, $"{title}, {p.Name}") { HasRowActions = key != "running" });
            if (Fill(known(key), title, parts, unread: false) is { Parts.Count: > 0 } group)
            {
                yield return group;
            }
        }

        List<ProjectNote> notes = [];
        foreach (var project in with)
        {
            var runs = project.PipelineRuns!;
            notes.AddRange(State("Pipeline runs", project.Name, runs.Error, runs.IsUnread, runs.Lists.IsRefreshing));
            if (runs.HasHidden)
            {
                notes.Add(new ProjectNote(project.Name, runs.HiddenText, ActionText: runs.ShowHiddenText, Command: runs.ToggleShowHiddenCommand, ActionName: "Show hidden runs"));
            }

            if (runs.HasOlderNotRead)
            {
                notes.Add(new ProjectNote(project.Name, "Older failed runs are not shown."));
            }
        }

        if (with.Count > 0 && with.All(p => p.PipelineRuns!.IsEmpty && p.PipelineRuns.Error is null))
        {
            notes.Add(new ProjectNote(null, with[0].PipelineRuns!.EmptyText));
        }

        if (Say(known("runs/notes"), notes) is { } said)
        {
            yield return said;
        }
    }

    private static IEnumerable<ProjectGroup> WorkItems(Func<string, ProjectGroup> known, IReadOnlyList<HomeProject> projects)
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
                var group = Fill(
                    known($"sprint/{project.Connection.Key}/{sprint.SprintId:N}"),
                    sprint.Name,
                    [new ProjectPart(project.Name, sprint.Rows, sprint.Detail.Selection, () => Number(sprint), $"{sprint.Title}, {project.Name}")],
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
            return items.ShowNoSprints ? state.Append(new ProjectNote(p.Name, items.NoSprintText)) : state;
        });
        if (Say(known("workitems/notes"), notes) is { } said)
        {
            said.Heading = heading;
            yield return said;
        }

        static int Number(WorkItemSprintGroup sprint) => int.Parse(sprint.Count, CultureInfo.InvariantCulture);
    }
}
