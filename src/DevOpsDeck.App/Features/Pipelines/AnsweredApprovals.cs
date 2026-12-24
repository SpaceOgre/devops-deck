using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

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

/// <summary>
/// The approvals I am answering or have answered since the app started, one per connection: every view turns its buttons
/// off at once and keeps them off, and a list read from before the answer does not bring the approval back. Nothing of it
/// is cached or sent. Used on the UI thread only.
/// </summary>
public sealed class AnsweredApprovals
{
    private readonly HashSet<Guid> _sending = [];
    private readonly Dictionary<Guid, ApprovalAnswer> _answered = [];

    private AnsweredApprovals()
    {
    }

    /// <summary>Raised when an answer starts, is accepted or fails.</summary>
    public event EventHandler? Changed;

    /// <summary>The sync engine's clock, for when an answer was accepted.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    public static AnsweredApprovals For(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Memory.Get(() => new AnsweredApprovals());
    }

    /// <summary>Whether I answered it (accepted by Azure DevOps).</summary>
    public bool IsAnswered(Guid id) => _answered.ContainsKey(id);

    public ApprovalAnswer? Answer(Guid id) => _answered.GetValueOrDefault(id);

    /// <summary>Marks it as being sent; false when it is being sent or was answered already.</summary>
    public bool TryStart(Guid id)
    {
        if (_answered.ContainsKey(id) || !_sending.Add(id))
        {
            return false;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>The send failed: it may be answered again.</summary>
    public void Failed(Guid id)
    {
        _sending.Remove(id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Accepted(Guid id, ApprovalAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        _sending.Remove(id);
        _answered[id] = answer;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// What Azure DevOps' answer to the update says: the approval as it is now. Without it (or a status in it), only what I
    /// answered is known.
    /// </summary>
    public static ApprovalAnswer From(Approval? updated, ApprovalStatus sent, DateTimeOffset at)
    {
        var mine = PipelineRunRules.Map(sent);
        if (updated is null)
        {
            return new ApprovalAnswer(mine, mine == ApproverStatus.Rejected ? mine : ApproverStatus.Pending, null, at);
        }

        // A rejection rejects the approval, whoever else was asked.
        var overall = mine == ApproverStatus.Rejected ? mine : PipelineRunRules.Map(updated.Status);
        int? waiting = null;
        if (overall == ApproverStatus.Pending && updated.Steps is { Count: > 0 } steps)
        {
            waiting = StillNeeded(updated.MinRequiredApprovers, steps.Count, steps.Count(s => s.Status == ApprovalStatus.Approved));
        }

        return new ApprovalAnswer(mine, overall, waiting, at)
        {
            Approvers = updated.Steps is { Count: > 0 } ? PipelineRunRules.Approvers(updated) : null,
        };
    }

    // At least one while it is pending, whatever the counts say.
    private static int StillNeeded(int minimum, int asked, int approved) =>
        Math.Max(1, (minimum > 0 ? Math.Min(minimum, asked) : asked) - approved);

    /// <summary>The approval as it is to be shown: with my answer, or that it is being sent.</summary>
    public ApprovalSnapshot Apply(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (_answered.TryGetValue(approval.Id, out var answer))
        {
            // A read that has my answer in it (not one this was applied to before) knows what the others did since: it wins
            // over what the answer to mine said, for the count and the approvers alike.
            if (approval.Answer is null && answer.Overall == ApproverStatus.Pending
                && (approval.MyAnswer is not null || approval.Status != ApproverStatus.Pending))
            {
                var approvers = approval.Approvers;
                answer = answer with
                {
                    Overall = approval.Status,
                    Waiting = approval.Status == ApproverStatus.Pending && approvers.Count > 0
                        ? StillNeeded(approval.MinRequiredApprovers, approvers.Count, approvers.Count(a => a.Status == ApproverStatus.Approved))
                        : null,
                    Approvers = approvers,
                };
                _answered[approval.Id] = answer;
            }

            return approval with
            {
                Answer = answer,
                IsSending = false,
                MyAnswer = approval.MyAnswer ?? answer.Mine,
                // A read from before my answer still has me as pending.
                Approvers = approval is { MyAnswer: null, Status: ApproverStatus.Pending } && answer.Approvers is { } known ? known : approval.Approvers,
                Status = approval.Status == ApproverStatus.Pending && answer.Overall != ApproverStatus.Pending ? answer.Overall : approval.Status,
            };
        }

        return _sending.Contains(approval.Id) ? approval with { IsSending = true }
            : approval.IsSending ? approval with { IsSending = false }
            : approval;
    }
}
