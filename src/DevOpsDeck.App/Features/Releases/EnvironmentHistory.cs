using DevOpsDeck.App.Features.Deployments;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// What a target is known to have run, and when. A run has one deployment per stage, with the time of its latest attempt:
/// when a stage was run again, what its earlier attempts put there, and when, is not in the answer. So from the time that
/// run was queued, the earliest such an attempt can have been, nothing is claimed until the rerun itself succeeded or a
/// run queued after it did. No Avalonia types.
/// </summary>
internal static class EnvironmentHistory
{
    /// <summary>A time a target is known to have run what <paramref name="Run"/> deployed.</summary>
    /// <param name="From">From when.</param>
    /// <param name="To">Until when.</param>
    /// <param name="Run">The success that put it there.</param>
    /// <param name="IsSinceKnown">Whether it got there at <paramref name="From"/>, and was not perhaps there before.</param>
    public sealed record Held(DateTimeOffset From, DateTimeOffset To, Deployment Run, bool IsSinceKnown);

    /// <summary>Whether what <paramref name="target"/> runs now is not known: a stage run again has not succeeded, and may
    /// have before.</summary>
    public static bool IsNowUnknown(TargetDeployments target) =>
        target.Deployments.Any(d => d.Attempt > 1 && d.State != DeployStageState.Succeeded && UnknownUntil(target, d) is null);

    /// <summary>The times <paramref name="target"/>'s deployments are known for, oldest first.</summary>
    public static IReadOnlyList<Held> Of(TargetDeployments target, DateTimeOffset now)
    {
        var ran = target.Deployments
            .Where(d => d.State == DeployStageState.Succeeded && (!d.IsOutsideTheLists || ReferenceEquals(d, target.Current)))
            .OrderBy(d => d.Time)
            .ToList();
        var unknown = target.Deployments
            .Where(d => d.Attempt > 1)
            .Select(d => (From: d.QueuedAt, To: UnknownUntil(target, d) ?? now))
            .OrderBy(w => w.From)
            .ToList();
        var held = new List<Held>();
        for (var i = 0; i < ran.Count; i++)
        {
            var run = ran[i];
            var from = target.ReachedSince is { } reached && reached > run.Time ? reached : run.Time;
            var end = i + 1 == ran.Count ? now : ran[i + 1].Time;
            foreach (var window in unknown)
            {
                if (window.From >= end || window.To <= from)
                {
                    continue;
                }

                Add(run, from, window.From);
                from = window.To;
            }

            Add(run, from, end);
        }

        return held;

        void Add(Deployment run, DateTimeOffset from, DateTimeOffset to)
        {
            if (to <= from)
            {
                return;
            }

            var known = from == run.Time && (run.Attempt <= 1 || (held.Count > 0 && held[^1].To == from));
            held.Add(new Held(from, to, run, known));
        }
    }

    // When what the target runs is known again after a rerun: at its own success, or at that of a run queued after it,
    // whichever came first; null when neither has.
    private static DateTimeOffset? UnknownUntil(TargetDeployments target, Deployment rerun)
    {
        var later = target.Deployments
            .Where(d => d.State == DeployStageState.Succeeded && d.RunId != rerun.RunId && d.QueuedAt > rerun.QueuedAt)
            .Min(d => (DateTimeOffset?)d.Time);
        var own = rerun.State == DeployStageState.Succeeded ? rerun.Time : (DateTimeOffset?)null;
        return later is { } l && (own is not { } o || l < o) ? l : own;
    }
}
