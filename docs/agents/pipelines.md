# Pipelines guide

My pipeline runs on home, a run's pane and its stages, the Pipelines page with its views, and Run new. The root
[AGENTS.md](../../AGENTS.md) rules apply: read it first.

| You touch | Read also |
|---|---|
| A job's steps and log, the Tests or Coverage tab | [run-logs-and-tests.md](run-logs-and-tests.md) |
| Approve, Reject, what waits for me or for others | [deploy-approvals.md](deploy-approvals.md) |
| What an answer's field means, what is unverified | [quirks.md](quirks.md#a-runs-yaml), Pipelines and approvals |

`Features/Pipelines/`, what reads and decides without a view in `DevOpsDeck.Core` ([Core](core.md)). Home composes `PipelineRunPanel`, `PipelineRunSections`, `PipelineRunRow`,
`PipelineRunDetailView`, `PipelineKeyboard` and `IPipelineRunPage`: the slice's public contract. The same run pane is
on home, on the Pipelines page and in a side tab, so a change is seen in three places. Every `--action` name is in the
[arguments table](running-and-screenshots.md#fixture-mode-and-app-arguments).

## My runs on home

`PipelineRunRules.Select`. It is a **to-do list**: what runs, and what failed and still needs someone. (The Pipelines
page is the history and leaves nothing out.)

- **Running**: mine (`requestedFor`), not finished. **Failed**: mine that failed, were cancelled or partly succeeded.
- **Rejected**, a small group of its own: every failed stage was stopped by a rejected approval. A rejection is
  someone's decision, not a fault, so it is neutral and not counted as a failure. A run stopped by an approval's
  timeout or a failed check stays in Failed in the waiting tone: nothing broke, but someone has to act.
- At most `PipelineRunRules.MaxRuns`, hidden ones not counted.

**A failure goes by itself** when:

- its pull request is completed or abandoned;
- a later run of the same pipeline on the same branch or tag replaces it (`PipelineRunRules.IsReplaced`): one that is
  going, succeeded or failed. A cancelled, partly succeeded or rejected one replaces nothing, except that a rejected
  one replaces an older rejected one;
- it is older than the days chosen in Settings › Pages (`PipelineRunSettings.FailedRunDays`).

**A picked run that left stays** in its place, with the reason (`RowSelection.Kept`, `KeptPipelineRun`), here and on the
Pipelines page: [What the user reads stays](../../AGENTS.md#adding-a-list-slice).

**For a pipeline the profile deploys with** (`DeployPipelines`) the same tag goes to several
environments, so the later run must also have the same template parameters (`PipelineRunSnapshot.ParametersKey`, a
hash) and be going or have succeeded. Where the answer gives no parameters nothing replaces it.

**The pull request's state** comes from a list the app holds, but only one that has refreshed since the start and
whose last refresh did not fail (`SyncSource.HasRefreshed`): a list from disk may be out of date. Else it is read by
id, a bounded number per refresh (`LoadPipelineRuns`), and remembered: completed for good, abandoned for a day, open
for minutes. One not known counts as open, so nothing disappears by mistake.

**A merge queue run** belongs to a pull request only when its branch is that pull request's (`refs/pull/{id}/merge`).

A full answer means older failures may be missing, and a line says so (`PipelineRunList.OlderNotRead`).

### Hiding a run on My work

Hide (Delete, the row's button, the palette) takes a failed or rejected run off home on this computer. Nothing is
sent; Undo is in the notice. Kept in `settings.json` by organisation, run id **and finish time**, never a name, so a
run that is retried and finishes again comes back. Old entries are dropped, and Clear stored lists, Disconnect and a
change of organisation forget them. Not offered on a running run or on the Pipelines page.

## The run pane

- At the top (`PipelineRunPaneTop`): the header, the box, one row of actions, the facts (the pull request it validates,
  the commit, the build id); then three tabs (`RunPaneTab.cs`): **Stages** (with how many),
  [Tests and Coverage](run-logs-and-tests.md#tests).
- **The box** (`RunAttention`) says at most three lines, the first giving colour and button: failed tests (**Show the
  tests**), failed jobs (**Show the job**), a rejected approval, another check, a failure the app cannot explain. A run
  still going has one only while it waits for an approval; a succeeded or cancelled run has none. It is made of what
  the pane reads anyway: no request of its own. Test results read before the run was rerun are not said.
- **The row**: Rerun failed jobs (Retry stage, Retry jobs) first, or Cancel run while it goes; Run new; the rest in
  More. Why one is off stands under the row.
- The time in the header stands out when the list, the stages or a kept run could not be read, or when a run still
  going is much older than its list. A finished run does not get old.
- **The result is shown as Azure DevOps gives it** ("Failed" also for a rejected run); a stage that a check stopped
  says that.
- The tab and each tab's scroll place are kept per run (`RunPaneMemory`). A refresh, a poll and F5 never change the
  tab; the one exception is `show-tests`, a failed check that opens its run at the tests.
- **Tests and Coverage are read when a run is selected, not when their tab is first shown**: the labels need the
  numbers. Switching tabs reads nothing.
- j/k walk the shown tab's links after the pull request's.
- The times line keeps waiting for approval apart from working, which is always "running", whatever the stage's name:
  a team may call it anything. Stages that wait side by side count once.
- Expand and collapse all work on the shown tab's groups ("more jobs", the coverage tree), and a hidden cursor goes to
  the nearest visible row.

A build's own texts (errors, names, comments) are plain selectable text, cleaned (`RunFailure.Clean`), never HTML or
Markdown.

## Stages

`PipelineRunRules.Stages`, from the run's timeline. **`TimelineIndex` is the one place that knows the timeline's
record types and how records link.** The shape for jobs that never ran and for checks is not documented, so several
are read there; do not read records anywhere else.

- A stage's ref name (what a rerun takes) is its `identifier`, else its name. A job's error is its first error issue,
  else the first of its tasks.
- **The implicit stage**: a pipeline without stages gets one named `__default`, which Azure DevOps' own pages never
  show (`PipelineRunRules.IsImplicitStage`). When it is the run's only stage, **nothing shows the stage level**: rows,
  pane, approvals, dialogs and notifications speak of the run's jobs (`PipelineRunSnapshot.HasOnlyImplicitStage`;
  decided). What acts on a stage still sends `stages/__default`. A run with real stages is
  unchanged, also with only one. A new text that names a stage needs its form without one (`ImplicitStageTests`).
- **Stopped stages** (`PipelineRunRules.StoppedBy`, the one place that decides): a failed stage whose check did not
  pass was stopped by it. Rejected (neutral), approval timed out, or check failed (both waiting). An approval that
  could not be read or says something else falls back to plain failed: **the app never calls something rejected
  without knowing it.** The jobs that never ran are listed as "did not run".
- **Unexplained failed stages** (`PipelineRunRules.Unexplained`): a failed stage with no failed job and no check that
  explains it says why the app cannot tell, without a token, address or payload.
- Jobs that need a look are listed, failed first; the rest fold into one line (`PipelineRunRules.SplitJobs`).

**What a cached stage holds changed? Bump `PipelineRunList.CurrentStageVersion`** and say in its comment what the
number means: a finished run's stages are never read again while the version and finish time are the same, so without
it old runs keep their old stages.

## Which stage waits for which

The timeline does not say it; the run's own YAML after templates does, its log 1 ([what that rests on](quirks.md#a-runs-yaml)).

- `StageYamlReader` reads only the top level `stages:` list: each `- stage:` and its `dependsOn` (none: the stage before;
  `[]`: nothing). There is no YAML package. **It never guesses**: a form it does not know, an anchor, a name twice, a
  name no stage has or a circle gives `NoStagesRead`, and `StageGraph.Match` gives nothing unless the names are the run's
  stages, ignoring case. The pane then looks as it did before.
- `StageGraph`: a column is one after the last stage waited for. A line that other lines already say is not drawn, but the
  words and a chosen box name every stage waited for directly.
- **A line never suggests a wait that is not there** (`StageRouting`). In each gap the pieces whose left ends all lead
  to all their right ends share a turn; others turn at places of their own, the one leaving a row before the one
  entering it. When no order does that, or a gap needs over 5 turns, there are no boxes (lanes instead).
  `StageRoutingTests` reads thousands of drawn graphs as a person would.
- **The desktop** (`RunStagePicture`): boxes above the list while the columns fit at `Size.StageBox.Min` and no column has
  over 8; else lanes at the left of the rows with "after …"; more than 4 lanes, the words alone. Never a sideways scroll.
  A click on a box lights it and what it waits for and scrolls to the stage; again, Esc or a pane too narrow for boxes
  ends it. A box's second line is the time (`StageTimes`), with the state's words where they say more or there is none.
  With the words alone, every stage that waits says "after …", also for the row above.
- **What arrives after the user scrolled or clicked in the stages is held** until the tab, the side pane's tab or the
  run is shown again, so that nothing moves under the pointer. On the phone, after a touch, until the page is shown
  again or pulled down.
- **The phone** has lanes only (`PhoneUi/Controls/StageLaneGutter`), with the words after the state; they go on past the
  jobs of an opened stage.

## What is read, and when

`PipelineRunLists` (home) and `ProjectPipelineRunLists` (the page) are `SyncSource`s shared per connection.
`RequestCountTests` holds the counts.

- **Home**: active runs and recently finished ones, in parallel; pull requests not known; then one timeline per run
  shown, except a finished run whose stages are kept; then the approval of each check that stopped a stage. A run
  whose approval could not be read does not reuse its stages, so the next refresh tries again.
- Successes are read too: they are what replaces an older failure.
- A failed timeline leaves that run without stages; the rest of the refresh stands, and selecting the run reads it
  again.
- At most six at a time (`RequestGate.PerRefresh`). The lists stop at their `$top`; continuation tokens are not
  followed.
- The run's pull request is named from a held list, else read once when the run is selected.
- The run's YAML (`StageLists`, 1 request): only for a run that is selected or opened and has two or more real stages,
  never for a list or an approval, and after the stages, which do not wait for it. Names and dependencies are kept in
  memory per connection (at most 200 runs); the text is not stored, logged or put in an error. Over 2 MB it is left out.
  A failure says nothing and is asked once with each later read of the run, never in a loop; not again after a 403, or a
  404 of a finished run. No other read of the phone waits for it.

## Actions on a run

- **Rerun failed jobs** (`RerunFailedJobs`; Retry stage on a stopped one, where the approval is asked for again): one
  request per failed stage, in order. When one fails nothing after it is sent, and the toast says which were. No answer
  or a 5xx says that it is not known whether the rerun started.
- **One stage again** (`RerunStage`, `StageRerunMenus`): a Rerun button on the stage's line, whose room is always kept, and
  the same menu with a right click or the menu key on the line or its box. The palette has it for the chosen stage, else the one
  whose Rerun button had the keyboard last (`StageRerunMenus.Focused`: no box can be chosen in lanes or words). No key. What
  a stage can be asked is `StageRerunRules`' alone: failed: its failed jobs or the whole stage; succeeded, partly succeeded
  or cancelled: the whole stage; stopped by a check: Retry stage; skipped, not known, the implicit stage, or a run that goes
  on: no button. One request, sent once. The menu is worked out when it opens, and looked at again when an entry is chosen.
  A refresh of a finished run keeps the row of every stage that was read the same (`StageReads.AreSame`), so its menu and the
  keyboard stay; of a changed one the keyboard goes to its new button (`StageMenuOpener`). A long state trims before the name.
- **What may follow a stage** (`StagesRunAgain`): what waits for it, also through others, by [the run's
  YAML](#which-stage-waits-for-which); without it every later stage. The dialog says "May run after it", never "runs", and
  the deploy rules count each of them as reached, also one that succeeded before.
- **On a run of a deploy pipeline a rerun deploys that run's version again**, so its dialog has the deploy rules, with
  what each target runs now: [Every way to production](ways-to-deploy.md#every-way-to-production). That is
  [compared again at Confirm](ways-to-deploy.md#compared-again-at-confirm).
- **Cancel** (`CancelPipelineRun`): the dialog says that a cancelled run cannot be resumed.
- Someone else's run has the same actions: Azure DevOps decides by the user's permissions, and a refusal is the toast.
- **Run new** has no key, on purpose: it starts a build. Nor has **New tag…** in More, which tags the run's commit
  ([Creating a tag](tags.md#the-parts)).
- The browser address is `_links.web.href` only when it is https, else the run's results page.

### What a stage's retry rests on

Documented: a retry of a failed stage runs its failed jobs and those that depend on them; a successful stage can be rerun,
"but it triggers all stages that depend on it to rerun as well" (a roadmap page, so the app says "may"). Not known, and what
the app does then:

- Release notes of 2020 say that a stage that was explicitly cancelled cannot be retried, and nothing newer says it can:
  the whole stage is offered, and Azure DevOps' refusal is shown.
- Whether a stage is accepted before its run has finished: not offered.
- Whether a retry of failed jobs asks for a passed approval again: not said.

## Pipelines page

Three views, tabs in the title's place ([Page views](shell-and-panes.md#page-views)), each with its own selection: Runs,
Pipelines and [Library](library.md), for one project or [all of them](projects.md#a-page-over-all-projects) (`PipelineRunProjects`,
`ProjectEntries`).
**Only the shown view holds its lease.** While a view waits for its list again, nothing is emptied or selected anew
(`PipelineListPanel.Apply`). An item opens beside as on every pane page.

### Runs view

Everyone's recent runs: Running, then Completed, with nothing hidden because a later success replaced it.

- **One call** (`BuildClient.ListProjectRunsAsync`, `ProjectPipelineRunRules`). Azure DevOps does the window, the
  pipelines not hidden, the order and the cap (`ProjectPipelineRunRules.MaxRuns`; a line says when it cut). The app
  does scope, filters and groups, so Mine and Everyone share one call and one cache entry. `minTime` is rounded to
  midnight UTC, so the request is the same all day.
- **Hidden pipelines** are a remembered hide-list, not a choose-list, so a pipeline created later shows. By id, so a
  renamed one stays hidden. Hiding is a server filter: a noisy pipeline must not use up the cap. It does not touch
  home, approvals, notifications or side tabs. The [phone](#on-the-phone) has its own list, of the same request.
  - `definitions` is sent only while some are hidden. A list too long for an address
    (`ProjectPipelineRunRules.MaxDefinitionsLength`), or pipelines not known yet: the call goes without it, and a line
    says that fewer runs may show. With every known pipeline hidden there is no call, and a line says so. **Hidden runs are dropped in memory in every case**, so an answer that ignores the
    parameter never shows one.
  - A list read for another window or hide-list is never shown as the current one (`ProjectPipelineRunList.IsFor`).
- **The project's pipelines** (`PipelineDefinitions`): read once a day, only when something needs them (one is hidden,
  the picker or a pick list of Settings › Team profile opens).
- **Timelines are not read per row**: only of the newest going runs and the newest that did not succeed, whose badge
  needs them. Any other run reads its own when selected.
- Each group shows its first screenful, then a "Show more" row, which is a stop for j/k. A refresh keeps how many are
  shown; a selected run further down makes its group show enough.
- A filter, scope or refresh keeps the selected run by id while it is shown. One the user picked also stays when a
  refresh drops it ([My runs on home](#my-runs-on-home)).

### On the phone

One that runs every few minutes would fill the 200 runs, so a pipeline can be hidden in the sheet where one is chosen (the eye on its row) and shown again there. As on the desktop it is a remembered hide-list that Azure DevOps applies (the rules above), with Core's request and words.

- **Kept on this phone**, by id, per organisation and project (`PhoneSettings.HiddenPipelines`): not in the team profile, not shared with a computer, gone with Disconnect.
- **With nothing hidden the list is asked as before**, and the project's pipelines are not read.
- A hidden pipeline's runs go at once; the others are read after a rest (`PipelinesPage.HideRest`), so several taps are one request. For half a second after the sheet's rows move, a tap on an eye does nothing (`MovedRows`), so a double tap does not hide the next one. One shown again stays in the sheet as "not read yet", and the page says that its runs are not read, until they are (`HidingNote`).
- A list, also a stored one, carries what it was read for (`StoredRuns`): read for another hide-list it is never shown as complete, and it is read again.
- Names are of the pipelines read for the request, or, after a restart, read when the sheet opens.
- Only this list is affected: My work, Deployments, Releases, approvals and a link to a run are not.
- **Stored**: the hidden ids in the settings and with the stored runs; while one is hidden, the project's pipelines (ids and names) for a day.

### Pipelines view

The project's pipelines by folder (`PipelineListPanel`, `PipelineListRules`), from **one** call with the latest runs,
never one per pipeline.

- **Running and queued counts have no request of their own**: the runs the app already holds, plus the
  latest run. The tooltip says "at least".
- The queue state decides before any read: a disabled pipeline's Run new is off. The pane's box says that a pipeline is
  paused or disabled and what that means for a new run.
- The pane's top is the run pane's: header (the latest run's state, id, folder), box, Run new and More.
- **Typing in the filter sends no request**: the first match is selected at once, but its runs are read only when the
  box has been still (`PipelineListPanel.FilterQuiet`). A row the user picks is read at once.
- The pane's recent runs are read when a pipeline is selected, on Refresh, after Run new, and when a refresh shows
  another latest run; a poll that shows the same reads nothing.
- Folders compare without case, as Azure DevOps does. A row that moves leaves the old group before it joins the new
  one, so it is never in two.
- A pipeline is not an item kind: no Copy id and not opened beside, and its only key is O
  (`PipelineKeyboard.PipelineKind`).

## Run new

`RunPipeline`, `RunPipelineForm`, `RunPipelineRules`: a confirmed two-phase write ([Actions](actions.md#actions)),
with a dry run first.

- **Refused for the profile's deploy pipelines**, with nothing read: Deploy on the Deployments page is the way. The
  form checks again against the connection as it is now, before the dry run and before the send, since a profile may
  be applied while the dialog is open.
- One read when the dialog opens. The branches offered are those of the runs already held. A pull request's merge ref
  starts at the pipeline's default branch. If the read fails the dialog still opens and offers no variables.
- **A variable is offered only when the answer says both `allowOverride: true` and `isSecret: false`.** Any other is
  never shown, offered or sent; the dialog counts them. Only changed ones are sent. Template parameters keep their
  defaults, since no documented read gives them.
- An unseen branch is a warning, never a block. `main` stands for `refs/heads/main`. **A tag is typed as
  `refs/tags/<name>`**: a known tag's name typed without it gets a warning that it is read as a branch.
- A disabled pipeline is a problem: Confirm stays off and no dry run is sent. A paused one is a warning: the run waits
  until it is resumed.
- The dialog's button enables only for the body that passed the dry run.
- **"Nothing was queued" is said only when Azure DevOps stated a refusal** (`RunPipelineRules.IsStatedRefusal`) or
  answered a sign-in page. No answer, a 5xx, an answer that cannot be read or without a run id all say that it is not
  known, and the form asks for a new dry run. The cause is never guessed from the message's words.
- With another dialog open nothing is read and the toast says so. Leaving the page stops the read, so no dialog opens
  late.

## What must change together

- **A row or pane field of a run**: `PipelineRunSnapshot` (cached, `PipelinesJsonContext`), `LoadPipelineRuns.Map` or
  `PipelineRunRules.Stages` (then the stage version), `PipelineRunRowViewModel.Update`, the views, the fixtures.
- **The selection rule**: `PipelineRunRules.IsReplaced` and `Select`, the `minTime` the finished call sends,
  `PipelineRunRulesTests`, `RequestCountTests`.
- **A new action**: [the list](actions.md#a-new-action), in `PipelineRunDetailViewModel` and `PipelineKeyboard`, as a
  button of the row or in `PipelineRunPaneTop.More`; `PipelineRunPaneTopTests` fails while it is in neither.
- **What a stage can be asked**: `StageRerunRules`, `RerunStage`, `StageRerunMenus`, `StageRerunRulesTests`, `RerunStageTests`,
  `StageRerunWindowTests`.
- **What the box says**: `RunAttention`, `PipelineRunPaneTopTests`, `PipelineRunPaneTopViewTests`.
- **A stopped or unexplained stage's words**: `StageCheckSnapshot`, `StageUnexplained`, `StoppedStageRulesTests`,
  `StageCacheAndShapeTests`.
- **The project call, window or hide-list**: `ProjectPipelineRunRules`, `PipelineRunQuery`, `PipelineRunSettings`,
  `HiddenPipelines`, the fixtures' query entries, `BuildClientTests`, `PipelinesHiddenAndWindowTests`.
- **A filter**: `PipelineRunFilter`, `PipelineRunFilterRules` with `TryApply`, `PipelineRunFilterBar`,
  `PipelinesView`, `PipelinesPageTests`.
- **A row's layout**: `PipelineRunPageRowLayoutTests`, `PipelineRowLayoutTests`.

## Fixtures

`fixtures/default/pipelines/`. Scripts write most of it: run them again after a change, never edit their outputs.

| Runs | What they are for |
|---|---|
| 9120, 9121 | mine, running and queued |
| 9117, 9113, 9124 | failed: two jobs, a pull request's run, an approval that timed out |
| 9125 | rejected by me |
| 9098, 9099, 9100, 9110 | gone by themselves, one per rule |
| 9140 to 9149 | other people's; 9146 has no stages (`__default`) |
| 9170 to 9175 | started by Run new |

Run 9210 is v2.8.0 with 9200's seven stages, failed in its smoke tests, served by id only: one stage again. Run 9109 (v2.7.0)
succeeded everywhere, and Prod runs v2.7.1: its stages put an older version back.

Run 9200 (seven stages) and a few others have a log 1. A run without one answers 404 in fixture mode, and that is not
counted as a missing fixture.

`make_pipeline_windows.py`: the pipelines and the 30- and 90-day answers, with a noisy merge queue that hits the cap.
`make_pipeline_list.py`: the Pipelines view. `make_run_new.py`: definitions with settable, fixed and secret variables,
a disabled and a paused pipeline. `make_logs.py`, `make_tests_coverage.py`: [logs and
tests](run-logs-and-tests.md#fixtures).
