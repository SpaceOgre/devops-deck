using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What a deploy approval's pane shows above its sections (<see cref="ApprovalDetailViewModel.Top"/>): what it is, what
/// needs attention first, what the buttons say, and More. The actions, their checks and requests are the pane's.
/// </summary>
public sealed class ApprovalPaneTop : ObservableObject
{
    private readonly ApprovalDetailViewModel _pane;

    internal ApprovalPaneTop(ApprovalDetailViewModel pane) => _pane = pane;

    private ApprovalSnapshot? Approval => _pane.Selected?.Snapshot;

    /// <summary>The header's icon: waiting until it is over, then how it ended.</summary>
    public StatusKind Status => Approval switch
    {
        { Answer: { Mine: ApproverStatus.Approved, Overall: not ApproverStatus.Pending } } or { Status: ApproverStatus.Approved } => StatusKind.Succeeded,
        { Answer.Mine: ApproverStatus.Rejected } or { Status: not (ApproverStatus.Pending or ApproverStatus.NotYet) } => StatusKind.Neutral,
        _ => StatusKind.Waiting,
    };

    /// <summary>Where it deploys (<c>orders-api to Test</c>); the pipeline when no target is known.</summary>
    public string Title => Approval is { } approval ? ApprovalRules.Places(approval) ?? approval.Pipeline : string.Empty;

    /// <summary>The pipeline, when the title does not say it, and what waits.</summary>
    public string Place => Approval is not { } approval ? string.Empty
        : approval.Targets.Count > 0 ? $"{approval.Pipeline} · {approval.Waiting}" : approval.Waiting;

    /// <summary>The latest read of it failed: the time in the header stands out.</summary>
    public bool IsReadOld => Approval is { Status: ApproverStatus.Pending, Details: ApprovalReadState.Failed, TargetsNotRead: false };

    /// <summary>What needs attention first, or null.</summary>
    public PaneAttention? Attention => Approval is { } approval
        ? ApprovalAttention.Of(approval, _pane.UnavailableReason, _pane.Selection.HasKept)
        : null;

    /// <summary>The box's button about the run the warning names: newer only when its version says so.</summary>
    public string NewerButton => Approval?.Newer is { IsByVersion: true } ? "Open the newer run" : "Open the later run";

    /// <summary>Approve is the coloured button only where it is mine to press.</summary>
    public bool IsApprovePrimary => Approval is { ForOthers: false };

    public string ApproveText => Approval is { ForOthers: true } ? "Approve for them…" : ApprovalActions.Approve.Label;

    public string RejectText => Approval is { ForOthers: true } ? "Reject…" : ApprovalActions.Reject.Label;

    public bool KnowsRun => Approval?.Run is not null;

    /// <summary>The pane's own lines of More.</summary>
    public IReadOnlyList<MenuEntry> More => Approval is null ? [] :
    [
        MenuEntry.For(_pane.CopyIdAction),
        MenuEntry.For(_pane.CopyLinkAction),
        MenuEntry.For(_pane.OpenAction) with { Text = "Open in browser" },
    ];

    /// <summary>How many of those needed have approved: <c>0 of 2</c>.</summary>
    public string? Approvals => Approval is { Approvers.Count: > 0 } approval ? ApprovalRules.ApprovedOf(approval) : null;

    /// <summary>What the stage deploys, a row per target.</summary>
    public IReadOnlyList<ApprovalTargetRow> Targets => Approval is { } approval ? ApprovalTargetRow.Of(approval, _pane.News.TaggedAt) : [];

    public bool HasTargets => Targets.Count > 0;

    /// <summary>Another approval, or what is known of it changed.</summary>
    internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>What an approval's pane says first.</summary>
public static class ApprovalAttention
{
    /// <summary>
    /// In this order: that it needs no answer any more, or has mine (then nothing else matters); a newer run; why it cannot
    /// be answered; whom it waits for; what the targets warn of. Nothing that keeps it from being answered is ever left out.
    /// </summary>
    /// <param name="approval">The approval.</param>
    /// <param name="unavailable">Why Approve is off (<see cref="AnswerApproval.Check"/>), or null.</param>
    /// <param name="isKept">Whether its list no longer has it.</param>
    public static PaneAttention? Of(ApprovalSnapshot approval, string? unavailable, bool isKept)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (isKept || approval.IsSending || approval.Answer is not null || approval.MyAnswer is not null || approval.Status != ApproverStatus.Pending)
        {
            var stillWaits = approval is { Status: ApproverStatus.Pending, IsSending: false, Answer: null } && !isKept;
            return PaneAttention.Of(
                (approval.Answer?.Mine ?? approval.MyAnswer ?? approval.Status) == ApproverStatus.Approved ? StatusKind.Succeeded : StatusKind.Neutral,
                [unavailable, stillWaits ? $"It waits for {ApprovalRules.AskedInOrder(approval)}." : null]);
        }

        // Of the reasons, one that I may not answer is in the sentence about whom it waits for.
        var newer = ApprovalRules.NewerWarning(approval);
        var notRead = approval is { CanAnswer: true, IAmBlocked: false } || !approval.ForOthers ? unavailable : null;
        return PaneAttention.Of(
            newer is not null || approval.Guard?.Warning is not null || approval.Details == ApprovalReadState.Failed ? StatusKind.Waiting : StatusKind.Neutral,
            [newer, notRead, approval.ForOthers ? ApprovalRules.AskedSentence(approval) : null, approval.Guard?.Warning]);
    }
}
