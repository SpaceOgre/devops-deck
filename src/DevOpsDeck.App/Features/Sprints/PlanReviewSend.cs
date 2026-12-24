using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// One review of the plan and what follows it: the review is shown for the lists as read, and shown again for as long as
/// the send, reading once more, finds that it would send something else than was shown. No Avalonia types.
/// </summary>
internal sealed class PlanReviewSend(
    AppServices services,
    ActiveConnection connection,
    PlanDraft draft,
    Func<CancellationToken, Task<BacklogList>> read,
    Func<PlanReviewForm, CancellationToken, Task<string>> send)
{
    // What the last send read when it found something else than its review showed.
    private BacklogList? _changed;

    private bool IsSameConnection => ReferenceEquals(connection, services.Connection.Now(connection));

    public static string TooManyChildren =>
        $"There are more than {LoadBacklog.MaxChildren.ToString(CultureInfo.InvariantCulture)} tasks and bugs under the planned stories, so the plan cannot be sent from here: take some stories out of it.";

    public static string CouldNotRead(Exception error) =>
        $"Could not read the stories again, so nothing was sent. {(error is HttpRequestException ? "The request failed." : error.Message)}";

    /// <summary>Reviews <paramref name="list"/> until the plan is sent, the person stops or <paramref name="gone"/>.</summary>
    public async Task RunAsync(BacklogList list, Func<bool> gone, Action nothingToSend)
    {
        PlanReviewForm? before = null;
        while (!gone() && !draft.IsEmpty && IsSameConnection)
        {
            if (list.ChildrenMayHaveMore)
            {
                services.Actions.ReportFailure(TooManyChildren);
                return;
            }

            var (review, requests) = Prepare(list);
            Leave(review);
            if (requests.Count == 0)
            {
                var reasons = review.LeftOut.Select(l => $"{l.Name}: {l.Why}.")
                    .Concat(review.Items.Where(i => i.NotPlaced is not null).Select(i => $"{i.Item.Name}: not placed, {i.NotPlaced}."));
                services.Actions.ReportFailure("Nothing to send. " + string.Join(" ", reasons));
                nothingToSend();
                return;
            }

            var form = new PlanReviewForm(review, requests, list, SprintPhaseRules.Today(services.Time), send, before);
            _changed = null;
            var outcome = await services.Actions.RunAsync(
                ActionRequest.ForForm(form.Title, form.Consequence, form, "Send") with { Name = PlanSend.ActionName, Connection = connection });
            if (outcome != ActionOutcome.NotSent || _changed is not { } again)
            {
                return;
            }

            (list, before) = (again, form);
        }
    }

    /// <summary>
    /// Reads again as Send is pressed. Only what <paramref name="shown"/> showed is sent: anything else fails with
    /// <see cref="ActionNotSentException"/> and goes back to the review.
    /// </summary>
    public async Task<(PlanReview Review, int Requests)> ReadToSendAsync(PlanReviewForm shown, CancellationToken cancellationToken)
    {
        BacklogList list;
        try
        {
            list = await read(cancellationToken);
        }
        catch (Exception ex) when (ex is AdoApiException or HttpRequestException)
        {
            throw new ActionNotSentException(CouldNotRead(ex));
        }

        if (!IsSameConnection)
        {
            throw new ActionNotSentException("The connection changed, so nothing was sent.");
        }

        var (review, requests) = Prepare(list);
        if (list.ChildrenMayHaveMore || !shown.Shows(requests))
        {
            _changed = list;
            throw new ActionNotSentException("Something changed since you looked, so nothing was sent.");
        }

        Leave(review);
        return (review, requests.Count);
    }

    // What a send of the plan would do, by the lists as read.
    private (PlanReview Review, IReadOnlyList<WriteRequest> Requests) Prepare(BacklogList list)
    {
        var places = PlanRules.Places(list, SprintPhaseRules.Today(services.Time));
        draft.Rebase(places);
        var review = PlanSend.Build(list, places, draft);
        return (review, PlanSend.Requests(connection, review));
    }

    // What there is nothing left to do for leaves the plan; the review says which.
    private void Leave(PlanReview review)
    {
        using (draft.Batch())
        {
            foreach (var done in review.LeftOut.Select(l => l.Done).OfType<int>())
            {
                draft.Leave(done);
            }
        }
    }
}
