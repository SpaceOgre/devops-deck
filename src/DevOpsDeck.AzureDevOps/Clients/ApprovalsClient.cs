using System.Globalization;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>Pipeline approvals and the checks of a stage (the <c>pipelines/approvals</c> and <c>pipelines/checks</c> areas).</summary>
public sealed class ApprovalsClient(AdoHttp http)
{
    /// <summary>The checks endpoints (check evaluations, check configurations) are preview resources.</summary>
    public const string ChecksApiVersion = "7.1-preview.1";

    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>
    /// The project's pending approvals with their steps and my permissions
    /// (<c>GET {project}/_apis/pipelines/approvals?state=pending&amp;$expand=steps,permissions&amp;top={top}</c>), at most
    /// <paramref name="top"/>.
    /// </summary>
    public Task<IReadOnlyList<Approval>> ListPendingAsync(string project, int top, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        return _http.GetListAsync(ApprovalsPath(project), AdoJsonContext.Default.AdoListApproval, PendingQuery(top), cancellationToken: cancellationToken);
    }

    /// <summary>The query <see cref="ListPendingAsync"/> sends.</summary>
    public static AdoQuery PendingQuery(int top) => new()
    {
        { "state", "pending" },
        { "$expand", "steps,permissions" },
        { "top", top.ToString(CultureInfo.InvariantCulture) },
    };

    /// <summary>One approval with its steps (<c>GET {project}/_apis/pipelines/approvals/{id}?$expand=steps</c>).</summary>
    public Task<Approval> GetAsync(string project, Guid approvalId, CancellationToken cancellationToken = default) =>
        _http.GetAsync(ApprovalPath(project, approvalId), AdoJsonContext.Default.Approval, new AdoQuery { { "$expand", "steps" } }, cancellationToken: cancellationToken);

    /// <summary>
    /// One approval with its steps and my permissions
    /// (<c>GET {project}/_apis/pipelines/approvals/{id}?$expand=steps,permissions</c>), as the pending list reads them: for
    /// an approval shown on its own, whose Approve and Reject need the permissions.
    /// </summary>
    public Task<Approval> GetWithPermissionsAsync(string project, Guid approvalId, CancellationToken cancellationToken = default) =>
        _http.GetAsync(ApprovalPath(project, approvalId), AdoJsonContext.Default.Approval, new AdoQuery { { "$expand", "steps,permissions" } }, cancellationToken: cancellationToken);

    /// <summary>
    /// Answers approvals (<c>PATCH {project}/_apis/pipelines/approvals</c> with a list of
    /// <c>{ "approvalId", "status", "comment" }</c>); returns them as they are now. Never sent twice: a 503 with
    /// <c>Retry-After</c> may have recorded the answer and started the stage (<see cref="AdoHttp.PostOnceAsync"/>).
    /// </summary>
    public async Task<IReadOnlyList<Approval>> UpdateAsync(
        string project,
        IReadOnlyList<ApprovalUpdateParameters> updates,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updates);
        var answer = await _http.PatchOnceAsync(
            ApprovalsPath(project),
            updates,
            AdoJsonContext.Default.IReadOnlyListApprovalUpdateParameters,
            AdoJsonContext.Default.AdoListApproval,
            cancellationToken).ConfigureAwait(false);
        return answer.Value ?? [];
    }

    /// <summary>The body that answers one approval; an empty comment is left out.</summary>
    public static IReadOnlyList<ApprovalUpdateParameters> UpdateBody(Guid approvalId, ApprovalStatus status, string? comment) =>
        [new(approvalId, status, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim())];

    /// <summary>
    /// The checks of one stage with their resources' names
    /// (<c>GET {project}/_apis/pipelines/checks/runs/{checkSuiteId}?$expand=resources</c>, a preview resource).
    /// </summary>
    public Task<CheckSuite> GetCheckSuiteAsync(string project, Guid checkSuiteId, CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            $"{AdoPath.Segment(project)}/_apis/pipelines/checks/runs/{checkSuiteId:D}",
            AdoJsonContext.Default.CheckSuite,
            new AdoQuery { { "$expand", "resources" } },
            ChecksApiVersion,
            cancellationToken);

    /// <summary>One configured check, for its timeout (<c>GET {project}/_apis/pipelines/checks/configurations/{id}</c>, a preview resource).</summary>
    public Task<CheckConfiguration> GetCheckConfigurationAsync(string project, int configurationId, CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            $"{AdoPath.Segment(project)}/_apis/pipelines/checks/configurations/{configurationId.ToString(CultureInfo.InvariantCulture)}",
            AdoJsonContext.Default.CheckConfiguration,
            apiVersion: ChecksApiVersion,
            cancellationToken: cancellationToken);

    /// <summary>The path approvals are listed and answered at.</summary>
    public static string ApprovalsPath(string project) => $"{AdoPath.Segment(project)}/_apis/pipelines/approvals";

    /// <summary>The path of one approval.</summary>
    public static string ApprovalPath(string project, Guid approvalId) => $"{ApprovalsPath(project)}/{approvalId:D}";
}
