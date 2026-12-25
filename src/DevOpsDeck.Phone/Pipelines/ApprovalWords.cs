using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;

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

    /// <summary>What there is to know before it is approved, the worst first. A run is called newer only when its version is higher.</summary>
    internal static IReadOnlyList<ApprovalWarning> Warnings(ApprovalSnapshot approval, string? name)
    {
        List<ApprovalWarning> all = [];
        var older = approval.Targets.Where(t => t is { Change: ApprovalChange.Older, Now: not null, Comes: not null })
            .Select(t => $"{Capital(approval, t)} over {t.Now!.Label} on {t.Environment}.").Distinct().ToList();
        if (older.Count > 0)
        {
            all.Add(new("This is an older version.", string.Join(' ', older)));
        }

        if (approval.Guard?.Warning is { } guard)
        {
            all.Add(new(older.Count > 0 ? "Compared with what runs there" : "It may be an older version.", guard));
        }
        else if (name is not null && approval is { Targets.Count: 0, Details: ApprovalReadState.Read })
        {
            all.Add(new("What it replaces is not known.", "No deploy target of a team profile covers it, so the app cannot say what runs there now. It may put an older version back."));
        }

        // One that is there already is what the first warning is about.
        if (ApprovalRules.NewerWarning(approval) is { } newer && !(older.Count > 0 && approval.Newer!.Progress == NewerRunProgress.Deployed))
        {
            all.Add(new(approval.Newer!.IsByVersion ? "There is a newer version." : "There is a later run.", newer, approval.Newer.Id));
        }

        return all;
    }

    /// <summary>What each target runs and gets, in sentences: <c>Prod runs v2.7.1 now. v2.8.0 comes.</c></summary>
    internal static IReadOnlyList<string> Replaces(ApprovalSnapshot approval) =>
    [
        .. approval.Targets.Select(t =>
        {
            var where = approval.Targets.Count > 1 ? $"{t.App} on {t.Environment}" : t.Environment;
            var now = t.Now is { } runs ? $"{where} runs {runs.Label} now." : $"What {where} runs now is not known.";
            return t.Comes is { } comes ? $"{now} {comes.Label} comes{(t.PartsNote is { } parts ? $", {parts}" : string.Empty)}." : now;
        }),
    ];

    internal static IReadOnlyList<ApprovalChangeCard> Cards(ApprovalSnapshot approval) =>
    [
        .. approval.Targets.Select(t => new ApprovalChangeCard(
            approval.Targets.Count > 1 ? $"What happens to {t.App} on {t.Environment}" : $"What happens on {t.Environment}",
            [
                new(approval.Status == ApproverStatus.Pending ? "Runs now" : "Ran before", t.Now?.Label ?? (t.LastKnown is { } last ? $"not known, last {last.Label}" : "not known")),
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
        return approval.Status switch
        {
            ApproverStatus.Approved => new("Comes", text, "Approved", StatusKind.Running),
            ApproverStatus.Pending or ApproverStatus.NotYet => WithChange(target.Change, text),
            ApproverStatus.Rejected or ApproverStatus.Canceled or ApproverStatus.TimedOut or ApproverStatus.Skipped or ApproverStatus.Unknown => new("Does not come", text),
            _ => new("Comes", text),
        };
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

    private static string Capital(ApprovalSnapshot approval, ApprovalTarget target) =>
        $"Approving puts {(approval.Targets.Count > 1 ? $"{target.App} " : string.Empty)}{target.Comes!.Label} back";

    private static bool IsOnEnvironment(ApprovalSnapshot approval) =>
        approval.Resource is not null && string.Equals(approval.ResourceType, "environment", StringComparison.OrdinalIgnoreCase);
}
