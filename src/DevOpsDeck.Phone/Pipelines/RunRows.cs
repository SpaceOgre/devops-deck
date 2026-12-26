using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>A pipeline run in a list. All of it is what may be stored: ids, names, states and dates; nothing of a log or a test.</summary>
/// <param name="Id">The run's id.</param>
/// <param name="PipelineId">Its pipeline's id.</param>
/// <param name="Pipeline">Its pipeline's name.</param>
/// <param name="Name">Its number (<c>20261214.1</c>), which is a name.</param>
/// <param name="Branch">The branch, tag or pull request it ran for.</param>
/// <param name="State">Its state and result in words.</param>
/// <param name="Status">The icon in front.</param>
/// <param name="IsActive">It has not finished.</param>
/// <param name="IsMine">I asked for it.</param>
/// <param name="Note">The stage it is at or that failed, or null.</param>
/// <param name="NoteStatus">The note's colour.</param>
/// <param name="At">What its age counts from.</param>
public sealed record RunRow(
    int Id, int PipelineId, string Pipeline, string Name, string Branch, string State, StatusKind Status, bool IsActive, bool IsMine, string? Note, StatusKind NoteStatus,
    DateTimeOffset? At)
{
    public static RunRow Of(PipelineRunSnapshot run, string? me)
    {
        ArgumentNullException.ThrowIfNull(run);
        var (note, tone) = RunWords.Note(run);
        return new(
            run.Id, run.PipelineId, run.Pipeline, run.RunName, PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId), PipelineRunRules.StateText(run),
            tone == StatusKind.Waiting && run.IsActive ? tone : PipelineRunRules.Status(run), run.IsActive, me is not null && string.Equals(run.RequestedForId, me, StringComparison.OrdinalIgnoreCase),
            note, tone, PipelineRunRules.AgeFrom(run));
    }
}

/// <summary>An approval that waits for me, in My work. A tap opens its page (<see cref="ApprovalPage"/>).</summary>
/// <param name="Id">The approval's id.</param>
/// <param name="RunId">The run that waits, or null when that is not known.</param>
/// <param name="Title">What is deployed where: <c>orders-api Deploy to Test, v2.8.0</c>.</param>
/// <param name="Stage">The stage that waits, when the title does not say where to.</param>
/// <param name="By">Who asked for the run, or null.</param>
/// <param name="Since">Since when it waits.</param>
public sealed record ApprovalRow(Guid Id, int? RunId, string Title, string? Stage, string? By, DateTimeOffset? Since)
{
    public static ApprovalRow Of(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var saysWhere = string.Equals(approval.ResourceType, "environment", StringComparison.OrdinalIgnoreCase) && approval.Resource is not null;
        return new(
            approval.Id, approval.RunId, ApprovalRules.TargetLine(approval),
            saysWhere || approval.IsAtImplicitStage ? null : approval.Stage, approval.Run?.RequestedFor, approval.WaitingSince);
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, Converters =
    [
        typeof(Storage.StoredName<StatusKind>),
        typeof(Storage.StoredName<PipelineHiding>),
    ])]
[JsonSerializable(typeof(StoredRuns))]
[JsonSerializable(typeof(IReadOnlyList<RunRow>))]
[JsonSerializable(typeof(IReadOnlyList<ApprovalRow>))]
internal sealed partial class RunRowsJsonContext : JsonSerializerContext;
