using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.Phone.Requests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>How a write ended, as the person is told.</summary>
public enum SendOutcome
{
    Sent,

    /// <summary>Azure DevOps does not have it: there was no connection, or it said no.</summary>
    NotSent,

    /// <summary>What it is about is not as it was shown any more: nothing was changed.</summary>
    ChangedMeanwhile,

    /// <summary>Azure DevOps said why it does not take it, in words of its own.</summary>
    Rejected,

    /// <summary>The token works and may not do this, or the person may not.</summary>
    Refused,

    /// <summary>The token itself is not accepted any more. Azure DevOps does not have it.</summary>
    TokenRefused,

    /// <summary>No answer came, or none that says it. Only the person decides whether it is sent again.</summary>
    MayHaveBeenSent,
}

/// <param name="Outcome">How it ended.</param>
/// <param name="Text">
/// Why it was not sent, in words; empty when it may have been, and when it was unless there is more to say of that. Never an address or what was written; a server's text only
/// in <see cref="SendOutcome.Rejected"/>.
/// </param>
public sealed record SendResult(SendOutcome Outcome, string Text = "");

/// <summary>What became of a change of a state.</summary>
/// <param name="Result">How it ended.</param>
/// <param name="Rev">The item's new revision; 0 when Azure DevOps did not say it, or did not change it.</param>
/// <param name="State">The state it answered with, or null.</param>
internal sealed record StateAnswer(SendResult Result, int Rev = 0, string? State = null);

/// <summary>What became of the answer to an approval.</summary>
/// <param name="Result">How it ended.</param>
/// <param name="Updated">The approval as Azure DevOps answered with it; null when it did not say it, or did not take it.</param>
internal sealed record ApprovalSent(SendResult Result, Approval? Updated = null);

/// <summary>What became of a change of a comment, or of a long text.</summary>
/// <param name="Result">How it ended.</param>
/// <param name="Text">The text Azure DevOps answered with; null when it did not say it, or did not change it.</param>
internal sealed record CommentChanged(SendResult Result, string? Text = null);

/// <summary>What came of trying to change a comment, or a long text.</summary>
internal union CommentChange(CommentChanged, SendIsBusy);

/// <summary>Another write is on its way, so nothing was begun.</summary>
internal sealed record SendIsBusy;

/// <summary>What came of trying to send the answer to an approval.</summary>
internal union ApprovalAnswered(ApprovalSent, SendIsBusy);

/// <summary>What came of trying to send a vote or a change of auto-complete, or to publish a draft.</summary>
internal union PullRequestAnswered(SendResult, SendIsBusy);

/// <summary>What became of a deployment, or of its check.</summary>
/// <param name="Result">How it ended. For a check, <see cref="SendOutcome.Sent"/>: Azure DevOps says that the run can start.</param>
/// <param name="Started">The run, when one was started.</param>
/// <param name="Again">The run of which a stage runs again, for a roll back that was taken.</param>
internal sealed record RunSent(SendResult Result, RunStarted? Started = null, int? Again = null)
{
    /// <summary>The run to look at; null when nothing is known to have started.</summary>
    internal int? RunId => Started?.Run.Id ?? Again;
}

/// <summary>What came of trying to start a deployment, or to check it.</summary>
internal union RunAnswered(RunSent, SendIsBusy);

/// <summary>What came of trying to create a tag.</summary>
internal union TagAnswered(SendResult, SendIsBusy);

/// <summary>An image is in Azure DevOps.</summary>
/// <param name="Address">The address a text shows it by: the organisation's own, and exactly this file's.</param>
internal sealed record ImageSent(Uri Address);

/// <summary>Azure DevOps took an image, and its answer holds no address that a text may name.</summary>
internal sealed record ImageSentUnusable;

/// <summary>An image is not known to be in Azure DevOps.</summary>
/// <param name="Result">How it ended; never <see cref="SendOutcome.Sent"/>.</param>
internal sealed record ImageNotSent(SendResult Result);

/// <summary>What came of trying to upload an image.</summary>
internal union ImageAnswered(ImageSent, ImageSentUnusable, ImageNotSent, SendIsBusy);

/// <summary>
/// The one place that sends a write, for a tap and for nothing else. It allows exactly the request it is about to send
/// (<see cref="WritePermit"/>), sends it once, one at a time, and never again by itself: its transport has no retries. What the
/// answer means is <see cref="AdoApiException.WriteMayHaveArrived"/>'s to say.
/// </summary>
internal sealed class SendStep
{
    private readonly AdoHttp _http;
    private readonly WritePermit _permit;
    private readonly string _project;
    private readonly TimeProvider _time;
    private readonly CoreClient _core;
    private readonly GitClient _git;
    private readonly WorkItemsClient _workItems;
    private readonly ApprovalsClient _approvals;
    private readonly PipelinesClient _pipelines;
    private readonly BuildClient _builds;
    private bool _isStopped;

    /// <summary>What one ends as that came to be sent after the app had gone on: it never left.</summary>
    internal static SendResult GoneOn { get; } = new(SendOutcome.NotSent, "It was not sent: the app has gone on to another project or token.");

    internal SendStep(AdoHttp http, WritePermit permit, string project, Guid projectId, TimeProvider time)
    {
        _http = http.WithoutRetries();
        _permit = permit;
        _project = project;
        _time = time;
        _core = new CoreClient(_http);
        _git = new GitClient(_http, projectId);
        _workItems = new WorkItemsClient(_http, project, projectId);
        _approvals = new ApprovalsClient(_http);
        _pipelines = new PipelinesClient(_http);
        _builds = new BuildClient(_http);
    }

    /// <summary>
    /// Told how each write that was offered ended, as the person is told: its line in <see cref="PhoneWrites"/> and the outcome.
    /// Not told of one that stopped at what is read before it.
    /// </summary>
    internal Action<PhoneWrite, SendOutcome>? Ended { get; set; }

    /// <summary>
    /// Whether the person has turned Change pull requests on, for the connection of now. Asked right before each write that needs it: with a
    /// no it gets no permit, whatever the screens show. No until the app says otherwise.
    /// </summary>
    internal Func<bool> MayChangePullRequests { get; set; } = static () => false;

    /// <summary>The same for Start deployments, which the check of one needs too.</summary>
    internal Func<bool> MayStartDeployments { get; set; } = static () => false;

    /// <summary>A write is on its way: no other goes beside it.</summary>
    internal bool IsBusy { get; private set; }

    /// <summary>The session is over: whatever is offered from now on, also by a write that has more than one step, does not go.</summary>
    internal void Stop() => _isStopped = true;

    /// <summary>A comment on a work item, as Markdown; null when another write is on its way.</summary>
    internal Task<SendResult?> CommentOnWorkItemAsync(int id, string text) => SendAsync(
        "POST",
        _http.BuildUri(WorkItemsClient.CommentsPath(_project, id), WorkItemsClient.AddCommentQuery, WorkItemsClient.CommentsApiVersion),
        Json(WorkItemsClient.CommentBody(text), AdoJsonContext.Default.WorkItemCommentCreate),
        () => _workItems.AddCommentAsync(_project, id, text),
        KeptWords,
        ResultOf);

    /// <summary>
    /// An image for a comment on a work item. It counts as there only with the address that Azure DevOps answers, which is data from
    /// outside: one that is not the organisation's own, or not this file's, is never used.
    /// </summary>
    internal async Task<ImageAnswered> UploadImageAsync(int id, string name, ReadOnlyMemory<byte> content)
    {
        UploadedAttachment? answer = null;
        var result = await SendAsync(
            "POST",
            _http.BuildUri(WorkItemsClient.AttachmentsPath(_project), WorkItemsClient.AttachmentQuery(name)),
            content.ToArray(),
            async () => answer = await _workItems.UploadAttachmentAsync(_project, id, name, content),
            KeptWords,
            ResultOf);
        return Uploaded(result, AttachmentAddress.OfWorkItem(_http.Organization, answer?.Url, name));
    }

    /// <summary>
    /// An image for a comment on a pull request or for its description, as <see cref="UploadImageAsync"/> does it for a work item, and only while
    /// <see cref="MayChangePullRequests"/>. Its name is its address, so each try has one of its own.
    /// </summary>
    internal async Task<ImageAnswered> UploadPullRequestImageAsync(Guid repository, int id, string name, ReadOnlyMemory<byte> content)
    {
        if (!MayChangePullRequests())
        {
            return new ImageNotSent(IsOff);
        }

        var file = ImageAddress.NewFileName(name);
        UploadedAttachment? answer = null;
        var result = await SendAsync(
            "POST",
            _http.BuildUri(GitClient.AttachmentPath(_project, repository, id, file)),
            content.ToArray(),
            async () => answer = await _git.UploadAttachmentAsync(_project, repository, id, file, content),
            KeptWords,
            ResultOf);
        return Uploaded(result, AttachmentAddress.OfPullRequest(_http.Organization, answer?.Url, repository, id, file));
    }

    // The address counts only with a success; without one of this file nothing can show the image.
    private static ImageAnswered Uploaded(SendResult? result, Uri? address) => result is null ? new SendIsBusy() : result.Outcome switch
    {
        SendOutcome.Sent => address is not null ? new ImageSent(address) : new ImageSentUnusable(),
        SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.Refused or SendOutcome.TokenRefused
            or SendOutcome.MayHaveBeenSent => new ImageNotSent(result),
    };

    /// <summary>A comment on a pull request itself, as a new thread; null when another write is on its way.</summary>
    internal Task<SendResult?> CommentOnPullRequestAsync(Guid repository, int id, string text) => SendAsync(
        "POST",
        _http.BuildUri(GitClient.ThreadsPath(_project, repository, id)),
        Json(GitClient.NewThreadBody(text), AdoJsonContext.Default.ThreadCreate),
        () => _git.CreateThreadAsync(_project, repository, id, text),
        KeptWords,
        ResultOf);

    /// <summary>
    /// A like of a comment on a pull request, or with <paramref name="removes"/> the end of the person's own; null when another write is on
    /// its way. One that Azure DevOps says is so already (409) counts as sent. A refusal for any other reason is said in the desktop's words
    /// (<see cref="CommentLikeRules.Words"/>).
    /// </summary>
    internal Task<SendResult?> LikeCommentAsync(Guid repository, int id, int thread, int comment, bool removes)
    {
        var what = removes ? CommentLikeRules.Removal : CommentLikeRules.Like;
        return SendAsync(
            removes ? "DELETE" : "POST",
            _http.BuildUri(GitClient.LikesPath(_project, repository, id, thread, comment)),
            [],
            () => removes
                ? _git.UnlikeCommentAsync(_project, repository, id, thread, comment)
                : _git.LikeCommentAsync(_project, repository, id, thread, comment),
            "Nothing was changed.",
            ex => ToggleResultOf(ex, e => CommentLikeRules.Words(e, what)));
    }

    /// <summary>
    /// The person's reaction to a comment on a work item, or with <paramref name="give"/> false the end of it; null when another write is
    /// on its way. The client reads first which project the item is in, and sends nothing to one of another. One that Azure DevOps says is
    /// so already (409) counts as sent.
    /// </summary>
    internal Task<SendResult?> ReactAsync(int id, int comment, ReactionKind kind, bool give)
    {
        var type = CommentReactions.ApiType(kind);
        return SendAsync(
            give ? "PUT" : "DELETE",
            _http.BuildUri(WorkItemsClient.ReactionPath(_project, id, comment, type), apiVersion: WorkItemsClient.ReactionsApiVersion),
            [],
            () => give
                ? _workItems.AddCommentReactionAsync(_project, id, comment, type)
                : _workItems.RemoveCommentReactionAsync(_project, id, comment, type),
            "Nothing was changed.",
            ex => ToggleResultOf(ex, e => CommentReactions.Refusal(e, give)));
    }

    /// <summary>
    /// The text of an own comment on a work item, as Markdown. That the item is in the connected project was read before
    /// <paramref name="item"/> could be made: the comment's own read comes after that, and is the last before this.
    /// </summary>
    internal async Task<CommentChange> ChangeOnWorkItemAsync(CheckedWorkItem item, int comment, string text)
    {
        string? answered = null;
        return Changed(await SendAsync(
            "PATCH",
            _http.BuildUri(WorkItemsClient.CommentPath(_project, item.Id, comment), WorkItemsClient.AddCommentQuery, WorkItemsClient.CommentsApiVersion),
            Json(WorkItemsClient.CommentBody(text), AdoJsonContext.Default.WorkItemCommentCreate),
            async () => answered = (await _workItems.UpdateCommentAsync(_project, item, comment, text)).Text,
            KeptWords,
            ResultOf), answered);
    }

    /// <summary>The text of an own comment on a pull request, after its own read.</summary>
    internal async Task<CommentChange> ChangeOnPullRequestAsync(Guid repository, int id, OwnComment comment, string text)
    {
        string? answered = null;
        return Changed(await SendAsync(
            "PATCH",
            _http.BuildUri(GitClient.CommentPath(_project, repository, id, comment.Thread, comment.Id)),
            Json(GitClient.CommentUpdateBody(text), AdoJsonContext.Default.CommentUpdate),
            async () => answered = (await _git.UpdateCommentAsync(_project, repository, id, comment.Thread, comment.Id, text)).Content,
            KeptWords,
            ResultOf), answered);
    }

    /// <summary>
    /// One long text of a work item that is Markdown and stays that, when the item's revision is still <paramref name="rev"/>. The client
    /// asks first which project the item is in, and sends nothing to one of another project.
    /// </summary>
    internal async Task<CommentChange> ChangeLongTextAsync(int id, int rev, string field, string text)
    {
        var patch = WorkItemsClient.MarkdownTextPatch(rev, field, text);
        string? answered = null;
        return Changed(await SendAsync(
            "PATCH",
            _http.BuildUri(WorkItemsClient.WorkItemPath(id), WorkItemsClient.EditQuery(validateOnly: false), WorkItemsClient.CreateApiVersion),
            Json(patch, AdoJsonContext.Default.IReadOnlyListJsonPatchOperation),
            async () => answered = (await _workItems.EditAsync(id, patch)).GetString(field),
            KeptWords,
            ItemResultOf), answered);
    }

    /// <summary>The description of a pull request and nothing else of it, after its own read, and only while <see cref="MayChangePullRequests"/>.</summary>
    internal async Task<CommentChange> ChangeDescriptionAsync(Guid repository, int id, string text)
    {
        if (!MayChangePullRequests())
        {
            return new CommentChanged(IsOff);
        }

        string? answered = null;
        return Changed(await SendAsync(
            "PATCH",
            _http.BuildUri(GitClient.PullRequestPath(_project, repository, id)),
            Json(GitClient.DescriptionBody(text), AdoJsonContext.Default.PullRequestDescriptionUpdate),
            async () => answered = await _git.UpdateDescriptionAsync(_project, repository, id, text) is { } pr && pr.PullRequestId == id ? pr.Description : null,
            KeptWords,
            ItemResultOf), answered);
    }

    // Not that nothing was sent: an image before it may have been.
    private static SendResult IsOff { get; } = new(SendOutcome.NotSent, $"{WriteScopes.ChangePullRequests} is off in Settings.");

    private static CommentChange Changed(SendResult? result, string? answered) => result is null ? new SendIsBusy() : new CommentChanged(result, answered);

    /// <summary>
    /// A work item's state, when its revision is still <paramref name="rev"/>; null when another write is on its way. The client asks
    /// first which project the item is in, and sends nothing to one of another project.
    /// </summary>
    internal async Task<StateAnswer?> ChangeStateAsync(int id, int rev, string state)
    {
        var patch = WorkItemsClient.StatePatch(rev, state);
        WorkItem? answer = null;
        var result = await SendAsync(
            "PATCH",
            _http.BuildUri(WorkItemsClient.WorkItemPath(id)),
            Json(patch, AdoJsonContext.Default.IReadOnlyListJsonPatchOperation),
            async () => answer = await _workItems.UpdateAsync(id, patch),
            "Nothing was changed.",
            ItemResultOf);
        return result is null ? null : new StateAnswer(result, answer?.Rev ?? 0, answer?.State);
    }

    /// <summary>
    /// The answer to one approval. It goes only with <paramref name="permission"/>, which the
    /// person gave for exactly this approval and answer, and which this uses up. It counts as sent only when Azure DevOps answers with
    /// this approval and this answer of <paramref name="me"/> in it: any other yes says nothing about it.
    /// </summary>
    internal async Task<ApprovalAnswered> AnswerApprovalAsync(AnswerPermission permission, Guid id, ApprovalStatus status, string? comment, Guid me)
    {
        if (IsBusy)
        {
            return new SendIsBusy();
        }

        if (!permission.TryUse(id, status))
        {
            return new ApprovalSent(new SendResult(SendOutcome.NotSent, AnswerPermission.GoneWords));
        }

        var body = ApprovalsClient.UpdateBody(id, status, comment);
        Approval? updated = null;
        SendResult? result = await SendAsync(
            "PATCH",
            _http.BuildUri(ApprovalsClient.ApprovalsPath(_project)),
            Json(body, AdoJsonContext.Default.IReadOnlyListApprovalUpdateParameters),
            async () => updated = (await _approvals.UpdateAsync(_project, body)).FirstOrDefault(a => a.Id == id),
            "Nothing was answered.",
            AnswerResultOf,
            // A yes that does not show this answer in this approval says nothing.
            yes => yes.Outcome == SendOutcome.Sent && (updated is null || !Has(updated, status, me)) ? new SendResult(SendOutcome.MayHaveBeenSent) : yes);
        return result is null ? new SendIsBusy() : result.Outcome switch
        {
            SendOutcome.MayHaveBeenSent => new ApprovalSent(result),
            SendOutcome.Refused => new ApprovalSent(result with { Text = $"{WriteScopes.ApprovalRefused} You can answer it in the browser." }),
            SendOutcome.Sent or SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.TokenRefused
                => new ApprovalSent(result, updated),
        };
    }

    // Its steps say who answered what. An answer without steps says it only as a whole, and one with a hole in them says nothing.
    private static bool Has(Approval updated, ApprovalStatus status, Guid me) => updated.Steps is { Count: > 0 } steps
        ? steps.All(s => s is not null) && steps.Any(s => s.Status == status && PersonKey.IsSame(s.ActualApprover?.Id, me))
        : updated.Status == status;

    /// <summary>
    /// The vote of <paramref name="me"/>, the person the token belongs to, on a pull request. It goes only while
    /// <see cref="MayChangePullRequests"/>, and with <paramref name="permission"/>, given for exactly this vote on this pull request at
    /// <paramref name="commit"/>, which this uses up. It counts as sent only when Azure DevOps answers with this vote of this person.
    /// </summary>
    internal async Task<PullRequestAnswered> VoteAsync(VotePermission permission, Guid repository, int id, PullRequestVote vote, string commit, Guid me)
    {
        if (WhyNot(permission, () => permission.TryUse(id, vote, commit)) is { } no)
        {
            return no;
        }

        IdentityRefWithVote? answer = null;
        var result = await SendAsync(
            "PUT",
            _http.BuildUri(GitClient.VotePath(_project, repository, id, me)),
            Json(GitClient.VoteBody((int)vote), AdoJsonContext.Default.ReviewerVoteUpdate),
            async () => answer = await _git.SetVoteAsync(_project, repository, id, me, (int)vote),
            "Nothing was sent.",
            ex => PullRequestResultOf(ex, "Azure DevOps did not take your vote."),
            // A yes that does not show this vote of this person says nothing.
            yes => yes.Outcome == SendOutcome.Sent && (answer is null || !PersonKey.IsSame(answer.Id, me) || answer.Vote != (int)vote)
                ? new SendResult(SendOutcome.MayHaveBeenSent) : yes);
        return result is null ? new SendIsBusy() : result;
    }

    /// <summary>
    /// Auto-complete on a pull request, as <paramref name="me"/>, the person the token belongs to. It goes only while <see cref="MayChangePullRequests"/>,
    /// and with <paramref name="permission"/>, given for exactly these options on this pull request at <paramref name="commit"/>, which this
    /// uses up. It counts as sent only when Azure DevOps answers with this pull request, set by this person and merged this way, or
    /// merged already.
    /// </summary>
    internal async Task<PullRequestAnswered> SetAutoCompleteAsync(
        AutoCompletePermission permission, Guid repository, int id, GitPullRequestCompletionOptions options, string commit, Guid me)
    {
        if (WhyNot(permission, () => permission.TryUse(id, AutoCompleteChange.Set, commit, AutoCompleteQuestion.TextOf(options))) is { } no)
        {
            return no;
        }

        return await ChangeAutoCompleteAsync(
            repository, id, GitClient.AutoCompleteBody(me, options), () => _git.SetAutoCompleteAsync(_project, repository, id, me, options),
            pr => pr.Status == PullRequestStatus.Completed || PersonKey.IsSame(pr.AutoCompleteSetBy?.Id, me) && pr.CompletionOptions?.MergeStrategy == options.MergeStrategy);
    }

    /// <summary>
    /// The end of auto-complete on a pull request, whoever set it: as <see cref="SetAutoCompleteAsync"/>, without options and a commit. It counts as sent
    /// only when Azure DevOps answers with this pull request, open and without auto-complete.
    /// </summary>
    internal async Task<PullRequestAnswered> CancelAutoCompleteAsync(AutoCompletePermission permission, Guid repository, int id)
    {
        if (WhyNot(permission, () => permission.TryUse(id, AutoCompleteChange.Cancel, string.Empty, string.Empty)) is { } no)
        {
            return no;
        }

        return await ChangeAutoCompleteAsync(
            repository, id, GitClient.CancelAutoCompleteBody, () => _git.CancelAutoCompleteAsync(_project, repository, id),
            pr => pr.Status == PullRequestStatus.Active && (pr.AutoCompleteSetBy is null || PersonKey.IsSame(pr.AutoCompleteSetBy.Id, Guid.Empty)));
    }

    private async Task<PullRequestAnswered> ChangeAutoCompleteAsync(
        Guid repository, int id, PullRequestAutoCompleteUpdate body, Func<Task<GitPullRequest>> write, Func<GitPullRequest, bool> hasIt)
    {
        GitPullRequest? answer = null;
        var result = await SendAsync(
            "PATCH",
            _http.BuildUri(GitClient.PullRequestPath(_project, repository, id)),
            Json(body, AdoJsonContext.Default.PullRequestAutoCompleteUpdate),
            async () => answer = await write(),
            "Nothing was sent.",
            ex => PullRequestResultOf(ex, "Azure DevOps did not take it."),
            // A yes that does not show it on this pull request says nothing.
            yes => yes.Outcome == SendOutcome.Sent && (answer is null || answer.PullRequestId != id || !hasIt(answer)) ? new SendResult(SendOutcome.MayHaveBeenSent)
                : yes.Outcome == SendOutcome.Sent && answer!.Status == PullRequestStatus.Completed ? yes with { Text = AutoCompleteRules.DoneMerged(id) } : yes);
        return result is null ? new SendIsBusy() : result;
    }

    /// <summary>
    /// The end of a draft. It goes only while <see cref="MayChangePullRequests"/>, and with <paramref name="permission"/>, given for exactly this
    /// pull request at <paramref name="commit"/>, which this uses up. It counts as sent only when Azure DevOps answers that this pull request is no draft.
    /// </summary>
    internal async Task<PullRequestAnswered> PublishAsync(PublishPermission permission, Guid repository, int id, string commit)
    {
        if (WhyNot(permission, () => permission.TryUse(id, commit)) is { } no)
        {
            return no;
        }

        PullRequestDraftAnswer? answer = null;
        var result = await SendAsync(
            "PATCH",
            _http.BuildUri(GitClient.PullRequestPath(_project, repository, id)),
            Json(GitClient.DraftBody(false), AdoJsonContext.Default.PullRequestDraftUpdate),
            async () => answer = await _git.SetDraftAsync(_project, repository, id, isDraft: false),
            "Nothing was sent.",
            ex => PullRequestResultOf(ex, "Azure DevOps did not publish it."),
            // A yes that does not say that this one is no draft says nothing.
            yes => yes.Outcome == SendOutcome.Sent && (answer is null || answer.PullRequestId != id || answer.IsDraft != false)
                ? new SendResult(SendOutcome.MayHaveBeenSent) : yes);
        return result is null ? new SendIsBusy() : result;
    }

    /// <summary>
    /// Asks Azure DevOps whether the run of <paramref name="plan"/> could start: the same request, which says of itself that it only
    /// checks. It starts nothing, so an answer that does not come is no more than that.
    /// </summary>
    internal async Task<RunAnswered> CheckRunAsync(QueuedRunPlan plan)
    {
        if (WhyNotRun(plan) is { } why)
        {
            return new RunSent(why);
        }

        PipelineRun? answer = null;
        var result = await SendAsync(
            "POST",
            _http.BuildUri(PipelinesClient.RunsPath(_project, plan.Pipeline)),
            Json(PipelinesClient.PreviewBody(plan.Body!), AdoJsonContext.Default.RunPipelineParameters),
            async () => answer = await _pipelines.PreviewRunAsync(_project, plan.Pipeline, plan.Body!),
            NothingStarted,
            RunResultOf,
            yes => yes.Outcome == SendOutcome.MayHaveBeenSent || yes.Outcome == SendOutcome.Sent && answer is null
                ? new SendResult(SendOutcome.NotSent, $"Azure DevOps gave no answer to the check. {NothingStarted} Try again.") : yes);
        return result is null ? new SendIsBusy() : new RunSent(InRunWords(result));
    }

    /// <summary>
    /// Starts the run of <paramref name="plan"/>, the one the person was shown. It goes only while <see cref="MayStartDeployments"/>, and
    /// with <paramref name="permission"/>, given for exactly this pipeline and this body, which this uses up. It counts as started only when
    /// Azure DevOps answers with a run.
    /// </summary>
    internal async Task<RunAnswered> StartRunAsync(RunPermission permission, QueuedRunPlan plan)
    {
        if (permission.IsOver)
        {
            return new RunSent(new SendResult(SendOutcome.NotSent, RunPermission.GoneWords));
        }

        if (WhyNotRun(plan) is { } why)
        {
            permission.End();
            return new RunSent(why);
        }

        if (IsBusy)
        {
            return new SendIsBusy();
        }

        if (!permission.TryUse(plan.Pipeline, TextOf(plan)))
        {
            return new RunSent(new SendResult(SendOutcome.NotSent, RunPermission.GoneWords));
        }

        RunStarted? started = null;
        var result = await SendAsync(
            "POST",
            _http.BuildUri(PipelinesClient.RunsPath(_project, plan.Pipeline)),
            Json(plan.Body!, AdoJsonContext.Default.RunPipelineParameters),
            async () => started = RunAnswer.Of(await _pipelines.RunAsync(_project, plan.Pipeline, plan.Body!), plan) is RunStarted run ? run : null,
            NothingStarted,
            RunResultOf,
            // A yes that names no run says nothing.
            yes => yes.Outcome == SendOutcome.Sent && started is null ? new SendResult(SendOutcome.MayHaveBeenSent) : yes);
        return result is null ? new SendIsBusy() : new RunSent(InRunWords(result), started);
    }

    /// <summary>
    /// Has the stage of <paramref name="plan"/> run again on its earlier run, with all its jobs. It goes as <see cref="StartRunAsync"/> does, with
    /// <paramref name="permission"/>, given for exactly this run and this stage. The answer has no body: a yes is a yes.
    /// </summary>
    internal async Task<RunAnswered> RollBackAsync(RollBackPermission permission, RollBackPlan plan)
    {
        if (permission.IsOver)
        {
            return new RunSent(new SendResult(SendOutcome.NotSent, RollBackPermission.GoneWords));
        }

        if (WhyNotRun(plan, isWhole: plan.Run is not null) is { } why)
        {
            permission.End();
            return new RunSent(why);
        }

        if (IsBusy)
        {
            return new SendIsBusy();
        }

        var (run, stage) = (plan.Run!.RunId, plan.Target.Target.Stage);
        if (!permission.TryUse(run, stage))
        {
            return new RunSent(new SendResult(SendOutcome.NotSent, RollBackPermission.GoneWords));
        }

        var result = await SendAsync(
            "PATCH",
            _http.BuildUri(BuildClient.StagePath(_project, run, stage)),
            Json(BuildClient.RetryStage(allJobs: true), AdoJsonContext.Default.UpdateStageParameters),
            () => _builds.RetryStageAsync(_project, run, stage, allJobs: true),
            NothingStarted,
            RollBackResultOf);
        return result is null ? new SendIsBusy() : new RunSent(InRunWords(result), Again: result.Outcome == SendOutcome.Sent ? run : null);
    }

    /// <summary>
    /// Creates the tag of <paramref name="plan"/>: one new ref, never one that is there. It goes only while <see cref="MayStartDeployments"/>,
    /// as pipelines may start on it, and with <paramref name="permission"/>, given for exactly this repository, name and commit. Azure DevOps
    /// answers a refusal with a 200 too, so it is created only when the answer says so.
    /// </summary>
    internal async Task<TagAnswered> CreateTagAsync(TagPermission permission, TagPlan plan)
    {
        if (permission.IsOver)
        {
            return new SendResult(SendOutcome.NotSent, TagPermission.GoneWords);
        }

        if (!MayStartDeployments())
        {
            permission.End();
            return new SendResult(SendOutcome.NotSent, $"{NothingCreated} {WriteScopes.StartDeployments} is off in Settings.");
        }

        if (IsBusy)
        {
            return new SendIsBusy();
        }

        var (repository, name, commit) = (plan.Repository, plan.Wanted.Name, plan.Commit.Id);
        if (!permission.TryUse(repository, name, commit))
        {
            return new SendResult(SendOutcome.NotSent, TagPermission.GoneWords);
        }

        GitRefUpdateResult? answer = null;
        var result = await SendAsync(
            "POST",
            _http.BuildUri(GitClient.RefsPath(_project, repository)),
            Json(GitClient.TagBody(name, commit), AdoJsonContext.Default.IReadOnlyListGitRefUpdate),
            async () => answer = await _git.CreateTagAsync(_project, repository, name, commit),
            NothingCreated,
            TagResultOf,
            yes => yes.Outcome != SendOutcome.Sent ? yes
                : answer is { Success: false, UpdateStatus: var status } ? new SendResult(SendOutcome.Rejected, $"{NothingCreated} {TagWords.Of(status)}")
                // A yes about another tag or another commit says nothing of this one.
                : answer is { Success: true } made && (made.Name ?? GitRefs.TagsPrefix + name) == GitRefs.TagsPrefix + name
                    && string.Equals(made.NewObjectId ?? commit, commit, StringComparison.OrdinalIgnoreCase) ? yes
                : new SendResult(SendOutcome.MayHaveBeenSent));
        return result is null ? new SendIsBusy() : result.Outcome == SendOutcome.Refused ? result with { Text = WriteScopes.TagRefused } : result;
    }

    /// <summary>The body of a plan as it is sent: what a <see cref="RunPermission"/> is for.</summary>
    internal static string TextOf(QueuedRunPlan plan) => System.Text.Encoding.UTF8.GetString(Json(plan.Body!, AdoJsonContext.Default.RunPipelineParameters));

    private SendResult? WhyNotRun(QueuedRunPlan plan) => WhyNotRun(plan, isWhole: plan.Body is not null);

    private SendResult? WhyNotRun(DeploymentPlan plan, bool isWhole) =>
        !MayStartDeployments() ? new(SendOutcome.NotSent, $"{NothingStarted} {WriteScopes.StartDeployments} is off in Settings.")
        : plan.Problem is not null || !isWhole ? new(SendOutcome.NotSent, $"{NothingStarted} {plan.Problem ?? "Something is still to be chosen."}")
        : null;

    private static SendResult InRunWords(SendResult result) => result.Outcome == SendOutcome.Refused ? result with { Text = WriteScopes.RunRefused } : result;

    // What keeps back a write that needs Change pull requests. Null: the permission is used up, and it goes.
    private PullRequestAnswered? WhyNot(Permission permission, Func<bool> tryUse)
    {
        // First: a session that another took the place of may not vote either, and there the switch is not the reason.
        if (permission.IsOver)
        {
            return new SendResult(SendOutcome.NotSent, PullRequestTurn.GoneWords);
        }

        if (!MayChangePullRequests())
        {
            permission.End();
            return IsOff with { Text = $"Nothing was sent: {IsOff.Text}" };
        }

        if (IsBusy)
        {
            return new SendIsBusy();
        }

        // Written out: in a conditional, null would become an answer without a value, which is not null.
        if (!tryUse())
        {
            return new SendResult(SendOutcome.NotSent, PullRequestTurn.GoneWords);
        }

        return null;
    }

    private static byte[] Json<T>(T body, JsonTypeInfo<T> type) => JsonSerializer.SerializeToUtf8Bytes(body, type);

    // finalOf: what the answer means where a yes alone does not say it.
    private async Task<SendResult?> SendAsync(string method, Uri to, byte[] body, Func<Task> write, string unsentWords,
        Func<AdoApiException, SendResult> resultOf, Func<SendResult, SendResult>? finalOf = null)
    {
        var isUnsent = false;
        var result = await SendOnceAsync(method, to, body, Watched, unsentWords, resultOf);
        if (result is null)
        {
            return null;
        }

        result = finalOf?.Invoke(result) ?? result;

        // A no to the read before the write says nothing about what the token may write.
        if (!isUnsent && PhoneWrites.Find(_http.Organization, _project, method, to, body) is { } line)
        {
            try
            {
                Ended?.Invoke(line, result.Outcome);
            }
#pragma warning disable CA1031 // Whoever listens writes to the phone's storage, which can be full: how the write ended is known, and stays that.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }

        return result;

        async Task Watched()
        {
            try
            {
                await write();
            }
            catch (AdoApiException ex)
            {
                isUnsent = ex.NothingWasSent;
                throw;
            }
        }
    }

    private async Task<SendResult?> SendOnceAsync(string method, Uri to, byte[] body, Func<Task> write, string unsentWords, Func<AdoApiException, SendResult> resultOf)
    {
        if (_isStopped)
        {
            return GoneOn;
        }

        if (IsBusy)
        {
            return null;
        }

        IsBusy = true;
        try
        {
            using (_permit.Allow(method, to, body))
            {
                await write();
            }

            return new SendResult(SendOutcome.Sent);
        }
        catch (AdoApiException ex) when (ex.Kind is AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired)
        {
            return await IsTokenRefusedAsync()
                ? new SendResult(SendOutcome.TokenRefused, $"Azure DevOps no longer accepts the token. It has expired or was revoked. {unsentWords}")
                : new SendResult(SendOutcome.Refused, RefusedWords);
        }
        catch (AdoApiException ex)
        {
            return resultOf(ex);
        }
        catch (RequestRefusedException)
        {
            return new SendResult(SendOutcome.NotSent, "The app stopped it before it left the phone.");
        }
#pragma warning disable CA1031 // Whatever happens is told, and what is not known is told as that.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new SendResult(SendOutcome.MayHaveBeenSent);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private const string NothingStarted = "Nothing was started.";
    private const string NothingCreated = "Nothing was created.";
    private const string RefusedWords = "Azure DevOps refused it.";
    private const string KeptWords = "Your text is kept: only a new token is needed.";

    // An answer that says no leaves the item as it was: the test of the revision and the change are one request, taken whole or not.
    private SendResult ItemResultOf(AdoApiException ex) => ex switch
    {
        { WriteMayHaveArrived: false, StatusCode: System.Net.HttpStatusCode.Conflict or System.Net.HttpStatusCode.PreconditionFailed } =>
            new(SendOutcome.ChangedMeanwhile, "It is not as it was shown any more, so it was not changed this time. It is read again."),
        { WriteMayHaveArrived: false, NothingWasSent: false, StatusCode: System.Net.HttpStatusCode.BadRequest, ServerMessage: { Length: > 0 } words } =>
            new(SendOutcome.Rejected, $"Azure DevOps did not change it: {words}"),
        _ => ResultOf(ex),
    };

    // Azure DevOps says no to an approval that was answered, or timed out, since it was read a moment ago.
    private SendResult AnswerResultOf(AdoApiException ex) => ex switch
    {
        {
            WriteMayHaveArrived: false, NothingWasSent: false, StatusCode: System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound
                or System.Net.HttpStatusCode.Conflict or System.Net.HttpStatusCode.PreconditionFailed
        } => new(SendOutcome.ChangedMeanwhile, "Azure DevOps did not take your answer. It may have been answered meanwhile, or no longer waits. It is read again."),
        _ => ResultOf(ex),
    };

    // Of a like or a reaction, in the desktop's words.
    private SendResult ToggleResultOf(AdoApiException ex, Func<AdoApiException, string> words)
    {
        if (ex is { WriteMayHaveArrived: false, NothingWasSent: false, StatusCode: System.Net.HttpStatusCode.Conflict })
        {
            return new(SendOutcome.Sent);
        }

        if (ex is { WriteWasAccepted: false, WriteMayHaveArrived: true })
        {
            return new(SendOutcome.MayHaveBeenSent, words(ex));
        }

        return ex is { NothingWasSent: false, Kind: AdoErrorKind.NotFound }
            ? new(SendOutcome.ChangedMeanwhile, words(ex))
            : ResultOf(ex);
    }

    private SendResult PullRequestResultOf(AdoApiException ex, string no) => ex switch
    {
        {
            WriteMayHaveArrived: false, NothingWasSent: false, StatusCode: System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound
                or System.Net.HttpStatusCode.Conflict or System.Net.HttpStatusCode.PreconditionFailed
        } => new(SendOutcome.ChangedMeanwhile, $"{no} The pull request may have been closed or changed meanwhile."),
        _ => ResultOf(ex),
    };

    // Azure DevOps says itself what is wrong with a run: a parameter, a tag that is gone, a pipeline that is off.
    private SendResult RunResultOf(AdoApiException ex) => RunResultOf(ex, "run", "Its pipeline or its version may be gone, or the pipeline is turned off.");

    private SendResult RollBackResultOf(AdoApiException ex) => RunResultOf(ex, "roll back", "Its run may be gone, or runs again already.");

    private SendResult RunResultOf(AdoApiException ex, string what, string mayBe) => ex switch
    {
        { WriteMayHaveArrived: false, NothingWasSent: false, StatusCode: System.Net.HttpStatusCode.BadRequest, ServerMessage: { Length: > 0 } words } =>
            new(SendOutcome.Rejected, $"Azure DevOps did not take the {what}: {words} {NothingStarted}"),
        {
            WriteMayHaveArrived: false, NothingWasSent: false, StatusCode: System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound
                or System.Net.HttpStatusCode.Conflict or System.Net.HttpStatusCode.PreconditionFailed
        } => new(SendOutcome.Rejected, $"Azure DevOps did not take the {what}. {mayBe} {NothingStarted}"),
        _ => ResultOf(ex) is { Outcome: SendOutcome.NotSent } no ? no with { Text = $"{no.Text} {NothingStarted}" } : ResultOf(ex),
    };

    // A person who may not create tags is told so: that is no word about the token.
    private SendResult TagResultOf(AdoApiException ex) => ex switch
    {
        { WriteMayHaveArrived: false, NothingWasSent: false } when TagWords.IsPermission(ex) => new(SendOutcome.Rejected, $"{NothingCreated} {TagWords.Permission}"),
        { WriteWasAccepted: true } => new(SendOutcome.MayHaveBeenSent),
        { WriteMayHaveArrived: false, NothingWasSent: false, StatusCode: System.Net.HttpStatusCode.BadRequest, ServerMessage: { Length: > 0 } words } =>
            new(SendOutcome.Rejected, $"{NothingCreated} Azure DevOps did not take the tag: {words}"),
        {
            WriteMayHaveArrived: false, NothingWasSent: false, StatusCode: System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound
                or System.Net.HttpStatusCode.Conflict or System.Net.HttpStatusCode.PreconditionFailed
        } => new(SendOutcome.Rejected, $"{NothingCreated} Azure DevOps did not take the tag. The repository may be gone, or you may not see it any more."),
        _ => ResultOf(ex) is { Outcome: SendOutcome.NotSent } no ? no with { Text = $"{NothingCreated} {no.Text}" } : ResultOf(ex),
    };

    private SendResult ResultOf(AdoApiException ex) => ex switch
    {
        // Its answer could not be read, but it said yes.
        { WriteWasAccepted: true } => new(SendOutcome.Sent),
        { WriteMayHaveArrived: true } => new(SendOutcome.MayHaveBeenSent),
        { Kind: AdoErrorKind.Forbidden } => new(SendOutcome.Refused, RefusedWords),
        { Kind: AdoErrorKind.Network } => new(SendOutcome.NotSent, "There is no connection to Azure DevOps."),
        { Kind: AdoErrorKind.NotFound } => new(SendOutcome.NotSent, "It is gone, or you may not see it any more."),
        { Kind: AdoErrorKind.OtherProject } => new(SendOutcome.NotSent, "It is in another project."),
        { Kind: AdoErrorKind.RateLimited } => new(SendOutcome.NotSent, Trouble.Of(ex, ReadSubject.Discussion, _time).Text),
        { StatusCode: System.Net.HttpStatusCode.Conflict or System.Net.HttpStatusCode.PreconditionFailed } =>
            new(SendOutcome.NotSent, "It was changed at the same moment. Try again."),

        // The read before it failed: the write itself was never offered.
        { NothingWasSent: true } => new(SendOutcome.NotSent, "Azure DevOps could not say which project it is in, and the app asks that first. Try again."),
        // What the lines above do not know, of whatever kind, was not taken: a write that may have arrived is said first.
        _ => new(SendOutcome.NotSent, "Azure DevOps did not take it."),
    };

    // A token without the permission is answered with a 401 too. Who it belongs to can be read with any token that works, so
    // that is asked once: a permission that is missing must not stop what the token does read.
    private async Task<bool> IsTokenRefusedAsync()
    {
        try
        {
            await _core.GetConnectionDataAsync();
            return false;
        }
        catch (AdoApiException ex)
        {
            return ex.Kind is AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired;
        }
#pragma warning disable CA1031 // The write was refused, whatever became of this question.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }
}
