using System.Globalization;
using System.Text;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>Where Move to sprint can move an item: one of the team's current or coming sprints, or its backlog.</summary>
/// <param name="Name">The sprint's name, or <c>Backlog</c>.</param>
/// <param name="Path">The iteration path sent (the sprint's, or the team's backlog iteration).</param>
/// <param name="IsBacklog">Whether it is the backlog.</param>
/// <param name="Detail">When it runs: <c>test · 5 days left</c>, <c>starts Mon 28 Dec</c>, or <c>no sprint</c>.</param>
/// <param name="Start">A sprint's first day; null for the backlog.</param>
/// <param name="InTest">Whether the sprint is in its test phase today (work is no longer planned into it); never for a team without phases.</param>
/// <param name="Title">
/// How the picker names it when two of the team's sprints share a name: the name with its parent iteration
/// (<c>Sprint 7 (Mobile team)</c>); null when the name is enough.
/// </param>
public sealed record MoveTarget(string Name, string Path, bool IsBacklog, string Detail, DateOnly? Start = null, bool InTest = false, string? Title = null)
{
    /// <summary>The name a target is given by <c>--action move-to-sprint:backlog</c> and shown as.</summary>
    public const string BacklogName = "Backlog";

    /// <summary>The picker's title: <c>Sprint 25</c>, <c>Sprint 7 (Mobile team)</c>, <c>Backlog</c>.</summary>
    public string Display => Title ?? Name;

    /// <summary>How the dialog and the notices name it: <c>Sprint 25</c>, <c>the backlog</c>.</summary>
    public string Words => IsBacklog ? "the backlog" : Display;
}

/// <summary>A story's children as read for a move, with the states of the types the backlog configuration does not map.</summary>
/// <param name="Items">The children read (any type: tasks, bugs, a story under the story).</param>
/// <param name="TypeStates">The children's types' own states, for a state the configuration does not map.</param>
public sealed record StoryChildren(IReadOnlyList<WorkItemSnapshot> Items, IReadOnlyList<WorkItemTypeStates>? TypeStates = null)
{
    public static StoryChildren None { get; } = new([]);
}

/// <summary>What a move does with a story's children (<see cref="MoveWorkItemToSprint.Split"/>).</summary>
/// <param name="Follow">The children that move with the story, in id order: open ones not already in the target.</param>
/// <param name="Stay">The closed children (completed or removed): they stay where they were done.</param>
/// <param name="Unknown">Of <paramref name="Follow"/>, those whose state's category the app does not know (they count as open).</param>
/// <param name="AlreadyThere">Open children already in the target: nothing is sent for them.</param>
/// <param name="OwnItems">Children on the requirement level themselves (a story under the story): they move on their own.</param>
public sealed record ChildSplit(
    IReadOnlyList<WorkItemSnapshot> Follow,
    IReadOnlyList<WorkItemSnapshot> Stay,
    IReadOnlyList<WorkItemSnapshot> Unknown,
    IReadOnlyList<WorkItemSnapshot>? AlreadyThere = null,
    IReadOnlyList<WorkItemSnapshot>? OwnItems = null)
{
    public IReadOnlyList<WorkItemSnapshot> AlreadyThereItems => AlreadyThere ?? [];

    public IReadOnlyList<WorkItemSnapshot> OwnItemsList => OwnItems ?? [];

    /// <summary>What is said of two or more closed children; of one, each dialog says where it stays.</summary>
    public string SeveralStay => $"{Stay.Count.ToString(CultureInfo.InvariantCulture)} closed tasks and bugs stay where they were done.";

    /// <summary>
    /// What a move to <paramref name="target"/> (<c>Sprint 24</c>) does not send, and what the app cannot tell, a sentence
    /// each, as the move's dialog and the plan's review say it: children there already, those that move on their own, and
    /// those whose state it does not know.
    /// </summary>
    public IReadOnlyList<string> Notes(string target)
    {
        var notes = new List<string>();
        if (AlreadyThereItems.Count > 0)
        {
            notes.Add($"Already in {target}, so nothing is sent for {(AlreadyThereItems.Count == 1 ? "it" : "them")}: {Names(AlreadyThereItems)}.");
        }

        if (OwnItemsList.Count > 0)
        {
            notes.Add($"Not moved with it: {Names(OwnItemsList)}, on the same level as the story (move {(OwnItemsList.Count == 1 ? "it" : "each")} on its own).");
        }

        if (Unknown.Count > 0)
        {
            var names = string.Join(", ", Unknown.Select(u => $"{u.Name} ({u.State})"));
            notes.Add($"The app does not know whether {names} is closed: neither the team's process nor the type maps its state, so it counts as open and moves.");
        }

        return notes;

        static string Names(IReadOnlyList<WorkItemSnapshot> items) => string.Join(", ", items.Select(i => i.Name));
    }
}

/// <summary>
/// Moves a requirement-level work item (a story) to another of the team's sprints or to its backlog: a JSON Patch of
/// <c>/fields/System.IterationPath</c> after a <c>test</c> of <c>/rev</c> (<c>PATCH _apis/wit/workitems/{id}</c>). Its
/// open tasks and bugs follow it and the closed ones stay where they were done (as Azure DevOps's Taskboard documents
/// for unfinished children): <see cref="Split"/> is the one function that decides,
/// over children read fresh at the moment of the move on every surface. A story with no child that follows moves at once
/// with Undo (direct); with children that follow it asks first, listing each and where it is, and sends one request per
/// item, the story last (Azure DevOps's batch update is documented as not atomic), with no Undo. After a failure the
/// list is read again, and a part-way move reports what moved. It never changes a state, an assignee or the order.
/// </summary>
public static class MoveWorkItemToSprint
{
    /// <summary><c>--action move-to-sprint:&lt;sprint name|backlog&gt;</c>.</summary>
    public const string ActionPrefix = "move-to-sprint:";

    /// <summary>
    /// The targets for <paramref name="item"/>: the team's sprints that are current (today within them) or coming (not
    /// started), by start date, then the backlog; the item's own place left out (the backlog only when the item is in the
    /// backlog iteration itself: a story in another team's sprint under it can be moved back to it). Past and undated
    /// iterations are not targets. Two sprints with the same name are titled with their parent iteration.
    /// </summary>
    public static IReadOnlyList<MoveTarget> Targets(TeamBacklog? backlog, IReadOnlyList<Sprint> teamSprints, DateOnly today, SprintRhythm rhythm, WorkItemSnapshot? item)
    {
        ArgumentNullException.ThrowIfNull(teamSprints);
        ArgumentNullException.ThrowIfNull(rhythm);
        if (backlog is null)
        {
            return [];
        }

        var targets = new List<MoveTarget>();
        var dated = teamSprints
            .Where(s => s.Start is not null && s.Finish is not null)
            .Select(s => (Sprint: s, Start: SprintPhaseRules.Day(s.Start!.Value), Finish: SprintPhaseRules.Day(s.Finish!.Value)))
            .Where(s => s.Finish >= today && s.Finish >= s.Start)
            .OrderBy(s => s.Start)
            .ThenBy(s => s.Sprint.Name, StringComparer.Ordinal)
            .ToList();
        var clashing = dated.GroupBy(s => s.Sprint.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var phases = SprintPhaseRules.Relevant(teamSprints, today, rhythm.WithoutReleasing);
        foreach (var (sprint, start, _) in dated)
        {
            if (item is not null && string.Equals(item.IterationPath, sprint.Path, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var phase = phases.FirstOrDefault(p => p.Sprint.Id == sprint.Id);
            var detail = phase is not null
                ? phase.Beside
                : $"starts {start.ToString("ddd d MMM", CultureInfo.InvariantCulture)}";
            var title = clashing.Contains(sprint.Name) ? $"{sprint.Name} ({ParentOf(sprint.Path)})" : null;
            targets.Add(new MoveTarget(sprint.Name, sprint.Path, false, detail, start, phase?.Phase == SprintPhase.Test, title));
        }

        if (item is null || !string.Equals(item.IterationPath, backlog.BacklogIterationPath, StringComparison.OrdinalIgnoreCase))
        {
            targets.Add(new MoveTarget(MoveTarget.BacklogName, backlog.BacklogIterationPath, true, "no sprint"));
        }

        return targets;
    }

    /// <summary>
    /// The target <c>--action move-to-sprint:&lt;wanted&gt;</c> names: the backlog, a picker title, else a sprint's name
    /// when only one sprint has it. Null with the reason when there is none, or the name is shared by two sprints.
    /// </summary>
    public static (MoveTarget? Target, string? Refusal) Find(IReadOnlyList<MoveTarget> targets, string wanted)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(wanted);
        if (string.Equals(wanted, "backlog", StringComparison.OrdinalIgnoreCase))
        {
            return targets.FirstOrDefault(t => t.IsBacklog) is { } backlog ? (backlog, null) : (null, "It is already on the backlog.");
        }

        if (targets.FirstOrDefault(t => string.Equals(t.Display, wanted, StringComparison.OrdinalIgnoreCase)) is { Title: not null } titled)
        {
            return (titled, null);
        }

        var named = targets.Where(t => !t.IsBacklog && string.Equals(t.Name, wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return named.Count switch
        {
            1 => (named[0], null),
            0 => (null, $"'{wanted}' is not a current or coming sprint of the team it can move to."),
            _ => (null, $"Two of the team's sprints are named '{wanted}': name one with its parent, as {string.Join(" or ", named.Select(t => $"'{t.Display}'"))}."),
        };
    }

    /// <summary>
    /// The palette's "Move to &lt;next sprint&gt;" for <paramref name="item"/>: for an item in a sprint, the first target
    /// sprint that starts after it; for any other (the backlog), the first one not in its test phase. Without phases that is
    /// the running sprint that started last, since work is no longer planned into the ones before it, and with none running
    /// the first coming one. Null when none.
    /// </summary>
    public static MoveTarget? NextSprint(
        IReadOnlyList<MoveTarget> targets, WorkItemSnapshot item, IReadOnlyList<Sprint> teamSprints, DateOnly today, SprintRhythm rhythm)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(teamSprints);
        ArgumentNullException.ThrowIfNull(rhythm);
        var own = teamSprints.FirstOrDefault(s => string.Equals(s.Path, item.IterationPath, StringComparison.OrdinalIgnoreCase));
        var sprints = targets.Where(t => !t.IsBacklog && t.Start is not null).ToList();
        if (own?.Start is { } start)
        {
            return sprints.FirstOrDefault(t => t.Start > SprintPhaseRules.Day(start));
        }

        return rhythm.HasPhases
            ? sprints.FirstOrDefault(t => !t.InTest)
            : sprints.LastOrDefault(t => t.Start <= today) ?? sprints.FirstOrDefault();
    }

    /// <summary>
    /// Where an item is, in words: one of the team's sprints by name, <c>the backlog</c> for the backlog iteration itself,
    /// else its path below the project (<c>Mobile team\Sprint 7</c>), so a story in another team's sprint is not called
    /// the backlog.
    /// </summary>
    public static string PlaceOf(string? iterationPath, TeamBacklog? backlog, IReadOnlyList<Sprint> teamSprints)
    {
        ArgumentNullException.ThrowIfNull(teamSprints);
        if (iterationPath is not { Length: > 0 } path)
        {
            return "no iteration";
        }

        if (teamSprints.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)) is { } sprint)
        {
            return sprint.Name;
        }

        return backlog is not null && string.Equals(path, backlog.BacklogIterationPath, StringComparison.OrdinalIgnoreCase)
            ? "the backlog"
            : WorkItemRules.IterationBelowProject(path);
    }

    /// <summary>Whether Move to sprint applies to <paramref name="item"/>.</summary>
    public static ActionAvailability Check(WorkItemSnapshot item, TeamBacklog? backlog, IReadOnlyList<MoveTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(targets);
        if (backlog is null)
        {
            return ActionAvailability.Unavailable("The team's backlog settings are not read yet: they are read when the Sprints page is shown.");
        }

        if (!backlog.IsRequirement(item.Type))
        {
            return backlog.TaskTypes.Contains(item.Type, StringComparer.OrdinalIgnoreCase)
                ? ActionAvailability.Unavailable($"Move to sprint moves {backlog.RequirementWords} items; a {item.Type} moves with its parent when the parent moves.")
                : ActionAvailability.Unavailable($"Move to sprint moves {backlog.RequirementWords} items; {item.Type} is not on the team's requirement backlog.");
        }

        return targets.Count == 0
            ? ActionAvailability.Unavailable("The team has no current or coming sprint to move it to.")
            : ActionAvailability.Available;
    }

    /// <summary>
    /// What a move depends on, read now and never taken from what the lists keep: the team's backlog settings and iterations
    /// (3 requests, <see cref="TeamReads"/>), then the story's children (<see cref="LoadStoryChildren"/>), split by
    /// <see cref="Split"/>. Throws <see cref="ActionFailedException"/>, for the user, when something cannot be read or
    /// <paramref name="target"/> is no longer a place <paramref name="item"/> can be moved to.
    /// </summary>
    public static async Task<(TeamBacklog Backlog, IReadOnlyList<Sprint> Sprints, ChildSplit Split)> ReadAsync(
        ActiveConnection connection,
        WorkItemSnapshot item,
        MoveTarget target,
        ISnapshotStore? store,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(target);
        var what = "the team's sprints";
        try
        {
            var team = TeamReads.For(connection, time);
            var reading = team.ReadSprintsAsync(CancellationToken.None);
            var backlog = await team.ReadBacklogAsync(CancellationToken.None);
            var sprints = await reading;
            var targets = Targets(backlog, sprints, SprintPhaseRules.Today(time), SprintRhythm.Of(connection.Profile), item);
            if (Check(item, backlog, targets) is { CanRun: false, Reason: var reason })
            {
                throw new ActionFailedException($"Nothing was moved. {reason}");
            }

            if (!targets.Any(t => t.IsBacklog == target.IsBacklog && string.Equals(t.Path, target.Path, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ActionFailedException($"Nothing was moved. {target.Display} is no longer a place the team can move {item.Name} to.");
            }

            what = $"the child items of {item.Name}";
            var states = store is null ? null : WorkItemStatesCache.For(connection, store, time);
            var children = await LoadStoryChildren.RunAsync(connection, item.Id, Guid.Empty, states, backlog, CancellationToken.None);
            return (backlog, sprints, Split(children, backlog, target));
        }
        catch (Exception ex) when (ex is AdoApiException or HttpRequestException)
        {
            throw new ActionFailedException($"Could not read {what}, so nothing was moved: {(ex is HttpRequestException ? "the request failed." : ex.Message)}");
        }
    }

    /// <summary>
    /// The one rule for which children follow a move of <paramref name="story"/> to <paramref name="target"/>: a child on
    /// the requirement level itself moves on its own (not with it); a closed one (completed or removed category) stays;
    /// an open one already in the target needs nothing sent; every other follows (a state of unknown category counts as
    /// open, and the dialog says so). The category comes from the backlog configuration, else from the type's own states
    /// (<see cref="StoryChildren.TypeStates"/>). Changing which children follow is a change here and its tests only.
    /// </summary>
    public static ChildSplit Split(StoryChildren children, TeamBacklog backlog, MoveTarget target)
    {
        ArgumentNullException.ThrowIfNull(children);
        ArgumentNullException.ThrowIfNull(backlog);
        ArgumentNullException.ThrowIfNull(target);
        var follow = new List<WorkItemSnapshot>();
        var stay = new List<WorkItemSnapshot>();
        var unknown = new List<WorkItemSnapshot>();
        var there = new List<WorkItemSnapshot>();
        var own = new List<WorkItemSnapshot>();
        foreach (var child in children.Items.OrderBy(c => c.Id))
        {
            if (backlog.IsRequirement(child.Type))
            {
                own.Add(child);
                continue;
            }

            var category = backlog.CategoryOf(child.Type, child.State, children.TypeStates);
            if (category is WorkItemStateCategory.Completed or WorkItemStateCategory.Removed)
            {
                stay.Add(child);
                continue;
            }

            if (string.Equals(child.IterationPath, target.Path, StringComparison.OrdinalIgnoreCase))
            {
                there.Add(child);
                continue;
            }

            follow.Add(child);
            if (category == WorkItemStateCategory.Unknown)
            {
                unknown.Add(child);
            }
        }

        return new ChildSplit(follow, stay, unknown, there, own);
    }

    /// <summary>
    /// The move as an action. With no child that follows: direct (sent at once, Undo moves the story back to where it was,
    /// testing the revision Azure DevOps answered with). With children that follow: confirmed, one request per child then
    /// the story, no Undo. A failure (also part-way, or cancelled) refreshes the list before it is reported.
    /// </summary>
    /// <param name="connection">The active connection.</param>
    /// <param name="story">The requirement-level item.</param>
    /// <param name="split">Its children, split (<see cref="Split"/>).</param>
    /// <param name="placeOf">Where an iteration path is, in words (<see cref="PlaceOf"/>).</param>
    /// <param name="target">Where it goes.</param>
    /// <param name="refresh">What to refresh after it was sent, and after a failure.</param>
    /// <param name="moved">Told which items moved, where and at which revision, so a list can show it before a read confirms it.</param>
    public static ActionRequest Create(
        ActiveConnection connection,
        WorkItemSnapshot story,
        ChildSplit split,
        Func<string?, string> placeOf,
        MoveTarget target,
        Action? refresh,
        Action<IReadOnlyList<MovedItem>>? moved)
    {
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(placeOf);
        ArgumentNullException.ThrowIfNull(story);
        var from = placeOf(story.IterationPath);
        return split.Follow.Count == 0
            ? Single(connection, story, story.Rev, from, target, StayText(split, placeOf), refresh, moved)
            : WithChildren(connection, story, split, from, placeOf, target, refresh, moved);
    }

    // The story alone, direct; its Undo is the same move back, from the revision the answer gave.
    private static ActionRequest Single(
        ActiveConnection connection,
        WorkItemSnapshot story,
        int rev,
        string from,
        MoveTarget target,
        string stay,
        Action? refresh,
        Action<IReadOnlyList<MovedItem>>? moved)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(story);
        ArgumentNullException.ThrowIfNull(target);
        var patch = WorkItemsClient.IterationPatch(rev, target.Path);
        var request = WorkItemPatch.Request(connection, story.Id, patch);
        var done = $"Moved {story.Name} from {from} to {target.Words}.{stay}";
        var after = rev;
        var back = new MoveTarget(from, story.IterationPath ?? string.Empty, string.Equals(from, "the backlog", StringComparison.Ordinal), string.Empty);
        return ActionRequest.ForDirectWrite(
            WorkItemActions.MoveToSprint.Name,
            done,
            request,
            story.About,
            async ct =>
            {
                AzureDevOps.Dtos.WorkItem? answer;
                try
                {
                    answer = await Send(connection, story with { Rev = rev }, patch, ct);
                }
                catch (Exception)
                {
                    // The row may hold a stale revision: read the list again, so a second try starts from what is there.
                    refresh?.Invoke();
                    throw;
                }

                if (answer is null)
                {
                    refresh?.Invoke();
                    throw new ActionDoneWithoutUndoException($"{done} Azure DevOps accepted it, but its answer could not be read, so Undo is not offered.");
                }

                after = WorkItemUndo.NewRevision(answer.Rev, done);
                moved?.Invoke([new MovedItem(story.Id, target.Path, after)]);
            },
            () => Single(
                connection,
                story with { IterationPath = target.Path },
                after,
                target.Words,
                back,
                string.Empty,
                refresh,
                moved)) with
        {
            Refresh = refresh,
        };
    }

    // The story with the children that follow: asked first, the children then the story, each with its own revision test.
    private static ActionRequest WithChildren(
        ActiveConnection connection,
        WorkItemSnapshot story,
        ChildSplit split,
        string from,
        Func<string?, string> placeOf,
        MoveTarget target,
        Action? refresh,
        Action<IReadOnlyList<MovedItem>>? moved)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(story);
        ArgumentNullException.ThrowIfNull(target);
        var items = split.Follow.Append(story).ToList();
        var patches = items.Select(i => (Item: i, Patch: WorkItemsClient.IterationPatch(i.Rev, target.Path))).ToList();
        var requests = patches.Select(p => WorkItemPatch.Request(connection, p.Item.Id, p.Patch)).ToList();
        var n = split.Follow.Count;
        var count = n == 1 ? "its open task or bug" : $"its {n.ToString(CultureInfo.InvariantCulture)} open tasks and bugs";
        return ActionRequest.ForWrites(
            $"Move {story.Name} and {count} to {target.Words}?",
            Consequence(story, split, from, placeOf, target),
            requests,
            story.About,
            $"Move {(n + 1).ToString(CultureInfo.InvariantCulture)} work items",
            async ct =>
            {
                var done = new List<MovedItem>();
                foreach (var (item, patch) in patches)
                {
                    try
                    {
                        var answer = await Send(connection, item, patch, ct);
                        // Without a readable answer the revision stays as read; the list is read again after the move.
                        done.Add(new MovedItem(item.Id, target.Path, answer?.Rev ?? item.Rev));
                    }
                    catch (Exception ex)
                    {
                        // Any exit part-way (a refusal, the network, a cancel): show what moved, read the list again, and
                        // say exactly which moved and which did not.
                        if (done.Count > 0)
                        {
                            moved?.Invoke(done);
                        }

                        refresh?.Invoke();
                        var movedItems = items.Take(done.Count).ToList();
                        var notMoved = items.Skip(done.Count).ToList();
                        var reason = ex is OperationCanceledException ? "the move was cancelled." : ex.Message;
                        throw new ActionFailedException(PartWay(movedItems, notMoved, target, reason), ex) { PartWay = done.Count > 0 };
                    }
                }

                moved?.Invoke(done);
            }) with
        {
            Name = WorkItemActions.MoveToSprint.Name,
            SuccessMessage = $"Moved {story.Name} and {count} from {from} to {target.Words}.{StayText(split, placeOf)}",
            Refresh = refresh,
        };
    }

    // What stays, in one short sentence after "Moved …": closed children, those already there, stories of their own.
    private static string StayText(ChildSplit split, Func<string?, string> placeOf)
    {
        var text = new StringBuilder();
        text.Append(split.Stay.Count switch
        {
            0 => string.Empty,
            1 => $" Its closed task or bug stays in {placeOf(split.Stay[0].IterationPath)}.",
            var k => split.Stay.Select(s => placeOf(s.IterationPath)).Distinct(StringComparer.Ordinal).Count() == 1
                ? $" Its {k.ToString(CultureInfo.InvariantCulture)} closed tasks and bugs stay in {placeOf(split.Stay[0].IterationPath)}."
                : $" Its {k.ToString(CultureInfo.InvariantCulture)} closed tasks and bugs stay where they were done.",
        });
        if (split.AlreadyThereItems.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $" Already there: {string.Join(", ", split.AlreadyThereItems.Select(i => i.Name))}.");
        }

        if (split.OwnItemsList.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $" {string.Join(", ", split.OwnItemsList.Select(i => i.Name))} under it {(split.OwnItemsList.Count == 1 ? "moves" : "move")} on {(split.OwnItemsList.Count == 1 ? "its" : "their")} own.");
        }

        return text.ToString();
    }

    // The dialog's text: what moves (each by id, title, state and where it is now; the
    // story last), what stays, what is already there, an unknown state, no Undo.
    private static string Consequence(WorkItemSnapshot story, ChildSplit split, string from, Func<string?, string> placeOf, MoveTarget target)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"These move to {target.Words}, in this order, each only if it has not changed since it was read:");
        foreach (var item in split.Follow.Append(story))
        {
            var now = item.Id == story.Id ? from : placeOf(item.IterationPath);
            string[] facts = [item.State, string.IsNullOrEmpty(item.IterationPath) ? string.Empty : $"now in {now}"];
            var said = string.Join(", ", facts.Where(f => f.Length > 0));
            text.Append(CultureInfo.InvariantCulture, $"\n• {item.Name} · {item.Title}{(said.Length == 0 ? string.Empty : $" ({said})")}");
        }

        text.Append("\n\n");
        text.Append(split.Stay.Count switch
        {
            0 => "No closed task or bug stays behind.",
            1 => $"1 closed task or bug stays in {placeOf(split.Stay[0].IterationPath)}, where it was done.",
            _ => split.SeveralStay,
        });
        foreach (var note in split.Notes(target.Words))
        {
            text.Append(' ').Append(note);
        }

        text.Append("\n\nNothing else changes: no state, assignee or order. There is no Undo for this move: to take it back, move the story again.");
        return text.ToString();
    }

    // A failure part-way, exactly: which moved, which did not, and why the first one failed.
    private static string PartWay(List<WorkItemSnapshot> done, List<WorkItemSnapshot> notMoved, MoveTarget target, string reason)
    {
        var first = notMoved[0];
        var moved = done.Count == 0 ? "Nothing was moved." : $"Moved to {target.Words}: {string.Join(", ", done.Select(d => d.Name))}.";
        return $"{moved} Not moved: {string.Join(", ", notMoved.Select(d => d.Name))}. {first.Name} failed: {reason} The list is read again.";
    }

    // A sprint's parent iteration, for two sprints of one name: the folder it is in, or the project for a top-level one.
    internal static string ParentOf(string path)
    {
        var cut = path.LastIndexOf('\\');
        if (cut <= 0)
        {
            return path;
        }

        var parent = path[..cut];
        return parent[(parent.LastIndexOf('\\') + 1)..];
    }

    // One PATCH; a refusal is said in the app's words (the revision test failing reads as "changed since"). Null: moved,
    // but the answer could not be read.
    private static async Task<AzureDevOps.Dtos.WorkItem?> Send(
        ActiveConnection connection,
        WorkItemSnapshot item,
        IReadOnlyList<AzureDevOps.Dtos.JsonPatchOperation> patch,
        CancellationToken cancellationToken)
    {
        try
        {
            return await connection.WorkItems.UpdateAsync(item.Id, patch, cancellationToken);
        }
        catch (AdoApiException ex) when (ex.WriteWasAccepted)
        {
            return null;
        }
        catch (AdoApiException ex) when (!ex.NothingWasSent && ex.Kind is AdoErrorKind.Unexpected or AdoErrorKind.NotFound or AdoErrorKind.Forbidden)
        {
            throw new ActionFailedException(
                $"Azure DevOps refused to move {item.Name}: it may have changed since it was read (revision {item.Rev.ToString(CultureInfo.InvariantCulture)}), or it cannot be moved there. {ex.Message}",
                ex);
        }
    }
}

/// <summary>
/// Reads a story's children for a move, fresh, on every surface (a list's copy may be a poll old): one WIQL by
/// <c>System.Parent</c>, then one <c>workitemsbatch</c> for them (at most 200), then the states of a child type the
/// backlog configuration does not map (the states cache: one request per type a day).
/// </summary>
public static class LoadStoryChildren
{
    /// <summary>The most children a move reads for one story (the WIQL's <c>$top</c>).</summary>
    public const int MaxChildren = 200;

    /// <summary>The WIQL for the children of <paramref name="storyIds"/>.</summary>
    public static string Wiql(IReadOnlyCollection<int> storyIds) => LoadBacklog.ChildrenWiql(storyIds);

    /// <param name="connection">The active connection.</param>
    /// <param name="storyId">The story.</param>
    /// <param name="me">The signed-in user's id (for the rows' "mine").</param>
    /// <param name="states">The states cache, for a state the backlog configuration does not map; null: none read.</param>
    /// <param name="backlog">The team's settings: only the types of children in a state it does not map are read; null: none.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public static async Task<StoryChildren> RunAsync(
        ActiveConnection connection,
        int storyId,
        Guid me,
        WorkItemStatesCache? states,
        TeamBacklog? backlog,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var ids = await connection.WorkItems.QueryIdsAsync(connection.Project, Wiql([storyId]), MaxChildren + 1, cancellationToken);
        if (ids.Count > MaxChildren)
        {
            throw new ActionFailedException(
                $"Work item {storyId.ToString(CultureInfo.InvariantCulture)} has more than {MaxChildren.ToString(CultureInfo.InvariantCulture)} child items: the app does not move so many, so nothing was moved.");
        }

        if (ids.Count == 0)
        {
            return StoryChildren.None;
        }

        var items = await connection.WorkItems.GetBatchAsync(ids, LoadWorkItems.Fields, cancellationToken);
        var children = items.Where(i => i.Parent == storyId).Select(i => LoadWorkItems.Map(i, me)).ToList();
        var typeStates = states is null || backlog is null ? [] : await states.ForAsync(
            children.Where(c => backlog.CategoryOf(c.Type, c.State) == WorkItemStateCategory.Unknown).Select(c => c.Type), cancellationToken);
        return new StoryChildren(children, typeStates);
    }
}
