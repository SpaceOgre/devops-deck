namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>
/// The three-pane composite (<c>--gallery composite</c>): rail, a mixed list and a detail pane, with invented
/// content, to judge density and hierarchy before any real view is built.
/// </summary>
public sealed class CompositeViewModel
{
    public IReadOnlyList<SampleRow> PullRequests { get; } =
    [
        new(StatusKind.Running, "Add retry budget to the export worker", "!4821", "Noor · 2h", []),
        new(StatusKind.Succeeded, "Move invoice totals to decimal arithmetic", "!4817", "Ivo · 5h", [new("Approved", BadgeTone.Succeeded)]),
        new(StatusKind.Failed, "Bump the HTTP client to the next major version", "!4809", "Mika · 1d", [new("Changes requested", BadgeTone.Waiting)]),
        new(StatusKind.Neutral, "Dark theme tokens for the reporting view", "!4802", "Tove · 2d", [new("Draft", BadgeTone.Draft)]),
    ];

    public IReadOnlyList<SampleRow> PipelineRuns { get; } =
    [
        new(StatusKind.Succeeded, "orders-api · main", "20261214.3", "4m 12s", [new("Prod", BadgeTone.Green)]),
        new(StatusKind.Running, "orders-api · feature/batch-export", "20261214.2", "1m", [new("Test", BadgeTone.Orange)]),
        new(StatusKind.Failed, "billing-web · main", "20261213.9", "12m 40s", [new("Demo", BadgeTone.Teal)]),
        new(StatusKind.Waiting, "search-indexer · release/2.4", "20261213.4", "approval", [new("Prod", BadgeTone.Green)]),
        new(StatusKind.Succeeded, "nightly-integration", "20261213.1", "38m", [new("Staging", BadgeTone.Slate)]),
    ];

    public IReadOnlyList<SampleRow> WorkItems { get; } =
    [
        new(StatusKind.Running, "Export fails for reports over 10 000 rows", "#10342", "Bug · Active", []),
        new(StatusKind.Neutral, "Let reviewers filter checks by environment", "#10318", "Story · New", []),
        new(StatusKind.Succeeded, "Document the release approval flow", "#10297", "Task · Closed", []),
        new(StatusKind.Waiting, "Renew the certificate on the test gateway", "#10285", "Task · Blocked", [new("Test", BadgeTone.Orange)]),
    ];

    public IReadOnlyList<SampleRow> Checks { get; } =
    [
        new(StatusKind.Succeeded, "Build", "ci/build", "1m 48s", []),
        new(StatusKind.Running, "Unit tests", "ci/test", "running", []),
        new(StatusKind.Neutral, "Deploy to Test", "cd/test", "not started", [new("Test", BadgeTone.Orange)]),
    ];

    public IReadOnlyList<SampleRow> Reviewers { get; } =
    [
        new(StatusKind.Succeeded, "Ivo", string.Empty, "1h", [new("Approved", BadgeTone.Succeeded)]),
        new(StatusKind.Waiting, "You", string.Empty, string.Empty, [new("Waiting", BadgeTone.Waiting)]),
    ];

    public SampleRow Selected => PullRequests[0];

    public string SourceBranch { get; } = "feature/export-retry";

    public string TargetBranch { get; } = "main";

    public string Author { get; } = "Noor";

    public string Description { get; } =
        "Export jobs retried forever when the storage queue was throttled. This adds a retry budget per job "
        + "(five attempts, doubling the wait) and reports the job as failed once the budget is spent, so the "
        + "export page shows an error instead of spinning.";
}
