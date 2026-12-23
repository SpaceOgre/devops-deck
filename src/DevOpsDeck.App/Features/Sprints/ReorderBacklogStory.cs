using System.Globalization;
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

    public required int FromIndex { get; init; }

    public required StoryNeighbours From { get; init; }

    public int ToIndex { get; set; }

    public required StoryNeighbours To { get; set; }

    public required int Count { get; init; }

    /// <summary>It had no place in the order before: the way back is the end of the list, never no place.</summary>
    public bool WasUnplaced { get; init; }

    /// <summary>The action's name, one of <see cref="DirectActions.Names"/>.</summary>
    public string Action { get; set; } = ReorderBacklogStory.Up;

    public bool IsUndo { get; init; }

    /// <summary>No further press changes it: it waits to be sent, or is being sent.</summary>
    public bool IsSealed { get; set; }

    /// <summary>Set once Azure DevOps accepted it: a read numbered above this shows it.</summary>
    public long? SentAfter { get; set; }

    /// <summary>The move back: its Undo, and Undo's own Undo.</summary>
    public OrderChange Reverse() => new()
    {
        Id = Id,
        Name = Name,
        GroupKey = GroupKey,
        IterationId = IterationId,
        IterationPath = IterationPath,
        ParentId = ParentId,
        FromIndex = ToIndex,
        From = To,
        ToIndex = FromIndex,
        To = From,
        Count = Count,
        Action = IsUndo ? (FromIndex > ToIndex ? ReorderBacklogStory.Down : ReorderBacklogStory.Up) : ReorderBacklogStory.Restore,
        IsUndo = !IsUndo,
        IsSealed = true,
    };
}

/// <summary>
/// Rearranging the backlog: one story moved between two others of its group, sent without a dialog with Undo. The
/// backlog's stories go to Reorder Backlog Work Items, a sprint's to Reorder Iteration
/// Work Items. Only the order changes. Undo sends the story back between the neighbours it had; it cannot restore the
/// order field's old value, only the place.
/// </summary>
internal static class ReorderBacklogStory
{
    public const string Up = "move-up";

    public const string Down = "move-down";

    public const string Top = "move-top";

    public const string Bottom = "move-bottom";

    /// <summary>Undo's name: it has no button or key of its own.</summary>
    public const string Restore = "restore-order";

    public static ReorderOperation Operation(OrderChange change) =>
        new([change.Id], change.ParentId, change.To.PreviousId, change.To.NextId, change.IterationPath);

    public static ActionRequest Create(ActiveConnection connection, OrderChange change, Func<CancellationToken, Task> send, Func<ActionRequest> undo)
    {
        return ActionRequest.ForDirectWrite(
            change.Action,
            BacklogOrder.Notice(change.Name, change.FromIndex, change.ToIndex, change.Count, change.IsUndo, change.WasUnplaced),
            Request(connection, Operation(change), change.IterationId),
            string.Create(CultureInfo.InvariantCulture, $"{change.Name}"),
            send,
            undo);
    }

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
