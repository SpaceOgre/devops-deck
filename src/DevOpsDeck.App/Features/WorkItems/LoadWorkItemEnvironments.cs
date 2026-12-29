using System.Globalization;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>One change's row in the pane's Environments section.</summary>
/// <param name="Change">The change.</param>
/// <param name="Branch">The branch it went into (none for a commit).</param>
/// <param name="IsCounted">Whether it counts (<see cref="WorkItemEnvironmentsRule.Counts"/>): it then has cells.</param>
/// <param name="IsPort">Whether it is a port to main of a release branch fix on the same item.</param>
/// <param name="FirstVersion">The version tag that first carried it, when found (<c>v2.7.1</c>), else null.</param>
/// <param name="Expected">When no tag of its kind carries it yet: when it is expected out, else null.</param>
/// <param name="Cells">One per environment, in the section's order; empty for a change that does not count.</param>
public sealed record WorkItemChangeResult(
    WorkItemChange Change,
    ChangeBranch Branch,
    bool IsCounted,
    bool IsPort,
    string? FirstVersion,
    ExpectedRelease? Expected,
    IReadOnlyList<ChangeCell> Cells);

/// <summary>The live answer for one work item, as the pane shows it.</summary>
/// <param name="Runs">What each environment runs, in the section's order.</param>
/// <param name="Changes">Its pull requests, in the order the item links them (commit links and abandoned ones are in <paramref name="AlsoLinked"/>).</param>
/// <param name="Summaries">The item on each environment (null for one with no counted change).</param>
/// <param name="Overall">The overall line.</param>
/// <param name="AlsoLinked">The quiet "also linked, not counted" line, or empty.</param>
/// <param name="Notes">What else to say: links not read, failures, the cap.</param>
/// <param name="Disagreements">Where the work item's fields say otherwise.</param>
/// <param name="CapReached">Whether <see cref="CommitAncestry.MaxChecksPerSelection"/> stopped the checks.</param>
/// <param name="Requests">How many ancestry requests this answer made.</param>
public sealed record WorkItemEnvironments(
    IReadOnlyList<EnvironmentRun> Runs,
    IReadOnlyList<WorkItemChangeResult> Changes,
    IReadOnlyList<EnvironmentSummary?> Summaries,
    string Overall,
    string AlsoLinked,
    IReadOnlyList<string> Notes,
    IReadOnlyList<EnvironmentDisagreement> Disagreements,
    bool CapReached,
    int Requests);

/// <summary>What the Releases slice says that the check needs: the versioning, the version tags and each sprint's version.</summary>
/// <param name="Versioning">The profile's <c>versioning</c> section.</param>
/// <param name="Tags">The version tags (<see cref="ReleaseLists"/>).</param>
/// <param name="SprintVersions">Each dated sprint's version line (<see cref="ReleaseLists.SprintVersions"/>).</param>
/// <param name="Zone">The user's time zone, which says the calendar day of a merge (null: the machine's).</param>
public sealed record ReleaseOutlook(
    Shared.Profiles.VersioningSettings? Versioning,
    IReadOnlyList<VersionTag> Tags,
    IReadOnlyList<SprintVersion> SprintVersions,
    TimeZoneInfo? Zone = null)
{
    public static ReleaseOutlook None { get; } = new(null, [], []);
}

/// <summary>
/// Works out the live answer for the selected work item from its pull requests, which the pane's Pull
/// requests section read (<see cref="LoadWorkItemPullRequests"/>): the ancestry checks through <see cref="CommitAncestry"/> (each pair asked once per run), at most
/// <see cref="CommitAncestry.MaxChecksPerSelection"/> new ones per answer: first every cell, then what is on its way, then
/// the versions, then since when.
/// </summary>
public static class LoadWorkItemEnvironments
{
    /// <summary>
    /// The Environments section's changes (<see cref="WorkItemChange"/>) from the item's git links and the pull requests
    /// read for the Pull requests section: no request. A commit link is a commit; a pull request in another project, or in
    /// the project on another repository than <paramref name="versionedRepository"/> (when known), is not checked; one not
    /// read cannot be checked: its read failed, or it was not read (past the cap, which <see cref="LoadWorkItemPullRequests.ReadRemainingAsync"/> lifts
    /// for the versioned repository, so only a link left unread otherwise).
    /// </summary>
    public static IReadOnlyList<WorkItemChange> Changes(
        IReadOnlyList<GitArtifact> artifacts,
        IReadOnlyList<LinkedPullRequest> pullRequests,
        Guid projectId,
        Guid? versionedRepository)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(pullRequests);
        var changes = new List<WorkItemChange>();
        foreach (var artifact in artifacts)
        {
            var read = artifact.Kind == GitArtifactKind.PullRequest ? pullRequests.FirstOrDefault(p => p.Artifact == artifact) : null;
            if (artifact.ProjectId != projectId)
            {
                changes.Add(new WorkItemChange(artifact, ChangeStatus.OtherProject));
            }
            else if (versionedRepository is { } repository && artifact.RepositoryId != repository)
            {
                changes.Add(new WorkItemChange(artifact, ChangeStatus.OtherRepository, Title: read?.PullRequest?.Title, Repository: read?.Repository));
            }
            else if (artifact.Kind == GitArtifactKind.Commit)
            {
                changes.Add(new WorkItemChange(artifact, ChangeStatus.Committed, artifact.CommitId));
            }
            else if (read?.PullRequest is { } pullRequest)
            {
                changes.Add(Map(artifact, pullRequest));
            }
            else if (read is { State: LinkedPullRequestState.ReadFailed })
            {
                changes.Add(new WorkItemChange(artifact, ChangeStatus.ReadFailed, Error: read.Error));
            }
            else
            {
                changes.Add(new WorkItemChange(artifact, ChangeStatus.NotRead));
            }
        }

        return changes;
    }

    /// <summary>A pull request's change: merged (its merge commit), open, abandoned, or why it could not be read.</summary>
    public static WorkItemChange Map(GitArtifact artifact, GitPullRequest pullRequest)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        ArgumentNullException.ThrowIfNull(pullRequest);
        var target = GitRefs.Branch(pullRequest.TargetRefName);
        var merge = pullRequest.LastMergeCommit?.CommitId;
        var status = pullRequest.Status switch
        {
            PullRequestStatus.Completed when GitClient.IsObjectId(merge) => ChangeStatus.Merged,
            PullRequestStatus.Completed => ChangeStatus.NoMergeCommit,
            PullRequestStatus.Abandoned => ChangeStatus.Abandoned,
            _ => ChangeStatus.Open,
        };
        return new WorkItemChange(
            artifact,
            status,
            status == ChangeStatus.Merged ? merge!.ToLowerInvariant() : null,
            pullRequest.Title,
            target,
            pullRequest.ClosedDate,
            pullRequest.Repository?.Name);
    }

    /// <summary>
    /// Works the answer out (<see cref="WorkItemEnvironmentsRule"/>): checks every counted pull request against what each
    /// environment runs and, where it is not there, against what is on its way there; then looks for the version that first
    /// carried each; then, where the item is on, walks back through the earlier deployments for the one that first brought
    /// it. Asks <paramref name="contains"/> (the connection's <see cref="CommitAncestry"/>) at most
    /// <see cref="CommitAncestry.MaxChecksPerSelection"/> pairs it does not already know (<paramref name="known"/>), in that
    /// order; a pair a deployment cannot hold (<see cref="WorkItemEnvironmentsRule.CannotContain"/>) is not asked. A failed
    /// answer is unknown, never "not in".
    /// </summary>
    public static async Task<WorkItemEnvironments> CheckAsync(
        WorkItemSnapshot item,
        IReadOnlyList<WorkItemChange> changes,
        int unreadableLinks,
        IReadOnlyList<EnvironmentRun> runs,
        ReleaseOutlook releases,
        IReadOnlyList<EnvironmentField> fields,
        Func<AncestryPair, CancellationToken, Task<bool>> contains,
        Func<AncestryPair, bool> known,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(releases);
        ArgumentNullException.ThrowIfNull(contains);
        ArgumentNullException.ThrowIfNull(known);
        var versioning = releases.Versioning;
        var budget = CommitAncestry.MaxChecksPerSelection;
        var requests = 0;
        var capReached = false;
        var failed = 0;
        var answers = new Dictionary<AncestryPair, bool?>();

        async Task<bool?> AskAsync(string holder, string commit)
        {
            var pair = new AncestryPair(holder, commit);
            if (answers.TryGetValue(pair, out var answer))
            {
                return answer;
            }

            var isKnown = known(pair);
            if (!isKnown && budget == 0)
            {
                capReached = true;
                return null;
            }

            if (!isKnown)
            {
                budget--;
                requests++;
            }

            try
            {
                answer = await contains(pair, cancellationToken);
            }
            catch (AdoApiException)
            {
                failed++;
                answer = null;
            }

            answers[pair] = answer;
            return answer;
        }

        // Does this deployment hold this change: false without a request when it cannot, null when not known.
        async Task<bool?> HoldsAsync(WorkItemChange change, DeploymentAt deployment) =>
            WorkItemEnvironmentsRule.CannotContain(change, deployment) ? false
            : deployment.Commit is { } holder ? await AskAsync(holder, change.Commit!)
            : null;

        // 1. Every cell first, so what is on its way never takes the budget a cell needs.
        var listed = changes.Where(c => !WorkItemEnvironmentsRule.IsAlsoLinked(c)).ToList();
        var results = new List<WorkItemChangeResult>();
        foreach (var change in listed)
        {
            var counted = WorkItemEnvironmentsRule.Counts(change, versioning);
            var cells = new List<ChangeCell>();
            if (counted)
            {
                foreach (var run in runs)
                {
                    bool? answer = run.CurrentAt is { } current ? await HoldsAsync(change, current) : null;
                    cells.Add(new ChangeCell(WorkItemEnvironmentsRule.Cell(run, answer)));
                }
            }

            results.Add(new WorkItemChangeResult(
                change,
                WorkItemEnvironmentsRule.BranchOf(change, versioning),
                counted,
                WorkItemEnvironmentsRule.IsPort(change, changes, versioning),
                null,
                null,
                cells));
        }

        // 2. Then what is on its way where a change is not there: the newest in-flight deployment that holds it, one that only
        // may go there last (Runs' order).
        foreach (var result in results.Where(r => r.IsCounted))
        {
            var cells = (List<ChangeCell>)result.Cells;
            for (var index = 0; index < runs.Count; index++)
            {
                if (!cells[index].IsNotThere)
                {
                    continue;
                }

                foreach (var incoming in runs[index].InFlight)
                {
                    if (await HoldsAsync(result.Change, incoming) == true)
                    {
                        cells[index] = new ChangeCell(EnvironmentCellState.Coming, incoming.Deployment);
                        break;
                    }
                }
            }
        }

        // 3. The version that first carried each counted change, or when it is expected: only once every candidate tag
        // was answered and none holds it (a tag not asked, or not known, may carry it).
        for (var i = 0; i < results.Count; i++)
        {
            var change = results[i].Change;
            var notHolding = new HashSet<string>(StringComparer.Ordinal);
            var allAnswered = true;
            foreach (var tag in WorkItemEnvironmentsRule.VersionCandidates(change, releases.Tags, versioning))
            {
                var holds = await AskAsync(tag.CommitId.ToLowerInvariant(), change.Commit!);
                if (holds == true)
                {
                    results[i] = results[i] with { FirstVersion = tag.Name };
                    break;
                }

                if (holds == false)
                {
                    notHolding.Add(tag.Name);
                }
                else
                {
                    allAnswered = false;
                }
            }

            if (results[i].FirstVersion is null && allAnswered)
            {
                results[i] = results[i] with
                {
                    Expected = WorkItemEnvironmentsRule.Expected(change, releases.Tags, releases.SprintVersions, versioning, notHolding, releases.Zone),
                };
            }
        }

        // 4. The roll-up per target branch, release branches first. A completed pull request into a branch that cannot be
        // checked is part of it (never on, not known); one not read may be open into or merged into any branch: all of them.
        var unread = listed.Where(c => c.Status is ChangeStatus.ReadFailed or ChangeStatus.NotRead).Select(WorkItemEnvironmentsRule.UncheckedReason).ToList();
        var groups = results
            .Where(r => r.Branch.Counts && (r.IsCounted || r.Change.Status == ChangeStatus.Open || WorkItemEnvironmentsRule.IsUnchecked(r.Change, versioning)))
            .GroupBy(r => r.Branch.Key)
            .OrderBy(g => g.First().Branch.Kind == ChangeBranchKind.Main)
            .ThenByDescending(g => g.First().Branch.Line)
            .ToList();
        var summaries = new List<EnvironmentSummary?>();
        for (var index = 0; index < runs.Count; index++)
        {
            var at = index;
            var branches = groups.Select(g => new BranchCells(
                g.First().Branch,
                // What is on its way to an environment whose current version is not known says nothing of what is there now.
                [.. g.Where(r => r.IsCounted).Select(r => runs[at].Current is null ? EnvironmentCellState.NothingDeployed : r.Cells[at].State)],
                [.. g.Where(r => r.Change.Status == ChangeStatus.Open).Select(r => r.Change.Label)],
                [.. g.Where(r => WorkItemEnvironmentsRule.IsUnchecked(r.Change, versioning) && r.Change.Status is not (ChangeStatus.ReadFailed or ChangeStatus.NotRead))
                    .Select(r => WorkItemEnvironmentsRule.UncheckedReason(r.Change)), .. unread])).ToList();
            summaries.Add(WorkItemEnvironmentsRule.Summary(branches)
                ?? (unread.Count > 0 ? new EnvironmentSummary(EnvironmentPresence.Unknown, 0, 0, Unchecked: unread) : null));
        }

        // 5. Since when: the earliest deployment, walking back, that still holds every merged pull request of the branch.
        for (var index = 0; index < runs.Count; index++)
        {
            if (summaries[index] is not { State: EnvironmentPresence.On } summary || runs[index].Current is not { } current)
            {
                continue;
            }

            var branch = groups.First(g => g.First().Branch.Name == summary.Branch);
            var merged = branch.Where(r => r.IsCounted).Select(r => r.Change).ToList();
            var since = current;
            var orEarlier = false;
            var walked = 0;
            var stopped = false;
            foreach (var earlier in runs[index].Before)
            {
                if (walked == WorkItemEnvironmentsRule.MaxEarlierDeployments)
                {
                    orEarlier = true;
                    stopped = true;
                    break;
                }

                walked++;
                bool? all = true;
                foreach (var change in merged)
                {
                    var holds = await HoldsAsync(change, earlier);
                    if (holds == false)
                    {
                        all = false;
                        break;
                    }

                    if (holds is null)
                    {
                        all = null;
                    }
                }

                if (all != true)
                {
                    orEarlier = all is null;
                    stopped = true;
                    break;
                }

                since = earlier.Deployment;
            }

            summaries[index] = summary with { Since = since, SinceOrEarlier = orEarlier || !stopped };
        }

        var named = runs.Select((run, index) => Answer(run, index, summaries[index], results)).ToList();
        return new WorkItemEnvironments(
            runs,
            results,
            summaries,
            WorkItemEnvironmentsRule.Overall(
                named,
                versioning?.MainBranchName ?? Shared.Profiles.VersioningSettings.DefaultMainBranch,
                [.. results.Select(r => WorkItemEnvironmentsRule.NotTaggedText(r.Change, r.Branch, r.IsPort, r.Expected)).OfType<string>()]),
            WorkItemEnvironmentsRule.AlsoLinked(changes),
            Notes(changes, unreadableLinks, failed, capReached, runs),
            WorkItemEnvironmentsRule.Disagreements(item, fields, named),
            capReached,
            requests);
    }

    private static EnvironmentAnswer Answer(EnvironmentRun run, int index, EnvironmentSummary? summary, List<WorkItemChangeResult> results)
    {
        // What is sure to come is said before what only may; the changes of the latter are then in their cells alone.
        var coming = results.Where(r => r.IsCounted && r.Cells[index].State == EnvironmentCellState.Coming)
            .GroupBy(r => r.Cells[index].Incoming?.MayGoTo is not null)
            .MinBy(g => g.Key)?.ToList() ?? [];
        return new EnvironmentAnswer(
            run.Environment,
            summary,
            coming.Count > 0 ? coming[0].Cells[index].Incoming : null,
            [.. coming.Select(r => r.Change.Label)]);
    }

    /// <summary>The section's notes, in words.</summary>
    public static IReadOnlyList<string> Notes(IReadOnlyList<WorkItemChange> changes, int unreadableLinks, int failedChecks, bool capReached, IReadOnlyList<EnvironmentRun> runs)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(runs);
        var notes = new List<string>();
        if (unreadableLinks > 0)
        {
            notes.Add(unreadableLinks == 1
                ? "1 git link is not a pull request or commit link (a branch link, say), so it is not counted."
                : $"{Count(unreadableLinks)} git links are not pull request or commit links (branch links, say), so they are not counted.");
        }

        foreach (var run in runs.Where(r => r.Current is null))
        {
            notes.Add($"What runs on {run.Environment} is {run.NotKnown}{(run.NotKnownSince is null ? ": the runs read do not say" : string.Empty)}.");
        }

        foreach (var run in runs.Where(r => r.Current is not null && r.Commit is null))
        {
            notes.Add($"The commit of what runs on {run.Environment} ({run.Label}) is not known, so it cannot be checked.");
        }

        if (failedChecks > 0)
        {
            notes.Add(failedChecks == 1
                ? "1 check could not be read from Azure DevOps: its cell says not known; the next selection asks again."
                : $"{Count(failedChecks)} checks could not be read from Azure DevOps: their cells say not known; the next selection asks again.");
        }

        if (capReached)
        {
            notes.Add($"Stopped after {Count(CommitAncestry.MaxChecksPerSelection)} checks, the most one selection makes: the cells not checked say not known.");
        }

        return notes;
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}
