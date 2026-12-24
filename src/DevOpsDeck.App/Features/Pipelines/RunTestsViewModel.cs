using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// A failed test as a row of the run pane: on its link cursor (j/k; Enter folds or unfolds its stack, Shift+Enter opens its
/// test run's page in the browser), its name copied by Ctrl+C there.
/// </summary>
public sealed partial class FailedTestRow(FailedTest test) : ObservableObject, ICursorRow
{
    public FailedTest Test { get; } = test ?? throw new ArgumentNullException(nameof(test));

    public string Name => Test.Name;

    public string? Container => Test.Container;

    public bool HasContainer => Test.Container is not null;

    /// <summary>The duration as shown, or empty.</summary>
    public string DurationText => Test.DurationText ?? string.Empty;

    public string? Message => Test.Message;

    public bool HasMessage => Test.Message is not null;

    public string? Stack => Test.Stack;

    public bool HasStack => Test.Stack is not null;

    /// <summary>The stack is unfolded.</summary>
    [ObservableProperty]
    public partial bool IsStackOpen { get; set; }

    /// <summary>The fold's text: <c>Stack trace</c>.</summary>
    public string StackToggleText => IsStackOpen ? "Hide the stack trace" : "Show the stack trace";

    partial void OnIsStackOpenChanged(bool value) => OnPropertyChanged(nameof(StackToggleText));

    /// <summary>Folds or unfolds the stack (its button; Enter on the cursor does the same).</summary>
    [RelayCommand]
    private void ToggleStack() => IsStackOpen = !IsStackOpen;

    /// <inheritdoc />
    [ObservableProperty]
    public partial bool IsCursor { get; set; }

    /// <inheritdoc />
    /// <remarks>The result's id within its test run: two cases of one parameterised test share a name and a class.</remarks>
    public string Key => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"test:{Test.RunId}:{Test.ResultId}");

    /// <summary>What the row's tooltip says.</summary>
    public string ToolTip => Test.WebUrl is null
        ? "Show or hide its stack trace (Enter); Ctrl+C copies its name"
        : "Show or hide its stack trace (Enter); Shift+Enter opens its test run in the browser; Ctrl+C copies its name";
}

/// <summary>
/// The run pane's Tests and Coverage tabs: a build's test results and coverage, each read on demand for the selected
/// run (a <see cref="SelectionLoad"/> each; nothing in a list refresh or a poll reads them), read again by F5 (each once
/// per press, the content shown kept until the new answer arrives) and once more when an attempt ends after they were read
/// (a run read while running, or rerun since). Holds no Avalonia types.
/// </summary>
public sealed partial class RunTestsViewModel : ObservableObject, IDisposable
{
    private readonly Func<ActiveConnection> _connection;
    private readonly Action<int>? _fetched;
    private int? _runId;
    private DateTimeOffset? _finishedAt;

    // The run is read once more when it ends: it was going when its results were read, or it was rerun since.
    private bool _readAtTheEnd;

    // Counted while the run is shown: a rerun is the next one. What was read belongs to the one it was asked for in.
    private int _attempt;
    private int _testsAttempt;
    private int _coverageAttempt;

    /// <summary>The most runs whose open coverage folders are kept for the session.</summary>
    public const int CoverageOpenRuns = 50;

    /// <summary>Which coverage folders are open, per run (tests).</summary>
    internal CoverageOpenStore CoverageOpen { get; } = new(CoverageOpenRuns);

    /// <param name="connection">The connection the reads go to.</param>
    /// <param name="fetched">Called when a new result is applied for the given run.</param>
    public RunTestsViewModel(Func<ActiveConnection> connection, Action<int>? fetched = null)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _fetched = fetched;
        TestsLoad.PropertyChanged += (_, _) => RaiseTests();
        CoverageLoad.PropertyChanged += (_, _) => RaiseCoverage();
        CoverageTree.RowsChanged += (_, _) => CoverageRowsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The Coverage tab's rows: every entry, as a folder tree when they are paths, else a flat list.</summary>
    public CoverageTreeViewModel CoverageTree { get; } = new();

    /// <summary>The coverage rows shown changed (a folder opened or closed, the filter, a new answer).</summary>
    public event EventHandler? CoverageRowsChanged;

    /// <summary>The test results' read.</summary>
    public SelectionLoad TestsLoad { get; } = new();

    /// <summary>The coverage read.</summary>
    public SelectionLoad CoverageLoad { get; } = new();

    /// <summary>Both reads, for tests and screenshots.</summary>
    internal Task Loaded => Task.WhenAll(TestsLoad.Loaded, CoverageLoad.Loaded);

    /// <summary>The test results read, or null before they arrive.</summary>
    [ObservableProperty]
    public partial RunTests? Tests { get; private set; }

    /// <summary>The coverage read, or null before it arrives.</summary>
    [ObservableProperty]
    public partial RunCoverage? Coverage { get; private set; }

    /// <summary>The test results when they are of the run's latest attempt; null when unread or from before a rerun.</summary>
    public RunTests? CurrentTests => _testsAttempt == _attempt ? Tests : null;

    private bool IsCoverageEarlier => Coverage is not null && _coverageAttempt != _attempt;

    /// <summary>The failed tests read, as rows.</summary>
    public ObservableCollection<FailedTestRow> FailedTests { get; } = [];

    /// <summary>The run had not finished when its results were read.</summary>
    [ObservableProperty]
    public partial bool IsRunActive { get; private set; }

    partial void OnTestsChanged(RunTests? value) => RaiseTests();

    partial void OnCoverageChanged(RunCoverage? value)
    {
        var tree = CoverageTreeRules.Build(value?.Modules ?? []);
        CoverageTree.Show(tree, tree.Entries > 0 ? OpenFolders(_runId) : new HashSet<string>(StringComparer.Ordinal));
        RaiseCoverage();
    }

    // The run's open coverage folders, kept for the session (CoverageOpenStore).
    private HashSet<string> OpenFolders(int? runId) =>
        runId is { } id ? CoverageOpen.For(id) : new HashSet<string>(StringComparer.Ordinal);

    partial void OnIsRunActiveChanged(bool value)
    {
        RaiseTests();
        RaiseCoverage();
    }

    /// <summary>
    /// The Tests tab's count (<see cref="RunPaneTabs.TestsLabel"/>): <c>6 failed</c>, <c>1,102</c>, or empty while
    /// unread, running or with nothing published.
    /// </summary>
    public TabLabel TestsTab => RunPaneTabs.TestsLabel(CurrentTests, IsRunActive);

    /// <summary>The Coverage tab's count (<see cref="RunPaneTabs.CoverageLabel"/>): <c>77.3 %</c>, or empty.</summary>
    public TabLabel CoverageTab => RunPaneTabs.CoverageLabel(IsCoverageEarlier ? null : Coverage, IsRunActive);

    /// <summary>The totals' line, when some test run was read.</summary>
    public string? TotalsLine => Tests is { IsEmpty: false } t && t.TotalsLine.Length > 0 ? t.TotalsLine : null;

    /// <summary>One line per test run, only when the build has several.</summary>
    public IReadOnlyList<TestRunNumbers> TestRuns => Tests is { Runs.Count: > 1 } t ? t.Runs : [];

    public bool HasTestRuns => TestRuns.Count > 0;

    /// <summary>The quiet line of a run with no test results.</summary>
    public string? NoTestsText => Tests is { IsEmpty: true } && !TestsLoad.IsLoading && TestsLoad.Error is null
        ? IsRunActive ? "No test results yet: the run is still running." : "No test results were published for this run."
        : null;

    /// <summary>What to know of the results shown: from before a rerun, or of a run still going; else null.</summary>
    public string? PartialText => Tests is not { IsEmpty: false } t ? null
        : CurrentTests is null ? "These results are from before the rerun."
        : IsRunActive || t.AnyInProgress ? "The run is still running: these results may be partial."
        : null;

    /// <summary>That the coverage shown is from before a rerun; else null.</summary>
    public string? CoverageEarlierText => IsCoverageEarlier && Coverage is { IsEmpty: false } ? "This coverage is from before the rerun." : null;

    /// <summary>"Failed tests", shown when some were read.</summary>
    public bool HasFailedTests => FailedTests.Count > 0;

    /// <summary>
    /// The test runs' title: shown when they follow failed tests (the tab reads totals, failed tests, then test runs), so
    /// they are not read as part of the last failure; with none failed they follow the totals untitled.
    /// </summary>
    public bool ShowsTestRunsHeading => HasTestRuns && HasFailedTests;

    /// <summary>"Showing the first 50 of 63 failed tests." when more failed than are listed; else null.</summary>
    public string? FailedCutText => Tests is { } t && t.Failed.Count > 0 && t.FailedTotal is { } total && total > t.Failed.Count
        ? $"Showing the first {RunTestRules.Count(t.Failed.Count)} of {RunTestRules.Count(total)} failed tests."
        : null;

    /// <summary>"2 earlier attempts are not counted." when a rerun published its test runs again; else null.</summary>
    public string? EarlierAttemptsText => Tests is { EarlierAttempts: > 0 and var n }
        ? n == 1 ? "1 test run of an earlier attempt is not counted." : $"{RunTestRules.Count(n)} test runs of earlier attempts are not counted."
        : null;

    /// <summary>More test runs than were read.</summary>
    public string? RunsCutText => Tests is { RunsCut: true }
        ? $"Showing the first {AzureDevOps.TestClient.MaxTestRuns} test runs of this run."
        : null;

    /// <summary>The coverage totals.</summary>
    public IReadOnlyList<CoverageNumber> CoverageTotals => Coverage?.Totals ?? [];

    public bool HasCoverageTotals => CoverageTotals.Count > 0;

    /// <summary>The coverage has entries (files or modules): the filter box, the header and the rows are shown.</summary>
    public bool HasCoverageModules => CoverageTree.HasEntries;

    /// <summary>The quiet line of a run with no coverage.</summary>
    public string? NoCoverageText => Coverage is { IsEmpty: true } && !CoverageLoad.IsLoading && CoverageLoad.Error is null
        ? IsRunActive ? "No code coverage yet: the run is still running." : "No code coverage was published for this run."
        : null;

    /// <summary>What part of the coverage could not be read, when the other part was; else null.</summary>
    public string? CoveragePartText => Coverage switch
    {
        { SummaryFailed: true } => "The coverage totals could not be read (F5 tries again); the modules are shown.",
        { ModulesFailed: true } => "The modules' coverage could not be read (F5 tries again).",
        _ => null,
    };

    /// <summary>
    /// Shows <paramref name="runId"/>'s results: another run clears what was shown and reads both; the same run reads
    /// nothing (a refresh of the list), except once for each attempt that ends after the results were read: the one that
    /// was going then, or a rerun's. Those are the only reads a poll starts (the row's update calls this).
    /// </summary>
    /// <param name="runId">The run shown; null: none.</param>
    /// <param name="isActive">It is going.</param>
    /// <param name="finishedAt">When it ended: a later end is another attempt's, also when no poll saw it going.</param>
    public void Show(int? runId, bool isActive, DateTimeOffset? finishedAt)
    {
        if (runId is not null && runId == _runId)
        {
            if (!IsRunActive && (isActive || finishedAt > _finishedAt))
            {
                _attempt++;
                _readAtTheEnd = true;
                RaiseTests();
                RaiseCoverage();
            }

            IsRunActive = isActive;
            if (!isActive)
            {
                _finishedAt = finishedAt < _finishedAt ? _finishedAt : finishedAt;
                if (_readAtTheEnd)
                {
                    StartBoth();
                }
            }

            return;
        }

        if (runId == _runId)
        {
            return;
        }

        TestsLoad.Stop();
        CoverageLoad.Stop();
        _runId = runId;
        _finishedAt = finishedAt;
        CoverageTree.ResetFilter();
        Tests = null;
        Coverage = null;
        SetFailed([]);
        IsRunActive = isActive;
        if (runId is not null)
        {
            StartBoth();
        }
    }

    /// <summary>
    /// F5: reads what was not read since <paramref name="since"/> again, keeping what is shown until the answer arrives.
    /// False when no run is shown.
    /// </summary>
    public bool Refresh(long since, bool isActive)
    {
        if (_runId is null)
        {
            return false;
        }

        IsRunActive = isActive;
        if (!TestsLoad.StartedSince(since))
        {
            StartTests();
        }

        if (!CoverageLoad.StartedSince(since))
        {
            StartCoverage();
        }

        return true;
    }

    /// <summary>The failed test under the cursor's name, for Ctrl+C; null when the cursor is not on one.</summary>
    public static string? NameOf(object? cursorValue) => (cursorValue as FailedTestRow)?.Name;

    /// <summary>The coverage row under the cursor's path, for Ctrl+C; null when the cursor is not on one.</summary>
    public static string? PathOf(object? cursorValue) => (cursorValue as CoverageRow)?.Path;

    public void Dispose()
    {
        TestsLoad.Dispose();
        CoverageLoad.Dispose();
    }

    private void StartBoth()
    {
        StartTests();
        StartCoverage();
    }

    private void StartTests()
    {
        var run = _runId!.Value;
        var attempt = _attempt;
        _readAtTheEnd = IsRunActive;
        var connection = _connection();
        TestsLoad.Start(
            ct => RunTestRules.ReadTestsAsync(connection, run, RunTestRules.MaxFailedShown, ct, nameRuns: true),
            tests =>
            {
                if (_runId == run)
                {
                    _testsAttempt = attempt;
                    Tests = tests;
                    RaiseTests();
                    SetFailed(tests.Failed);
                    _fetched?.Invoke(run);
                }
            },
            "Could not read the test results");
    }

    private void StartCoverage()
    {
        var run = _runId!.Value;
        var attempt = _attempt;
        var connection = _connection();
        CoverageLoad.Start(
            ct => RunTestRules.ReadCoverageAsync(connection, run, modules: true, ct),
            coverage =>
            {
                if (_runId == run)
                {
                    _coverageAttempt = attempt;
                    Coverage = coverage;
                    RaiseCoverage();
                    _fetched?.Invoke(run);
                }
            },
            "Could not read the code coverage");
    }

    // The rows follow the answer, each kept unfolded when the same test is listed again (a refresh).
    private void SetFailed(IReadOnlyList<FailedTest> failed)
    {
        var open = FailedTests.Where(r => r.IsStackOpen).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        FailedTests.Clear();
        foreach (var test in failed)
        {
            var row = new FailedTestRow(test);
            row.IsStackOpen = open.Contains(row.Key);
            FailedTests.Add(row);
        }

        OnPropertyChanged(nameof(HasFailedTests));
        OnPropertyChanged(nameof(ShowsTestRunsHeading));
        FailedTestsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The failed test rows were replaced (the pane's link cursor follows).</summary>
    public event EventHandler? FailedTestsChanged;

    private void RaiseTests()
    {
        OnPropertyChanged(nameof(CurrentTests));
        OnPropertyChanged(nameof(TestsTab));
        OnPropertyChanged(nameof(TotalsLine));
        OnPropertyChanged(nameof(TestRuns));
        OnPropertyChanged(nameof(HasTestRuns));
        OnPropertyChanged(nameof(ShowsTestRunsHeading));
        OnPropertyChanged(nameof(NoTestsText));
        OnPropertyChanged(nameof(PartialText));
        OnPropertyChanged(nameof(FailedCutText));
        OnPropertyChanged(nameof(EarlierAttemptsText));
        OnPropertyChanged(nameof(RunsCutText));
        OnPropertyChanged(nameof(NoCoverageText));
    }

    private void RaiseCoverage()
    {
        OnPropertyChanged(nameof(CoverageTab));
        OnPropertyChanged(nameof(CoverageEarlierText));
        OnPropertyChanged(nameof(CoverageTotals));
        OnPropertyChanged(nameof(HasCoverageTotals));
        OnPropertyChanged(nameof(HasCoverageModules));
        OnPropertyChanged(nameof(NoCoverageText));
        OnPropertyChanged(nameof(CoveragePartText));
    }
}

/// <summary>
/// The coverage folders open per run, for the session: the <c>capacity</c> runs whose coverage tree was shown last (a run
/// whose coverage has no entries gets none); the one used longest ago goes first.
/// </summary>
internal sealed class CoverageOpenStore(int capacity)
{
    private readonly Dictionary<int, HashSet<string>> _open = [];
    private readonly LinkedList<int> _order = new();

    /// <summary>How many runs it keeps.</summary>
    public int Count => _open.Count;

    /// <summary>Whether it keeps <paramref name="runId"/>'s.</summary>
    public bool Holds(int runId) => _open.ContainsKey(runId);

    /// <summary><paramref name="runId"/>'s open folders (a new set the first time); it becomes the most recent.</summary>
    public HashSet<string> For(int runId)
    {
        if (_open.TryGetValue(runId, out var open))
        {
            _order.Remove(runId);
            _order.AddLast(runId);
            return open;
        }

        open = new HashSet<string>(StringComparer.Ordinal);
        _open[runId] = open;
        _order.AddLast(runId);
        while (_order.Count > capacity)
        {
            _open.Remove(_order.First!.Value);
            _order.RemoveFirst();
        }

        return open;
    }
}
