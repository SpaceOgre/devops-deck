using System.Globalization;
using DevOpsDeck.App.Features.WorkItems;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>Why a drafted story cannot be sent as planned.</summary>
public enum PlanIssue
{
    None,

    /// <summary>Not among the open stories any more: closed, removed, or moved out of what the app reads.</summary>
    Gone,

    /// <summary>Someone else moved it since it was planned: moving it again decides.</summary>
    MovedElsewhere,

    /// <summary>It is already where the plan wants it, with nothing left to move.</summary>
    AlreadyThere,

    /// <summary>The sprint it was to go to is over, or no longer the team's.</summary>
    TargetClosed,

    /// <summary>The stories it was placed between are gone.</summary>
    PlaceLost,
}

/// <summary>One story as a side of the Plan view lists it.</summary>
/// <param name="Id">The work item.</param>
/// <param name="Story">As last read; null when no read holds it any more.</param>
/// <param name="Item">The draft's change, or null.</param>
/// <param name="Issue">Why it cannot be sent, or <see cref="PlanIssue.None"/>.</param>
public sealed record PlanEntry(int Id, WorkItemSnapshot? Story, PlanItem? Item, PlanIssue Issue = PlanIssue.None);

/// <summary>The Plan view's rules: the places to choose from, what each side lists and what changed under the draft. Plain functions.</summary>
public static class PlanRules
{
    /// <summary>The backlog, the latest finished sprint (a source only) when there is one, then the current and coming sprints.</summary>
    public static IReadOnlyList<PlanPlace> Places(BacklogList list, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(list);
        var places = new List<PlanPlace>
        {
            new(BacklogRules.BacklogKey, "Backlog", list.Backlog.BacklogIterationPath, IsBacklog: true),
        };
        if (LatestFinished(list.Sprints, today) is { } finished)
        {
            places.Add(PlaceOf(finished) with { IsFinished = true });
        }

        places.AddRange(BacklogRules.Shown(list.Sprints, today).Select(PlaceOf));

        // Two sprints of one name are told apart as Move to sprint's picker does.
        var clashing = places.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. places.Select(p => clashing.Contains(p.Name) && !p.IsBacklog ? p with { Name = $"{p.Name} ({MoveWorkItemToSprint.ParentOf(p.Path)})" } : p)];
    }

    public static PlanPlace PlaceOf(Sprint sprint)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        return new PlanPlace(BacklogRules.KeyOf(sprint), sprint.Name, sprint.Path, sprint.Id);
    }

    /// <summary>The sprint that ended last, or null when none has ended.</summary>
    public static Sprint? LatestFinished(IReadOnlyList<Sprint> sprints, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(sprints);
        return sprints
            .Where(s => s.Start is not null && s.Finish is not null && SprintPhaseRules.Day(s.Finish!.Value) < today)
            .OrderByDescending(s => s.Finish)
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    /// <summary>The side the right of the view starts with: the next sprint to start, else the latest current one, else null.</summary>
    public static PlanPlace? DefaultTarget(BacklogList list, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(list);
        var shown = BacklogRules.Shown(list.Sprints, today);
        var next = shown.FirstOrDefault(s => SprintPhaseRules.Day(s.Start!.Value) > today) ?? (shown.Count > 0 ? shown[^1] : null);
        return next is null ? null : PlaceOf(next);
    }

    /// <summary>
    /// The sentence about a sprint under its chooser: <c>14 days left</c> for one running (its phase first, when the team has phases), its dates for one coming or
    /// over; empty for the backlog.
    /// </summary>
    public static string Dates(BacklogList list, PlanPlace place, DateOnly today, SprintRhythm rhythm)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(rhythm);
        if (list.Sprints.FirstOrDefault(s => BacklogRules.KeyOf(s) == place.Key) is not { Start: { } start, Finish: { } finish })
        {
            return string.Empty;
        }

        if (SprintPhaseRules.Relevant(list.Sprints, today, rhythm.WithoutReleasing).FirstOrDefault(p => p.Sprint.Id == place.SprintId) is { } running)
        {
            return running.Beside;
        }

        var from = SprintPhaseRules.Day(start).ToString("d MMM", CultureInfo.InvariantCulture);
        var to = SprintPhaseRules.Day(finish).ToString("d MMM", CultureInfo.InvariantCulture);
        return place.IsFinished ? $"finished {to}" : $"{from} – {to}";
    }

    /// <summary>Where an iteration path is, in words, a sprint named as the choosers name it.</summary>
    public static string PlaceWords(BacklogList list, IReadOnlyList<PlanPlace> places, string? path)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(places);
        return places.FirstOrDefault(p => !p.IsBacklog && string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase))?.Words
            ?? MoveWorkItemToSprint.PlaceOf(path, list.Backlog, list.Sprints);
    }

    /// <summary>The stories Azure DevOps has in a place, in backlog order.</summary>
    public static IReadOnlyList<int> Server(BacklogList list, PlanPlace place)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(place);
        return [.. list.Stories
            .Where(s => place.IsBacklog
                ? list.Backlog.InBacklog(s.IterationPath, list.Sprints)
                : string.Equals(s.IterationPath, place.Path, StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Id)];
    }

    /// <summary>The place a story is in, by its iteration path; null when it is in none the plan shows.</summary>
    public static PlanPlace? PlaceHolding(IReadOnlyList<PlanPlace> places, BacklogList list, WorkItemSnapshot story)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(story);
        return places.FirstOrDefault(p => !p.IsBacklog && string.Equals(p.Path, story.IterationPath, StringComparison.OrdinalIgnoreCase))
            ?? (list.Backlog.InBacklog(story.IterationPath, list.Sprints) ? places.FirstOrDefault(p => p.IsBacklog) : null);
    }

    /// <summary>
    /// What a side lists: the place's stories without those the draft moves out, with those it moves in (a story no read
    /// holds any more, or one someone else moved, stays where the plan put it, marked), in the draft's order.
    /// </summary>
    public static IReadOnlyList<PlanEntry> Side(BacklogList list, IReadOnlyList<PlanPlace> places, PlanDraft draft, PlanPlace place)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(place);
        var (ids, lost) = Ids(list, places, draft, place);
        var byId = list.Stories.ToDictionary(s => s.Id);
        return [.. ids.Select(id =>
        {
            var story = byId.GetValueOrDefault(id);
            var item = draft.Find(id);
            var issue = item is null ? PlanIssue.None : Check(list, places, item, story);
            return new PlanEntry(id, story, item, issue == PlanIssue.None && lost.Contains(id) ? PlanIssue.PlaceLost : issue);
        })];
    }

    /// <summary>The ids of a side, in the order shown, and which of them lost the place they were given.</summary>
    public static (IReadOnlyList<int> Ids, IReadOnlySet<int> Lost) Ids(BacklogList list, IReadOnlyList<PlanPlace> places, PlanDraft draft, PlanPlace place)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return draft.Order(place?.Key ?? string.Empty, Baseline(list, places, draft, place!));
    }

    /// <summary>
    /// The stories of a place before anything is placed by hand, in backlog order: a story moved in keeps its rank, so it
    /// stands where it will be once sent. <paramref name="include"/> is one that is about to be put there.
    /// </summary>
    public static IReadOnlyList<int> Baseline(BacklogList list, IReadOnlyList<PlanPlace> places, PlanDraft draft, PlanPlace place, int? include = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(place);
        var server = Server(list, place).ToHashSet();
        bool Here(int id) => id == include
            || (draft.Find(id) is not { } item ? server.Contains(id)
                : item.Target.Key == place.Key
                    // A move to a sprint that takes no stories any more: it is shown where it came from, to be decided again.
                    || (item.IsMove && item.Story.Place.Key == place.Key && !places.Any(p => p.Key == item.Target.Key && !p.IsFinished)));

        var members = list.Stories.Select(s => s.Id).Where(Here).ToList();

        // Those no read holds any more, last.
        members.AddRange(draft.Items.Select(i => i.Id).Concat(include is { } more ? [more] : []).Where(id => Here(id) && !members.Contains(id)));
        return members;
    }

    /// <summary>What changed under one drafted story, from what was read now.</summary>
    public static PlanIssue Check(BacklogList list, IReadOnlyList<PlanPlace> places, PlanItem item, WorkItemSnapshot? story)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(item);
        // A change of order too: a sprint that finished meanwhile keeps the order it has.
        if (!places.Any(p => p.Key == item.Target.Key && !p.IsFinished))
        {
            return PlanIssue.TargetClosed;
        }

        if (story is null)
        {
            return PlanIssue.Gone;
        }

        if (string.Equals(story.IterationPath, item.Story.Path, StringComparison.OrdinalIgnoreCase))
        {
            return PlanIssue.None;
        }

        if (item.IsMove && string.Equals(story.IterationPath, item.Target.Path, StringComparison.OrdinalIgnoreCase))
        {
            // Some of its open tasks and bugs may still be behind: then there is something left to send.
            var split = Split(list, item.Id, item.Target);
            return split.Follow.Count == 0 && !item.IsPlaced ? PlanIssue.AlreadyThere : PlanIssue.None;
        }

        return PlanIssue.MovedElsewhere;
    }

    /// <summary>The one rule for what follows a story to <paramref name="target"/>: <see cref="MoveWorkItemToSprint.Split"/>.</summary>
    public static ChildSplit Split(BacklogList list, int storyId, PlanPlace target)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(target);
        return MoveWorkItemToSprint.Split(
            // A bug on the requirement level under a story is listed among the stories.
            new StoryChildren([.. list.Children.Concat(list.Stories).Where(c => c.ParentId == storyId && c.Id != storyId)], list.States),
            list.Backlog,
            TargetOf(target));
    }

    public static MoveTarget TargetOf(PlanPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return new MoveTarget(place.Name, place.Path, place.IsBacklog, string.Empty);
    }

    /// <summary>What a row and the review say about an issue; empty for none.</summary>
    public static string Words(PlanIssue issue, BacklogList list, PlanItem? item, WorkItemSnapshot? story)
    {
        ArgumentNullException.ThrowIfNull(list);
        return issue switch
        {
            PlanIssue.Gone => "closed, removed or moved away: not sent",
            PlanIssue.MovedElsewhere => $"moved by someone else to {MoveWorkItemToSprint.PlaceOf(story?.IterationPath, list.Backlog, list.Sprints)}: move it again to decide",
            PlanIssue.AlreadyThere => $"already in {item?.Target.Words}",
            PlanIssue.TargetClosed => item is { IsMove: false }
                ? $"{item.Target.Name} is over, so its order is not changed: take the change out of the plan"
                : $"{item?.Target.Name} can take no stories any more: move it somewhere else",
            PlanIssue.PlaceLost => "the stories it was placed between are gone: place it again",
            PlanIssue.None => string.Empty,
        };
    }

    /// <summary>The finished sprint and its unfinished stories added to what the Backlog view read.</summary>
    public static BacklogList Merge(BacklogList open, BacklogList? finished)
    {
        ArgumentNullException.ThrowIfNull(open);
        if (finished is null)
        {
            return open;
        }

        // A requirement-level item (a bug, say) under an open story is that story's child in one read and a story of its
        // own sprint in the other: it is listed as a story, as when one read finds it both ways.
        var listed = open.Stories.Select(s => s.Id).ToHashSet();
        var more = finished.Stories.Where(s => !listed.Contains(s.Id)).ToList();
        var stories = WithRanked(open.Stories, more);
        var all = stories.Select(s => s.Id).ToHashSet();
        var children = open.Children.Where(c => !all.Contains(c.Id)).ToList();
        var held = all.Concat(children.Select(c => c.Id)).ToHashSet();
        return open with
        {
            Stories = stories,
            Children = [.. children, .. finished.Children.Where(c => !held.Contains(c.Id))],
            States = [.. open.States, .. finished.States.Where(s => !open.States.Any(o => string.Equals(o.Type, s.Type, StringComparison.OrdinalIgnoreCase)))],
            Parents = [.. open.ParentItems, .. finished.ParentItems.Where(p => !held.Contains(p.Id))],
            ChildrenMayHaveMore = open.ChildrenMayHaveMore || finished.ChildrenMayHaveMore,
        };
    }

    // Both reads are in backlog order: the finished sprint's stories go in among the open ones by their rank.
    private static List<WorkItemSnapshot> WithRanked(IReadOnlyList<WorkItemSnapshot> open, IReadOnlyList<WorkItemSnapshot> more)
    {
        var result = open.ToList();
        foreach (var story in more)
        {
            var rank = story.Order ?? double.PositiveInfinity;
            var at = result.FindIndex(s => (s.Order ?? double.PositiveInfinity) is var other && (other > rank || (other == rank && s.Id > story.Id)));
            result.Insert(at < 0 ? result.Count : at, story);
        }

        return result;
    }
}
