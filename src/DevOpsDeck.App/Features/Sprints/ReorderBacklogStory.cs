using System.Globalization;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>One story's new place, from the move that made it until a read shows it.</summary>
internal sealed class OrderChange
{
    public required int Id { get; init; }

    /// <summary><c>User Story 4165</c>.</summary>
    public required string Name { get; init; }

    public required string GroupKey { get; init; }

    /// <summary>The sprint, for a sprint's group; null on the backlog.</summary>
    public Guid? IterationId { get; init; }

    public string? IterationPath { get; init; }

    /// <summary>Its parent: as read just before the move was sent, once it was.</summary>
    public required int ParentId { get; set; }

    /// <summary>Its group's order as the move was made in, with our moves before it: ids of what has a place.</summary>
    public required IReadOnlyList<int> Before { get; set; }

    /// <summary>The same order with this move made.</summary>
    public required IReadOnlyList<int> After { get; set; }

    public int FromIndex => WasUnplaced ? After.Count - 1 : Before.ToList().IndexOf(Id);

    public StoryNeighbours From => BacklogOrder.NeighboursOf(Before, Id);

    public int ToIndex => After.ToList().IndexOf(Id);

    public StoryNeighbours To => BacklogOrder.NeighboursOf(After, Id);

    public int Count => After.Count;

    /// <summary>The move it was made after was not made, and it cannot be made without it.</summary>
    public string? Lost { get; private set; }

    /// <summary>It had no place in the order before. The app cannot take a place away again, so this move asks first.</summary>
    public bool WasUnplaced { get; init; }

    /// <summary>It waits for the answer in its dialog (or for the dialog): nothing to send before that.</summary>
    public bool IsUnanswered { get; set; }

    /// <summary>Its dialog has been opened, and says where it goes: a further move cannot change that behind it.</summary>
    public bool IsAsked { get; set; }

    /// <summary>The action's name, one of <see cref="DirectActions.Names"/>.</summary>
    public string Action { get; set; } = ReorderBacklogStory.Up;

    public bool IsUndo { get; init; }

    /// <summary>No further press changes it: it waits to be sent, or is being sent.</summary>
    public bool IsSealed { get; set; }

    /// <summary>Set once Azure DevOps accepted it: a read numbered above this shows it.</summary>
    public long? SentAfter { get; set; }

    /// <summary>The first move of item <paramref name="id"/> of <paramref name="list"/>, from its place in <paramref name="order"/>.</summary>
    public static OrderChange Of(BacklogList list, StoryOrder order, int id, IReadOnlyList<int> after)
    {
        var story = list.Stories.First(s => s.Id == id);
        var sprint = list.Sprints.FirstOrDefault(s => BacklogRules.KeyOf(s) == order.Key);
        return new()
        {
            Id = id,
            Name = story.Name,
            GroupKey = order.Key,
            IterationId = sprint?.Id,
            IterationPath = sprint?.Path,
            ParentId = story.ParentId ?? 0,
            Before = order.IsUnplaced ? [.. order.Ids.Where(i => i != id)] : order.Ids,
            After = after,
            WasUnplaced = order.IsUnplaced,
            IsUnanswered = order.IsUnplaced,
        };
    }

    /// <summary>
    /// Makes this move again on <paramref name="before"/>, the order without <paramref name="gone"/>: first or last if it was,
    /// else beside the nearest item it passed. False when the item is not in that order.
    /// </summary>
    public bool Rework(IReadOnlyList<int> before, OrderChange gone)
    {
        if (!WasUnplaced && !before.Contains(Id))
        {
            // It is taken back when its turn comes; until then it moves nothing.
            Lost = gone.Name;
            (Before, After) = (before, before);
            return false;
        }

        var others = before.Where(i => i != Id).ToList();
        var known = After.Where(i => i == Id || (i != gone.Id && others.Contains(i))).ToList();
        var (previous, next) = BacklogOrder.NeighboursOf(known, Id);
        var at = ToIndex == 0 ? 0
            : ToIndex == Count - 1 ? others.Count
            : next != 0 && (previous == 0 || ToIndex < FromIndex) ? others.IndexOf(next)
            : others.IndexOf(previous) + 1;
        (Before, After) = (before, BacklogOrder.Moved(before, Id, at));
        return true;
    }

    /// <summary>The move back: its Undo, and Undo's own Undo.</summary>
    public OrderChange Reverse() => new()
    {
        Id = Id,
        Name = Name,
        GroupKey = GroupKey,
        IterationId = IterationId,
        IterationPath = IterationPath,
        ParentId = ParentId,
        Before = After,
        After = Before,
        Action = IsUndo ? (FromIndex > ToIndex ? ReorderBacklogStory.Down : ReorderBacklogStory.Up) : ReorderBacklogStory.Restore,
        IsUndo = !IsUndo,
        IsSealed = true,
    };
}

/// <summary>
/// Rearranging the backlog: one story moved between two others of its group, sent without a dialog with Undo. The
/// backlog's stories go to Reorder Backlog Work Items, a sprint's to Reorder Iteration
/// Work Items. Only the order changes. Undo sends the story back between the neighbours it had; it cannot restore the
/// order field's old value, only the place. An item that had no place is asked about first and has no Undo
/// (<see cref="Placement"/>).
/// </summary>
internal static class ReorderBacklogStory
{
    public const string Up = "move-up";

    public const string Down = "move-down";

    public const string Top = "move-top";

    public const string Bottom = "move-bottom";

    /// <summary>Undo's name: it has no button or key of its own.</summary>
    public const string Restore = "restore-order";

    /// <summary>The name of a move to an end; null for one place, whose name follows from where it ends up.</summary>
    public static string? EndName(int step) => step switch
    {
        BacklogOrder.Top => Top,
        BacklogOrder.Bottom => Bottom,
        _ => null,
    };

    public static ReorderOperation Operation(OrderChange change) =>
        new([change.Id], change.ParentId, change.To.PreviousId, change.To.NextId, change.IterationPath);

    public static ActionRequest Create(ActiveConnection connection, OrderChange change, Func<CancellationToken, Task> send, Func<ActionRequest> undo)
    {
        return ActionRequest.ForDirectWrite(
            change.Action,
            BacklogOrder.Notice(change.Name, change.FromIndex, change.ToIndex, change.Count, change.IsUndo),
            Request(connection, Operation(change), change.IterationId),
            string.Create(CultureInfo.InvariantCulture, $"{change.Name}"),
            send,
            undo);
    }

    /// <summary>
    /// The first place of an item that had none: confirmed, since "no place" cannot be sent back. The dialog says where it
    /// goes, by the names in <paramref name="stories"/>.
    /// </summary>
    public static ActionRequest Placement(
        ActiveConnection connection, OrderChange change, IReadOnlyList<WorkItemSnapshot> stories, Func<CancellationToken, Task> send)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(stories);
        string Named(int id) => stories.FirstOrDefault(s => s.Id == id) is { } item
            ? $"{item.Name} ({item.Title})"
            : id.ToString(CultureInfo.InvariantCulture);
        var where = change.To switch
        {
            { PreviousId: 0, NextId: 0 } => "It gets the first place: no other item here has one yet.",
            { PreviousId: 0, NextId: var next } => $"It goes first, before {Named(next)}.",
            { PreviousId: var previous, NextId: 0 } => $"It goes last of those that have a place, after {Named(previous)}.",
            var (previous, next) => $"It goes between {Named(previous)} and {Named(next)}.",
        };
        return ActionRequest.ForWrite(
            $"Give {change.Name} a place in the backlog?",
            $"{where} Everyone in the team sees the new order. The app cannot take the place away again, so there is no Undo; you can still move the item.",
            Request(connection, Operation(change), change.IterationId),
            stories.FirstOrDefault(s => s.Id == change.Id)?.Title ?? change.Name,
            "Give it a place",
            send) with
        {
            Name = change.Action,
            SuccessMessage = string.Create(CultureInfo.InvariantCulture, $"Placed {change.Name}, now {change.ToIndex + 1} of {change.Count}."),
        };
    }

    /// <summary>What is said when the read after an accepted placement shows no place.</summary>
    public static string StillUnplaced(string name) =>
        $"Azure DevOps accepted the place of {name} but gave it none: it is still not placed. Try again, or place it in Azure DevOps.";

    /// <summary>The request that sends an order: a sprint's own, or the backlog's without <paramref name="sprint"/>.</summary>
    public static WriteRequest Request(ActiveConnection connection, ReorderOperation operation, Guid? sprint)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var path = sprint is { } iteration
            ? WorkClient.IterationReorderPath(connection.Project, connection.Team, iteration)
            : WorkClient.ReorderPath(connection.Project, connection.Team);
        return WriteRequest.Json(connection.Http, "PATCH", path, operation, AdoJsonContext.Default.ReorderOperation);
    }

    /// <summary>Sends what <see cref="Request"/> describes.</summary>
    public static Task SendAsync(ActiveConnection connection, ReorderOperation operation, Guid? sprint, CancellationToken cancellationToken) =>
        sprint is { } iteration
            ? connection.Work.ReorderIterationAsync(connection.Project, connection.Team, iteration, operation, cancellationToken)
            : connection.Work.ReorderAsync(connection.Project, connection.Team, operation, cancellationToken);

    /// <summary>
    /// What a failure says. A refusal (a 4xx, or a sign-in page) changed nothing; anything else (no answer, a 5xx) may
    /// have been processed, so that is not claimed.
    /// </summary>
    public static string Failure(string name, AdoApiException error) =>
        !error.WriteMayHaveArrived
            ? $"{name} was not moved. {error.Message}"
            : $"It is not known whether {name} was moved. {error.Message} The list is read again.";
}
