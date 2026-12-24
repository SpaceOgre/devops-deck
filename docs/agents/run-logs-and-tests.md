# Run logs and tests guide

What the run pane shows of a job and of a run's tests: steps, logs, the Tests tab and the Coverage tab. The root
[AGENTS.md](../../AGENTS.md) rules apply: read it first. The run, its stages and the pane's tabs:
[pipelines.md](pipelines.md).

## Job logs

`JobLogViewModel` (`PipelineRunDetailViewModel.JobLog`), the same on home, on the Pipelines page and in a side tab. An
open job takes the place of the tabs; Esc goes back to the tab it left.

- **A job opens where the answer is** (`PipelineRunRules.OpeningStep`): its first failed step, else the running one,
  else the first with a log. A failed step's log starts at its first error, a running one's at its end.
- **The steps column** (`JobLogViewModel.Outline`) has every job of the run with the open job's steps under it. It is
  updated in place by key (`KeyedListDiffer`), so a refresh keeps the rows, the keyboard's row and the scroll. It is
  virtualised: a run may have hundreds of jobs.
- **Exactly one row has the selected colour**: the shown step, or the open job while it shows none. The cursor on
  another row is a border, or three rows look selected at once.
- **Left of the log or above it** (`JobLogLayout.Compute`): a column from a pane of `LogStepsLimits.PaneMin`, else
  above. The width must be known before the first frame, so the view gives it while measuring; else a wide pane flips.
- A step without a log says why in the log's place: not started, skipped, or still running.
- The log's own keys and find box are the shared [log view](design-system.md#log-view)'s. **F** moves the keys between
  steps and log, also when no log shows, so the keyboard can always leave the column.

### Reading a log

- Read and parsed off the UI thread, one `SelectionLoad`: another step, job or run stops the read before it.
- **A log is held only while it is shown**: never in `snapshots.db`, never in the app's log file.
- **Capped** (`LoadJobLog.Limits`): the last lines are kept, and what was left out is said above the log. Beyond
  the download cap the line count is asked for and only the last part read: as many lines as should fit by the length of the first ones, and
  fewer, at most 3 times, when the last ones are longer (`BuildClient.GetLogTailAsync`, shared with the phone). So the end shown is the log's
  end. When it cannot be (no line count, or a last line over the cap) the note names the lines shown.
- **A running step has no log yet**, as documented: the agent uploads a step's log when the step ends,
  and the live lines have no documented read. So the app says that instead of "nothing was written". Following the
  web's live console would need a push channel from the organisation's host: not built, and a decision for the review if it is ever wanted.
- The timeline gives no line count, so "read again only when it grew" would cost the same request as reading.

### A running job follows by itself

- **On a page** the run's list reads the timelines of the running runs, so the open job follows with no request of its
  own, and a running step that has a log is read again. At the end the view stays at the end; scrolled up it stays
  put.
- **A run beside** has no list polling it (`PipelineRunItemTab`): while its open job can still change, its tab is
  shown **and** the window can be seen, it reads the timeline every `PipelineRunLists.VisibleInterval`. It stops when
  the job finishes, is closed, or the tab is not seen. An interval that ended just as the tab was hidden reads
  nothing, and a read that throws does not end the following. Nothing polls while no job is open.
- **Refresh** (F5, the button) reads the timeline, then the shown step's log whatever its state. The log follows
  however the timeline read ends (`SelectionLoadEnd`): read, failed (the log is read anyway, with the error above it),
  or stopped (nothing more). A press while one is reading is ignored.
- A run beside that is read again by id comes without its stages: the open job waits for its timeline
  (`NeedsTimeline`) instead of closing. That read starts only once the row shows the whole run; started earlier, its
  answer was overwritten with empty stages.
- Tests step the clock only once the loop waits on its timer (`PipelineRunItemTab.ParkedAsync`) or is over (`ParkSignal`), never by real time.

## Tests

The run pane's Tests tab (`RunTestsViewModel`, `RunTestRules`); the calls are in [the client's
section](platform.md#test-results-and-coverage-client).

- **Read when a run is selected, never by a poll**, with one exception: each attempt that ends after the
  results were read is read once (a run that was going then, or one rerun since, also when no poll saw it going). Until
  that answer the results shown say that they are from before the rerun, and the tabs and the box give no number of them. F5 reads once more, with the old content shown until then.
- A page waits for tests and coverage (`AllLoaded`), a run tab does not (`TimelineLoaded`), so a check opened from a
  pull request goes to its failed job at once.
- **Totals count only the latest attempt** of each stage, phase and job (`RunTestRules.LatestAttempts`). When the
  answer cannot tell reruns apart, no totals are shown, only that there may be reruns (`RunTests.MayHaveReruns`). A
  total shows only when every counted test run gives it.
- While the run or a test run is going, the tab says that the results may be partial.
- **Test run names** (`TestRunNames`): several files published under one title are "Title_1" to
  "Title_7", so each is named by its test assembly, **only when what was read says so**. Its first and last result are
  read: both name the same assembly, and it is that one; they name two, and it is "… and others"; one says nothing,
  and there is no name. Two that agree are evidence, not proof, so the run's own name stays beside it. Any failure of
  a name read is that run's alone, but when Azure DevOps asks to wait, the rest is not asked. Never read for a pull request's check, nor in the pane for a run with one test run;
  the [phone](android-tests.md) lists that one too, so it names it.
- **Failed tests**: message and stack are cut (`TestTextLimits`: `List` here, more on the phone's page of one test) and cleaned, plain text, never Markdown or HTML. A row is keyed by its
  test run's and result's ids, so two cases of one parameterised test fold on their own. Its browser link is the
  answer's address only on the organisation's own host (`RunTestRules.OwnedWebUrl`).
- Nothing published is one quiet line. A 403 names the missing scope, and the rest of the pane still shows.

## Coverage

- The summary and the modules are read and kept each on its own; only both failing is the tab's error.
- **Percent is rounded down**, in whole numbers, and never worked out from anything but covered and total. Measures
  and flavours (configuration and platform) are never summed together.
- **The tree** (`CoverageTreeRules`): a published report answers one "module" per source file, named by the build
  agent's path. It is a tree when at least half the entries are source paths, else a flat list of the names as given.
- **Names are kept whole**, and one too long is cut at its start: two long paths that share a start must stay two
  files, and Ctrl+C must copy the real path.
- The common folder prefix is cut from what is shown, either separator is one, and the same file twice is one row with
  both numbers, so the folders add up to the totals.
- Sorted by what is **not** covered, most first, at every level.
- Which folders are open is kept by whole path, so they stay open when a refresh changes the common prefix. The filter
  opens folders without changing what is kept.
- A file is not a link: an agent's path cannot be mapped to a repository file safely.
- The rows are virtualised, and opening a folder is one change of the list.

## What must change together

- **Jobs and steps cached with a run**: `JobSnapshot`, `StepSnapshot`, `TimelineIndex.StepsOf`, and
  `PipelineRunList.CurrentStageVersion` ([why](pipelines.md#stages)).
- **The steps column**: `JobLogLayout`, `LogStepsLimits`, the `Size.LogSteps.*` tokens,
  `PipelineRunSettings.LogStepsWidth`, `LayoutWidths.Named`, `JobLogPaneLayoutTests`, `JobLogWindowTests`.
- **A cap**: `LoadJobLog.Limits` and `NoteFor`, `BuildClient.GetLogTailAsync`, `BuildLogTests`, `JobLogTests`.
- **Following and Refresh**: `JobLogViewModel`, `PipelineRunDetailViewModel.ReadTimelineAgain`, `PipelineRunItemTab`,
  `IPaneRefresh`, `IItemTab.OnHidden` and who calls it, `RefreshKeyTests`, `RequestCountTests`.
- **Tests or coverage**: `RunTestsTests`, `TestRunNamesTests`, `CoverageTreeTests`, `RunPaneTabsTests`,
  `RunTestsLayoutTests`, and `TestsPageTests` of the phone; the check's line on a pull request reads the same answers ([its
  guide](pull-request-checks.md#why-it-failed-and-its-tests)).

## Fixtures

- `tools/fixtures/make_logs.py` (fixed seed) writes the steps and logs of 9117 (a failed test step, a skipped step, a
  50,000-line log), 9120 (a step running with a log), 9141 (a step running without one, the documented case) and 9146
  (no stages).
- `tools/fixtures/make_tests_coverage.py` writes the tests and coverage: 9117 (failed tests, an earlier attempt), 9111
  (one title for three test runs, a report's coverage), 9145 (all green), 9120 (in progress), 9151 (a pull request's
  check). Every other build published nothing.
- To measure a log: `--view pipelines --action "select-run:9117,open-job:Indexer tests,open-step:Run
  tests,find:term4242"` with `--timing-probe`; 50,000 lines open in about 0.2 s with no pause over 60 ms.
