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
/// <param name="IsWaiting">Whether anything there waits for an approval, whatever else goes on.</param>
/// <param name="Share">The share of the running run's stages that are over, 0 to 1; null while nothing runs or it is not known.</param>
/// <param name="ShareText">The same in words.</param>
public sealed record DeploymentCard(string Version, string Since, IReadOnlyList<DeploymentCardLine> Lines, bool IsWaiting, double? Share, string? ShareText)
{
    public static DeploymentCard Empty { get; } = new(string.Empty, string.Empty, [], false, null, null);

    public bool HasLines => Lines.Count > 0;

    /// <summary>The run its first line is about, else the one that runs there; null when it names none, or Azure DevOps no longer has it.</summary>
    public int? RunId { get; init; }

    public bool HasShare => Share is not null;

    /// <summary>What it shows as text, which the page's filter searches.</summary>
    public string Shown => string.Join(". ", new[] { $"{Version}, {Since}" }.Concat(Lines.Select(l => l.IsNote ? l.Text : $"{l.Label} {l.Text}")));

    /// <summary>The whole card in one sentence, for a screen reader.</summary>
    public string Spoken => ShareText is null ? Shown : $"{Shown}. {ShareText}";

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

        // Those a newer success took out of what is on its way still run or wait: they are said, and called superseded. One
        // of them leads only when nothing else is on its way.
        var gone = target.Superseded.Where(s => !s.ByInFlight && target.Incoming.All(i => i.RunId != s.Deployment.RunId)).Select(s => s.Deployment).ToList();
        var lead = (target.Incoming.Count > 0 ? target.Incoming : gone)
            .OrderBy(d => d.State switch
            {
                DeployStageState.Running => 0,
                DeployStageState.Waiting => For(d) == ApprovalWaitsFor.Me ? 1 : 2,
                DeployStageState.Queued or DeployStageState.Succeeded or DeployStageState.Failed or DeployStageState.Canceled or DeployStageState.NotRun => 3,
            })
            .FirstOrDefault();
        var over = lead is null ? null : target.Superseded.FirstOrDefault(s => !s.ByInFlight && s.Deployment.RunId == lead.RunId);
        Deployment[] shown = [.. new[] { target.Current, lead, target.Failed, over?.By }.OfType<Deployment>()];

        var about = new List<DeploymentCardLine>();
        if (lead is not null)
        {
            about.Add(new(Label(lead, shown, now), DeploymentPresenter.CardWords(lead, For(lead)), DeploymentPresenter.InFlightTone(lead)));
            var its = new[] { lead.PartsNote, over is null ? null : DeploymentPresenter.OlderNote(over, Label(over.By, shown, now)) }.OfType<string>().ToList();
            if (its.Count > 0)
            {
                about.Add(new(null, string.Join(", ", its)));
            }
        }

        var isFailedFirst = false;
        if (target.Failed is { } failed)
        {
            var line = new DeploymentCardLine(Label(failed, shown, now), DeploymentPresenter.CardWords(failed, default), DeploymentPresenter.FailedTone(failed));

            // What only stands in line comes after what went wrong, but before a decision already taken (rejected, cancelled);
            // what runs or waits comes before both.
            isFailedFirst = lead?.State == DeployStageState.Queued && line.Tone != BadgeTone.Neutral;
            about.Insert(isFailedFirst ? 0 : about.Count, line);
        }

        var more = target.Incoming.Concat(gone)
            .Where(d => !ReferenceEquals(d, lead))
            .GroupBy(d => (d.State, d.MayGoTo, Whose: For(d), IsGone: gone.Contains(d)))
            .OrderBy(g => g.Key.State == DeployStageState.Running ? 0 : g.Key.State == DeployStageState.Waiting ? 1 : 2)
            .ThenBy(g => g.Key.Whose switch { ApprovalWaitsFor.Me => 0, ApprovalWaitsFor.Others => 1, ApprovalWaitsFor.NotKnown => 2 })
            .ThenBy(g => g.Key.IsGone)
            .ToLookup(g => g.Key.State == DeployStageState.Waiting && g.Key.Whose == ApprovalWaitsFor.Me, g => MoreText(g.First(), g.Count(), g.Key.Whose, g.Key.IsGone));
        if (more[true].Any())
        {
            about.Add(new(null, string.Join(", ", more[true]), BadgeTone.Waiting));
        }

        var unread = target.UnknownRuns.Count switch
        {
            0 => null,
            1 => "1 run could not be read",
            var n => $"{Number(n)} runs could not be read",
        };
        var notes = more[false].ToList();
        if (unread is not null && target.Now is not NoSuccessRead)
        {
            notes.Add(unread);
        }

        if (notes.Count > 0)
        {
            about.Add(new(null, string.Join(", ", notes)));
        }

        var running = lead is { State: DeployStageState.Running, RunStages: > 0 } ? lead : null;
        return new DeploymentCard(
            target.Current is { } current ? Label(current, shown, now) : DeploymentPresenter.CurrentLabel(target),
            SinceOf(target, shown, now, isRead, unread),
            about,
            Waits(target),
            running is null ? null : (double)running.RunStagesDone / running.RunStages,
            running is null ? null : $"{Number(running.RunStagesDone)} of the run's {WordText.Count(running.RunStages, "stage")} done")
        {
            RunId = (isFailedFirst ? target.Failed : lead ?? target.Failed ?? target.Current ?? target.Cause ?? target.LastKnown) is { IsRunDeleted: false } first ? first.RunId : null,
        };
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

        if (Waiting(targets) is { } waiting)
        {
            return waiting;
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

    /// <summary>How many of the app's environments wait for approval while it deploys, beside <see cref="Doing"/>; else null.</summary>
    public static DeploymentCardLine? AlsoWaits(IReadOnlyList<TargetDeployments> targets) =>
        Doing(targets) is { IsRunning: true } ? Waiting(targets) : null;

    private static DeploymentCardLine? Waiting(IReadOnlyList<TargetDeployments> targets) => targets.Count(Waits) switch
    {
        0 => null,
        1 => new(null, "1 waits for approval", BadgeTone.Waiting),
        var n => new(null, $"{Number(n)} wait for approval", BadgeTone.Waiting),
    };

    // Also one that a newer success supersedes: it can still be answered.
    private static bool Waits(TargetDeployments target) =>
        target.Incoming.Concat(target.Superseded.Select(s => s.Deployment)).Any(d => d.State == DeployStageState.Waiting);

    // "1 more waits for you", "2 more queued", "1 superseded waits for others".
    private static string MoreText(Deployment deployment, int count, ApprovalWaitsFor whose, bool isGone)
    {
        var does = deployment.State != DeployStageState.Waiting ? DeploymentPresenter.InFlightText(deployment)
            : DeploymentPresenter.CardWords(deployment, whose) is var waits && count == 1 ? waits
            : $"wait{waits["waits".Length..]}";
        return $"{Number(count)} {(isGone ? "superseded" : "more")} {does}";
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
        return target.Now switch
        {
            RunsThere { Deployment: var current } => $"{TimeText.Ago(current.Time, now)}{(current.PartsNote is { } parts ? $" · {parts}" : string.Empty)}",
            NotKnownSinceRerun or NotKnownRunUnread or NotKnownRunsMissed or NoSuccessRead when !isRead => "not read yet",
            NotKnownSinceRerun { Rerun: var rerun } => $"since {Label(rerun, shown, now)} was run again",
            NotKnownRunUnread { Unread: var run } => $"since {Label(run, shown, now)}'s run could not be read",
            NotKnownRunsMissed { Last: var last } => $"{Label(last, shown, now)} ran there before",
            NoSuccessRead => unread ?? (target.IsEmpty ? "no deployment among the runs read" : "none of the runs read succeeded"),
        };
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
