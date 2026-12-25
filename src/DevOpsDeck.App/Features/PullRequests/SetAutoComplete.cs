using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Sets auto-complete as me: <c>PATCH …/pullRequests/{id}</c> with <c>autoCompleteSetBy</c> and
/// <c>completionOptions</c>. Keeps the completion options already on the pull request; without any, it uses the user's
/// <see cref="AutoCompleteDefaults"/> from Settings (delete the source branch: on; complete linked work items: off,
/// unless changed). Always sends a merge strategy, so Azure DevOps never falls back to a merge commit a branch policy blocks:
/// the one <see cref="MergeStrategyRules.Decided"/> gives, else the one chosen in the dialog (<see cref="AutoCompleteForm"/>).
/// Shortcut: C.
/// </summary>
public static class SetAutoComplete
{
    /// <summary>Whether it can be set (<see cref="AutoCompleteRules.CheckSet"/>).</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr) => AutoCompleteRules.CheckSet(pr);

    /// <inheritdoc cref="AutoCompleteRules.Strategy"/>
    public static MergeStrategyChoice? Strategy(PullRequestSnapshot pr, PullRequestMergeStrategy? profileDefault) => AutoCompleteRules.Strategy(pr, profileDefault);

    /// <inheritdoc cref="AutoCompleteRules.Options"/>
    public static GitPullRequestCompletionOptions Options(PullRequestSnapshot pr, PullRequestMergeStrategy strategy, AutoCompleteDefaults defaults) =>
        AutoCompleteRules.Options(pr, strategy, defaults);

    /// <summary>
    /// What happens to the source branch and the linked work items, in words, for the confirm dialog, with where those
    /// two choices come from.
    /// </summary>
    public static string AfterMerge(PullRequestSnapshot pr, GitPullRequestCompletionOptions options)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var source = pr.Completion is null ? "your defaults in Settings" : "the pull request's own options";
        return $"Then {AutoCompleteRules.BranchAfter(pr, options)} and {AutoCompleteRules.WorkItemsAfter(options)} ({source}).";
    }

    /// <summary>What is sent again from the pull request's own options (<see cref="AutoCompleteRules.Kept"/>), after a sentence.</summary>
    public static string Kept(GitPullRequestCompletionOptions options) => string.Concat(AutoCompleteRules.Kept(options).Select(k => $" {k}"));

    /// <param name="defaults">The user's auto-complete options from Settings, used when the pull request has none.</param>
    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Guid me, AutoCompleteDefaults defaults, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var profileDefault = connection.Profile.PullRequests?.DefaultMergeStrategy;
        var title = $"Set auto-complete on !{pr.Id}?";
        const string Confirm = "Set auto-complete";
        if (Strategy(pr, profileDefault) is not { } choice)
        {
            // Only the strategy is open: what else happens is the same whichever is chosen.
            var form = new AutoCompleteForm(connection, pr, me, defaults);
            return ActionRequest.ForForm(title, Consequence(connection, pr, defaults, string.Empty), form, Confirm) with { Refresh = refresh };
        }

        var strategy = $" Merge strategy: {MergeStrategyRules.Describe(choice.Strategy)} ({MergeStrategyRules.DescribeSource(choice.Source, pr.TargetBranch)}).";
        return ActionRequest.ForWrite(
            title,
            Consequence(connection, pr, defaults, strategy),
            Request(connection, pr, me, Options(pr, choice.Strategy, defaults)),
            SubjectOf(pr),
            Confirm,
            ct => SendAsync(connection, pr, me, Options(pr, choice.Strategy, defaults), ct)) with
        {
            SuccessMessage = Done(pr, choice.Strategy),
            Refresh = refresh,
        };
    }

    internal static string SubjectOf(PullRequestSnapshot pr) => $"{pr.Repository} · {pr.SourceBranch} → {pr.TargetBranch}";

    internal static string Done(PullRequestSnapshot pr, PullRequestMergeStrategy strategy) =>
        AutoCompleteRules.DoneSet(pr.Id, strategy);

    internal static WriteRequest Request(ActiveConnection connection, PullRequestSnapshot pr, Guid me, GitPullRequestCompletionOptions options) =>
        WriteRequest.Json(
            connection.Http, "PATCH", GitClient.PullRequestPath(connection.Project, pr.RepositoryId, pr.Id), GitClient.AutoCompleteBody(me, options),
            AdoJsonContext.Default.PullRequestAutoCompleteUpdate);

    internal static Task SendAsync(ActiveConnection connection, PullRequestSnapshot pr, Guid me, GitPullRequestCompletionOptions options, CancellationToken cancellationToken) =>
        connection.Git.SetAutoCompleteAsync(connection.Project, pr.RepositoryId, pr.Id, me, options, cancellationToken);

    private static string Consequence(ActiveConnection connection, PullRequestSnapshot pr, AutoCompleteDefaults defaults, string strategy)
    {
        var options = AutoCompleteRules.OptionsOf(pr, defaults);
        return $"Azure DevOps completes the pull request as you once every required policy and review passes. {AfterMerge(pr, options)}"
            + $"{strategy}{Kept(options)}{MergeQueueNote.OnSet(connection.Profile.MergeQueue, pr)}";
    }
}
