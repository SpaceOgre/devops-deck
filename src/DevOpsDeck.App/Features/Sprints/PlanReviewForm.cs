using System.Globalization;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>One story of the review.</summary>
/// <param name="Person">Who it is assigned to, or null.</param>
/// <param name="Title">Its id and title.</param>
/// <param name="Detail">Who has it, where it comes from and its place, in words.</param>
/// <param name="Children">The open tasks and bugs that go along, one line each; one not where its story is says where.</param>
/// <param name="Notes">What does not come along, and what the app cannot tell, as Move to sprint's dialog says it.</param>
public sealed record PlanReviewLine(PersonKey? Person, string Title, string Detail, IReadOnlyList<string> Children, IReadOnlyList<string> Notes)
{
    public bool HasChildren => Children.Count > 0;

    /// <summary>What changed since the review before this one, or null.</summary>
    public string? Mark { get; init; }
}

/// <summary>The stories that go to one place.</summary>
public sealed record PlanReviewGroup(string Title, IReadOnlyList<PlanReviewLine> Lines)
{
    public string Count => Lines.Count.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// The review of Review and send: everything that will be sent, in plain words and grouped by where it goes, what is left
/// out and why, and the send itself. It has no choices: the send reads again, and when it would send anything else than
/// is shown, nothing is sent and a new review marks what changed.
/// </summary>
public sealed class PlanReviewForm : ActionForm
{
    private readonly PlanReview _review;
    private readonly IReadOnlyList<WriteRequest> _requests;
    private readonly Func<PlanReviewForm, CancellationToken, Task<string>> _send;
    private readonly bool _isAgain;

    public PlanReviewForm(
        PlanReview review,
        IReadOnlyList<WriteRequest> requests,
        BacklogList list,
        DateOnly today,
        Func<PlanReviewForm, CancellationToken, Task<string>> send,
        PlanReviewForm? before = null)
    {
        _review = review ?? throw new ArgumentNullException(nameof(review));
        _requests = requests ?? throw new ArgumentNullException(nameof(requests));
        _send = send ?? throw new ArgumentNullException(nameof(send));
        ArgumentNullException.ThrowIfNull(list);
        _isAgain = before is not null;
        var places = PlanRules.Places(list, today);
        Groups =
        [
            .. review.Items
                .GroupBy(i => (i.Item.Target.Key, i.Item.IsMove))
                .Select(g =>
                {
                    var place = g.First().Item.Target;
                    var title = !g.Key.IsMove ? $"New order in {place.Words}" : $"To {place.Words}";
                    return new PlanReviewGroup(title, [.. g.Select(i => Marked(Line(i, list, places), i, before, list, places))]);
                }),
        ];
        LeftOut = [.. review.LeftOut.Where(l => l.Done is null).Select(l => $"{l.Name}: {l.Why}.")];
        TakenOut = [.. review.LeftOut.Where(l => l.Done is not null).Select(l => $"{l.Name}: {l.Why}.")];
        if (before is not null)
        {
            var said = before.LeftOut.Concat(before.TakenOut).ToHashSet(StringComparer.Ordinal);
            LeftOut = [.. LeftOut.Select(l => said.Contains(l) ? l : $"{l} (new since you looked)")];
            TakenOut = [.. TakenOut.Select(l => said.Contains(l) ? l : $"{l} (new since you looked)")];
        }
    }

    public override string? Warning => _isAgain
        ? "Something changed since you looked, so nothing was sent. Look again: what changed is marked."
        : null;

    /// <summary>Whether <paramref name="requests"/> are exactly the ones shown.</summary>
    public bool Shows(IReadOnlyList<WriteRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        return requests.Select(Signature).SequenceEqual(_requests.Select(Signature), StringComparer.Ordinal);
    }

    private static string Signature(WriteRequest request) => $"{request.Method} {request.Uri} {request.Body}";

    // What a line of an earlier review says now that it did not say then.
    private static PlanReviewLine Marked(
        PlanReviewLine line, PlanSendItem item, PlanReviewForm? before, BacklogList list, IReadOnlyList<PlanPlace> places)
    {
        if (before is null)
        {
            return line;
        }

        if (before._review.Items.FirstOrDefault(i => i.Item.Id == item.Item.Id) is not { } was)
        {
            return line with { Mark = "New since you looked" };
        }

        var then = Line(was, list, places);
        var reads = then.Title != line.Title || then.Detail != line.Detail
            || !then.Children.SequenceEqual(line.Children) || !then.Notes.SequenceEqual(line.Notes);
        return reads ? line with { Mark = "Changed since you looked" }
            : Sent(was) != Sent(item) ? line with { Mark = "Edited in Azure DevOps since you looked" }
            : line;
    }

    // What of one story goes into its requests.
    private static string Sent(PlanSendItem item) => string.Join(
        ' ',
        item.Children.Append(item.Story).Select(i => $"{Number(i.Id)}:{Number(i.Rev)}")
            .Append(item.Order is { Operation: var order } ? $"{Number(order.ParentId)}/{Number(order.PreviousId)}/{Number(order.NextId)}" : "-"));

    public IReadOnlyList<PlanReviewGroup> Groups { get; }

    public IReadOnlyList<string> LeftOut { get; }

    public bool HasLeftOut => LeftOut.Count > 0;

    /// <summary>Those there was nothing left to do for: taken out of the plan.</summary>
    public IReadOnlyList<string> TakenOut { get; }

    public bool HasTakenOut => TakenOut.Count > 0;

    /// <summary><c>Move 4 stories?</c></summary>
    public string Title
    {
        get
        {
            var moves = _review.Items.Count(i => i.Item.IsMove);
            return moves > 0 ? $"Move {Stories(moves)}?" : $"Change the order of {Stories(_review.Items.Count)}?";
        }
    }

    /// <summary>What happens, in words.</summary>
    public string Consequence
    {
        get
        {
            var children = _review.Items.Sum(i => i.Children.Count);
            var stays = _review.Items.Sum(i => i.Stays);
            var placed = _review.Items.Count(i => i.Order is not null);
            var sentences = new List<string>();
            if (children > 0)
            {
                sentences.Add($"{Number(children)} open {(children == 1 ? "task or bug goes" : "tasks and bugs go")} with them.");
            }

            if (stays > 0)
            {
                sentences.Add($"Closed ones stay where they are ({Number(stays)}).");
            }

            if (placed > 0)
            {
                sentences.Add($"Then the order is sent for the {Stories(placed)} you placed.");
            }

            sentences.Add("Only the sprint and the order change: no state and no assignee. There is no Undo.");
            return string.Join(" ", sentences);
        }
    }

    public override IReadOnlyList<WriteRequest> Requests => _requests;

    public override string Subject => $"Plan · {Stories(_review.Items.Count)}";

    // The title and the groups already say it.
    public override string? ShownSubject => null;

    public override string? CancelText => "Back to the plan";

    // There is no Undo: only a click on Send, or Space on it, sends.
    public override bool ConfirmsOnEnter => false;

    protected override async Task SendCoreAsync(CancellationToken cancellationToken) =>
        SuccessMessage = await _send(this, cancellationToken);

    private static PlanReviewLine Line(PlanSendItem item, BacklogList list, IReadOnlyList<PlanPlace> places)
    {
        var story = item.Story;
        var parts = new List<string>();
        if (item.Item.IsMove)
        {
            parts.Add(item.MovesStory ? $"from {item.From}" : "already there: only what is left behind moves");
        }

        if (item.Place is { } place)
        {
            parts.Add(place);
        }
        else if (item.NotPlaced is { } why)
        {
            parts.Add($"not placed: {why}");
        }

        List<string> children =
        [
            .. item.Children.Select(c => string.Equals(c.IterationPath, story.IterationPath, StringComparison.OrdinalIgnoreCase)
                ? $"with {Number(c.Id)} {c.Title}"
                : $"with {Number(c.Id)} {c.Title} · now in {PlanRules.PlaceWords(list, places, c.IterationPath)}"),
        ];
        var notes = new List<string>();
        if (item.Split is { } split)
        {
            if (split.Stay.Count > 0)
            {
                notes.Add(split.Stay.Count == 1
                    ? $"1 closed task or bug stays in {PlanRules.PlaceWords(list, places, split.Stay[0].IterationPath)}."
                    : split.SeveralStay);
            }

            notes.AddRange(split.Notes(item.Item.Target.Words));
        }

        return new PlanReviewLine(
            story.AssignedTo is { } name ? PersonKey.Of(story.AssignedToId, name, descriptor: story.AssignedToDescriptor) : null,
            $"{Number(story.Id)} {story.Title}",
            $"{story.AssignedTo ?? "Unassigned"} · {string.Join(", ", parts)}",
            children,
            notes);
    }

    private static string Stories(int count) => count == 1 ? "1 story" : $"{Number(count)} stories";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
