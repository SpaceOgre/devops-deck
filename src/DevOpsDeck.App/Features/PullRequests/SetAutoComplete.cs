using System.Globalization;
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
    /// <summary>Not on a draft, and not when it is already set.</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        if (pr.IsDraft)
        {
            return ActionAvailability.Unavailable("A draft cannot auto-complete; publish it first.");
        }

        return pr.AutoCompleteSetBy is { } setBy
            ? ActionAvailability.Unavailable($"Auto-complete is already set by {setBy}.")
            : ActionAvailability.Available;
    }

    /// <summary>The merge strategy to send and why, or null when nothing decides it and the dialog asks (<see cref="MergeStrategyRules.Decided"/>).</summary>
    public static MergeStrategyChoice? Strategy(PullRequestSnapshot pr, PullRequestMergeStrategy? profileDefault)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return MergeStrategyRules.Decided(MergeStrategyRules.Own(pr.Completion, pr.MergePolicy), pr.MergePolicy, profileDefault);
    }

    /// <summary>
    /// The completion options to send: the pull request's own, else the user's <paramref name="defaults"/>, always
    /// with <paramref name="strategy"/>.
    /// </summary>
    public static GitPullRequestCompletionOptions Options(PullRequestSnapshot pr, PullRequestMergeStrategy strategy, AutoCompleteDefaults defaults)
    {
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(defaults);
        return pr.Completion is { } current
            ? current.ToOptions() with { MergeStrategy = strategy }
            : new GitPullRequestCompletionOptions(strategy, defaults.DeleteSourceBranch, defaults.TransitionWorkItems);
    }

    /// <summary>
    /// What happens to the source branch and the linked work items, in words, for the confirm dialog, with where those
    /// two choices come from.
    /// </summary>
    public static string AfterMerge(PullRequestSnapshot pr, GitPullRequestCompletionOptions options)
    {
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(options);
        var branch = options.DeleteSourceBranch == true ? $"{pr.SourceBranch} is deleted" : $"{pr.SourceBranch} is kept";
        var workItems = options.TransitionWorkItems == true
            ? "linked work items move on to their next state (such as Resolved or Closed)"
            : "linked work items are left as they are";
        var source = pr.Completion is null ? "your defaults in Settings" : "the pull request's own options";
        return $"Then {branch} and {workItems} ({source}).";
    }

    /// <summary>
    /// What is sent again from the pull request's own options and is no choice of this dialog: its merge commit message
    /// and the checks auto-complete was told not to wait for; empty when it has neither.
    /// </summary>
    public static string Kept(GitPullRequestCompletionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var kept = string.Empty;
        if (options.AutoCompleteIgnoreConfigIds is { Count: > 0 } ignored)
        {
            var checks = ignored.Count == 1 ? "1 optional check" : $"{ignored.Count.ToString(CultureInfo.InvariantCulture)} optional checks";
            kept += $" As before, it does not wait for {checks}.";
        }

        if (options.MergeCommitMessage?.Trim() is { Length: > 0 } message)
        {
            var line = message.ReplaceLineEndings(" ");
            kept += $" The merge commit message stays: \"{(line.Length > 200 ? string.Concat(line.AsSpan(0, 199), "…") : line)}\"";
        }

        return kept;
    }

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
        $"Auto-complete set on !{pr.Id} ({MergeStrategyRules.Describe(strategy).ToLowerInvariant()}).";

    internal static WriteRequest Request(ActiveConnection connection, PullRequestSnapshot pr, Guid me, GitPullRequestCompletionOptions options) =>
        WriteRequest.Json(
            connection.Http, "PATCH", GitClient.PullRequestPath(connection.Project, pr.RepositoryId, pr.Id), GitClient.AutoCompleteBody(me, options),
            AdoJsonContext.Default.PullRequestAutoCompleteUpdate);

    internal static Task SendAsync(ActiveConnection connection, PullRequestSnapshot pr, Guid me, GitPullRequestCompletionOptions options, CancellationToken cancellationToken) =>
        connection.Git.SetAutoCompleteAsync(connection.Project, pr.RepositoryId, pr.Id, me, options, cancellationToken);

    private static string Consequence(ActiveConnection connection, PullRequestSnapshot pr, AutoCompleteDefaults defaults, string strategy)
    {
        var options = pr.Completion?.ToOptions() ?? new GitPullRequestCompletionOptions(null, defaults.DeleteSourceBranch, defaults.TransitionWorkItems);
        return $"Azure DevOps completes the pull request as you once every required policy and review passes. {AfterMerge(pr, options)}"
            + $"{strategy}{Kept(options)}{MergeQueueNote.OnSet(connection, pr)}";
    }
}
