using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>What was read of a run, and the end the run had then: a rerun has another, or none yet.</summary>
/// <param name="Value">What was read.</param>
/// <param name="End">When the run had finished; null while it went on.</param>
/// <param name="Of">The test runs it was read for, when it is of their tests.</param>
public sealed record OfRun<T>(T Value, DateTimeOffset? End, RunTests? Of = null);

/// <summary>The test runs with the names that could be read, and what went wrong with the others, if anything did.</summary>
public sealed record ReadNames(RunTests Tests, Trouble? Trouble);

/// <summary>
/// The tests of a run, read when their page is opened: the failed ones (1 request for each test run with failures, at most
/// <see cref="RunTestRules.MaxRunsReadForFailures"/>), then the test projects' names (at most 2 for each of
/// <see cref="RunTestRules.MaxRunsNamed"/> test runs), and beside them the code coverage of a finished run (1). It belongs to its
/// <see cref="RunPage"/>, which reads the numbers. In memory only while a screen of the run is open.
/// </summary>
public sealed class TestsPage
{
    /// <summary>How many failed tests are shown before a tap shows the rest.</summary>
    public const int FirstFailed = 3;

    private readonly ActiveConnection _connection;
    private readonly TimeProvider _time;
    private Task? _reading;
    private bool _isClosed;

    internal TestsPage(RunPage run, ActiveConnection connection, TimeProvider time)
    {
        Run = run;
        _connection = connection;
        _time = time;
        Tests = new(ReadSubject.Tests, time);
        Names = new(ReadSubject.Tests, time);
        Coverage = new(ReadSubject.Coverage, time);
        Tests.Changed += run.OnChanged;
        Names.Changed += run.OnChanged;
        Coverage.Changed += run.OnChanged;
    }

    /// <summary>Its run, whose news are this page's too.</summary>
    public RunPage Run { get; }

    public Load<OfRun<RunTests>> Tests { get; }

    public Load<OfRun<ReadNames>> Names { get; }

    public Load<OfRun<RunCoverage>> Coverage { get; }

    /// <summary>The numbers with the failed tests; null until they are read for the run as it is now.</summary>
    public RunTests? Failed => Tests.Value is { } read && Run.IsNow(read) ? read.Value : null;

    /// <summary>The same with the test runs' names.</summary>
    public RunTests? Named => Names.Value is { } read && Run.IsNow(read) ? read.Value.Tests : null;

    /// <summary>The coverage, or null: not published, not read, or refused, which the tests can do without.</summary>
    public CoverageLine? Covered => Coverage.Value is { } read && Run.IsNow(read) ? TestWords.Coverage(read.Value) : null;

    /// <summary>All that were read are shown, not only the first few.</summary>
    public bool ShowsAll { get; private set; }

    /// <summary>The failed tests that are shown now.</summary>
    public IReadOnlyList<FailedTest> ShownFailed => ShowsAll ? Failed?.Failed ?? [] : [.. (Failed?.Failed ?? []).Take(FirstFailed)];

    /// <summary>
    /// What a tap that shows the rest is called: <c>3 more failed</c>, or <c>Show 47 more failed</c> when even more failed than
    /// were read. Null when there is no rest.
    /// </summary>
    public string? MoreText => Failed is not { } tests || tests.Failed.Count - ShownFailed.Count is not (> 0 and var rest) ? null
        : tests.FailedCut ? $"Show {RunTestRules.Count(rest)} more failed" : $"{RunTestRules.Count(rest)} more failed";

    /// <summary>That the browser has more failed tests than could be shown; null until all that were read are.</summary>
    public string? FailedCutText => Failed is { FailedCut: true } tests && MoreText is null
        ? $"{tests.FailedCutText ?? "Not every failed test could be listed."} The browser has all of them." : null;

    /// <summary>What went wrong last on the way to what the page shows, the run itself first; null while it is read.</summary>
    public Trouble? Trouble => new[] { Of(Run.Run), Run.TestNumbers is null ? Of(Run.Stages) : null, Of(Run.Tests), Of(Tests), StopOfCoverage }.OfType<Trouble>().FirstOrDefault();

    /// <summary>Every test passed: of a run that ended well, by all of its test runs. One that was cancelled or failed may not have come to all of its tests.</summary>
    public bool AllPassed => Run is { Run.Value: { IsActive: false, Result: RunResult.Succeeded }, KnownTests: { AllPassed: true, HasFailures: false } };

    public void ShowAll()
    {
        ShowsAll = true;
        Run.OnChanged();
    }

    /// <summary>A failed test by its ids; null while it is not read, or no longer among them.</summary>
    public FailedTest? Find(FailedTestScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return Failed?.Failed.FirstOrDefault(t => t.RunId == screen.TestRunId && t.ResultId == screen.ResultId);
    }

    public Task OpenAsync() => ReadAsync(pulled: false);

    public Task RefreshAsync() => ReadAsync(pulled: true);

    /// <summary>Azure DevOps asked to wait at one of its reads, and the time is not over.</summary>
    internal bool IsAskedToWait => new[] { Tests.Trouble, Names.Value?.Value.Trouble, Coverage.Trouble }.Any(t => t is { Kind: TroubleKind.AskedToWait } && t.StopsReading(_time));

    /// <summary>The failed tests read for just these numbers; null when they were not.</summary>
    internal RunTests? FailedOf(RunTests numbers) => Tests.Value is { } read && ReferenceEquals(read.Of, numbers) ? read.Value : null;

    internal void Close()
    {
        _isClosed = true;
        Tests.Stop();
        Names.Stop();
        Coverage.Stop();
    }

    // Its refusal is not mentioned, but this stops the other reads too.
    private Trouble? StopOfCoverage => Of(Coverage) is { Kind: TroubleKind.AskedToWait or TroubleKind.TokenRefused } trouble ? trouble : null;

    private static Trouble? Of<T>(Load<T> load)
        where T : class => load.IsReading ? null : load.Trouble;

    private Task ReadAsync(bool pulled)
    {
        if (_isClosed)
        {
            return Task.CompletedTask;
        }

        return _reading is { IsCompleted: false } running ? running : _reading = RunAsync();

        async Task RunAsync()
        {
            await (pulled ? Run.RefreshAsync() : Run.OpenAsync());
            if (_isClosed || Run.Run.Trouble is not null || Run.Tests.Trouble is not null || Run.TestNumbers is not { IsEmpty: false } tests
                || !pulled && (IsAskedToWait || Tests.Trouble?.StopsReading(_time) == true || Coverage.Trouble?.StopsReading(_time) == true))
            {
                return;
            }

            var coverage = CoverageAsync(pulled);
            var end = Run.Run.Value!.FinishedAt;
            if (pulled || (Tests.Trouble is null ? !ReferenceEquals(Tests.Value?.Of, tests) : Tests.IsDue))
            {
                await Tests.RunAsync(async ct => new(await RunTestRules.ReadFailedAsync(
                    _connection, tests, RunTestRules.MaxFailedShown, ct, limits: TestTextLimits.Page), end, tests));
            }

            if (!_isClosed && Tests is { Trouble: null, Value: { } read } && ReferenceEquals(read.Of, tests) && StopOfCoverage is null
                && (pulled || !ReferenceEquals(Names.Value?.Of, tests) || Names is { Value.Value.Trouble: not null, IsDue: true }))
            {
                // After a failure only the names that are missing.
                var from = !pulled && Names.Value is { } before && ReferenceEquals(before.Of, tests) ? before.Value.Tests : read.Value;
                await Names.RunAsync(async ct =>
                {
                    var named = await TestRunNames.ReadAsync(_connection, from, ct);
                    return new(new(named.Tests, named.Failure is { } failure ? Trouble.Of(failure, ReadSubject.Tests, _time) : null), end, tests);
                });
            }

            await coverage;
        }
    }

    // A run that goes on publishes it at its end.
    private async Task CoverageAsync(bool pulled)
    {
        if (Run.Run.Value is not { IsActive: false, FinishedAt: var end })
        {
            return;
        }

        var isDue = Coverage.Value is not { } read || !Run.IsNow(read) || read.Value.IsEmpty && Run.MayStillPublish && Coverage.IsDue;
        if (pulled || (Coverage.Trouble is null ? isDue : Coverage.IsDue))
        {
            await Coverage.RunAsync(async ct => new(await RunTestRules.ReadCoverageAsync(_connection, Run.Id, modules: false, ct), end));
        }
    }
}
