using System.Globalization;
using System.Net;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>The order request of one placed story: between which stories, and in which sprint (null: the backlog).</summary>
public sealed record PlanOrderStep(ReorderOperation Operation, Guid? SprintId, PlanPlace Place);

/// <summary>What one drafted story sends.</summary>
/// <param name="Item">The draft's record, to check it still stands when its turn comes.</param>
/// <param name="Story">As read for the review: its revision is the one tested.</param>
/// <param name="Children">The open tasks and bugs that go along, in the order sent (before the story).</param>
/// <param name="Stays">How many closed tasks and bugs stay.</param>
/// <param name="MovesStory">Whether the story itself is sent (false: it is already there, or only its order changes).</param>
/// <param name="Order">The order request, or null when the user did not place it.</param>
/// <param name="NotPlaced">Why a placed story cannot be given its place, or null.</param>
/// <param name="From">Where it is now, in words.</param>
/// <param name="Place">Where it was put, in words: <c>placed first</c>, or null.</param>
/// <param name="Split">What the move does with its tasks and bugs; null when only its order changes.</param>
public sealed record PlanSendItem(
    PlanItem Item,
    WorkItemSnapshot Story,
    IReadOnlyList<WorkItemSnapshot> Children,
    int Stays,
    bool MovesStory,
    PlanOrderStep? Order,
    string? NotPlaced,
    string From,
    string? Place,
    ChildSplit? Split = null);

/// <summary>A drafted story the send leaves out, and why.</summary>
/// <param name="Name">How it is named.</param>
/// <param name="Why">Why, in words.</param>
/// <param name="Done">The item to take out of the plan because there is nothing left to do for it; null keeps it.</param>
public sealed record PlanLeftOut(string Name, string Why, int? Done = null);

/// <summary>What Review and send shows and sends.</summary>
public sealed record PlanReview(IReadOnlyList<PlanSendItem> Items, IReadOnlyList<PlanLeftOut> LeftOut);

/// <summary>
/// The plan's write: each story's open tasks and bugs, then the story, each as Move to sprint sends it (a revision test,
/// then the iteration path), and then an order request for each story the user placed. Only what the review showed is
/// sent, or nothing of it. Never a batch: a refused story does not stop the others; after a failure inside a story,
/// nothing more of that story is sent.
/// </summary>
public static class PlanSend
{
    /// <summary>The action's name, as the log writes it.</summary>
    public const string ActionName = "send-plan";

    /// <summary>What the review shows, from the lists as read for it.</summary>
    public static PlanReview Build(BacklogList list, IReadOnlyList<PlanPlace> places, PlanDraft draft)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(draft);
        var items = new List<PlanSendItem>();
        var leftOut = new List<PlanLeftOut>();
        var byId = list.Stories.ToDictionary(s => s.Id);
        foreach (var item in draft.Items)
        {
            var story = byId.GetValueOrDefault(item.Id);
            var issue = PlanRules.Check(list, places, item, story);
            if (issue != PlanIssue.None)
            {
                leftOut.Add(new PlanLeftOut(item.Name, PlanRules.Words(issue, list, item, story), issue == PlanIssue.AlreadyThere ? item.Id : null));
                continue;
            }

            IReadOnlyList<WorkItemSnapshot> children = [];
            var stays = 0;
            var movesStory = false;
            ChildSplit? split = null;
            if (item.IsMove)
            {
                split = PlanRules.Split(list, item.Id, item.Target);

                // What goes there anyway, by itself or by the plan, is not said to stay behind.
                split = split with
                {
                    OwnItems = [.. split.OwnItemsList.Where(own => draft.Find(own.Id)?.Target.Key != item.Target.Key
                        && !string.Equals(own.IterationPath, item.Target.Path, StringComparison.OrdinalIgnoreCase))],
                };
                children = split.Follow;
                stays = split.Stay.Count;
                movesStory = !string.Equals(story!.IterationPath, item.Target.Path, StringComparison.OrdinalIgnoreCase);
            }

            var from = PlanRules.PlaceWords(list, places, story!.IterationPath);
            items.Add(new PlanSendItem(item, story, children, stays, movesStory, null, null, from, null, split));
        }

        return new PlanReview(WithOrder(list, places, draft, items, leftOut), leftOut);
    }

    /// <summary>The requests of the review, in the order they are sent.</summary>
    public static IReadOnlyList<WriteRequest> Requests(ActiveConnection connection, PlanReview review)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(review);
        var requests = new List<WriteRequest>();
        foreach (var item in review.Items)
        {
            foreach (var child in item.Children)
            {
                requests.Add(MoveRequest(connection, child, item.Item.Target));
            }

            if (item.MovesStory)
            {
                requests.Add(MoveRequest(connection, item.Story, item.Item.Target));
            }
        }

        requests.AddRange(Ordered(review).Select(i => ReorderBacklogStory.Request(connection, i.Order!.Operation, i.Order.SprintId)));
        return requests;
    }

    /// <summary>
    /// Sends the review's requests. Sent stories leave the draft; the others stay, and the message says which and why.
    /// </summary>
    /// <param name="connection">The connection the review was read with.</param>
    /// <param name="review">What was shown.</param>
    /// <param name="draft">The draft: a story changed or dropped since is not sent.</param>
    /// <param name="isCurrent">Whether the connection is still the one the app uses.</param>
    /// <param name="readAgain">Reads the lists again, before the first order request.</param>
    /// <param name="moved">Told each item Azure DevOps accepted, with its new revision.</param>
    /// <param name="ordered">Told each order it accepted: the place and its ids as they now stand.</param>
    /// <param name="requesting">Told before each change is sent, with what it changes, to show how far the send has come.</param>
    /// <param name="cancellationToken">Cancels what is not sent yet.</param>
    /// <returns>The sentences of the notice, and whether everything was sent.</returns>
    public static async Task<(string Message, bool AllSent)> SendAsync(
        ActiveConnection connection,
        PlanReview review,
        PlanDraft draft,
        Func<bool> isCurrent,
        Func<CancellationToken, Task<BacklogList>> readAgain,
        Action<IReadOnlyList<MovedItem>> moved,
        Action<PlanOrderStep> ordered,
        Action<string> requesting,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(review);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(isCurrent);
        ArgumentNullException.ThrowIfNull(readAgain);
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(ordered);
        ArgumentNullException.ThrowIfNull(requesting);
        var movedIds = new List<int>();
        var placedIds = new List<int>();
        var arrived = new List<PlanSendItem>();
        var sentItems = new List<MovedItem>();
        var notMoved = new List<(int Id, string Why)>();
        var notPlaced = new List<(int Id, string Why)>();
        var unsent = new List<int>();

        // Sent, or being sent, with no answer: they may or may not have arrived.
        var notKnown = new List<(int Id, string Why)>();
        var cancelled = false;

        // What ends the whole send (Azure DevOps takes no more requests now, or cannot be reached), in its words.
        string? stopped = null;

        foreach (var item in review.Items)
        {
            if (item.Children.Count == 0 && !item.MovesStory)
            {
                arrived.Add(item);
                continue;
            }

            if (stopped is not null)
            {
                unsent.Add(item.Item.Id);
                continue;
            }

            var done = new List<MovedItem>();
            string? why = null;
            var unanswered = false;

            // The item whose own request failed; null when the story stopped before a request.
            WorkItemSnapshot? failed = null;
            foreach (var work in item.MovesStory ? item.Children.Append(item.Story) : item.Children)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    why = "sending was cancelled";
                }
                else if (!isCurrent())
                {
                    why = "the connection changed";
                }
                else if (draft.Find(item.Item.Id) != item.Item)
                {
                    why = "you changed it in the plan while it was being sent";
                }

                if (why is not null)
                {
                    break;
                }

                requesting($"{work.Type} {Number(work.Id)}");
                try
                {
                    var answer = await connection.WorkItems.UpdateAsync(
                        work.Id, WorkItemsClient.IterationPatch(work.Rev, item.Item.Target.Path), cancellationToken);
                    var result = new MovedItem(work.Id, item.Item.Target.Path, answer.Rev);
                    done.Add(result);
                    moved([result]);
                }
                catch (AdoApiException ex) when (StopsSending(ex))
                {
                    stopped = ex.Message;
                    why = "sending stopped";
                }
                catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.Network && ex.NothingWasSent)
                {
                    stopped = ex.Message;
                    why = "sending stopped";
                }
                catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.Network)
                {
                    // The next request would wait as long for nothing.
                    stopped = ex.Message;
                    unanswered = true;
                    why = "Azure DevOps did not answer, so it may or may not have been moved: review again to see";
                }
                catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
                {
                    why = await RefusalAsync(connection, work, ex, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    unanswered = true;
                    why = "sending was cancelled before Azure DevOps answered, so it may or may not have been moved";
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Whatever else went wrong, the request may have arrived: the report and the draft's clean-up still run.
                    unanswered = true;
                    why = "Azure DevOps gave no usable answer, so it may or may not have been moved: review again to see";
                }

                if (why is not null)
                {
                    failed = work;
                    break;
                }
            }

            // A task or bug is named: the report names the story.
            if (failed is not null && failed.Id != item.Story.Id)
            {
                why = $"{failed.Type} {Number(failed.Id)}: {why}";
            }

            sentItems.AddRange(done);
            if (why is null)
            {
                movedIds.Add(item.Item.Id);
                arrived.Add(item);
            }
            else if (stopped is not null && done.Count == 0 && !unanswered)
            {
                unsent.Add(item.Item.Id);
            }
            else
            {
                if (done.Count > 0)
                {
                    why += $" ({Ids([.. done.Select(d => d.Id)])} {(done.Count == 1 ? "was" : "were")} moved first)";
                }

                (unanswered ? notKnown : notMoved).Add((item.Item.Id, why));
            }
        }

        // What the review already said would not be placed: it is said again, and is no failure.
        var asReviewed = 0;
        foreach (var item in arrived)
        {
            if (item.Item.IsPlaced && item.Order is null && item.NotPlaced is { } reason)
            {
                notPlaced.Add((item.Item.Id, reason));
                asReviewed++;
            }
        }

        var ordering = arrived.Where(i => i.Order is not null).ToList();
        BacklogList? fresh = null;
        var unread = false;
        if (ordering.Count > 0 && stopped is null && !cancellationToken.IsCancellationRequested && isCurrent())
        {
            try
            {
                fresh = await readAgain(cancellationToken);
            }
            catch (AdoApiException ex) when (StopsSending(ex) || ex.Kind == AdoErrorKind.Network)
            {
                stopped = ex.Message;
                unread = true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                unread = true;
            }
        }

        // The stories no order can be sent next to: those that did not get where they were going.
        var notThere = notMoved.Select(n => n.Id).Concat(unsent).ToDictionary(id => id, _ => "was not moved");
        foreach (var (id, _) in notKnown)
        {
            notThere[id] = "is not known to have moved";
        }

        var notKnownPlaced = new List<(int Id, string Why)>();
        var placed = new HashSet<int>();

        // The stories as they stand while the orders are sent: each accepted order moves one.
        var standing = fresh is null ? [] : WithSent(fresh, sentItems).Stories;
        foreach (var item in Ordered(review).Where(ordering.Contains))
        {
            var step = item.Order!;
            var operation = step.Operation;
            string? why = null;
            var unanswered = false;
            var neighbour = new[] { operation.PreviousId, operation.NextId }.FirstOrDefault(notThere.ContainsKey);
            try
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    why = "sending was cancelled";
                }
                else if (stopped is not null)
                {
                    if (!movedIds.Contains(item.Item.Id))
                    {
                        unsent.Add(item.Item.Id);
                        notThere[item.Item.Id] = "was not placed";
                        continue;
                    }

                    why = "sending stopped";
                }
                else if (unread)
                {
                    why = "the list could not be read";
                }
                else if (!isCurrent() || draft.Find(item.Item.Id) != item.Item || fresh is null)
                {
                    why = "the plan or the connection changed while it was being sent";
                }
                else if (neighbour != 0)
                {
                    why = $"it was to be placed next to {Number(neighbour)}, which {notThere[neighbour]}";
                }
                else
                {
                    // The stories just moved are there, also when the read does not show it yet.
                    var there = PlanRules.Server(fresh with { Stories = standing }, step.Place).ToList();
                    var previous = there.IndexOf(operation.PreviousId);
                    var next = there.IndexOf(operation.NextId);
                    if (!there.Contains(item.Item.Id)
                        || (operation.PreviousId != 0 && previous < 0)
                        || (operation.NextId != 0 && next < 0))
                    {
                        why = "the stories it was placed between are gone";
                    }
                    else if (operation.PreviousId != 0 && operation.NextId != 0 && previous > next)
                    {
                        why = "the stories it was placed between have changed places";
                    }
                    else
                    {
                        // The parent from the read made for ordering: the one the review read could put an old parent back.
                        // The same read named its project: another one, or none, is not placed.
                        var story = standing.First(s => s.Id == item.Item.Id);
                        if (await connection.WorkItems.IsOwnProjectAsync(story.Project, cancellationToken))
                        {
                            requesting($"the new place of {item.Item.Name}");
                            await ReorderBacklogStory.SendAsync(connection, operation with { ParentId = story.ParentId ?? 0 }, step.SprintId, cancellationToken);
                        }
                        else
                        {
                            why = WorkItemRules.NotOwnReason(story.Project).TrimEnd('.');
                        }
                    }
                }
            }
            catch (AdoApiException ex) when (StopsSending(ex))
            {
                stopped = ex.Message;
                why = "sending stopped";
            }
            catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.Network)
            {
                stopped = ex.Message;
                unanswered = true;
                why = "Azure DevOps did not answer";
            }
            catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
            {
                why = $"Azure DevOps refused the new place ({Said(ex)})";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                unanswered = true;
                why = "sending was cancelled before Azure DevOps answered";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                unanswered = true;
                why = "Azure DevOps gave no usable answer";
            }

            if (why is null)
            {
                placed.Add(item.Item.Id);
                placedIds.Add(item.Item.Id);
                standing = BacklogOrder.Place(standing, item.Item.Id, new StoryNeighbours(operation.PreviousId, operation.NextId));
                ordered(step);
            }
            else
            {
                (unanswered ? notKnownPlaced : notPlaced).Add((item.Item.Id, why));
                notThere[item.Item.Id] = unanswered ? "is not known to have been placed" : "was not placed";
            }
        }

        // The draft keeps what is still to be done.
        using (draft.Batch())
        {
            foreach (var item in arrived)
            {
                if (draft.Find(item.Item.Id) != item.Item || unsent.Contains(item.Item.Id))
                {
                    continue;
                }

                if (!item.Item.IsPlaced || placed.Contains(item.Item.Id) || (item.Order is null && item.NotPlaced is null))
                {
                    draft.Leave(item.Item.Id);
                }
                else if (item.Item.IsMove)
                {
                    draft.Arrived(item.Item.Id, item.Item.Target.Path);
                }
            }
        }

        var sentences = new List<string>();
        if (movedIds.Count > 0)
        {
            sentences.Add($"Moved {Ids(movedIds)}.");
        }

        var onlyPlaced = placedIds.Where(id => !movedIds.Contains(id)).ToList();
        if (onlyPlaced.Count > 0)
        {
            sentences.Add($"Placed {Ids(onlyPlaced)}.");
        }

        sentences.AddRange(notMoved.Select(n => $"Not moved: {Number(n.Id)}, {n.Why}."));

        sentences.AddRange(notKnown.Select(n => $"Not known: {Number(n.Id)}, {n.Why}."));
        sentences.AddRange(notKnownPlaced.Select(n =>
            $"Not known: {Number(n.Id)}{(movedIds.Contains(n.Id) ? " was moved, but" : string.Empty)} may or may not have been placed: {n.Why}."));

        // Each reason once, however many stories it holds for.
        foreach (var group in notPlaced.GroupBy(n => (n.Why, Moved: movedIds.Contains(n.Id))))
        {
            List<int> ids = [.. group.Select(n => n.Id)];
            var were = ids.Count == 1 ? "was" : "were";
            sentences.Add(group.Key.Moved
                ? $"{Ids(ids)} {were} moved but not placed: {group.Key.Why}."
                : $"{Ids(ids)} {were} not placed: {group.Key.Why}.");
        }

        if (stopped is not null)
        {
            sentences.Add($"Sending stopped: {stopped}{(unsent.Count > 0 ? $" Not sent: {Ids(unsent)}." : string.Empty)}");
        }

        sentences.AddRange(review.LeftOut.Where(l => l.Done is null).Select(l => $"Not sent: {l.Name}, {l.Why}."));
        sentences.AddRange(review.LeftOut.Where(l => l.Done is not null).Select(l => $"Taken out of your plan: {l.Name}, {l.Why}."));
        var open = notMoved.Count + notKnown.Count + notPlaced.Count - asReviewed + notKnownPlaced.Count + unsent.Count;
        var all = open == 0 && !cancelled && stopped is null;
        var kept = open + asReviewed + review.LeftOut.Count(l => l.Done is null);
        if (kept > 0)
        {
            sentences.Add(kept == 1 ? "It is still in your plan." : "They are still in your plan.");
        }

        return (string.Join(" ", sentences), all);
    }

    /// <summary><c>4166</c>, <c>4166 and 4165</c>, <c>4166, 4165 and 4173</c>.</summary>
    public static string Ids(IReadOnlyList<int> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return WordText.Join([.. ids.Select(Number)]);
    }

    private static string Number(int id) => id.ToString(CultureInfo.InvariantCulture);

    // Every further request would get the same answer.
    private static bool StopsSending(AdoApiException error) =>
        error.Kind is AdoErrorKind.RateLimited or AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired;

    // A failed revision test says the item was changed; so does a revision that is another one when read again. Else the
    // process or a permission refused it, in Azure DevOps's words.
    private static async Task<string> RefusalAsync(ActiveConnection connection, WorkItemSnapshot work, AdoApiException refusal, CancellationToken cancellationToken)
    {
        const string Changed = "someone changed it while you planned";
        if (refusal.NothingWasSent)
        {
            return refusal.Message.TrimEnd('.');
        }

        if (refusal.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
        {
            return Changed;
        }

        try
        {
            var read = await connection.WorkItems.GetBatchAsync([work.Id], ["System.Rev"], cancellationToken);
            if (read.FirstOrDefault(i => i.Id == work.Id) is { } now && now.Rev != work.Rev)
            {
                return Changed;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // It cannot be told: the refusal is said as it came.
        }

        return $"Azure DevOps refused the move ({Said(refusal)})";
    }

    // Azure DevOps's own words for a refusal, else the status.
    private static string Said(AdoApiException refusal) =>
        refusal.ServerMessage?.TrimEnd('.', ' ') ?? $"HTTP {((int?)refusal.StatusCode)?.ToString(CultureInfo.InvariantCulture)}";

    private static BacklogList WithSent(BacklogList list, IReadOnlyList<MovedItem> sent)
    {
        var paths = sent.ToDictionary(m => m.Id);
        return list with
        {
            Stories = [.. list.Stories.Select(s => paths.TryGetValue(s.Id, out var m) ? s with { IterationPath = m.IterationPath, Rev = m.Rev } : s)],
        };
    }

    // The order requests in the order they are sent: place by place, top to bottom.
    private static IEnumerable<PlanSendItem> Ordered(PlanReview review) =>
        review.Items.Where(i => i.Order is not null)
            .GroupBy(i => i.Order!.Place.Key)
            .SelectMany(g => g);

    private static WriteRequest MoveRequest(ActiveConnection connection, WorkItemSnapshot work, PlanPlace target) =>
        WorkItemPatch.Request(connection, work.Id, WorkItemsClient.IterationPatch(work.Rev, target.Path));

    // Gives each placed story its order request, computed against the list as read, and sorts the items by place and by
    // where they end up in it, so each request is sent after the one for the story above it.
    private static List<PlanSendItem> WithOrder(
        BacklogList list, IReadOnlyList<PlanPlace> places, PlanDraft draft, List<PlanSendItem> items, List<PlanLeftOut> leftOut)
    {
        var result = new List<PlanSendItem>();
        foreach (var group in items.GroupBy(i => i.Item.Target.Key))
        {
            var place = group.First().Item.Target;
            var (ids, lost) = PlanRules.Ids(list, places, draft, place);
            var server = PlanRules.Server(list, place).ToHashSet();
            var sending = group.Select(i => i.Item.Id).ToHashSet();

            // Only what will be there once it is sent: a story left out that is not there yet is no neighbour.
            var there = ids.Where(id => server.Contains(id) || sending.Contains(id)).ToList();
            var placed = draft.Items.Where(i => i.IsPlaced && i.Target.Key == place.Key).Select(i => i.Id).ToHashSet();
            foreach (var item in group.OrderBy(i => there.IndexOf(i.Item.Id)))
            {
                if (!item.Item.IsPlaced)
                {
                    result.Add(item);
                    continue;
                }

                var at = there.IndexOf(item.Item.Id);
                string? why = lost.Contains(item.Item.Id) ? "the stories it was placed between are gone"
                    : list.MayHaveMore ? "the list is too long to order here"
                    : !LoadWorkItems.IsPlainReferenceName(list.Backlog.OrderField) ? "the team's backlog has no order field"
                    : !list.Backlog.IsRequirement(item.Story.Type) ? $"{item.Story.Type} is not on the backlog level"
                    : null;
                var previous = at > 0 ? there[at - 1] : 0;
                var next = there.Skip(at + 1).FirstOrDefault(id => !placed.Contains(id));
                if (why is not null || (previous == 0 && next == 0))
                {
                    // Alone in its place: there is no order to send.
                    if (why is null && !item.MovesStory && item.Children.Count == 0)
                    {
                        leftOut.Add(new PlanLeftOut(item.Item.Name, "it is alone there: there is no order to change"));
                        continue;
                    }

                    result.Add(item with { NotPlaced = why });
                    continue;
                }

                var position = at == 0 ? "placed first"
                    : at == there.Count - 1 ? "placed last"
                    : $"placed after {Number(previous)}";
                var operation = new ReorderOperation(
                    [item.Item.Id], item.Story.ParentId ?? 0, previous, next, place.IsBacklog ? null : place.Path);
                result.Add(item with { Order = new PlanOrderStep(operation, place.SprintId, place), Place = position });
            }
        }

        return result;
    }
}
