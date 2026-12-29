namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What the connection's deploy targets say supersedes a deploy approval: when
/// the profile describes deployments, the "newer run" warning follows the target rules (a higher version, a redeploy, a
/// newer waiting deployment at the same target) instead of <see cref="ApprovalRules.Newer"/> (same pipeline, same stage,
/// by queue time). Part of the slice's public contract; the Deployments slice implements it, because it already reads
/// this slice (its timelines and stage states) and a reference the other way would make the two slices depend on each
/// other. A page that shows approvals (home, the Deployments page) hands one to its <see cref="ApprovalPanel"/>.
/// </summary>
public interface IApprovalTargets
{
    /// <summary>Raised when what <see cref="TryNewer"/> answers may have changed (the targets were read again).</summary>
    event EventHandler? Changed;

    /// <summary>
    /// Whether the targets judge approval <paramref name="approvalId"/>: true when they are read and one of them has a
    /// deployment waiting for it, with <paramref name="newer"/> what supersedes it (null: nothing does). False when they
    /// are not read yet, or no target knows the approval: then <see cref="ApprovalRules.Newer"/> stands.
    /// </summary>
    bool TryNewer(Guid approvalId, out NewerRunSnapshot? newer);

    /// <summary>Whether it judges now: false once what needed it is hidden, and another one then judges.</summary>
    bool IsNeeded => true;

    /// <summary>Whether what it judges by was read this session and its latest refresh succeeded. Never read while not needed.</summary>
    ApprovalReadState State => ApprovalReadState.Read;

    /// <summary>Whether they are not read at all, because Azure DevOps refused to show the runs: <see cref="State"/> is then failed.</summary>
    bool IsLeftOut => false;

    /// <summary>
    /// <see cref="State"/> for <paramref name="approval"/>: targets read before the approval came know nothing of it, so
    /// they count as not read for it until they are read again.
    /// </summary>
    ApprovalReadState StateOf(ApprovalSnapshot approval) => State;

    /// <summary>
    /// Whether the profile deploys a target with pipeline <paramref name="pipelineId"/>: only its approvals wait for
    /// <see cref="State"/>.
    /// </summary>
    bool Covers(int pipelineId) => true;

    /// <summary>The app and environment of every target whose deployment waits for approval <paramref name="approvalId"/>; empty for none.</summary>
    IReadOnlyList<ApprovalTarget> TargetsOf(Guid approvalId) => [];

    /// <summary>
    /// What approving <paramref name="approval"/> needs because it puts an older version on production, or one that cannot be
    /// compared with what runs there; null when it needs nothing, or nothing is read yet.
    /// </summary>
    ApprovalGuard? GuardOf(ApprovalSnapshot approval) => null;
}

/// <summary>An <see cref="IApprovalTargets"/> that reads its targets only while something needs them.</summary>
public interface IApprovalTargetsLease : IApprovalTargets, IDisposable
{
    bool IApprovalTargets.IsNeeded => IsNeeded;

    /// <summary>Whether something must be judged: the targets are read while true.</summary>
    new bool IsNeeded { get; set; }

    /// <summary>Whether what needs them is shown: they are read more often while it is.</summary>
    bool IsPageVisible { get; set; }

    /// <summary>Completes once the targets were read (or could not be), or at once while nothing needs them.</summary>
    Task WhenReadAsync();
}

/// <summary>Where an approval's deployment goes, in the profile's words, what runs there now and what comes.</summary>
public sealed record ApprovalTarget(string App, string Environment)
{
    /// <summary>What it runs now; null when that is not known, which is never "nothing".</summary>
    public ApprovalVersion? Now { get; init; }

    /// <summary>What it ran when that was last known, while <see cref="Now"/> is not.</summary>
    public ApprovalVersion? LastKnown { get; init; }

    /// <summary>That <see cref="Now"/> is not known, in words: <c>not known since v2.7.1 was run again</c>, else <c>not known</c>.</summary>
    public string NotKnown => NotKnownSince is null ? "not known" : $"not known {NotKnownSince}";

    /// <summary>From when it is not known: <c>since v2.7.1 was run again</c>; null when it is known, or not known for another reason.</summary>
    public string? NotKnownSince { get; init; }

    /// <summary>What the run waiting deploys.</summary>
    public ApprovalVersion? Comes { get; init; }

    /// <summary>How <see cref="Comes"/> compares with <see cref="Now"/>, by the rule that guards every way to deploy.</summary>
    public ApprovalChange Change { get; init; }

    /// <summary>The parts the run deploys when it leaves some out: <c>API only</c>.</summary>
    public string? PartsNote { get; init; }

    /// <summary>Whether the app is built from the repository the profile's version tags are on, so <see cref="IApprovalContents"/> can say what is new.</summary>
    public bool HasContents { get; init; }

    /// <summary>That the profile does not allow what comes there, in a sentence that <see cref="ApprovalGuard.Warning"/> has too; null when it does, or when nobody asked.</summary>
    public string? NotAllowed { get; init; }
}

/// <summary>What a target runs, or gets.</summary>
/// <param name="Label">The version tag, else <c>branch @ 1a2b3c4</c>.</param>
/// <param name="IsVersion">Whether <paramref name="Label"/> is a version tag of the profile's pattern.</param>
/// <param name="Since">When it was deployed; null for one that is not deployed yet.</param>
public sealed record ApprovalVersion(string Label, bool IsVersion, DateTimeOffset? Since = null);

/// <summary>What an approval does to a target.</summary>
public enum ApprovalChange
{
    /// <summary>It cannot be compared.</summary>
    Unknown,

    /// <summary>Not older than what runs now, nor the same.</summary>
    Newer,

    /// <summary>The same runs there now.</summary>
    Same,

    /// <summary>It takes the target back.</summary>
    Older,
}
