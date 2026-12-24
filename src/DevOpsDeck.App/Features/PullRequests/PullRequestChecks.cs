using System.Globalization;
using System.Runtime.ExceptionServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The checks of the pull request a pane shows (<see cref="PullRequestDetailViewModel.Checks"/>): their rows and links on
/// the Overview, what is read about them on selection (why one failed, its tests, newer runs), opening one, re-queueing one
/// and making one optional. Their links share the Overview's cursor with the linked work items.
/// </summary>
public sealed partial class PullRequestChecks : ObservableObject
{
    private readonly PullRequestDetailViewModel _pane;
    private readonly IPullRequestDetailHost _lists;
    private readonly ActionPipeline _actions;
    private readonly IUrlLauncher _launcher;
    private readonly BoundActions<CheckSubject> _bound;

    // The check a Re-queue button or a palette command names, while it starts; else the check under the cursor.
    private CheckRow? _target;

    internal PullRequestChecks(PullRequestDetailViewModel pane, IPullRequestDetailHost lists, ActionPipeline actions, IUrlLauncher launcher)
    {
        _pane = pane;
        _lists = lists;
        _actions = actions;
        _launcher = launcher;

        // A check of the selected pull request: the one a row's button or the palette names, else the one under the
        // Overview's cursor (Q). After sending, the check shows queued and the list refreshes (the checks are read again).
        _bound = new BoundActions<CheckSubject>(actions, () =>
            _pane.Selected?.Snapshot is { } pr && (_target ?? CursorCheck) is { } check ? new CheckSubject(pr, check) : null, pane.Selection.Claim, () => _lists.Connection);
        RequeueAction = _bound.Add(PullRequestActions.RequeueCheck, RequeueCheck.Check, c =>
        {
            var row = _pane.Selected!;
            var id = c.Check.EvaluationId!.Value;

            // When it is sent: the check as the row has it then (a refresh may have changed it while the dialog was open).
            CheckSubject? Current() => row.Snapshot is { } pr && row.Checks.FirstOrDefault(x => x.EvaluationId == id) is { } now ? new CheckSubject(pr, now) : null;
            return RequeueCheck.Create(_lists.Connection, c, Current, () => row.MarkQueued(id, _lists.Now), _pane.RefreshOf(row));
        });
    }

    /// <summary>Every check of the selection, each with its link on the cursor (null for a check that links nowhere).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CheckEntry> Entries { get; private set; } = [];

    /// <summary>
    /// Why the selected pull request's failed build checks failed: one timeline read per failed check with a run
    /// (<see cref="Pipelines.RunFailure.ReadAsync"/>), on selection, never in a list refresh.
    /// </summary>
    public SelectionLoad Failures { get; } = new();

    /// <summary>
    /// The selected pull request's finished build checks' test results and coverage (<see cref="CheckTests"/>:
    /// at most one request per check per kind), on selection, never in a list refresh.
    /// </summary>
    public SelectionLoad Tests { get; } = new();

    /// <summary>The read of runs newer than the build checks' own.</summary>
    public SelectionLoad Newer { get; } = new();

    /// <summary>Re-queue (Q) on the check under the Overview's cursor; the rows' buttons and the palette name their check.</summary>
    public BoundAction RequeueAction { get; }

    // The check under the Overview's cursor, while the Overview shows.
    private CheckRow? CursorCheck => _pane.IsOverviewTab && _pane.OverviewCursor.Current?.Value is CheckLink link ? link.Row : null;

    /// <summary>A check's Re-queue button: re-queues that check (after the confirm). False when it cannot run now.</summary>
    [RelayCommand]
    public void RequeueEntry(CheckEntry? entry) => StartRequeue(entry?.Row);

    /// <summary>Starts confirmation for the optional policy on this check's row.</summary>
    [RelayCommand]
    public async Task MakeOptionalEntryAsync(CheckEntry? entry)
    {
        if (entry is not { CanMakeOptional: true } || !Entries.Any(e => ReferenceEquals(e, entry))
            || _pane.Selected is not { Snapshot: { } pr, DetailsOutdated: false } row
            || !MakeCheckOptional.CanRun(new CheckSubject(pr, entry.Row)))
        {
            return;
        }

        var id = entry.Row.OptionalPolicyConfigurationId!.Value;
        _pane.Selection.Claim();
        CheckSubject? Current() => row is { DetailsOutdated: false, Snapshot: { } snapshot }
            && row.Checks.FirstOrDefault(c => c.OptionalPolicyConfigurationId == id) is { } check
            ? new CheckSubject(snapshot, check) : null;

        await _actions.RunAsync(MakeCheckOptional.Create(_lists.Connection, new CheckSubject(pr, entry.Row), Current,
            () => row.MarkCheckOptional(id, _lists.Now), _pane.RefreshOf(row)).On(_lists.Connection));
    }

    /// <summary>
    /// The palette's "re-queue {check}": re-queues the check with <paramref name="evaluationId"/> (after the confirm), the
    /// one the command named even when a refresh reordered the checks since. When it is gone or can no longer be queued
    /// again, says so under the checks (<see cref="RequeueNotice"/>) and returns false.
    /// </summary>
    public bool Requeue(Guid evaluationId, string name)
    {
        RequeueNotice = null;
        var check = _pane.Selected?.Checks.FirstOrDefault(c => c.EvaluationId == evaluationId);
        if (check is null || _pane.Selected?.Snapshot is not { } pr)
        {
            RequeueNotice = $"{name} is no longer among the pull request's checks; nothing was started.";
            return false;
        }

        if (RequeueCheck.Check(new CheckSubject(pr, check)) is { CanRun: false } refused)
        {
            RequeueNotice = $"{name} cannot be queued again now: {refused.Reason}";
            return false;
        }

        return StartRequeue(check);
    }

    /// <summary>Why the palette's re-queue started nothing (its check changed since it was listed), or null.</summary>
    [ObservableProperty]
    public partial string? RequeueNotice { get; private set; }

    private bool StartRequeue(CheckRow? check)
    {
        if (check is null)
        {
            return false;
        }

        _target = check;
        try
        {
            return _bound.Start(PullRequestActions.RequeueCheck.Name);
        }
        finally
        {
            _target = null;
            _bound.Refresh();
        }
    }

    /// <summary>What it reads for the selected pull request; the pane stops, awaits and disposes them with its own.</summary>
    internal SelectionLoad[] Loads => [Failures, Tests, Newer];

    /// <summary>What Q acts on changed (the tab, the cursor).</summary>
    internal void RefreshActions() => _bound.Refresh();

    /// <summary>Starts a check's action by name on the check under the cursor.</summary>
    internal bool StartAction(string name) => _bound.Start(name);

    /// <summary>The check at a place of the Overview, from 1 (<c>--action requeue-check:2</c>).</summary>
    internal bool RequeueAt(int place) => Entries.FirstOrDefault(e => e.Place == place) is { } entry && StartRequeue(entry.Row);

    /// <summary>Another selection, its loads stopped: what is asked for again on <paramref name="row"/>.</summary>
    internal void SelectionChanged(PullRequestRowViewModel? row)
    {
        // A run whose failure was asked for but not read (stopped, or the read failed) is asked again on this selection;
        // one Azure DevOps no longer has (404) is not.
        row?.CheckFailuresAsked.IntersectWith(row.CheckFailures.Keys.Concat(row.CheckFailuresGone));
        // A check's tests not settled (a part that failed, or an empty answer read just after the build finished) are asked
        // again on this selection; a refusal is not (F5 asks again).
        var now = _lists.Now;
        row?.CheckTestsAsked.IntersectWith(row.CheckTests.Where(e => e.Value.IsSettled(now)).Select(e => e.Key));
        RequeueNotice = null;
    }

    /// <summary>Another pull request is shown: what the last opened check said is gone.</summary>
    internal void ClearOpenError() => OpenError = null;

    /// <summary>F5: what was read for the row and failed or may be outdated, again (<see cref="PullRequestDetailViewModel.RefreshInPane"/>).</summary>
    internal void RefreshInPane(PullRequestRowViewModel row, long since)
    {
        if ((Failures.Failed || Failures.IsLoading) && !Failures.StartedSince(since))
        {
            row.CheckFailuresAsked.IntersectWith(row.CheckFailures.Keys.Concat(row.CheckFailuresGone));
            StartCheckFailures(row);
        }

        // F5 asks again for every check whose tests are not complete: a refusal (the token's scope may be fixed now), an
        // empty part (published since?) and a failed part. Once per press; what is shown stays until the answer arrives.
        if (!Tests.StartedSince(since))
        {
            row.CheckTestsAsked.IntersectWith(row.CheckTests.Where(e => e.Value.IsComplete).Select(e => e.Key));
            StartCheckTests(row, restart: true);
        }
    }

    /// <summary>
    /// The Overview's links again (the checks or the work items changed): the same selection keeps the cursor's link, a
    /// check by its name, run and address, else by its name and place among the checks so named (two "Build" policies).
    /// </summary>
    internal void Show(bool keep)
    {
        var checks = _pane.Selected?.Checks ?? [];
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var links = checks.Select(c =>
        {
            var nth = seen.TryGetValue(c.Name, out var n) ? n + 1 : 0;
            seen[c.Name] = nth;
            return CheckLinks.Of(c, _lists.Connection) is { } link ? link with { Nth = nth } : null;
        }).ToList();
        var zone = TimeZoneInfo.Local;
        var newer = checks.Select(c => NewerOf(_pane.Selected, c)).ToList();
        var newerLinks = checks.Select((c, i) => newer[i] is { } run
            ? new CheckLink(
                c,
                _lists.Connection.Item(Pipelines.PipelinesFeature.RunItemKind, run.Id.ToString(CultureInfo.InvariantCulture)),
                PipelineRunAddress.Url(_lists.Connection, run.Id),
                $"Opens run {run.Id.ToString(CultureInfo.InvariantCulture)} beside (Shift+Enter: in the browser)")
            {
                IsNewer = true,
                Nth = links[i]?.Nth ?? 0,
            }
            : null).ToList();
        var all = checks.SelectMany((c, i) => new[] { links[i], newerLinks[i] }).OfType<CheckLink>().ToList();
        var previous = keep ? _pane.OverviewCursor.Current?.Value as CheckLink : null;
        var kept = previous is null ? null
            : all.FirstOrDefault(l => l.IsSameAs(previous))
                ?? all.FirstOrDefault(l => string.Equals(l.Row.Name, previous.Row.Name, StringComparison.Ordinal) && l.Nth == previous.Nth && l.IsNewer == previous.IsNewer);
        _pane.OverviewCursor.Reset(
            [.. all, .. _pane.LinkedWorkItems],
            keep,
            (a, b) => (a, b) switch
            {
                (CheckLink x, CheckLink) => ReferenceEquals(x, kept),
                (LinkedWorkItem x, LinkedWorkItem y) => x.Id == y.Id,
                _ => false,
            });
        var row = _pane.Selected;
        Entries = [.. checks.Select((c, i) => new CheckEntry(c, links[i] is { } link ? _pane.OverviewCursor.Items.First(item => ReferenceEquals(item.Value, link)) : null)
        {
            Place = i + 1,
            Requeue = row?.Snapshot is { } pr ? RequeueCheck.Check(new CheckSubject(pr, c)) : ActionAvailability.Unavailable(string.Empty),
            CanMakeOptional = row is { DetailsOutdated: false, Snapshot: { } snapshot } && MakeCheckOptional.CanRun(new CheckSubject(snapshot, c)),
            FailureText = c is { IsFailed: true, RunId: { } run } && row?.CheckFailures.GetValueOrDefault(run) is { } failure
                ? failure.Error is { } error ? $"{failure.Where}: {error}" : failure.Where
                : null,
            TestsSummary = TestsOf(row, c)?.Summary,
            NewerText = newer[i] is { } again ? NewerRuns.Text(again, _lists.Now, zone) : null,
            NewerLink = newerLinks[i] is { } newest ? _pane.OverviewCursor.Items.First(item => ReferenceEquals(item.Value, newest)) : null,
            AgeText = c is { IsBuild: true, Status: Shared.Design.StatusKind.Succeeded, FinishedAt: { } finished } && _lists.Now - finished >= TimeSpan.FromDays(1)
                ? (_lists.Now - finished).Days == 1 ? "1 day ago" : $"{(_lists.Now - finished).Days.ToString(CultureInfo.InvariantCulture)} days ago"
                : null,
            FailedTestNames = c.IsFailed ? TestsOf(row, c)?.FailedNames : null,
        })];
        _pane.WorkItemCursorItems = [.. _pane.OverviewCursor.Items.Where(i => i.Value is LinkedWorkItem)];
        _bound.Refresh();
        StartCheckFailures(row);
        StartCheckTests(row);
        StartNewerRuns(row);
    }

    private static NewerRun? NewerOf(PullRequestRowViewModel? row, CheckRow check) =>
        check is { IsBuild: true, RunId: { } run, PipelineId: { } pipeline } && row?.NewerRuns.GetValueOrDefault(pipeline) is { } newer && newer.Id > run
            ? newer
            : null;

    // Read only while the merge queue holds the pull request, a list has seen a newer run of a check's pipeline, or one
    // found earlier was still running: once per snapshot of the row and per new run seen.
    internal void StartNewerRuns(PullRequestRowViewModel? row)
    {
        if (row?.Snapshot is not { State: PullRequestState.Active } pr || !ReferenceEquals(row, _pane.Selected))
        {
            return;
        }

        var checks = row.Checks.Where(c => c is { IsBuild: true, RunId: not null, PipelineId: not null }).ToList();
        if (checks.Count == 0)
        {
            return;
        }

        if (NewerRunsKeyOf(row, pr, checks) is not { } key || row.NewerRunsKey == key)
        {
            return;
        }

        row.NewerRunsKey = key;
        var connection = _lists.Connection;
        Newer.Start(
            ct => NewerRuns.ReadAsync(connection, pr.Id, checks, ct),
            found =>
            {
                row.NewerRuns = found;

                // What was found may be a reason of its own to ask on the next snapshot, not to ask again now.
                row.NewerRunsKey = row.NewerRunsKey == key ? NewerRunsKeyOf(row, pr, checks) ?? key : null;
                if (ReferenceEquals(row, _pane.Selected))
                {
                    Show(keep: true);
                }
            },
            "Could not read the newer runs",
            end =>
            {
                // Stopped or failed: asked again next time.
                if (end != SelectionLoadEnd.Applied && row.NewerRunsKey == key)
                {
                    row.NewerRunsKey = null;
                }
            });
    }

    // What a read of the newer runs answers for: null when nothing calls for one.
    private string? NewerRunsKeyOf(PullRequestRowViewModel row, PullRequestSnapshot pr, IReadOnlyList<CheckRow> checks)
    {
        var seen = Shared.Items.ListSightings.For(_lists.Connection).RunsOf(pr.Id)
            .Where(r => checks.Any(c => c.PipelineId == r.DefinitionId && r.Id > c.RunId))
            .Select(r => $"{r.Id.ToString(CultureInfo.InvariantCulture)}{r.State}")
            .Order(StringComparer.Ordinal)
            .ToList();
        var each = pr.MergeQueue is { Kind: MergeQueueStatusKind.InQueue }
            || row.NewerRuns.Values.Any(r => r.Status != DevOpsDeck.AzureDevOps.Dtos.BuildStatus.Completed);
        return each || seen.Count > 0
            ? $"{(each ? row.Updates : 0).ToString(CultureInfo.InvariantCulture)}:{string.Join(',', seen)}"
            : null;
    }

    // A check's tests as read for the row, or null (not read, or not a finished build check).
    private static CheckTests? TestsOf(PullRequestRowViewModel? row, CheckRow check) =>
        check.RunId is { } run && row?.CheckTests.GetValueOrDefault(run) is { } tests ? tests : null;

    // A check whose tests are read: a build check with a run that has finished (passed or failed). A running one is not
    // read, as its results are partial and would be kept with the row.
    private static bool ReadsTests(CheckRow check) =>
        check is { IsBuild: true, RunId: not null, Status: Shared.Design.StatusKind.Succeeded or Shared.Design.StatusKind.Failed };

    // The selected row's finished build checks' tests and coverage, for those with a run not asked yet: one after the
    // other, each shown as it comes. Each entry is kept on the row by run id (rows belong to one connection, so a
    // connection change starts empty). A refusal is kept and named on the check's row, not asked again on a selection or
    // a refresh; a part that could not be read, or an empty answer read just after the build finished, is asked again at
    // the next selection (CheckTests.IsSettled); F5 asks again for every entry not complete. A failed part says so under
    // the checks. Never in a poll: a refresh of the list only shows what was read.
    private void StartCheckTests(PullRequestRowViewModel? row, bool restart = false)
    {
        if (row is null || (Tests.IsLoading && !restart))
        {
            return;
        }

        var checks = row.Checks.Where(ReadsTests).GroupBy(c => c.RunId!.Value)
            .Select(g => (Run: g.Key, Failed: g.Any(c => c.IsFailed), FinishedAt: g.Max(c => c.FinishedAt)))
            .Where(c => !row.CheckTestsAsked.Contains(c.Run)).ToList();
        if (checks.Count == 0)
        {
            return;
        }

        row.CheckTestsAsked.UnionWith(checks.Select(c => c.Run));
        var connection = _lists.Connection;
        var now = _lists.Now;
        Tests.Start(
            async ct =>
            {
                string? error = null;
                foreach (var (run, isFailed, finishedAt) in checks)
                {
                    // When the build finished: its evaluation's completion, else when this check was first read.
                    var finished = finishedAt ?? row.CheckTests.GetValueOrDefault(run)?.FinishedAt ?? now;
                    var tests = await CheckTests.ReadAsync(connection, run, isFailed, finished, ct);
                    ct.ThrowIfCancellationRequested();
                    row.CheckTests[run] = tests;
                    error ??= tests.TestsError is { } t ? $"test results: {t}" : tests.CoverageError is { } c ? $"coverage: {c}" : null;
                    if (ReferenceEquals(row, _pane.Selected))
                    {
                        Show(keep: true);
                    }
                }

                if (error is not null)
                {
                    throw new AdoApiException(AdoErrorKind.Unexpected, error);
                }

                return true;
            },
            _ =>
            {
                if (ReferenceEquals(row, _pane.Selected))
                {
                    StartCheckTests(row);
                }
            },
            "Could not read the checks' test results");
    }

    // Why the selected row's failed build checks failed, for those with a run not asked yet: one timeline each, read one
    // after the other, each shown as it comes. A run Azure DevOps no longer has (404) is remembered and not read again
    // until the check has another run; any other failure leaves the others shown, says so under the checks, and is read
    // again the next time the row is selected. Runs a refresh added meanwhile are read once these are done.
    private void StartCheckFailures(PullRequestRowViewModel? row)
    {
        if (row is null || Failures.IsLoading)
        {
            return;
        }

        var runs = row.Checks.Where(c => c is { IsBuild: true, IsFailed: true }).Select(c => c.RunId).OfType<int>()
            .Where(r => !row.CheckFailuresAsked.Contains(r)).Distinct().ToList();
        if (runs.Count == 0)
        {
            return;
        }

        row.CheckFailuresAsked.UnionWith(runs);
        var connection = _lists.Connection;
        Failures.Start(
            async ct =>
            {
                AdoApiException? failed = null;
                foreach (var run in runs)
                {
                    try
                    {
                        var failure = await Pipelines.RunFailure.ReadAsync(connection, run, ct);
                        ct.ThrowIfCancellationRequested();
                        row.CheckFailures[run] = failure;
                        if (ReferenceEquals(row, _pane.Selected))
                        {
                            Show(keep: true);
                        }
                    }
                    catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.NotFound && !ct.IsCancellationRequested)
                    {
                        row.CheckFailuresGone.Add(run);
                    }
                    catch (AdoApiException ex) when (!ct.IsCancellationRequested)
                    {
                        failed ??= ex;
                    }
                }

                if (failed is not null)
                {
                    ExceptionDispatchInfo.Throw(failed);
                }

                return true;
            },
            _ =>
            {
                if (ReferenceEquals(row, _pane.Selected))
                {
                    StartCheckFailures(row);
                }
            },
            "Could not read why a check failed");
    }

    // Counts the checks opened, so a failed job opens only for the latest one.
    private int _opens;

    /// <summary>
    /// Why the last check opened beside could not open its failed job ("Could not open run 9113's failed job: …"), shown
    /// under the checks; null otherwise. Cleared by the next check opened and by another selection.
    /// </summary>
    [ObservableProperty]
    public partial string? OpenError { get; private set; }

    /// <summary>
    /// A check opened: its run beside (through the host's opener; in the browser without one), then, when the check failed,
    /// the run's first failed job once the run's tab has read the run and its stages, only if that tab is still the one
    /// shown beside, this pull request is still selected and no other check was opened meanwhile (else the user has moved
    /// on); a run with no failed job shows the run itself. A failure while waiting becomes <see cref="OpenError"/>.
    /// A check that links to a page opens it in the browser.
    /// </summary>
    public async Task OpenAsync(CheckLink check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var attempt = ++_opens;
        OpenError = null;
        if (check.Run is not { } run || _lists.Opener is not { } opener)
        {
            await OpenInBrowserAsync(check);
            return;
        }

        var testsFailed = TestsOf(_pane.Selected, check.Row)?.HasFailures == true;
        if (opener.OpenBeside(run) is not { } tab || check.IsNewer || !(check.Row.IsFailed || testsFailed))
        {
            return;
        }

        var selected = _pane.Selected;
        try
        {
            await tab.WhenIdleAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (attempt == _opens)
            {
                OpenError = $"Could not open run {run.Id}'s failed job: {(ex is OperationCanceledException ? "its read was stopped." : ex.Message)}";
            }

            return;
        }

        if (attempt != _opens || !ReferenceEquals(selected, _pane.Selected) || !opener.IsShowing(tab))
        {
            return;
        }

        if (tab.ErrorText is { } error)
        {
            OpenError = $"Could not open run {run.Id}'s failed job: {error}";
            return;
        }

        // Failed tests open the run on its Tests tab; else its first failed job.
        tab.StartAction(testsFailed ? CheckLinks.ShowTests : CheckLinks.OpenFailedJob);
    }

    /// <summary>
    /// A check's run or page in the browser (Shift+Enter, Ctrl+click), through the pipeline; nothing is sent. The request
    /// is named by a fixed name, never the check's: a status's name is text whoever posted it chose, and the log holds names.
    /// </summary>
    public Task OpenInBrowserAsync(CheckLink check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var request = ActionRequest.OpenInBrowser(check.Row.Name, check.Run is null ? "the check's target" : "the run's results", check.Browser, _launcher.OpenAsync)
            with
        { Name = check.Run is null ? OpenCheckPageName : OpenCheckRunName };
        return _actions.RunAsync(request);
    }

    /// <summary>The log's name for a check's page opened in the browser (never the check's own name).</summary>
    public const string OpenCheckPageName = "open-check-page";

    /// <summary>The log's name for a check's run opened in the browser.</summary>
    public const string OpenCheckRunName = "open-check-run";
}
