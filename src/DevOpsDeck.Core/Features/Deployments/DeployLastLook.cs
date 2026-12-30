using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>What the last look before a deployment is sent found.</summary>
public union LastLook(NothingChanged, SomethingChanged);

/// <summary>Everything is as it was shown: it may be sent.</summary>
public sealed record NothingChanged;

/// <summary>Something is not as it was shown, or could not be read: nothing is sent.</summary>
/// <param name="Message">That nothing was sent, why, and what to do instead.</param>
public sealed record SomethingChanged(string Message)
{
    /// <summary>The branch that is at another commit than the one shown, when that is all; else null.</summary>
    public string? MovedBranch { get; init; }

    /// <summary>Nothing was sent, and <paramref name="why"/>.</summary>
    public static SomethingChanged Because(string why) => new($"Nothing was sent: {why}");
}

/// <summary>The deploy targets read once more.</summary>
public union TargetsAgain(TargetsRead, TargetsNotRead);

/// <summary>Each target's state now.</summary>
public sealed record TargetsRead(IReadOnlyList<TargetDeployments> Targets);

/// <summary>They could not be read, and why.</summary>
public sealed record TargetsNotRead(string Problem);

/// <summary>A branch read once more.</summary>
public union BranchAgain(BranchAt, BranchGone, BranchNotRead);

/// <summary>Its latest commit now.</summary>
public sealed record BranchAt(string Commit);

/// <summary>There is no such branch any more.</summary>
public sealed record BranchGone;

/// <summary>It could not be read, and why.</summary>
public sealed record BranchNotRead(string Problem);

/// <summary>A version tag read once more.</summary>
public union TagAgain(TagAt, TagGone, TagNotRead);

/// <summary>The commit it names now.</summary>
public sealed record TagAt(string Commit);

/// <summary>There is no such tag any more.</summary>
public sealed record TagGone;

/// <summary>It could not be read, and why.</summary>
public sealed record TagNotRead(string Problem);

/// <summary>An earlier run read once more, with its stages.</summary>
public union RunAgain(RunAt, RunGone, RunNotRead);

/// <summary>How it is now.</summary>
public sealed record RunAt(DeployRunSnapshot Run);

/// <summary>Azure DevOps does not have it any more.</summary>
public sealed record RunGone;

/// <summary>It, or its stages, could not be read, and why.</summary>
public sealed record RunNotRead(string Problem);

/// <summary>What the last look reads, by the app that sends.</summary>
public interface IDeploymentReads
{
    /// <summary>The connection as it is now; null when there is none any more.</summary>
    ActiveConnection? Connection { get; }

    /// <summary>Reads the targets again: right now when told so (production), else at most a minute ago.</summary>
    Task<TargetsAgain> TargetsAsync(bool readNow, CancellationToken cancellationToken);

    /// <summary>Reads a branch of the deploy pipeline's repository again, right now.</summary>
    Task<BranchAgain> BranchAsync(string branch, CancellationToken cancellationToken);

    /// <summary>Reads a version tag of the profile's repository again, right now. Asked only for a version whose commit was shown.</summary>
    Task<TagAgain> TagAsync(string tag, CancellationToken cancellationToken);

    /// <summary>Reads an earlier run and its stages again, right now (<see cref="LoadDeployments.RunAgainAsync"/>).</summary>
    Task<RunAgain> RunAsync(int run, CancellationToken cancellationToken);
}

/// <summary>
/// The last look at a deployment, after it was confirmed and right before it is sent: whether what was shown still holds. One
/// order for every way: that it may be sent at all, the connection with its profile, what runs there and is on its way, what
/// is deployed (a branch's latest commit, the run a roll back goes to), and the connection again. A first finding ends it.
/// </summary>
public static class DeployLastLook
{
    /// <param name="shown">
    /// The very plan the person saw and confirmed, with the targets as they were shown. Never one built again from targets
    /// read since: it would be compared with itself.
    /// </param>
    /// <param name="reads">What is read again.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <param name="others">Other targets the person was shown, compared too (<see cref="QueuedRunPlan.OtherTargets"/>); null for none.</param>
    public static async Task<LastLook> RunAsync(
        DeploymentPlan shown, IDeploymentReads reads, CancellationToken cancellationToken, IReadOnlyList<TargetDeployments>? others = null)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(reads);
        if (shown.Problem is { } problem)
        {
            return SomethingChanged.Because(problem);
        }

        if (!IsSame(shown.Connection, reads.Connection))
        {
            return OtherConnection(shown);
        }

        var running = await reads.TargetsAsync(shown.IsOnProduction, cancellationToken) switch
        {
            TargetsRead read => CompareRunning(shown.Compared.Concat(others ?? []), read.Targets),
            TargetsNotRead unread => NotCompared(unread.Problem),
        };
        if (running is not NothingChanged)
        {
            return running;
        }

        // The last read, since the one of the targets can take half a minute.
        var source = await shown.LookAtSourceAsync(reads, cancellationToken);
        return source is not NothingChanged ? source
            : IsSame(shown.Connection, reads.Connection) ? new NothingChanged()
            : OtherConnection(shown);
    }

    // An applied profile replaces the connection's, so the same one is the same object.
    private static bool IsSame(ActiveConnection shown, ActiveConnection? now) =>
        now is not null && ReferenceEquals(now.Http, shown.Http) && now.ProjectId == shown.ProjectId && ReferenceEquals(now.Profile, shown.Profile);

    private static SomethingChanged OtherConnection(DeploymentPlan shown) =>
        SomethingChanged.Because($"the connection or its profile changed since this was opened. Start {shown.ActionName} again.");

    private static SomethingChanged NotCompared(string why) =>
        SomethingChanged.Because($"what runs there now could not be compared again: {why}");

    private static LastLook CompareRunning(IEnumerable<TargetDeployments> shown, IReadOnlyList<TargetDeployments> now)
    {
        var changed = new List<string>();
        foreach (var before in shown)
        {
            // One that is not in the answer is not one that runs nothing.
            if (now.FirstOrDefault(n => string.Equals(n.Key, before.Key, StringComparison.OrdinalIgnoreCase)) is not { } again)
            {
                return NotCompared($"{DeploymentPresenter.KeyText(before.Key)} is not among the deploy targets read.");
            }

            changed.AddRange(Changes(before, again));
        }

        return changed.Count == 0
            ? new NothingChanged()
            : SomethingChanged.Because($"{string.Join("; ", changed)}. Start it again to check it against that.");
    }

    /// <summary>
    /// What a target runs, what is on its way there and the runs whose stages could not be read, against what was shown: each
    /// difference in words, none when nothing changed.
    /// </summary>
    public static IEnumerable<string> Changes(TargetDeployments before, TargetDeployments now)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(now);
        return Differences(before, now);
    }

    private static IEnumerable<string> Differences(TargetDeployments before, TargetDeployments now)
    {
        var target = DeploymentPresenter.KeyText(before.Key);
        if (before.Current?.RunId != now.Current?.RunId)
        {
            yield return now.Current is null ? $"what {target} runs now is {Now(now)}, and was {Now(before)}"
                : before.Current is null ? $"{target} runs {Now(now)} now, which was {Now(before)}"
                : $"{target} runs {Now(now)} now, not {Now(before)}";
        }
        else if (now.Current is null && Now(now) != Now(before))
        {
            yield return $"what {target} runs now is still not known, but for another reason: it is {Now(now)}, and was {Now(before)}";
        }

        var incoming = now.Incoming;
        foreach (var added in incoming.Where(d => before.Incoming.All(b => b.RunId != d.RunId)))
        {
            yield return added.MayGoTo is null
                ? $"{target} has {DeploymentPresenter.InFlightRun(added)} since"
                : $"{DeploymentPlan.RunText(added)} may go to {target} since";
        }

        // One that cannot be read may have deployed something newer: what was compared does not hold any more.
        var unread = now.UnknownRuns;
        foreach (var run in unread.Where(r => before.UnknownRuns.All(b => b.RunId != r.RunId)))
        {
            yield return $"whether run {DeploymentPlan.Number(run.RunId)} {(run.IsFinished ? "deployed" : "deploys")} {target} is not known, its stages could not be read";
        }

        foreach (var gone in before.Incoming.Where(b =>
            b.RunId != now.Current?.RunId && incoming.All(d => d.RunId != b.RunId) && unread.All(r => r.RunId != b.RunId)))
        {
            yield return gone.MayGoTo is null
                ? $"{DeploymentPlan.RunText(gone)} is not on its way to {target} any more"
                : $"{DeploymentPlan.RunText(gone)} does not go to {target} any more";
        }
    }

    private static string Now(TargetDeployments target) => DeploymentPresenter.NowText(target);
}
