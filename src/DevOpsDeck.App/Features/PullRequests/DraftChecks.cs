using DevOpsDeck.App.Shared.Drafts;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What threads read after an unclear answer say of a draft.</summary>
/// <param name="Check">The answer.</param>
/// <param name="At">When they were read.</param>
/// <param name="Comments">The comments that are it, or may be.</param>
/// <param name="WrittenAt">When the latest of them was written, as Azure DevOps says.</param>
public sealed record DraftFinding(DraftCheck Check, DateTimeOffset? At, IReadOnlyList<SentComment> Comments, DateTimeOffset? WrittenAt)
{
    internal static DraftFinding Of(DraftCheck check) => new(check, null, [], null);
}

/// <summary>
/// What is known of the drafts not known to have arrived, on the pull request shown. Every read of its threads settles them
/// again: a comment can arrive long after its answer was given up.
/// </summary>
internal sealed class DraftChecks
{
    private readonly Dictionary<(Guid Id, DateTimeOffset? SentAt), DraftFinding> _found = [];

    public DraftFinding? Of(CommentDraft draft) => _found.GetValueOrDefault((draft.Id, draft.SentAt));

    public void Clear() => _found.Clear();

    public void Set(CommentDraft draft, DraftFinding finding) => _found[(draft.Id, draft.SentAt)] = finding;

    /// <summary>
    /// Takes what a read of the threads shows. A comment that is there counts whenever it was read; that none is counts only
    /// from a read begun after the last one that said so (<paramref name="startedAt"/>; null: not known), and never takes
    /// back a comment that was seen. True when something changed.
    /// </summary>
    public bool Settle(IReadOnlyList<CommentDraft> drafts, IReadOnlyList<PullRequestThread> threads, Guid me, DateTimeOffset now, DateTimeOffset? startedAt)
    {
        var changed = false;
        foreach (var draft in drafts.Where(d => d.State == CommentDraftState.Unknown))
        {
            var before = Of(draft);
            var finding = DraftRules.Judge(draft, threads, me, drafts, now);
            if (finding.Check == DraftCheck.NotThere
                    ? before is not { Check: DraftCheck.NotThere or DraftCheck.Failed } || startedAt is not { } from || from < before.At
                    : before?.Check == DraftCheck.Arrived || (before is not null && before.Check == finding.Check && before.Comments.SequenceEqual(finding.Comments)))
            {
                continue;
            }

            Set(draft, finding);
            changed = true;
        }

        return changed;
    }
}
