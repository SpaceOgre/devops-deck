using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// The checks evaluated for one stage (<c>pipelines/checks/runs/{checkSuiteId}</c>). The run's timeline holds a
/// <c>Checkpoint</c> record whose id is the suite id (not documented).
/// </summary>
/// <param name="Id">The suite id.</param>
/// <param name="Status">The suite's overall status.</param>
/// <param name="CheckRuns">Each check evaluated.</param>
public sealed record CheckSuite(Guid Id, CheckRunStatus Status, IReadOnlyList<CheckRun>? CheckRuns);

/// <summary>One check evaluated for a stage.</summary>
/// <param name="Id">The check run's id (an approval's id for an approval check; not documented).</param>
/// <param name="Status">Its status.</param>
/// <param name="ResultMessage">Why it ended so, as written.</param>
/// <param name="CheckConfigurationRef">The check configured on the resource.</param>
public sealed record CheckRun(Guid Id, CheckRunStatus Status, string? ResultMessage, CheckConfigurationRef? CheckConfigurationRef);

/// <summary>A check configured on a resource.</summary>
/// <param name="Id">The check configuration id.</param>
/// <param name="Type">The check's type: <c>Approval</c>, <c>Task Check</c>, …</param>
/// <param name="Resource">The resource the check is on: an environment, a service connection, …</param>
public sealed record CheckConfigurationRef(int Id, CheckType? Type, CheckResource? Resource);

/// <summary>A check type.</summary>
/// <param name="Id">The type id.</param>
/// <param name="Name">The type's name: <c>Approval</c>.</param>
public sealed record CheckType(Guid? Id, string? Name);

/// <summary>A protected resource.</summary>
/// <param name="Id">Its id, as text.</param>
/// <param name="Name">Its name (with <c>$expand=resources</c>): <c>Prod</c>.</param>
/// <param name="Type">Its type: <c>environment</c>, <c>endpoint</c>, <c>queue</c>, …</param>
public sealed record CheckResource(string? Id, string? Name, string? Type);

/// <summary>A configured check (<c>pipelines/checks/configurations/{id}</c>); only its timeout is read.</summary>
/// <param name="Id">The configuration id.</param>
/// <param name="Timeout">How long the check waits, in minutes; null when not given.</param>
public sealed record CheckConfiguration(int Id, int? Timeout);

/// <summary>A check run's status. Numbers as in Azure DevOps's <c>CheckRunStatus</c> (a flags enum).</summary>
[JsonConverter(typeof(TolerantEnumConverter<CheckRunStatus>))]
public enum CheckRunStatus
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>No status.</summary>
    None = 0,

    /// <summary>Queued.</summary>
    Queued = 1,

    /// <summary>Being evaluated.</summary>
    Running = 2,

    /// <summary>Approved (passed).</summary>
    Approved = 4,

    /// <summary>Rejected.</summary>
    Rejected = 8,

    /// <summary>Cancelled.</summary>
    Canceled = 16,

    /// <summary>Timed out.</summary>
    TimedOut = 32,

    /// <summary>Failed.</summary>
    Failed = 64,

    /// <summary>Any completed status (a filter value).</summary>
    Completed = 124,

    /// <summary>Every status (a filter value).</summary>
    All = 127,
}
