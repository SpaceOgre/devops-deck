using System.Globalization;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>What I answered an approval, as Azure DevOps accepted it.</summary>
/// <param name="Mine">My answer.</param>
/// <param name="Overall">The approval's status as the answer gave it (pending while more approvers are needed).</param>
/// <param name="Waiting">How many more approvers it waits for, when the answer told; else null.</param>
/// <param name="At">When.</param>
public sealed record ApprovalAnswer(ApproverStatus Mine, ApproverStatus Overall, int? Waiting, DateTimeOffset At)
{
    /// <summary>Every approver with their answer, as the answer to mine gave them; null when it did not.</summary>
    public IReadOnlyList<ApproverSnapshot>? Approvers { get; init; }

    /// <summary>
    /// Whether the deploy targets had judged it when I answered: then <see cref="Newer"/> and <see cref="Guard"/> are what
    /// they said, also when that was nothing, and stay so once the targets are read no more, for the runs there were then (<see cref="ApprovalRules.WithTargets"/>).
    /// </summary>
    public bool IsJudged { get; init; }

    /// <summary>With <see cref="IsJudged"/>: the run the approval's own rule named then. Another one that a later read names was not judged.</summary>
    public NewerRunSnapshot? OwnNewer { get; init; }

    /// <summary>The newer run there was when I answered; null when nothing superseded it.</summary>
    public NewerRunSnapshot? Newer { get; init; }

    /// <summary>What the deploy targets warned of when I answered.</summary>
    public ApprovalGuard? Guard { get; init; }

    /// <summary>
    /// <c>You approved this at 14:44, waiting for 1 more approver.</c>, or how it ended when not as I answered:
    /// <c>You approved this at 14:44. It was rejected by Alex Example.</c>
    /// </summary>
    public string Text
    {
        get
        {
            var time = At.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
            var verb = Mine == ApproverStatus.Rejected ? "rejected" : "approved";
            var more = Overall == ApproverStatus.Pending && Waiting is { } n
                ? $", waiting for {n.ToString(CultureInfo.InvariantCulture)} more {(n == 1 ? "approver" : "approvers")}"
                : string.Empty;
            var ended = Mine == ApproverStatus.Rejected ? null : ApprovalRules.EndedText(Overall, Approvers ?? []);
            return $"You {verb} this at {time}{more}.{(ended is null ? string.Empty : " " + ended)}";
        }
    }
}
