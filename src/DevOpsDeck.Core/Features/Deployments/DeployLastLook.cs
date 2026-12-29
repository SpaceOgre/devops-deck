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
    /// <summary>Nothing was sent, and <paramref name="why"/>.</summary>
    public static SomethingChanged Because(string why) => new($"Nothing was sent: {why}");
}

/// <summary>The deploy targets read once more.</summary>
public union TargetsAgain(TargetsRead, TargetsNotRead);

/// <summary>Each target's state now.</summary>
public sealed record TargetsRead(IReadOnlyList<TargetDeployments> Targets);

/// <summary>They could not be read, and why.</summary>
public sealed record TargetsNotRead(string Problem);

/// <summary>
/// The last look at a deployment, after it was confirmed and right before it is sent: whether what was shown still holds. One
/// order for every way: the connection with its profile, what runs there and is on its way, what is deployed (a branch's
/// latest commit), and the connection again. A first finding ends it.
/// </summary>
public static class DeployLastLook
{
    /// <param name="shown">The deployment as it was shown.</param>
    /// <param name="current">The connection as it is now; null when there is none any more.</param>
    /// <param name="readTargets">Reads the targets again: right now when told so (production), else at most a minute ago.</param>
    /// <param name="lookAtSource">
    /// Looks at what is deployed again. The last read, since the one of the targets can take half a minute.
    /// </param>
    public static async Task<LastLook> RunAsync(
        DeploymentPlan shown,
        Func<ActiveConnection?> current,
        Func<bool, CancellationToken, Task<TargetsAgain>> readTargets,
        Func<CancellationToken, Task<LastLook>> lookAtSource,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(readTargets);
        ArgumentNullException.ThrowIfNull(lookAtSource);
        if (!IsSame(shown.Connection, current()))
        {
            return OtherConnection(shown);
        }

        var running = await readTargets(shown.IsOnProduction, cancellationToken) switch
        {
            TargetsRead read => CompareRunning(shown.Compared, read.Targets),
            TargetsNotRead unread => SomethingChanged.Because($"what runs there now could not be compared again: {unread.Problem}"),
        };
        if (running is not NothingChanged)
        {
            return running;
        }

        var source = await lookAtSource(cancellationToken);
        return source is not NothingChanged ? source
            : IsSame(shown.Connection, current()) ? new NothingChanged()
            : OtherConnection(shown);
    }

    // An applied profile replaces the connection's, so the same one is the same object.
    private static bool IsSame(ActiveConnection shown, ActiveConnection? now) =>
        now is not null && ReferenceEquals(now.Http, shown.Http) && now.ProjectId == shown.ProjectId && ReferenceEquals(now.Profile, shown.Profile);

    private static SomethingChanged OtherConnection(DeploymentPlan shown) =>
        SomethingChanged.Because($"the connection or its profile changed since this dialog opened. Start {shown.ActionName} again.");

    private static LastLook CompareRunning(IEnumerable<TargetDeployments> shown, IReadOnlyList<TargetDeployments> now)
    {
        var changed = shown
            .SelectMany(t => Changes(t, now.FirstOrDefault(n => string.Equals(n.Key, t.Key, StringComparison.OrdinalIgnoreCase))))
            .ToList();
        return changed.Count == 0
            ? new NothingChanged()
            : SomethingChanged.Because($"{string.Join("; ", changed)}. Start it again to check it against that.");
    }

    /// <summary>
    /// What a target runs, what is on its way there and the runs whose stages could not be read, against what was shown: each
    /// difference in words, none when nothing changed.
    /// </summary>
    public static IEnumerable<string> Changes(TargetDeployments before, TargetDeployments? now)
    {
        ArgumentNullException.ThrowIfNull(before);
        return Differences(before, now);
    }

    private static IEnumerable<string> Differences(TargetDeployments before, TargetDeployments? now)
    {
        var target = DeploymentPresenter.KeyText(before.Key);
        if (before.Current?.RunId != now?.Current?.RunId)
        {
            yield return now?.Current is null ? $"what {target} runs now is {Now(now)}, and was {Now(before)}"
                : before.Current is null ? $"{target} runs {Now(now)} now, which was {Now(before)}"
                : $"{target} runs {Now(now)} now, not {Now(before)}";
        }
        else if (now?.Current is null && Now(now) != Now(before))
        {
            yield return $"what {target} runs now is still not known, but for another reason: it is {Now(now)}, and was {Now(before)}";
        }

        var incoming = now?.Incoming ?? [];
        foreach (var added in incoming.Where(d => before.Incoming.All(b => b.RunId != d.RunId)))
        {
            yield return added.MayGoTo is null
                ? $"{target} has {DeploymentPresenter.InFlightRun(added)} since"
                : $"{DeploymentPlan.RunText(added)} may go to {target} since";
        }

        // One that cannot be read may have deployed something newer: what was compared does not hold any more.
        var unread = now?.UnknownRuns ?? [];
        foreach (var run in unread.Where(r => before.UnknownRuns.All(b => b.RunId != r.RunId)))
        {
            yield return $"whether run {DeploymentPlan.Number(run.RunId)} {(run.IsFinished ? "deployed" : "deploys")} {target} is not known, its stages could not be read";
        }

        foreach (var gone in before.Incoming.Where(b =>
            b.RunId != now?.Current?.RunId && incoming.All(d => d.RunId != b.RunId) && unread.All(r => r.RunId != b.RunId)))
        {
            yield return gone.MayGoTo is null
                ? $"{DeploymentPlan.RunText(gone)} is not on its way to {target} any more"
                : $"{DeploymentPlan.RunText(gone)} does not go to {target} any more";
        }
    }

    private static string Now(TargetDeployments? target) => DeploymentPresenter.NowText(target);
}
