using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>A check of a pull request, the subject Re-queue acts on.</summary>
/// <param name="PullRequest">The pull request.</param>
/// <param name="Check">The check (a row of its Checks list).</param>
public sealed record CheckSubject(PullRequestSnapshot PullRequest, CheckRow Check);

/// <summary>
/// Re-queues a build validation check, as the web's Re-queue button does: <c>PATCH
/// {project}/_apis/policy/evaluations/{evaluationId}?api-version=7.1-preview.1</c> with no body ("Evaluations - Requeue
/// Policy Evaluation"; unverified against Azure DevOps, see quirks.md). Azure DevOps queues a new build of the policy's
/// pipeline for the pull request (on its current merge commit), cancelling one still running. Offered on a build check
/// that failed (a cancelled build fails its check too) or whose build expired, on an active pull request, a draft
/// included (the web queues a draft's build validation too); not on one queued, running, passed or just queued again,
/// not on a status check (posted by another service: no evaluation to re-queue), not without an evaluation id. Key: Q
/// on the check under the cursor of a focused detail or side pane.
/// </summary>
/// <remarks>
/// A pipeline the profile deploys with may deploy the pull request's code when its deploy stage runs for one: the dialog then
/// has the deploy rules of a run that cannot be compared (docs/agents/ways-to-deploy.md, "Every way to production").
/// </remarks>
public static class RequeueCheck
{
    /// <summary>Whether <paramref name="subject"/>'s check can be re-queued now, and if not, why.</summary>
    public static ActionAvailability Check(CheckSubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (PullRequestRules.Closed(subject.PullRequest) is { } closed)
        {
            return closed;
        }

        var check = subject.Check;
        if (check.IsStatus)
        {
            return ActionAvailability.Unavailable(StatusReason);
        }

        if (subject.PullRequest.DetailsReadAt is not null)
        {
            return ActionAvailability.Unavailable(KeptReason);
        }

        // Before !IsBuild: a row cached by a version without these fields has neither, and must not be called "not a
        // build validation"; the next refresh reads them.
        if (check.EvaluationId is null)
        {
            return ActionAvailability.Unavailable(NoEvaluationReason);
        }

        if (!check.IsBuild)
        {
            return ActionAvailability.Unavailable("Only a build validation can be queued again.");
        }

        if (check.IsQueuedAgain)
        {
            return ActionAvailability.Unavailable("It was just queued again; the next refresh shows its new run.");
        }

        return check.IsExpired ? ActionAvailability.Available : check.Status switch
        {
            StatusKind.Failed => ActionAvailability.Available,
            StatusKind.Running => ActionAvailability.Unavailable("Its build is running."),
            StatusKind.Succeeded => ActionAvailability.Unavailable("It passed."),
            StatusKind.Neutral or StatusKind.Waiting => ActionAvailability.Unavailable("It is queued or waiting already."),
        };
    }

    /// <summary>
    /// The confirm: which check (and pipeline) runs again for which pull request, and the request it sends (one object,
    /// shown and sent). When it is sent the check is looked at again as <paramref name="current"/> has it (a refresh may
    /// have shown it running or passed, or the pull request completed, while the dialog was open): nothing is sent unless
    /// it can still be re-queued. On success <paramref name="queued"/> (the check shows queued), then
    /// <paramref name="refresh"/>. A failure becomes the dialog's error in words (<see cref="Failure"/>).
    /// </summary>
    public static ActionRequest Create(ActiveConnection connection, CheckSubject subject, Func<CheckSubject?>? current, Action? queued, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(subject);
        var (pr, check) = (subject.PullRequest, subject.Check);
        var evaluationId = check.EvaluationId ?? throw new ArgumentException("The check has no evaluation id.", nameof(subject));
        var call = GitClient.RequeuePolicyEvaluation(connection.Project, evaluationId);
        var what = check.IsExpired ? "its build expired" : "it failed";
        var deploys = MayDeploy(connection.Profile, check);
        var production = TypedNames.For(deploys.Where(t => connection.Profile.IsProduction(t.Environment)).Select(t => t.Environment));
        return ActionRequest.ForWrite(
            $"Re-queue {check.Name} on !{pr.Id}?",
            $"Azure DevOps queues a new run of the {check.Name} build validation for !{pr.Id} ({what}), on the pull request's "
                + "current merge commit, and cancels a run of it still going. The check shows queued until the run starts.",
            WriteRequest.WithoutBody(connection.Http, PolicyEvaluationRequeue.Method, call.Path, call.ApiVersion),
            pr.About,
            "Re-queue",
            async ct =>
            {
                if (current is not null)
                {
                    if (current() is not { } now)
                    {
                        throw new ActionFailedException($"Nothing was sent: {check.Name} is no longer among !{pr.Id}'s checks. Refresh and look again.");
                    }

                    if (Check(now) is { CanRun: false } changed)
                    {
                        throw new ActionFailedException($"Nothing was sent: {check.Name} changed while this was open. {changed.Reason}");
                    }
                }

                try
                {
                    await connection.Git.RequeuePolicyEvaluationAsync(call, ct);
                }
                catch (AdoApiException ex)
                {
                    throw new ActionFailedException(Failure(check.Name, ex), ex);
                }

                queued?.Invoke();
            }) with
        {
            Name = RequestName,
            Warning = deploys.Count == 0 ? null
                : $"Its pipeline has stages that deploy {WordText.Join([.. deploys.Select(t => $"{t.App} · {t.Environment}")])}. "
                    + "If they run for a pull request, they put its code there, and what runs there now was not compared with it: that may be newer.",
            IsDestructive = deploys.Count > 0,
            ConfirmsOnEnter = production is null,
            RequiredName = production?.Text,
            RequiredNameOf = production?.Of ?? "environment",
            SuccessMessage = $"Re-queued {check.Name} on !{pr.Id}.",
            Refresh = refresh,
        };
    }

    /// <summary>
    /// The deploy targets a new run of <paramref name="check"/>'s pipeline may deploy: by the stage, as a rerun of a pull
    /// request's run is judged (the jobs of a pipeline without stages build and test). Whether the stage runs for a pull request
    /// is the pipeline's decision, which the app cannot know before the run.
    /// </summary>
    private static IReadOnlyList<DeployTarget> MayDeploy(ConnectionProfile profile, CheckRow check) => check.PipelineId is { } pipeline
        ? [.. profile.Targets.Where(t => t.Pipelines.Contains(pipeline) && !PipelineRunRules.IsImplicitStage(t.Stage))]
        : [];

    /// <summary>Why a status check is not re-queued (its tooltip says it).</summary>
    public const string StatusReason =
        "Not re-queued from here: a status check is posted by its own service, with no build to queue again (its page may have a way).";

    /// <summary>Why nothing is re-queued from checks the list kept: the pane's own read of them is not in, or failed.</summary>
    public const string KeptReason = "This check is from an earlier read and is being read again. If that fails, press F5.";

    /// <summary>Why a check without an evaluation id is not re-queued (also a row cached before the id was kept).</summary>
    public const string NoEvaluationReason =
        "Azure DevOps has not said which evaluation this check is (a refresh reads it again), so it cannot be queued again.";

    /// <summary>The request's fixed name in the log (a check's name is never logged).</summary>
    public const string RequestName = "Re-queue a check";

    /// <summary>
    /// A failure in words, then what Azure DevOps answered (its safe message). A refusal (400, 403, 404, 409 and other
    /// answers in the 400s, a rate limit, a token not accepted) says the check was not re-queued and why; a failure that leaves the
    /// outcome unknown (no answer, a server error, a timeout) says so, and to look before trying again: the
    /// call is not idempotent, and a second one cancels the build the first may have started.
    /// </summary>
    public static string Failure(string check, AdoApiException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var status = exception.StatusCode is { } code ? (int)code : 0;

        var refused = !exception.WriteMayHaveArrived;
        var words = !refused
            ? $"It is not known whether {check} was queued again: Azure DevOps {Unanswered(exception.Kind, status)}. Refresh and look at the check before "
                + "trying again: a second re-queue cancels the run the first may have started."
            : exception.Kind switch
            {
                AdoErrorKind.Forbidden => $"{check} was not re-queued: it needs permission to contribute to pull requests in this repository.",
                AdoErrorKind.NotFound => $"{check} was not re-queued: Azure DevOps no longer has this check's evaluation, so the policy may no longer apply. Refresh and look again.",
                AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired => $"{check} was not re-queued: Azure DevOps did not accept {(exception.SignIn.HasScopes ? "the token. Replace it" : "your Azure CLI sign-in. See")} in Settings › Connection.",
                AdoErrorKind.RateLimited => $"{check} was not re-queued: Azure DevOps asked to slow down. Try again in a moment.",
                AdoErrorKind.Network or AdoErrorKind.Server or AdoErrorKind.OtherProject or AdoErrorKind.Unexpected => status == 409
                    ? $"{check} was not re-queued: Azure DevOps refused it as a conflict (the evaluation changed meanwhile). Refresh and look again."
                    : $"{check} was not re-queued: Azure DevOps refused it (HTTP {status}); the policy may no longer apply, or the pull request changed. Refresh and look again.",
            };
        return $"{words} ({exception.Message})";

        static string Unanswered(AdoErrorKind kind, int status) => kind switch
        {
            AdoErrorKind.Network => "did not answer",
            AdoErrorKind.RateLimited => "asked to slow down",
            AdoErrorKind.Server => $"had an error of its own (HTTP {status})",
            AdoErrorKind.SignInRequired or AdoErrorKind.Unauthorized or AdoErrorKind.Forbidden or AdoErrorKind.NotFound or AdoErrorKind.OtherProject or AdoErrorKind.Unexpected =>
                status == 408 ? "timed out" : "answered in a way that does not say",
        };
    }
}
