using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>How one branch policy stands on one pull request (<c>policy/evaluations</c>).</summary>
/// <param name="EvaluationId">The evaluation id.</param>
/// <param name="Status">Queued, running, approved, rejected, …</param>
/// <param name="Configuration">The policy being evaluated.</param>
/// <param name="StartedDate">When it was first evaluated.</param>
/// <param name="CompletedDate">When it finished.</param>
public sealed record PolicyEvaluationRecord(
    Guid EvaluationId,
    PolicyEvaluationStatus Status = PolicyEvaluationStatus.Unknown,
    PolicyConfiguration? Configuration = null,
    DateTimeOffset? StartedDate = null,
    DateTimeOffset? CompletedDate = null)
{
    /// <summary>
    /// The evaluation's <c>context</c> as sent: documented only as "internal context data", which "may contain things such
    /// as a build ID", so it is kept as raw JSON and read with <see cref="BuildContext"/>, which never fails. A context of an
    /// unexpected shape must not cost the pull request its checks and review state.
    /// </summary>
    public JsonElement? Context { get; init; }

    /// <summary>What the app reads of a build policy's <see cref="Context"/>; null without one.</summary>
    [JsonIgnore]
    public PolicyEvaluationContext? BuildContext => PolicyEvaluationContext.Read(Context);
}

/// <summary>
/// What the app reads of a build policy's evaluation context (names assumed: <c>buildId</c>, <c>isExpired</c>,
/// <c>buildIsNotCurrent</c>; see quirks.md). Each field is null when it is missing or of a shape the app does not expect.
/// </summary>
/// <param name="BuildId">The run that evaluates the policy (the pipeline run's build id); null before one is queued.</param>
/// <param name="IsExpired">The run no longer counts: the policy's build expired.</param>
/// <param name="BuildIsNotCurrent">The run built older source than the pull request's latest (a newer push came after it).</param>
public sealed record PolicyEvaluationContext(int? BuildId, bool? IsExpired, bool? BuildIsNotCurrent = null, int? BuildDefinitionId = null)
{
    /// <summary>
    /// Reads the three fields from a context, whatever else it holds: a build id as a number or a string of digits that
    /// fits an <see cref="int"/> and is above 0, the flags as <c>true</c>/<c>false</c> (or those words as strings); any
    /// other shape is null for that field. Never throws. Null when there is no context object.
    /// </summary>
    public static PolicyEvaluationContext? Read(JsonElement? context)
    {
        if (context is not { ValueKind: JsonValueKind.Object } value)
        {
            return null;
        }

        int? buildId = null;
        bool? isExpired = null;
        bool? notCurrent = null;
        int? definitionId = null;
        foreach (var property in value.EnumerateObject())
        {
            if (property.NameEquals("buildId"))
            {
                buildId = IdOf(property.Value);
            }
            else if (property.NameEquals("isExpired"))
            {
                isExpired = FlagOf(property.Value);
            }
            else if (property.NameEquals("buildDefinitionId"))
            {
                definitionId = IdOf(property.Value);
            }
            else if (property.NameEquals("buildIsNotCurrent"))
            {
                notCurrent = FlagOf(property.Value);
            }
        }

        return new PolicyEvaluationContext(buildId, isExpired, notCurrent, definitionId);
    }

    private static int? IdOf(JsonElement value)
    {
        var id = value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var n) => n,
            JsonValueKind.String when int.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) => n,
            _ => (int?)null,
        };
        return id > 0 ? id : null;
    }

    private static bool? FlagOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String when bool.TryParse(value.GetString(), out var flag) => flag,
        _ => null,
    };
}

/// <summary>The policy an evaluation belongs to.</summary>
/// <param name="Id">The configuration id.</param>
/// <param name="IsBlocking">Whether it must pass before the pull request can complete.</param>
/// <param name="IsEnabled">Whether it is switched on.</param>
/// <param name="Type">Which kind of policy (build, minimum reviewers, status, …).</param>
/// <param name="Settings">The few settings the app reads; they differ per policy type.</param>
/// <param name="IsDeleted">Whether it was deleted since the evaluation was made.</param>
public sealed record PolicyConfiguration(int Id, bool? IsBlocking, bool IsEnabled, PolicyTypeRef? Type, PolicySettings? Settings, bool IsDeleted = false)
{
    /// <summary>It asks something of the pull request: switched on, and still there.</summary>
    [JsonIgnore]
    public bool IsInForce => IsEnabled && !IsDeleted;
}

/// <summary>A policy type.</summary>
/// <param name="Id">The policy type id; <see cref="PolicyTypes"/> lists the ones the app knows.</param>
/// <param name="DisplayName">Its name, such as <c>Build</c>.</param>
public sealed record PolicyTypeRef(Guid Id, string? DisplayName);

/// <summary>The settings of a policy the app reads. All optional: each policy type has its own.</summary>
/// <param name="DisplayName">A build or status policy's own name, if one was given.</param>
/// <param name="StatusGenre">A status policy's status genre.</param>
/// <param name="StatusName">A status policy's status name.</param>
/// <param name="AllowSquash">A merge strategy policy: squash merge is allowed.</param>
/// <param name="AllowNoFastForward">A merge strategy policy: a merge commit (no fast-forward) is allowed.</param>
/// <param name="AllowRebase">A merge strategy policy: rebase and fast-forward is allowed.</param>
/// <param name="AllowRebaseMerge">A merge strategy policy: rebase with a merge commit (semi-linear) is allowed.</param>
/// <param name="DefaultDisplayName">A status policy's optional "Default display name".</param>
/// <param name="UseSquashMerge">A merge strategy policy written before the <c>allow*</c> settings: always squash (deprecated).</param>
/// <param name="CreatorVoteCounts">
/// A minimum-reviewer policy: whether the pull request's creator's own vote counts toward the minimum ("Allow requestors
/// to approve their own changes"). The automatically included reviewers policy has the same option for itself.
/// </param>
/// <param name="MinimumApproverCount">A minimum-reviewer policy: how many approvals it needs.</param>
/// <param name="RequiredReviewerIds">
/// The automatically included reviewers policy: who it adds (identity ids; read as text, so an id the client cannot parse
/// is skipped, not an error).
/// </param>
/// <param name="FilenamePatterns">The automatically included reviewers policy: the paths it applies to, when it is limited.</param>
public sealed record PolicySettings(
    string? DisplayName,
    string? StatusGenre,
    string? StatusName,
    bool? AllowSquash = null,
    bool? AllowNoFastForward = null,
    bool? AllowRebase = null,
    bool? AllowRebaseMerge = null,
    bool? UseSquashMerge = null,
    string? DefaultDisplayName = null,
    bool? CreatorVoteCounts = null,
    int? MinimumApproverCount = null,
    IReadOnlyList<string>? RequiredReviewerIds = null,
    IReadOnlyList<string>? FilenamePatterns = null,
    int? BuildDefinitionId = null)
{
    /// <summary>
    /// A minimum-reviewer policy: the vote of whoever pushed last does not count ("Prohibit the most recent pusher from
    /// approving their own changes"). Null when the answer leaves it out: that is not known, never no.
    /// </summary>
    public bool? BlockLastPusherVote { get; init; }

    /// <summary>A minimum-reviewer policy: "Require at least one approval on every iteration". Null when it is left out.</summary>
    public bool? RequireVoteOnEachIteration { get; init; }
}

/// <summary>An evaluation's status. Numbers as in Azure DevOps's <c>PolicyEvaluationStatus</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<PolicyEvaluationStatus>))]
public enum PolicyEvaluationStatus
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>Queued, or waiting for an event.</summary>
    Queued = 0,

    /// <summary>Running.</summary>
    Running = 1,

    /// <summary>Passed.</summary>
    Approved = 2,

    /// <summary>Failed.</summary>
    Rejected = 3,

    /// <summary>Does not apply to this pull request.</summary>
    NotApplicable = 4,

    /// <summary>Hit an unexpected error.</summary>
    Broken = 5,
}

/// <summary>The policy type ids the app treats specially (the same in every organisation).</summary>
public static class PolicyTypes
{
    /// <summary>Build validation.</summary>
    public static readonly Guid Build = Guid.Parse("0609b952-1397-4640-95ec-e00a01b2c241");

    /// <summary>Minimum number of reviewers.</summary>
    public static readonly Guid MinimumReviewers = Guid.Parse("fa4e907d-c16b-4a4c-9dfa-4906e5d171dd");

    /// <summary>Automatically included (required) reviewers.</summary>
    public static readonly Guid RequiredReviewers = Guid.Parse("fd2167ab-b0be-447a-8ec8-39368250530e");

    /// <summary>Comment requirements (all comments resolved).</summary>
    public static readonly Guid CommentRequirements = Guid.Parse("c6a1889d-b943-4856-b76f-9e46bb6b0df2");

    /// <summary>Status check (a required pull request status).</summary>
    public static readonly Guid Status = Guid.Parse("cbdc66da-9728-4af8-aada-9a5a32e4a226");

    /// <summary>Require a merge strategy ("Limit merge types"): which merge strategies may complete a pull request.</summary>
    public static readonly Guid MergeStrategy = Guid.Parse("fa4e907d-c16b-4a4c-9dfa-4916e5d171ab");
}
