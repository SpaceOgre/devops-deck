using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>A run the app sent (Deploy, Redeploy, an app's own deploy) or a stage it asked to rerun (Roll back).</summary>
/// <param name="Run">
/// What is known of the run from the answer and the dialog's choices; for a rollback, the run as the list held it.
/// </param>
/// <param name="Environments">The environments the run deploys.</param>
/// <param name="SentAfter">How many reads had started when the send was answered: a later one may confirm it.</param>
/// <param name="SentAt">When the send was answered.</param>
/// <param name="RetryStage">The stage a rollback, or a rerun of one stage, reran; else null.</param>
/// <param name="AttemptBefore">That stage's attempt before the rerun.</param>
public sealed record StartedRun(
    DeployRunSnapshot Run,
    IReadOnlyList<string> Environments,
    long SentAfter,
    DateTimeOffset SentAt,
    string? RetryStage = null,
    int AttemptBefore = 0)
{
    public bool IsRetry => RetryStage is not null;

    /// <summary>The stages, by identifier, that may run after <see cref="RetryStage"/>: what they deploy is never said as certain.</summary>
    public IReadOnlyList<string> MayFollow { get; init; } = [];
}

/// <summary>
/// What the Deployments page shows before a runs list says it (report: a pipeline tags a run from its first stage, so a
/// just-queued one is in no tagged list): the runs the app started. Where other people's runs go is worked out from the
/// profile on every apply (<see cref="DeploymentOverlay.EnvironmentsOf"/>) and never remembered, so an applied profile counts
/// at once. One per organisation and project (<see cref="ActiveConnection.Memory"/>), so it survives a page switch, an
/// applied profile and Clear stored lists, not a restart. Nothing of it is cached or sent. Used on the UI thread only.
/// </summary>
public sealed class StartedRuns
{
    /// <summary>How often the list is read while a run the app started is unfinished and a page shows it.</summary>
    public static readonly TimeSpan FastInterval = TimeSpan.FromSeconds(15);

    /// <summary>For how long after a send the list is read that often.</summary>
    public static readonly TimeSpan FastFor = TimeSpan.FromMinutes(20);

    private readonly Dictionary<int, StartedRun> _sent = [];

    private StartedRuns()
    {
    }

    /// <summary>Numbers the reads of the connection's deployment list (<see cref="DeploymentLists"/> wraps its load).</summary>
    public ReadMarks Marks { get; } = new();

    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>The runs the app started and still follows, oldest send first.</summary>
    public IReadOnlyList<StartedRun> Sent => [.. _sent.Values.OrderBy(s => s.SentAt).ThenBy(s => s.Run.Id)];

    /// <summary>Until when the list is read every <see cref="FastInterval"/>; null with nothing sent.</summary>
    public DateTimeOffset? FastUntil => _sent.Count == 0 ? null : _sent.Values.Max(s => s.SentAt) + FastFor;

    public static StartedRuns For(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Memory.Get(() => new StartedRuns());
    }

    /// <summary>A run that was just queued.</summary>
    public void AddRun(DeployRunSnapshot run, IReadOnlyList<string> environments)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(environments);
        _sent[run.Id] = new StartedRun(run with { QueuedAt = run.QueuedAt ?? Time.GetUtcNow() }, environments, Marks.Started, Time.GetUtcNow());
    }

    /// <summary>A stage of <paramref name="run"/> that was just asked to run again.</summary>
    /// <param name="environments">Where that stage deploys, and those that may run after it.</param>
    /// <param name="mayFollow">The stages that may run after it, by identifier; null when nothing is said of them.</param>
    public void AddRetry(DeployRunSnapshot run, string stage, int attemptBefore, IReadOnlyList<string> environments, IReadOnlyList<string>? mayFollow = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(environments);
        _sent[run.Id] = new StartedRun(run, environments, Marks.Started, Time.GetUtcNow(), stage, attemptBefore) { MayFollow = mayFollow ?? [] };
    }

    /// <summary>The run finished, was cancelled, or Azure DevOps says there is none: followed no longer.</summary>
    public void Remove(int runId) => _sent.Remove(runId);
}
