using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// Setting auto-complete on a pull request of my own, and cancelling it on any. Setting it merges the pull request sooner or later, so
/// Android always asks who it is first; cancelling merges nothing.
/// </summary>
public sealed class PullRequestAutoComplete : PullRequestWrite<AutoCompleteQuestion, AutoCompleteChange>
{
    internal const string NoScreenLock =
        "This phone has no screen lock, and the app asks who you are before it sets auto-complete, which merges the pull request. Set one in Android's settings, or do it in the browser.";

    private readonly Func<ConnectionProfile?> _profile;

    internal PullRequestAutoComplete(SendStep send, UnsureChanges unsure, Func<int, ChangeFor> keyOf, ActiveConnection connection, Func<ConnectionProfile?> profile,
        TimeProvider time, Action outdate, PullRequestTurn turn)
        : base(send, unsure, keyOf, connection, time, outdate, turn) => _profile = profile;

    internal override string NotHeardWords => "The app did not hear whether your last change of auto-complete arrived. Look at the pull request in the browser.";

    internal override string NotSentWords => "Your last change of auto-complete was not sent.";

    internal override string SeenIn => "whether it is set";

    private protected override string NoLockWords => NoScreenLock;

    /// <summary>Whether I can set or cancel it now, or why not.</summary>
    public ActionAvailability Check(PullRequestPage page, AutoCompleteChange change)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (HeldBack(page) is { } held)
        {
            return ActionAvailability.Unavailable(held);
        }

        var pr = page.Details.Value!.Snapshot;
        return change switch
        {
            AutoCompleteChange.Set => WhyNotSet(pr) is { } no ? ActionAvailability.Unavailable(no)
                : page.ShownCommit is null ? ActionAvailability.Unavailable("Azure DevOps does not say which commit it is at, so the app does not know what would be merged. Pull down to read it again.")
                : ActionAvailability.Available,
            AutoCompleteChange.Cancel => AutoCompleteRules.CheckCancel(pr),
        };
    }

    /// <summary>
    /// The person tapped one of the two: it is asked about, and nothing is sent. The pull request and its policies are read first for
    /// setting it: two requests. For cancelling, one where the team profile says that it leaves a merge queue with it, else none.
    /// </summary>
    public async Task TapAsync(PullRequestPage page, AutoCompleteChange change)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (IsTaken)
        {
            return;
        }

        if (!Check(page, change).CanRun || page.Details.Value is not { Snapshot: var shown })
        {
            RaiseChanged();
            return;
        }

        var profile = _profile();
        await PrepareAsync(page, change, change switch
        {
            AutoCompleteChange.Set => async () =>
            {
                var commit = page.ShownCommit!;
                var read = await LoadAutoComplete.ForSettingAsync(Connection, page.Id, CancellationToken.None);
                return WhyNot(shown, commit, read.PullRequest) is { } stop ? (null, stop) : (AutoCompleteQuestion.ToSet(page, commit, read, profile), null);
            }
            ,
            AutoCompleteChange.Cancel => async () =>
                (AutoCompleteQuestion.ToCancel(page, await LoadAutoComplete.ForCancellingAsync(Connection, shown, profile?.MergeQueue, CancellationToken.None), profile), null),
        });
    }

    /// <summary>The person chose how it is merged, where nothing decides it. One of those that are offered, and not any more once it is confirmed.</summary>
    public void Choose(AutoCompleteQuestion question, AutoCompleteWay way)
    {
        ArgumentNullException.ThrowIfNull(question);
        if (Asking == question && !IsBusy && question.Ways.Contains(way))
        {
            question.Chosen = way;
            RaiseChanged();
        }
    }

    /// <summary>The person chose whether the source branch is deleted, where the pull request does not say; not any more once it is confirmed.</summary>
    public void ChooseBranch(AutoCompleteQuestion question, bool isDeleted)
    {
        ArgumentNullException.ThrowIfNull(question);
        if (Asking == question && !IsBusy && question.AsksBranch)
        {
            question.DeletesBranch = isDeleted;
            RaiseChanged();
        }
    }

    internal override string DoneWords(AutoCompleteQuestion question) => question.Change switch
    {
        AutoCompleteChange.Set => AutoCompleteRules.DoneSet(question.PullRequest.Id, question.Options.MergeStrategy!.Value),
        AutoCompleteChange.Cancel => AutoCompleteRules.DoneCancel(question.PullRequest.Id),
    };

    internal override string MayBeWords(AutoCompleteChange change, int? id = null) => $"Auto-complete{(id is null ? null : $" on !{id}")} may have been {Done(change)}";

    internal override string NotSentWordsOf(AutoCompleteChange change, int id) => $"Auto-complete on !{id} was not {Done(change)}.";

    internal override string RefusedWords(AutoCompleteChange change, int id) => $"Azure DevOps refused it, so auto-complete on !{id} was not {Done(change)}: the token may not do this, or you may not.";

    private protected override string SendingWords(AutoCompleteChange change) => $"Auto-complete is being {Done(change)}";

    private protected override string NotThereWords(PullRequestSnapshot pr, AutoCompleteChange change) => change switch
    {
        AutoCompleteChange.Set when PullRequestRules.Closed(pr) is { Reason: { } closed } => $"It was read again. {closed}",
        AutoCompleteChange.Set when pr.AutoCompleteSetBy is null => "It was read again, and auto-complete is not set. That may yet change.",
        AutoCompleteChange.Set => $"It was read again, and {pr.AutoCompleteSetBy} has set auto-complete. Yours is not there.",

        // Whether it is the one that was to be cancelled, or was set anew since, is not known.
        AutoCompleteChange.Cancel => $"It was read again, and auto-complete is set by {pr.AutoCompleteSetBy}. That may yet change.",
    };

    private protected override string? WordsOnceRead(AutoCompleteQuestion question) =>
        question.Change == AutoCompleteChange.Set && question.Page.Details is { Trouble: null, Value.Snapshot: { State: PullRequestState.Completed } }
            ? AutoCompleteRules.DoneMerged(question.PullRequest.Id) : null;

    private protected override string UnsaidWords(IReadOnlyList<int> ids) => ids is [var id]
        ? $"The app did not hear whether your last change of auto-complete on !{id} arrived. Open it to see whether it is set."
        : $"The app did not hear whether your changes of auto-complete on {string.Join(", ", ids.Select(id => $"!{id}"))} arrived. Open them to see whether it is set.";

    private protected override bool IsThere(PullRequestSnapshot pr, AutoCompleteChange change) => change switch
    {
        AutoCompleteChange.Set => pr.State == PullRequestState.Completed || IsMine(pr),

        // Closed, there is nothing left to cancel, whatever it still names.
        AutoCompleteChange.Cancel => pr.AutoCompleteSetBy is null || pr.State != PullRequestState.Active,
    };

    private protected override Permission PermissionFor(AutoCompleteQuestion question) =>
        new AutoCompletePermission(question.PullRequest.Id, question.Change, question.Commit, question.Change switch
        {
            AutoCompleteChange.Set => AutoCompleteQuestion.TextOf(question.Options),
            AutoCompleteChange.Cancel => string.Empty,
        }, Time);

    private protected override async Task<(PullRequestSnapshot Now, StoppedWrite? Stop)> ReadAgainAsync(AutoCompleteQuestion question)
    {
        switch (question.Change)
        {
            case AutoCompleteChange.Set:
                var read = await LoadAutoComplete.ForSettingAsync(Connection, question.PullRequest.Id, CancellationToken.None);
                return (read.PullRequest, WhyNot(question.PullRequest, question.Commit, read.PullRequest) ?? WhyNotAsAsked(question, read));
            case AutoCompleteChange.Cancel:
                var now = await LoadApprovalCount.PullRequestNowAsync(Connection, question.PullRequest.Id, CancellationToken.None);
                return (now, WhyNotCancel(question.PullRequest, now));
            default:
                throw new InvalidOperationException();
        }
    }

    private protected override Task<PullRequestAnswered> SendAsync(AutoCompleteQuestion question, Permission permission, PullRequestSnapshot now, Guid me) => question.Change switch
    {
        AutoCompleteChange.Set => Send.SetAutoCompleteAsync((AutoCompletePermission)permission, now.RepositoryId, now.Id, question.Options, question.Commit, me),
        AutoCompleteChange.Cancel => Send.CancelAutoCompleteAsync((AutoCompletePermission)permission, now.RepositoryId, now.Id),
    };

    // The desktop's rule, and two of the phone's own: only my own pull request, and never one that is told to pass over its policies, which
    // the app would neither send nor know to be gone.
    private static string? WhyNotSet(PullRequestSnapshot pr) =>
        AutoCompleteRules.CheckSet(pr) is { CanRun: false, Reason: var reason } ? reason ?? "It cannot be set now."
        : !pr.CreatedByMe ? "The app sets auto-complete on your own pull requests only."
        : pr.Completion is { HasPolicyBypass: true } ? "It is told to merge without what its policies ask for. The app does not do that: set auto-complete in the browser."
        : null;

    // What is new since it was shown that setting it must not go past, or null.
    private static StoppedWrite? WhyNot(PullRequestSnapshot shown, string commit, PullRequestSnapshot now) =>
        now.State == PullRequestState.Active && !now.IsDraft && now.AutoCompleteSetBy is { } by ? NotSet(now, IsSameSetter(now, shown.AuthorId) ? "You have set it meanwhile." : $"{by} has set it meanwhile.")
        : WhyNotSet(now) is { } no ? NotSet(now, no)
        : now.SourceCommit is null ? NotSet(now, "Azure DevOps does not say which commit it is at now, so the app does not know what would be merged.")
        : !string.Equals(now.SourceCommit, commit, StringComparison.OrdinalIgnoreCase)
            ? new StoppedWrite(now.Id, NotSetTitle, "New changes were pushed after you opened this. They would be merged too.", HasNewChanges: true)
        : !string.Equals(now.TargetBranch, shown.TargetBranch, StringComparison.Ordinal) ? NotSet(now, $"It goes into {now.TargetBranch} now, not into {shown.TargetBranch}.")
        : null;

    // What the question said is not so any more.
    private static StoppedWrite? WhyNotAsAsked(AutoCompleteQuestion question, AutoCompleteRead read)
    {
        var (shown, now) = (question.PullRequest, read.PullRequest);
        var strategy = question.Options.MergeStrategy!.Value;
        return !MergeStrategyRules.Allowed(now.MergePolicy).Contains(strategy) ? NotSet(now, $"{now.TargetBranch} does not allow this way to merge any more: {MergeStrategyRules.Describe(strategy)}.")
            : now.MergePolicy != shown.MergePolicy ? NotSet(now, $"{now.TargetBranch} allows other ways to merge now.")
            // Also when it now says just what the app would have: the person may have chosen otherwise.
            : now.Completion is null != shown.Completion is null || AutoCompleteQuestion.TextOf(AutoCompleteRules.OptionsOf(now, AutoCompleteDefaults.Default)) != AutoCompleteQuestion.TextOf(AutoCompleteRules.OptionsOf(shown, AutoCompleteDefaults.Default))
                ? NotSet(now, "How it is merged, or what happens after that, was changed meanwhile.")
            : read.Wait is AutoCompleteWait.AtOnce && question.Wait is not AutoCompleteWait.AtOnce ? NotSet(now, "Nothing holds it any more, so this would merge it at once.")
            : read.Wait is AutoCompleteWait.NotKnown && question.Wait is AutoCompleteWait.Open ? NotSet(now, "It is not certain any more that something holds it, so this could merge it at once.")
            : null;
    }

    // New code or another branch does not matter to it: whoever wants to stop a merge must not be held up by that.
    private static StoppedWrite? WhyNotCancel(PullRequestSnapshot shown, PullRequestSnapshot now) =>
        PullRequestRules.Closed(now) is { Reason: { } closed } ? NotCancelled(now, closed)
        : now.AutoCompleteSetBy is not { } by ? NotCancelled(now, "It is not set any more.")
        : !string.Equals(now.AutoCompleteSetById, shown.AutoCompleteSetById, StringComparison.OrdinalIgnoreCase) ? NotCancelled(now, $"{by} has set it anew meanwhile.")
        : null;

    private const string NotSetTitle = "Auto-complete was not set";

    private static StoppedWrite NotSet(PullRequestSnapshot now, string text) => new(now.Id, NotSetTitle, text);

    private static StoppedWrite NotCancelled(PullRequestSnapshot now, string text) => new(now.Id, "Auto-complete was not cancelled", text);

    private static string Done(AutoCompleteChange change) => change switch
    {
        AutoCompleteChange.Set => "set",
        AutoCompleteChange.Cancel => "cancelled",
    };

    private bool IsMine(PullRequestSnapshot pr) => Connection.UserId is { } me && pr.AutoCompleteSetBy is not null && PersonKey.IsSame(pr.AutoCompleteSetById, me);

    // Only my own pull request comes here, so its author is me.
    private static bool IsSameSetter(PullRequestSnapshot pr, string? author) => Guid.TryParse(author, out var me) && PersonKey.IsSame(pr.AutoCompleteSetById, me);
}
