using System.Globalization;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>Whose approval a deployment waits for, as the approvals above the targets say.</summary>
public enum ApprovalWaitsFor
{
    /// <summary>Not among the approvals read (they are left out, or their list was cut).</summary>
    NotKnown,

    /// <summary>For me ("Waiting for you").</summary>
    Me,

    /// <summary>For others ("Waiting for others").</summary>
    Others,
}

/// <summary>One line under a card's rule.</summary>
/// <param name="Label">What it is about (<c>v2.8.0</c>), which trims first; null for a note.</param>
/// <param name="Text">What it does (<c>waits for you</c>), always whole; or the note.</param>
/// <param name="Tone">Its colour; neutral is muted.</param>
public sealed record DeploymentCardLine(string? Label, string Text, BadgeTone Tone = BadgeTone.Neutral)
{
    public bool IsNote => Label is null;

    public bool IsAbout => Label is not null;

    public bool IsFailed => Tone == BadgeTone.Failed;

    public bool IsRunning => Tone == BadgeTone.Running;

    public bool IsWaiting => Tone == BadgeTone.Waiting;

    public bool IsNeutral => Tone == BadgeTone.Neutral;
}

/// <summary>
/// What a deploy target's card says: what runs there and since when, and under a rule what is on its way and what went
/// wrong. Nothing in flight is left unsaid because something else failed, and what was not read says so.
/// </summary>
/// <param name="Version">What runs there: <c>v2.7.1</c>, <c>main, 14 Dec</c>, or <c>not known</c>.</param>
/// <param name="Since">How long ago, with the part note; or what is known instead.</param>
/// <param name="Lines">The lines under the rule; none on a calm target.</param>
/// <param name="IsWaiting">Whether something waits for an approval there.</param>
/// <param name="Share">The share of the running run's stages that are over, 0 to 1; null while nothing runs or it is not known.</param>
/// <param name="ShareText">The same in words.</param>
public sealed record DeploymentCard(string Version, string Since, IReadOnlyList<DeploymentCardLine> Lines, bool IsWaiting, double? Share, string? ShareText)
{
    public static DeploymentCard Empty { get; } = new(string.Empty, string.Empty, [], false, null, null);

    public bool HasLines => Lines.Count > 0;

    public bool HasShare => Share is not null;

    /// <summary>The whole card in one sentence, for a screen reader.</summary>
    public string Spoken => string.Join(
        ". ", new[] { $"{Version}, {Since}" }.Concat(Lines.Select(l => l.IsNote ? l.Text : $"{l.Label} {l.Text}")).Append(ShareText).Where(t => !string.IsNullOrEmpty(t)));

    /// <summary>The card of <paramref name="target"/> at <paramref name="now"/>.</summary>
    /// <param name="target">The target's state.</param>
    /// <param name="now">The time ages count from.</param>
    /// <param name="waitsFor">Whose approval an approval is.</param>
    /// <param name="isRead">Whether the targets were read; false while only an older app's list is stored.</param>
    public static DeploymentCard Of(TargetDeployments target, DateTimeOffset now, Func<Guid, ApprovalWaitsFor> waitsFor, bool isRead = true)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(waitsFor);
        ApprovalWaitsFor For(Deployment d) => WaitsFor(d, waitsFor);

        var lead = target.Incoming
            .OrderBy(d => d.State switch
            {
                DeployStageState.Running => 0,
                DeployStageState.Waiting => For(d) == ApprovalWaitsFor.Me ? 1 : 2,
                _ => 3,
            })
            .FirstOrDefault();

        // Those a newer success took out of what is on its way still run or wait: they are counted, never dropped. That they
        // are superseded, and by what, is in the tooltip and the pane.
        var rest = target.Incoming.Concat(target.Superseded.Select(s => s.Deployment).Where(s => target.Incoming.All(i => i.RunId != s.RunId)))
            .Where(d => !ReferenceEquals(d, lead))
            .ToList();
        Deployment[] shown = [.. new[] { target.Current, lead, target.Failed }.OfType<Deployment>()];

        var about = new List<DeploymentCardLine>();
        if (lead is not null)
        {
            about.Add(new(Label(lead, shown, now), DeploymentPresenter.CardWords(lead, For(lead)), DeploymentPresenter.InFlightTone(lead)));
        }

        if (target.Failed is { } failed)
        {
            var line = new DeploymentCardLine(Label(failed, shown, now), DeploymentPresenter.CardWords(failed, default), DeploymentPresenter.FailedTone(failed));

            // What only stands in line comes after what went wrong; what runs or waits comes before it.
            about.Insert(lead?.State == DeployStageState.Queued ? 0 : about.Count, line);
        }

        var notes = new List<string>();
        if (lead?.PartsNote is { } parts)
        {
            notes.Add(parts);
        }

        var more = lead is null ? string.Empty : "more ";
        notes.AddRange(rest
            .GroupBy(d => (d.State, d.MayGoTo))
            .OrderBy(g => g.Key.State == DeployStageState.Running ? 0 : g.Key.State == DeployStageState.Waiting ? 1 : 2)
            .Select(g => $"{Number(g.Count())} {more}{(g.Key.State == DeployStageState.Waiting && g.Count() == 1 ? "waits for approval" : g.Key.State == DeployStageState.Waiting ? "wait for approval" : DeploymentPresenter.InFlightText(g.First()))}"));
        var unread = target.UnknownRuns.Count switch
        {
            0 => null,
            1 => "1 run could not be read",
            var n => $"{Number(n)} runs could not be read",
        };
        if (unread is not null && (target.Current ?? target.LastKnown) is not null)
        {
            notes.Add(unread);
        }

        if (notes.Count > 0)
        {
            about.Add(new(null, string.Join(", ", notes)));
        }

        var running = lead is { State: DeployStageState.Running, RunStages: > 0 } ? lead : null;
        return new DeploymentCard(
            target.Current is { } current ? Label(current, [current], now) : DeploymentPresenter.CurrentLabel(target),
            SinceOf(target, shown, now, isRead, unread),
            about,
            lead?.State == DeployStageState.Waiting,
            running is null ? null : (double)running.RunStagesDone / running.RunStages,
            running is null ? null : $"{Number(running.RunStagesDone)} of the run's {WordText.Count(running.RunStages, "stage")} done");
    }

    /// <summary>
    /// What goes on in an app, in a word beside its name: where it is deploying, else how many of its environments wait for
    /// approval, else where the last attempt went wrong, else where one is queued; null when it is calm.
    /// </summary>
    public static DeploymentCardLine? Doing(IReadOnlyList<TargetDeployments> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        string[] With(DeployStageState state) =>
            [.. targets.Where(t => t.Incoming.Any(d => d.State == state && d.MayGoTo is null)).Select(t => t.Target.Environment)];

        if (With(DeployStageState.Running) is { Length: > 0 } running)
        {
            return new(null, $"Deploying to {WordText.Join(running)}", BadgeTone.Running);
        }

        if (With(DeployStageState.Waiting) is { Length: > 0 } waiting)
        {
            return new(null, $"{Number(waiting.Length)} {(waiting.Length == 1 ? "waits" : "wait")} for approval", BadgeTone.Waiting);
        }

        // A rejection and a cancellation are someone's decision: the card says them, the heading does not.
        if (targets.Where(t => t.Failed is { } f && DeploymentPresenter.FailedTone(f) != BadgeTone.Neutral)
            .OrderBy(t => DeploymentPresenter.FailedTone(t.Failed!) != BadgeTone.Failed)
            .GroupBy(t => DeploymentPresenter.FailedWord(t.Failed!))
            .FirstOrDefault() is { } failed)
        {
            return new(
                null,
                $"{WordText.Capital(failed.Key)} on {WordText.Join([.. failed.Select(t => t.Target.Environment)])}",
                DeploymentPresenter.FailedTone(failed.First().Failed!));
        }

        return With(DeployStageState.Queued) is { Length: > 0 } queued ? new(null, $"Queued for {WordText.Join(queued)}") : null;
    }

    /// <summary>
    /// The columns of the cards: every environment some target is on, in the profile's order (one the profile does not list
    /// comes last), the same for every app.
    /// </summary>
    public static IReadOnlyList<string> Columns(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var used = profile.Targets.Select(t => t.Environment).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return [.. profile.EnvironmentList.Select(e => e.Name).Concat(used).Where(e => used.Contains(e, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string SinceOf(TargetDeployments target, Deployment[] shown, DateTimeOffset now, bool isRead, string? unread)
    {
        if (target.Current is { } current)
        {
            var ago = TimeText.Ago(current.Time, now);
            return current.PartsNote is { } parts ? $"{ago} · {parts}" : ago;
        }

        return !isRead ? "not read yet"
            : target.LastKnown is { } last ? $"{Label(last, shown, now)} ran there before"
            : unread ?? (target.IsEmpty ? "no deployment among the runs read" : "none of the runs read succeeded");
    }

    // A build without a version by its branch and the day it was built, as long as that names one build on the card; else
    // the label the pane has (branch and commit), also when the day was not read.
    private static string Label(Deployment deployment, Deployment[] shown, DateTimeOffset now)
    {
        var day = DayLabel(deployment, now);
        return day is not null && shown.All(o => o.Label == deployment.Label || DayLabel(o, now) != day) ? day : deployment.Label;
    }

    private static string? DayLabel(Deployment deployment, DateTimeOffset now)
    {
        if (deployment is not { Version: null, BuiltAt: { } built, SourceRef: { } source } || !source.StartsWith(GitRefs.HeadsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var at = built.ToLocalTime();
        return $"{GitRefs.Branch(source, StringComparison.OrdinalIgnoreCase)}, {at.ToString(at.Year == now.ToLocalTime().Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture)}";
    }

    // Several approvals of one stage: mine counts first; others' only when each of them is known to be.
    private static ApprovalWaitsFor WaitsFor(Deployment deployment, Func<Guid, ApprovalWaitsFor> waitsFor)
    {
        var all = (deployment.OtherApprovals ?? []).Concat(deployment.ApprovalId is { } id ? [id] : Array.Empty<Guid>()).Select(waitsFor).ToList();
        return all.Contains(ApprovalWaitsFor.Me) ? ApprovalWaitsFor.Me
            : all.Count > 0 && all.All(a => a == ApprovalWaitsFor.Others) ? ApprovalWaitsFor.Others
            : ApprovalWaitsFor.NotKnown;
    }

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
