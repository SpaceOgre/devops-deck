using DevOpsDeck.App.Features.Deployments;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// What a target is known to have run, and when. A run has one deployment per stage, with the time of its latest attempt:
/// when a stage was run again, what its earlier attempts put there, and when, is not in the answer. So for the time in which
/// that is not known (<see cref="RerunRules"/>) nothing is claimed. No Avalonia types.
/// </summary>
internal static class EnvironmentHistory
{
    /// <summary>A time a target is known to have run what <paramref name="Run"/> deployed.</summary>
    /// <param name="From">From when.</param>
    /// <param name="To">Until when.</param>
    /// <param name="Run">The success that put it there.</param>
    /// <param name="IsSinceKnown">Whether it got there at <paramref name="From"/>, and was not perhaps there before.</param>
    public sealed record Held(DateTimeOffset From, DateTimeOffset To, Deployment Run, bool IsSinceKnown);

    /// <summary>The times <paramref name="target"/>'s deployments are known for, oldest first.</summary>
    public static IReadOnlyList<Held> Of(TargetDeployments target, DateTimeOffset now)
    {
        var all = target.Deployments.Concat(target.Unsure).ToList();
        var successes = all.SelectMany(d => d.State == DeployStageState.Succeeded ? d.EarlierSuccesses.Prepend(d) : d.EarlierSuccesses).ToList();
        var ran = successes
            .Where(d => !d.IsOutsideTheLists || ReferenceEquals(d, target.Current))
            .OrderBy(d => d.Time)
            .ToList();
        var unknown = all
            .Where(d => d is { IsRerun: true, AreEarlierKnown: false })
            .Select(d => (From: d.QueuedAt, To: d.BeforeRerun is EarlierDeployed { Deployment: var earlier } ? earlier.Time : RerunRules.KnownAgainAt(d, successes) ?? now))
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
}
