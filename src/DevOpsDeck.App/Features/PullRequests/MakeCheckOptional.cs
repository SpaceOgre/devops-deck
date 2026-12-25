using System.Text.Json;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Stops auto-complete waiting for one optional branch policy on this pull request.</summary>
internal static class MakeCheckOptional
{
    internal static bool IsAutoCompleting(PullRequestSnapshot pr) =>
        PullRequestRules.IsAutoCompleting(pr);

    /// <summary>Whether the list left out what auto-complete waits for, so that the pull request is read by its id.</summary>
    internal static bool NeedsCompletionRead(PullRequestSnapshot pr) =>
        !pr.CompletionReadById && pr.Completion?.AutoCompleteIgnoreConfigIds is null
        && IsAutoCompleting(pr)
        && (pr.AutoCompleteOnlyChecks.Count > 0 || pr.Checks.Any(c => c.OptionalPolicyConfigurationId is > 0));

    internal static bool CanRun(CheckSubject subject) =>
        subject.Check is { IsBlocking: false, Status: not StatusKind.Succeeded }
        && IsWaitingFor(subject.PullRequest, subject.Check.OptionalPolicyConfigurationId);

    internal static bool IsWaitingFor(PullRequestSnapshot pr, int? configurationId) =>
        PullRequestRules.IsWaitingFor(pr, configurationId);

    internal static bool MatchesActivePullRequest(PullRequestSnapshot pr, GitPullRequest latest) =>
        latest.Status == PullRequestStatus.Active && !latest.IsDraft && latest.Repository?.Id == pr.RepositoryId
        && string.Equals(PullRequestRules.BranchName(latest.TargetRefName), pr.TargetBranch, StringComparison.Ordinal)
        && Guid.TryParse(latest.AutoCompleteSetBy?.Id, out var setBy) && setBy != Guid.Empty
        && Guid.TryParse(pr.AutoCompleteSetById, out var expected) && setBy == expected;

    internal static ActionRequest Create(
        ActiveConnection connection,
        CheckSubject subject,
        Func<CheckSubject?> current,
        Action applied,
        Action refresh)
    {
        var (pr, check) = subject;
        var id = check.OptionalPolicyConfigurationId!.Value;
        var options = pr.Completion!.ToOptions();
        var ignore = options.AutoCompleteIgnoreConfigIds!;
        var originalOptions = new PullRequestCompletionUpdate(options);
        var body = new PullRequestCompletionUpdate(options with { AutoCompleteIgnoreConfigIds = [.. ignore, id] });
        var json = AdoJsonContext.Default.PullRequestCompletionUpdate;
        var path = GitClient.PullRequestPath(connection.Project, pr.RepositoryId, pr.Id);
        var originalBody = JsonSerializer.Serialize(originalOptions, json);

        return ActionRequest.ForWrite(
            $"Make {check.Name} optional on !{pr.Id}?",
            $"Auto-complete for !{pr.Id} will stop waiting for {check.Name}. The pull request can complete immediately if the remaining requirements are satisfied.",
            WriteRequest.Json(connection.Http, "PATCH", path, body, json),
            pr.About,
            "Make optional",
            async ct =>
            {
                var latest = await connection.Git.GetPullRequestAsync(connection.Project, pr.Id, ct);
                if (!MatchesActivePullRequest(pr, latest)
                    || latest.CompletionOptions is not { } latestOptions
                    || CompletionSettings.From(latestOptions) is not { HasPolicyBypass: false } completion
                    || JsonSerializer.Serialize(new PullRequestCompletionUpdate(completion.ToOptions()), json) != originalBody
                    || current() is not { } now || !CanRun(now) || now.Check.OptionalPolicyConfigurationId != id)
                {
                    throw new ActionNotSentException($"The check or auto-complete settings on !{pr.Id} changed. Review the refreshed check and try again.");
                }

                await connection.Git.UpdateCompletionOptionsAsync(connection.Project, pr.RepositoryId, pr.Id, body, ct);
                applied();
            }) with
        {
            Name = "Make a check optional",
            SuccessMessage = $"Auto-complete on !{pr.Id} will stop waiting for {check.Name}.",
            Refresh = refresh,
        };
    }
}
