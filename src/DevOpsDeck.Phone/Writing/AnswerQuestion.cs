using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.Pipelines;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// One answer to one approval, as the person is asked about it: everything they are told before they say yes. Read again just
/// before it is sent, it has to say the same (<see cref="SaysTheSame"/>).
/// </summary>
public sealed class AnswerQuestion
{
    private readonly Told _told;

    internal AnswerQuestion(ApprovalPage page, ApprovalSnapshot approval, bool approves, ConnectionProfile profile)
    {
        (Page, Approval, Approves) = (page, approval, approves);
        (Name, NameOf) = approves ? NameFor(approval, profile) : (null, string.Empty);
        Warnings = approves ? ApprovalWords.Warnings(approval, Name, profile) : ApprovalWords.Newer(approval);
        Replaces = approves ? ApprovalWords.Replaces(approval) : [];
        Words = approves ? ApprovalAnswerRules.Approve(approval) : ApprovalAnswerRules.Reject(approval);
        _told = new Told(approval.RunId, approval.StageRefName, approval.CheckSuiteId, approval.Resource, Title, Words, Name, ApprovalWords.Title(approval), Subject, approval.Instructions);
    }

    public bool Approves { get; }

    /// <summary><c>Approve Deploy to Prod?</c></summary>
    public string Title => $"{Verb} {Approval.StageText}?";

    /// <summary>What it is about: the app and its version, or the pipeline, and the run.</summary>
    public string Subject => ApprovalWords.Subject(Approval);

    /// <summary>What the answer does, by the desktop's rules.</summary>
    public string Words { get; }

    /// <summary>What runs where it deploys, and what comes; none for a rejection.</summary>
    public IReadOnlyList<string> Replaces { get; }

    /// <summary>What to know first; for a rejection only that a run came after it.</summary>
    public IReadOnlyList<ApprovalWarning> Warnings { get; }

    /// <summary>What has to be typed before it can be approved, or null.</summary>
    public string? Name { get; }

    /// <summary>What <see cref="Name"/> is of: <c>environment</c>, <c>stage</c>.</summary>
    public string NameOf { get; }

    public string Verb => Approves ? "Approve" : "Reject";

    /// <summary>What Android's own question names: the answer and its stage.</summary>
    public string PromptTitle => $"{Verb} {Approval.StageText}";

    /// <summary>What it is about: <c>orders-api v2.8.0</c>.</summary>
    public string PromptText => ApprovalWords.Deploys(Approval);

    /// <summary>The comment, as it stands in the box.</summary>
    public string Comment { get; internal set; } = string.Empty;

    /// <summary>What was typed for <see cref="Name"/>.</summary>
    public string Typed { get; set; } = string.Empty;

    /// <summary>Nothing is left to type.</summary>
    public bool IsReady => Name is not { } name || TypedNames.Is(Typed, name);

    /// <summary>Why nothing came of the last try, while the sheet stays; else null.</summary>
    public string? Problem { get; internal set; }

    internal ApprovalPage Page { get; }

    internal ApprovalSnapshot Approval { get; }

    internal ApprovalStatus Status => Approves ? ApprovalStatus.Approved : ApprovalStatus.Rejected;

    /// <summary>Whether another reading of the approval tells the person nothing else than this one did.</summary>
    internal bool SaysTheSame(AnswerQuestion now) =>
        Approves == now.Approves && _told == now._told && Warnings.SequenceEqual(now.Warnings) && Replaces.SequenceEqual(now.Replaces)
        && Approval.Targets.SequenceEqual(now.Approval.Targets) && Approval.Newer == now.Approval.Newer && Approval.Guard == now.Approval.Guard;

    // Without a target that waits for it nothing says what is replaced, so the stage is typed, also without a team profile.
    private static (string? Name, string Of) NameFor(ApprovalSnapshot approval, ConnectionProfile profile) =>
        ApprovalAnswerRules.TakesBack(profile, approval) is { } takesBack ? (takesBack, approval.Guard?.Name is null ? "environment" : approval.Guard.NameOf)
        : approval.Targets.Count > 0 ? (null, string.Empty)
        : approval.IsAtImplicitStage || approval.Stage is null ? (approval.Pipeline, "pipeline")
        : (approval.Stage, "stage");

    private sealed record Told(int? Run, string? Stage, Guid? Suite, string? Resource, string Title, string Words, string? Name, string Where, string What, string? Instructions);
}
