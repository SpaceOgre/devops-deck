using System.Globalization;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>One target the approval's stage deploys, in words: what runs there now and what comes.</summary>
/// <param name="Name">The app and the environment, when the stage deploys several; else null (the pane's title says it).</param>
/// <param name="Now">What runs there now, or that it is not known.</param>
/// <param name="NowNote">Since when, or what is known instead.</param>
/// <param name="Comes">What the run waiting deploys.</param>
/// <param name="ComesNote">When it was tagged, and the parts when it leaves some out.</param>
/// <param name="Verdict">When it is not simply newer: older, the same, or not comparable.</param>
/// <param name="IsWarning">Whether <paramref name="Verdict"/> is something to look at.</param>
public sealed record ApprovalTargetRow(string? Name, string Now, string NowNote, string Comes, string ComesNote, string? Verdict, bool IsWarning)
{
    /// <summary>
    /// A row per target, once they are read: before that, and when they could not be, nothing is said here, and the pane's
    /// box says why.
    /// </summary>
    /// <param name="approval">The approval.</param>
    /// <param name="taggedAt">When a version was tagged, when that is known.</param>
    public static IReadOnlyList<ApprovalTargetRow> Of(ApprovalSnapshot approval, Func<string, DateTimeOffset?> taggedAt)
    {
        ArgumentNullException.ThrowIfNull(approval);
        ArgumentNullException.ThrowIfNull(taggedAt);
        return approval.Status == ApproverStatus.Pending && approval.Details != ApprovalReadState.Read
            ? []
            : [.. approval.Targets.Where(t => t.Comes is not null).Select(t => Of(t, approval.Targets.Count > 1, taggedAt(t.Comes!.Label)))];
    }

    private static ApprovalTargetRow Of(ApprovalTarget target, bool isNamed, DateTimeOffset? tagged)
    {
        var comes = target.Comes!.Label;
        var note = tagged is { } at ? $"tagged {at.ToLocalTime().ToString("ddd d MMM", CultureInfo.InvariantCulture)}" : "comes";
        return new ApprovalTargetRow(
            isNamed ? $"{target.App} to {target.Environment}" : null,
            target.Now?.Label ?? "Not known",
            target.Now is { } now
                ? now.Since is { } since ? $"runs now, since {since.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture)}" : "runs now"
                : $"{target.NotKnownSince ?? "what runs now"}{(target.LastKnown is { } last ? $"; {last.Label} when last known" : string.Empty)}",
            comes,
            target.PartsNote is { } parts ? $"{note} · {parts}" : note,
            target.Change switch
            {
                ApprovalChange.Older => $"Older than what runs now: it goes back to {comes}.",
                ApprovalChange.Same => "The same version runs now.",
                ApprovalChange.Unknown => "It could not be compared with what runs now: it may be older.",
                ApprovalChange.Newer => null,
            },
            target.Change is ApprovalChange.Older or ApprovalChange.Unknown);
    }
}
