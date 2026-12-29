using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// Publishing a draft of my own. One that has auto-complete can be merged by it, so Android asks who it is first. One that is no draft any
/// more, closed, at another commit than was shown, or into another branch gets nothing.
/// </summary>
public sealed class PullRequestPublish : PullRequestWrite<PublishQuestion, DraftChange>
{
    internal const string NoScreenLock =
        "This phone has no screen lock, and the app asks who you are before it publishes a draft that can merge. Set one in Android's settings, or publish it in the browser.";

    private const string Bypass = "Its auto-complete is told to merge without what its policies ask for. The app does not do that: publish it in the browser.";

    internal PullRequestPublish(SendStep send, UnsureChanges unsure, Func<int, ChangeFor> keyOf, ActiveConnection connection, TimeProvider time, Action outdate, PullRequestTurn turn)
        : base(send, unsure, keyOf, connection, time, outdate, turn)
    {
    }

    internal override string NotHeardWords => "The app did not hear whether your last draft was published. Look at the pull request in the browser.";

    internal override string NotSentWords => "Your last draft was not published.";

    internal override string SeenIn => "whether it is a draft";

    private protected override string NoLockWords => NoScreenLock;

    /// <summary>Whether I can publish it now, or why not.</summary>
    public ActionAvailability Check(PullRequestPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return HeldBack(page) is { } held ? ActionAvailability.Unavailable(held)
            : WhyNot(page.Details.Value!.Snapshot) is { } no ? ActionAvailability.Unavailable(no)
            : page.ShownCommit is null ? ActionAvailability.Unavailable("Azure DevOps does not say which commit it is at, so the app does not know what you would publish. Pull down to read it again.")
            : ActionAvailability.Available;
    }

    /// <summary>The person tapped Publish: it is asked about, and nothing is read or sent.</summary>
    public void Tap(PullRequestPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (IsTaken)
        {
            return;
        }

        if (!Check(page).CanRun || page is not { Details.Value.Snapshot: { } shown, ShownCommit: { } commit })
        {
            RaiseChanged();
            return;
        }

        AskNow(new PublishQuestion(page, commit, shown, Connection.UserId));
    }

    internal override string DoneWords(PublishQuestion question) => PublishRules.Done(question.PullRequest.Id);

    internal override string MayBeWords(DraftChange change, int? id = null) => $"{(id is null ? "It" : $"!{id}")} may have been published";

    internal override string NotSentWordsOf(DraftChange change, int id) => $"!{id} was not published.";

    internal override string RefusedWords(DraftChange change, int id) => $"Azure DevOps refused it, so !{id} was not published: the token may not do this, or you may not.";

    private protected override string SendingWords(DraftChange change, int? id = null) => $"{(id is null ? "It" : $"!{id}")} is being published";

    private protected override string NotThereWords(PullRequestSnapshot pr, DraftChange change) =>
        PullRequestRules.Closed(pr) is { Reason: { } closed } ? $"It was read again. {closed}" : "It was read again, and it is a draft. That may yet change.";

    private protected override string UnsaidWords(IReadOnlyList<int> ids) => ids is [var id]
        ? $"The app did not hear whether !{id} was published. Open it to see whether it is a draft."
        : $"The app did not hear whether {string.Join(", ", ids.Select(id => $"!{id}"))} were published. Open them to see whether they are drafts.";

    private protected override bool IsThere(PullRequestSnapshot pr, DraftChange change) => !pr.IsDraft;

    private protected override Permission PermissionFor(PublishQuestion question) => new PublishPermission(question.PullRequest.Id, question.Commit, Time);

    private protected override async Task<(PullRequestSnapshot Now, StoppedWrite? Stop)> ReadAgainAsync(PublishQuestion question)
    {
        var now = await LoadApprovalCount.PullRequestNowAsync(Connection, question.PullRequest.Id, CancellationToken.None);
        return (now, WhyNotAsShown(question, now));
    }

    private protected override Task<PullRequestAnswered> SendAsync(PublishQuestion question, Permission permission, PullRequestSnapshot now, Guid me) =>
        Send.PublishAsync((PublishPermission)permission, now.RepositoryId, now.Id, question.Commit);

    // The desktop's rule, and one of the phone's own: nothing here merges past the policies.
    private static string? WhyNot(PullRequestSnapshot pr) =>
        PublishRules.Check(pr) is { CanRun: false, Reason: var reason } ? reason ?? "It cannot be published now."
        : pr is { AutoCompleteSetBy: not null, Completion.HasPolicyBypass: true } ? Bypass
        : null;

    // What is new since it was shown that publishing it must not go past, or null.
    private StoppedWrite? WhyNotAsShown(PublishQuestion question, PullRequestSnapshot now) =>
        WhyNot(now) is { } no ? Stop(now.Id, no)
        : now.SourceCommit is null ? Stop(now.Id, "Azure DevOps does not say which commit it is at now, so the app does not know what you would publish.")
        : !string.Equals(now.SourceCommit, question.Commit, StringComparison.OrdinalIgnoreCase)
            ? new StoppedWrite(now.Id, NotSentTitle, "New changes were pushed after you opened this. They would be published too.", HasNewChanges: true)
        : !string.Equals(now.TargetBranch, question.PullRequest.TargetBranch, StringComparison.Ordinal) ? Stop(now.Id, $"It goes into {now.TargetBranch} now, not into {question.PullRequest.TargetBranch}.")
        : PublishQuestion.AutoCompleteBy(now, Connection.UserId) is not { } by ? null
        : !IsSetBySame(question.PullRequest, now) ? Stop(now.Id, $"{by} set auto-complete meanwhile, so publishing it can merge it now.")
        : AutoCompleteQuestion.HasOtherOptions(question.PullRequest, now) ? Stop(now.Id, AutoCompleteQuestion.OtherOptions)
        : null;

    // By id: two people can have the same name.
    private static bool IsSetBySame(PullRequestSnapshot shown, PullRequestSnapshot now) =>
        shown.AutoCompleteSetBy is not null && string.Equals(now.AutoCompleteSetById, shown.AutoCompleteSetById, StringComparison.OrdinalIgnoreCase);

    private const string NotSentTitle = "It was not published";

    private static StoppedWrite Stop(int id, string text) => new(id, NotSentTitle, text);
}
