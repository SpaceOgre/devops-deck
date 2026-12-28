using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// My vote on a pull request. A draft, a closed one, one at another commit than was shown, and one that has another vote of mine meanwhile
/// get none.
/// </summary>
public sealed class PullRequestVotes : PullRequestWrite<VoteQuestion, PullRequestVote>
{
    internal const string NoScreenLock =
        "This phone has no screen lock, and the app asks who you are before an approval that can merge. Set one in Android's settings, or approve in the browser.";

    // True for each reason: also when I approved it in the browser, or it is completed.
    private const string NotSentTitle = "Your vote was not sent";

    internal PullRequestVotes(SendStep send, UnsureChanges unsure, Func<int, ChangeFor> keyOf, ActiveConnection connection, TimeProvider time, Action outdate, PullRequestTurn turn)
        : base(send, unsure, keyOf, connection, time, outdate, turn)
    {
    }

    internal override string NotHeardWords => PhoneApp.VoteNotHeard;

    internal override string NotSentWords => PhoneApp.VoteNotSent;

    internal override string SeenIn => "your vote";

    private protected override string NoLockWords => NoScreenLock;

    /// <summary>Whether I can give this vote now, or why not.</summary>
    public ActionAvailability Check(PullRequestPage page, PullRequestVote vote)
    {
        ArgumentNullException.ThrowIfNull(page);
        return HeldBack(page) is { } held ? ActionAvailability.Unavailable(held)
            : VoteRules.Check(page.Details.Value!.Snapshot, vote) is { CanRun: false } no ? no
            : page.ShownCommit is null ? ActionAvailability.Unavailable("Azure DevOps does not say which commit it is at, so the app does not know what you would vote on. Pull down to read it again.")
            : ActionAvailability.Available;
    }

    /// <summary>
    /// The person chose a vote: it is asked about, and nothing is sent. For an approval the pull request, its policies and, when one of
    /// them asks it, who pushed are read first: two or three requests.
    /// </summary>
    public async Task TapAsync(PullRequestPage page, PullRequestVote vote)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (IsTaken)
        {
            return;
        }

        if (!Check(page, vote).CanRun || page is not { Details.Value.Snapshot: { } shown, ShownCommit: { } commit })
        {
            RaiseChanged();
            return;
        }

        if (!VoteRules.Approves(vote))
        {
            AskNow(new VoteQuestion(page, commit, new VoteRead(shown, new ApprovalCount.NotRead()), vote, Connection.UserId));
            return;
        }

        await PrepareAsync(page, vote, async () =>
        {
            var now = await LoadApprovalCount.PullRequestNowAsync(Connection, page.Id, CancellationToken.None);
            return WhyNot(shown, commit, vote, now) is { } stop ? (null, stop)
                : (new VoteQuestion(page, commit, await LoadApprovalCount.ReadAsync(Connection, now, CancellationToken.None), vote, Connection.UserId), null);
        });
    }

    internal override string DoneWords(VoteQuestion question) => VoteRules.Done(question.PullRequest.Id, question.Vote);

    internal override string MayBeWords(PullRequestVote change, int? id = null) => $"Your vote{(id is null ? null : $" on !{id}")} may have been sent";

    internal override string NotSentWordsOf(PullRequestVote change, int id) => $"Your vote on !{id} was not sent.";

    internal override string RefusedWords(PullRequestVote change, int id) => $"Azure DevOps refused your vote on !{id}: the token may not vote, or you may not.";

    private protected override string SendingWords(PullRequestVote change, int? id = null) => $"Your vote{(id is null ? null : $" on !{id}")} is being sent";

    private protected override string NotThereWords(PullRequestSnapshot pr, PullRequestVote change) => "It was read again, and your last vote is not there. It may yet arrive.";

    private protected override string UnsaidWords(IReadOnlyList<int> ids) => ids is [var id]
        ? $"The app did not hear whether your last vote on !{id} arrived. Open it to see your vote."
        : $"The app did not hear whether your votes on {string.Join(", ", ids.Select(id => $"!{id}"))} arrived. Open them to see your votes.";

    private protected override bool IsThere(PullRequestSnapshot pr, PullRequestVote change) => (pr.MyVote ?? PullRequestRules.NoVote) == (int)change;

    private protected override Permission PermissionFor(VoteQuestion question) => new VotePermission(question.PullRequest.Id, question.Vote, question.Commit, Time);

    private protected override async Task<(PullRequestSnapshot Now, StoppedWrite? Stop)> ReadAgainAsync(VoteQuestion question)
    {
        var now = await LoadApprovalCount.PullRequestNowAsync(Connection, question.PullRequest.Id, CancellationToken.None);
        return (now, WhyNot(question.PullRequest, question.Commit, question.Vote, now)
            ?? (now.AutoCompleteSetBy is { } by && question.Merges is null && VoteQuestion.CanMerge(now, question.Vote)
                ? Stop(now.Id, $"{by} has set auto-complete meanwhile, so your vote can merge it now.") : null));
    }

    private protected override Task<PullRequestAnswered> SendAsync(VoteQuestion question, Permission permission, PullRequestSnapshot now, Guid me) =>
        Send.VoteAsync((VotePermission)permission, now.RepositoryId, now.Id, question.Vote, question.Commit, me);

    // What is new since it was shown that a vote must not go past, or null.
    private static StoppedWrite? WhyNot(PullRequestSnapshot shown, string commit, PullRequestVote vote, PullRequestSnapshot now)
    {
        if (PullRequestRules.Closed(now) is { Reason: { } closed })
        {
            return Stop(now.Id, closed);
        }

        var before = shown.MyVote ?? PullRequestRules.NoVote;
        var mine = now.MyVote ?? PullRequestRules.NoVote;
        return now.IsDraft ? Stop(now.Id, $"It is a draft now. {VoteRules.Check(now, vote).Reason}")
            : now.SourceCommit is null ? Stop(now.Id, "Azure DevOps does not say which commit it is at now, so the app does not know what your vote would be for.")
            : !string.Equals(now.SourceCommit, commit, StringComparison.OrdinalIgnoreCase) ? new StoppedWrite(now.Id, VoteRules.Approves(vote) && mine <= PullRequestRules.NoVote ? "Not approved yet" : NotSentTitle,
                $"New changes were pushed after you opened this. Your {(VoteRules.Approves(vote) ? "approval" : "vote")} would count for them too.", HasNewChanges: true)
            : mine != before ? Stop(now.Id, mine == PullRequestRules.NoVote ? "Your vote was reset meanwhile." : $"Your vote is another one now: {PullRequestRules.DescribeVote(mine).ToLowerInvariant()}.")
            : !string.Equals(now.TargetBranch, shown.TargetBranch, StringComparison.Ordinal) ? Stop(now.Id, $"It goes into {now.TargetBranch} now, not into {shown.TargetBranch}.")
            : null;
    }

    private static StoppedWrite Stop(int id, string text) => new(id, NotSentTitle, text);
}
