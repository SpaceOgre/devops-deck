using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>A button under a pull request. One that is not on is there all the same.</summary>
public closed record FootButton
{
    /// <summary>Always the filled one.</summary>
    public sealed record Publish(bool IsOn) : FootButton;

    /// <param name="IsOn">It can be set now.</param>
    /// <param name="IsFilled">It is my own pull request: on another's the approval comes first.</param>
    public sealed record SetAutoComplete(bool IsOn, bool IsFilled) : FootButton;

    public sealed record CancelAutoComplete(bool IsOn) : FootButton;

    /// <param name="CanApprove">Approve is on.</param>
    /// <param name="CanVote">Some vote can be given: the choice opens.</param>
    /// <param name="Mine">The vote I gave.</param>
    /// <param name="IsFilled">Approve is the filled one: another's pull request that I have not voted on.</param>
    public sealed record Vote(bool CanApprove, bool CanVote, int Mine, bool IsFilled) : FootButton;
}

/// <summary>What stands under a pull request while Change pull requests is on: its buttons in their order, and why there are none, or not all.</summary>
/// <param name="Buttons">The first one first.</param>
/// <param name="Above">What became of the last write, or why a button is off; null for nothing.</param>
/// <param name="Under">That it is a draft, and who publishes it; null when it is none.</param>
public sealed record PullRequestFoot(IReadOnlyList<FootButton> Buttons, string? Above, string? Under)
{
    /// <summary>Null for nothing at all: the switch is off, or the pull request is not read or not open.</summary>
    public static PullRequestFoot? Of(PhoneSession session, PullRequestPage page)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(page);
        if (!session.Votes.IsOn || page.Details.Value is not { Snapshot: { State: PullRequestState.Active } pr })
        {
            return null;
        }

        List<FootButton> buttons = [];
        List<string?> reasons = [];
        if (pr.IsDraft)
        {
            // Not mine, the line under it says why there is no button.
            if (pr.CreatedByMe)
            {
                var publish = session.Publishing.Check(page);
                buttons.Add(new FootButton.Publish(publish.CanRun));
                reasons.Add(publish.Reason);
            }
        }
        else
        {
            var approve = session.Votes.Check(page, PullRequestVote.Approve);
            var canVote = Enum.GetValues<PullRequestVote>().Any(v => session.Votes.Check(page, v).CanRun);
            var mine = pr.MyVote ?? PullRequestRules.NoVote;
            buttons.Add(new FootButton.Vote(approve.CanRun, canVote, mine, IsFilled: !pr.CreatedByMe && mine == PullRequestRules.NoVote));
            reasons.Add(canVote ? null : approve.Reason);
        }

        if (pr.AutoCompleteSetBy is not null)
        {
            var cancel = session.AutoComplete.Check(page, AutoCompleteChange.Cancel);
            buttons.Add(new FootButton.CancelAutoComplete(cancel.CanRun));
            reasons.Add(cancel.Reason);
        }
        else if (!pr.IsDraft)
        {
            var set = session.AutoComplete.Check(page, AutoCompleteChange.Set);
            buttons.Insert(pr.CreatedByMe ? 0 : buttons.Count, new FootButton.SetAutoComplete(set.CanRun, IsFilled: pr.CreatedByMe));
            reasons.Add(set.Reason);
        }

        List<string> words = [.. session.PullRequestWrites.Select(w => w.WordsOf(page.Id)).OfType<string>()];
        if (words.Count == 0 && !page.IsReadingComments)
        {
            words = [.. reasons.OfType<string>().Distinct(StringComparer.Ordinal)];
        }

        return new PullRequestFoot(buttons, words.Count == 0 ? null : string.Join("\n", words), DraftWords(pr));
    }

    private static string? DraftWords(PullRequestSnapshot pr)
    {
        // With auto-complete set, that is not what it waits for.
        var what = pr.AutoCompleteSetBy is null ? "votes or auto-complete" : "votes";
        return !pr.IsDraft ? null
            : pr.CreatedByMe ? $"It is a draft: publish it before it can have {what}."
            : $"It is a draft. {pr.Author} publishes it before it can have {what}.";
    }
}
