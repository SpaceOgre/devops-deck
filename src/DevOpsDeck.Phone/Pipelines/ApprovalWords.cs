using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>Something to know before an approval is answered.</summary>
/// <param name="Title">What it is.</param>
/// <param name="Text">What it means.</param>
/// <param name="Run">The other run it is about, or null.</param>
public sealed record ApprovalWarning(string Title, string Text, int? Run = null);

/// <summary>What a target runs, or gets.</summary>
/// <param name="Name">What the row is about: <c>Runs now</c>.</param>
/// <param name="Text">The version, or that it is not known.</param>
/// <param name="Badge">How it compares, or null.</param>
/// <param name="Status">The badge's colour.</param>
public sealed record ApprovalFact(string Name, string Text, string? Badge = null, StatusKind Status = StatusKind.Neutral);

/// <summary>What happens on one target.</summary>
/// <param name="Title"><c>What happens on Prod</c>.</param>
/// <param name="Facts">What runs there, and what comes.</param>
public sealed record ApprovalChangeCard(string Title, IReadOnlyList<ApprovalFact> Facts);

/// <summary>An approval in a phone's words. What is so, is decided by the desktop's rules; only the words that name a tap or a button are the phone's.</summary>
internal static class ApprovalWords
{
    /// <summary><c>orders-api to Prod</c>.</summary>
    internal static string Title(ApprovalSnapshot approval) =>
        ApprovalRules.Places(approval) ?? (IsOnEnvironment(approval) ? $"{approval.Pipeline} to {approval.Resource}" : $"{approval.Pipeline}, {approval.StageText}");

    /// <summary>What it deploys, for Android's own question: <c>orders-api v2.8.0</c>.</summary>
    internal static string Deploys(ApprovalSnapshot approval) => approval.Targets.Count == 0
        ? approval.Name
        : WordText.Join([.. approval.Targets.Select(t => t.Comes is { } comes ? $"{t.App} {comes.Label}" : t.App).Distinct()]);

    /// <summary>
    /// Whether what its targets say may be told: for one that waits only from a read of now, whole. One that is over has what was known.
    /// </summary>
    internal static bool KnowsTargets(ApprovalSnapshot approval) => approval is not { Status: ApproverStatus.Pending, Details: not ApprovalReadState.Read };

    /// <summary>What an answer is about, by its app or its pipeline: <c>orders-api v2.8.0, orders-api Deploy 20261214.3</c>.</summary>
    internal static string Subject(ApprovalSnapshot approval) => approval.Targets.Count == 0 ? approval.Name : $"{Deploys(approval)}, {approval.Name}";

    /// <summary>What there is to know before it is approved, a run that came after it first, then the worst. A run is called newer only when its version is higher.</summary>
    internal static IReadOnlyList<ApprovalWarning> Warnings(ApprovalSnapshot approval, string? name, ConnectionProfile profile)
    {
        List<ApprovalWarning> all = [];
        IReadOnlyList<ApprovalTarget> targets = KnowsTargets(approval) ? approval.Targets : [];
        List<ApprovalTarget> back = [.. targets.Where(t => t is { Change: ApprovalChange.Older, Now: not null, Comes: not null })];
        List<string> older = [.. back.Select(t => $"{Capital(approval, t)} over {t.Now!.Label} on {t.Environment}.").Distinct()];

        // What runs there already on the very targets it takes back is what the next warning says.
        if (approval.Newer is not { Progress: NewerRunProgress.Deployed, Warning: { } said } || !said.Split('\n').All(line => back.Any(t => IsAbout(line, t))))
        {
            all.AddRange(Newer(approval));
        }

        if (older.Count > 0)
        {
            all.Add(new("This is an older version.", string.Join(' ', older)));
        }

        // The guard has a line for each thing it says. Production alone is in it: elsewhere no name is typed, and it is said all the same.
        List<string> notAllowed = [.. targets.Select(t => t.NotAllowed).OfType<string>().Distinct()];
        List<string> compared =
        [
            .. targets.Count == 0 ? [] : (approval.Guard?.Warning?.Split('\n') ?? []).Except(notAllowed),
            .. targets.Where(t => t.Change == ApprovalChange.Unknown && !profile.IsProduction(t.Environment)).Select(NotCompared),
        ];
        if (compared.Count > 0)
        {
            all.Add(new(older.Count > 0 ? "Compared with what runs there" : "It may be an older version.", string.Join('\n', compared)));
        }

        if (notAllowed.Count > 0)
        {
            all.Add(new("The team profile does not allow it.", string.Join('\n', notAllowed)));
        }

        if (approval is { Targets.Count: 0, Details: ApprovalReadState.Read } && (approval.Guard?.Warning ?? (name is null ? null
            : "No deploy target of a team profile covers it, so the app cannot say what runs there now. It may put an older version back.")) is { } nothing)
        {
            all.Add(new("What it replaces is not known.", nothing));
        }

        return all;
    }

    /// <summary>That a run came after it, whoever answers it; none when none did.</summary>
    internal static IReadOnlyList<ApprovalWarning> Newer(ApprovalSnapshot approval) => approval.Newer is { } run && ApprovalRules.NewerWarning(approval) is { } words
        ? [new(run.IsByVersion ? "There is a newer version." : "There is a later run.", words, run.Id)]
        : [];

#pragma warning disable CS8524 // A new status is to be named here; a number without a name is none.
    /// <summary>How it stands. How it ended comes before what I answered: one I approved may have been rejected by another.</summary>
    internal static string State(ApprovalSnapshot? approval) => approval is null ? "Approval" : approval.Status switch
    {
        ApproverStatus.Rejected when approval.MyAnswer == ApproverStatus.Rejected => "Rejected by you",
        ApproverStatus.Rejected or ApproverStatus.TimedOut or ApproverStatus.Canceled or ApproverStatus.Skipped or ApproverStatus.Unknown =>
            ApprovalRules.EndedText(approval.Status, approval.Approvers)?.TrimEnd('.') ?? "No longer pending",
        ApproverStatus.Approved => approval.MyAnswer == ApproverStatus.Approved ? "Approved by you" : "Approved",
        ApproverStatus.Pending or ApproverStatus.NotYet when approval.MyAnswer == ApproverStatus.Rejected => "Rejected by you",
        ApproverStatus.Pending or ApproverStatus.NotYet when approval.MyAnswer == ApproverStatus.Approved => "Approved by you, waits for others",
        ApproverStatus.NotYet => "Not your turn yet",
        ApproverStatus.Pending => approval.ForOthers ? "Waits for others" : "Waits for your approval",
    };

    /// <summary>The mark beside <see cref="State"/>.</summary>
    internal static StatusKind Status(ApprovalSnapshot? approval) => approval is null ? StatusKind.Neutral : approval.Status switch
    {
        ApproverStatus.Rejected => StatusKind.Failed,
        ApproverStatus.Approved => StatusKind.Succeeded,
        ApproverStatus.Pending or ApproverStatus.NotYet => approval.MyAnswer == ApproverStatus.Rejected ? StatusKind.Failed : StatusKind.Waiting,
        ApproverStatus.TimedOut or ApproverStatus.Canceled or ApproverStatus.Skipped or ApproverStatus.Unknown => StatusKind.Neutral,
    };
#pragma warning restore CS8524

    /// <summary>What each target runs and gets, in sentences: <c>Prod runs v2.7.1 now. v2.8.0 comes.</c></summary>
    internal static IReadOnlyList<string> Replaces(ApprovalSnapshot approval) =>
    [
        .. (KnowsTargets(approval) ? approval.Targets : []).Select(t =>
        {
            var where = approval.Targets.Count > 1 ? $"{t.App} on {t.Environment}" : t.Environment;
            var now = t.Now is { } runs ? $"{where} runs {runs.Label} now." : $"What {where} runs now is not known.";
            return t.Comes is { } comes ? $"{now} {comes.Label} comes{(t.PartsNote is { } parts ? $", {parts}" : string.Empty)}." : now;
        }),
    ];

    internal static IReadOnlyList<ApprovalChangeCard> Cards(ApprovalSnapshot approval) =>
    [
        .. (KnowsTargets(approval) ? approval.Targets : []).Select(t => new ApprovalChangeCard(
            approval.Targets.Count > 1 ? $"What happens to {t.App} on {t.Environment}" : $"What happens on {t.Environment}",
            [
                new(approval.Status == ApproverStatus.Approved ? "Ran before" : "Runs now", t.Now?.Label ?? (t.LastKnown is { } last ? $"not known, last {last.Label}" : "not known")),
                .. t.Comes is { } comes ? [Comes(approval, t, comes)] : Array.Empty<ApprovalFact>(),
            ])),
    ];

    /// <summary>How many must approve: <c>1 needed, yours</c>, <c>1 of 2 approved</c>.</summary>
    internal static string Approvals(ApprovalSnapshot approval)
    {
        var needed = approval.MinRequiredApprovers <= 0 ? approval.Approvers.Count : Math.Min(approval.MinRequiredApprovers, Math.Max(approval.Approvers.Count, 1));
        var approved = approval.Approvers.Count(a => a.Status == ApproverStatus.Approved);
        var order = approval.InSequence && needed > 1 ? ", in order" : string.Empty;
        return approved > 0 ? $"{ApprovalRules.ApprovedOf(approval)} approved{order}"
            : $"{needed} needed{order}{(needed == 1 && approval is { ForOthers: false, Status: ApproverStatus.Pending, MyAnswer: null, IAmBlocked: false } ? ", yours" : string.Empty)}";
    }

    // What the approval's own state adds, once it is answered: the app that comes is on its way.
    private static ApprovalFact Comes(ApprovalSnapshot approval, ApprovalTarget target, ApprovalVersion comes)
    {
        var text = target.PartsNote is { } parts ? $"{comes.Label}, {parts}" : comes.Label;
#pragma warning disable CS8524 // As below.
        return approval.Status switch
        {
            ApproverStatus.Approved => new("Comes", text, "Approved", StatusKind.Running),
            ApproverStatus.Pending or ApproverStatus.NotYet => WithChange(target.Change, text),
            ApproverStatus.Rejected or ApproverStatus.Canceled or ApproverStatus.TimedOut or ApproverStatus.Skipped or ApproverStatus.Unknown => new("Does not come", text),
        };
#pragma warning restore CS8524
    }

#pragma warning disable CS8524 // A new kind of change is to be named here; a number without a name is none.
    private static ApprovalFact WithChange(ApprovalChange change, string text) => change switch
    {
        ApprovalChange.Newer => new("Comes", text, "Newer", StatusKind.Succeeded),
        ApprovalChange.Same => new("Comes", text, "Runs there already"),
        ApprovalChange.Older => new("Comes", text, "Older", StatusKind.Waiting),
        ApprovalChange.Unknown => new("Comes", text, "Not compared", StatusKind.Waiting),
    };
#pragma warning restore CS8524

    private static string NotCompared(ApprovalTarget target) =>
        $"{target.Comes?.Label ?? "What comes"} could not be compared with what {target.App} on {target.Environment} runs now, {target.Now?.Label ?? "not known"}: it may be older.";

    private static string Capital(ApprovalSnapshot approval, ApprovalTarget target) =>
        $"Approving puts {(approval.Targets.Count > 1 ? $"{target.App} " : string.Empty)}{target.Comes!.Label} back";

    // A line of the later run's warning, as DeploymentRules.SupersededWarning words one that is deployed. Another wording only says both.
    private static bool IsAbout(string line, ApprovalTarget target) =>
        line.StartsWith($"{DeploymentPresenter.KeyText($"{target.App}/{target.Environment}")} runs {target.Now!.Label} (", StringComparison.Ordinal);

    private static bool IsOnEnvironment(ApprovalSnapshot approval) =>
        approval.Resource is not null && string.Equals(approval.ResourceType, "environment", StringComparison.OrdinalIgnoreCase);
}
