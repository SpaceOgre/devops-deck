using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.MyWork;

/// <summary>
/// Home's keys for the router (<see cref="PaneKeys"/>): one selection across approvals, pull requests, pipeline runs
/// and work items, so the selected kind's keys are the ones asked; a key of another kind on the page only is refused
/// with a notice ("T does nothing on !4821: it is a work item key").
/// </summary>
public static class MyWorkKeyboard
{
    /// <summary>Every kind of row home shows, in the page's order.</summary>
    public static IReadOnlyList<KeyKind> Kinds { get; } = [ApprovalKeyboard.Kind, PullRequestKeyboard.Kind, PipelineKeyboard.HomeKind, WorkItemKeyboard.Kind];

    /// <summary>The kinds whose blocks are shown: a key of a block that is off is no key of home's.</summary>
    public static IReadOnlyList<KeyKind> ShownKinds(IReadOnlyList<string> blocks) =>
        [.. Kinds.Where(k => blocks.Contains(BlockOf(k)))];

    private static string BlockOf(KeyKind kind) =>
        kind == ApprovalKeyboard.Kind ? HomeBlocks.Approvals
        : kind == PullRequestKeyboard.Kind ? HomeBlocks.PullRequests
        : kind == PipelineKeyboard.HomeKind ? HomeBlocks.Runs
        : HomeBlocks.WorkItems;

    /// <summary>Home's keys now: the selection and its kind.</summary>
    public static PaneKeyMap MapFor(MyWorkViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var kind = page switch
        {
            { ShowsWorkItem: true } => WorkItemKeyboard.Kind,
            { ShowsPipelineRun: true } => PipelineKeyboard.HomeKind,
            { ShowsApproval: true } => ApprovalKeyboard.Kind,
            { ShowsPullRequest: true } => PullRequestKeyboard.Kind,
            _ => null,
        };
        return new PaneKeyMap(kind is null ? null : page.SubjectName, kind, ShownKinds(page.Blocks));
    }
}
