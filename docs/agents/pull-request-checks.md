# Pull request checks guide

The Checks section of a pull request's Overview: which checks count, where one leads, why it failed, its tests,
Re-queue and Make optional. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. The page and the rest of
the pane: [pull-requests.md](pull-requests.md).

The rows are `PullRequestChecks` (`PullRequestDetailViewModel.Checks`), the rules `PullRequestRules.Checks`, the links
`CheckLinks`. The pane is the same on the page, on home, on the Merge queue page and in a tab beside, so all four have
all of this.

## Which checks count

- **A check** is every enabled, applicable policy evaluation except those shown elsewhere: the reviewer policies
  (review state), the comment policy (comment count), the merge strategy policy, and the merge queue's own status
  policy (queue place). The merge strategy policy evaluates as rejected or queued on any open pull request, so
  counting it would turn every summary red. Then the latest status (highest id) of each context no status policy
  covers. Not applicable is no check at all, so it never counts as passed.
- **Required** means the configuration's `isBlocking`. A status without a policy blocks nothing, so it is optional.
- **The summary** (`PullRequestRules.ChecksSummary`: the row's dot, and the phone app's badge) is the worst of the
  required ones only. With none required it comes from the optional ones, but a failure there is a warning, never
  failed. Optional failures are still named, in the row's tooltip and the line above the checks. The desktop pane says the required ones in its [attention
  box](pull-requests.md#above-the-tabs).
- **The line above the list** (`PullRequestPresenter.ChecksSummaryLine`) counts an expired check as expired whatever
  its old status said: it must be queued again before it counts. It adds the merge state from `mergeStatus`, and
  nothing while that is queued or unknown. Azure DevOps gives no time for the last merge check, so the line gives
  none.

## Where a check leads

A check that has somewhere to go is a link on the Overview's cursor (`PullRequestDetailViewModel.OverviewCursor`),
decided from what was already read.

- **A build policy** opens its run beside (`context.buildId`, an [assumed name](quirks.md#quirks-found), unless
  `context.isExpired`). A failed one then opens the run's first failed job, so the failure is one key away; when its
  tests failed, the Tests section instead. A run with no failed job shows the run itself, never a green job's log.
- That second step happens only if, once the run is read, its tab is still the one shown (`IItemOpener.IsShowing`),
  the same pull request is selected and no other check was opened meanwhile.
- **A status** links to its `targetUrl`, read by the one link parser (`ItemAddresses.Parse`). A run of a
  project the app works with opens beside. Any other http(s) address opens only in the browser, on a key or click, never read, and the
  token never goes with it (`MarkdownLinks.IsWeb`). Anything else (`javascript:`, `file:`, a relative path) stays
  plain text.
- **Everything else is plain text**; a build policy without a run says why in its tooltip
  (`PullRequestRules.NoRunReason`).
- A refresh keeps the cursor on the same check: by name, run and address, else by name and its place among the checks
  of that name (`CheckLink.Nth`: two build policies without a display name are both "Build").
- **Opening a check is logged by a fixed name**, never the check's own: a status's name is whatever the service that
  posted it chose.

## Why it failed, and its tests

- **The reason** (`RunFailure`): the run's first failed job, its first failed step and the first line of the first
  error, from the run's timeline; no log is downloaded. **The text comes from a build, so it is cleaned**
  (`RunFailure.Clean`): escape sequences, control characters and bidi marks go, one line stays, and it is cut.
- **Tests and coverage** (`CheckTests`): of a finished build check only, since a running one's results are partial.
  The passed and failed counts, the coverage (the lowest, when there are several), and the first failed tests' names.
- Both are read **for the selected pull request only**, one check after the other, kept on the row by run id, and
  never read again by a refresh unless the check has a new run.
- **Each read fails on its own**: the others still show and one line says which failed. A 404 on a timeline is
  remembered; any other failure is read again at the next selection. A 403 on the tests is a refusal named on the check's row (the token's scope) and not asked again until
  F5.
- **An early "none" is not final**: Azure DevOps publishes results some minutes after a build is marked finished, so
  an empty answer within `RunTestRules.PublishWindow` is asked again at the next selection, never by a poll. A 404 on
  the test runs is an error, since a build without tests answers an empty list; a 404 on the coverage summary means no
  coverage.

## A newer run than the check's

Azure DevOps keeps a build policy's evaluation on the run that satisfied it while the same pipeline runs again on the
pull request's merge ref, as a merge queue does. `NewerRuns` reads that ref's newest runs in one request, only for a
shown, active pull request with a build check whose run and pipeline are known, and only when it is in the merge
queue, a run list has shown a newer run, or one found earlier was still running. Once per snapshot of the row.

It is a second link under the check, with how that run went, called the merge queue's only when it carries the
profile's `mergeQueue.runTag`. **The check's state and the summary stay the policy's**:
that is what blocks completion. A check that passed over a day ago says its age. A failed read shows no line and is
tried again.

## Re-queue

`RequeueCheck`, key Q: queues a build validation again, through the action pipeline. Unverified against Azure DevOps
([Quirks](quirks.md#quirks-found)).

- **Offered** (`RequeueCheck.Check`) on a build check that failed or expired, with its evaluation id known, on an
  active pull request, drafts included. Not on one that runs, waits, passed or was just queued, and not on a status:
  the service that posts it runs it. A check cached before Re-queue existed has no evaluation id until the next
  refresh; its reason is worded so that it does not read as "not a build".
- **Q acts only on what is under the cursor**, with the Overview shown and the pane focused; in the list it is refused
  with a notice, in a text box, tree or diff it does nothing (`RequeueKeyTests`). The row's button is how an expired
  check is reached, which has no link. A palette entry carries the evaluation id, so a refresh that reorders the
  checks still asks about the same.
- **A pipeline that deploys**: when a stage of it deploys a target of the profile, the dialog has the deploy rules, on
  production with the environment's name typed ([Every way to production](ways-to-deploy.md#every-way-to-production)).
- **Confirm checks again** against the row's latest data and sends nothing when the check no longer qualifies.
- **The call is not idempotent**: a second one cancels the run the first may have started. So a timeout (408), a
  server error or no answer says that it is not known and to look first; any other 4xx, 429 included, says that it was
  not re-queued (`RequeueCheck.Failure`, by `AdoApiException.WriteMayHaveArrived`). It is never sent twice by itself.
  Any success status is a success; the answer is not read.
- Once sent the check says "queued again" and is not offered while refreshes still show the same old run (one may have
  been on its way), until it moves on or `PullRequestRowViewModel.QueuedAgainGuard` has passed.
- The log has only the action's fixed name and the failure's facts, never the check's name or the server's words.

## Make optional

**Make optional…** on a check tells auto-complete not to wait for a policy that does not block (`MakeCheckOptional`).

- **Offered** when an active, published pull request has auto-complete set, the evaluation is of an enabled,
  applicable and **explicitly** non-blocking policy that has yet to pass, and its configuration id is not in an
  **explicit** ignore list. An omitted or null list leaves the action off, since what is ignored is then unknown; an
  empty list ignores nothing. The configuration id is not Re-queue's evaluation id.
- Reviewer, comment, merge strategy and queue policies get a row here too when they are what auto-complete waits for.
  They stay out of the summaries, and the row goes once auto-complete no longer waits.
- When a policy may be waiting and the list omitted the ignore list, the selected pull request reads its options by
  id, in the same request that reads a cut description.
- **Before the `PATCH` the pull request is read by id again** and its state, target, auto-complete identity and
  options are compared with the preview, and the policy with the pane's latest evaluation. The request keeps the
  ignore ids and options that were there and leaves out the auto-complete identity and merge options. The dialog warns
  that Azure DevOps may complete the pull request at once. An edit between that read and the `PATCH` can still be lost
  ([Quirks](quirks.md#quirks-found)).
- Set auto-complete carries an existing ignore list forward.

## What must change together

- **A check or its link**: `PullRequestRules.Checks`, `CheckSnapshot`, `BuildContext` (reads the evaluation's raw
  context and never fails), `CheckRow`, `CheckLinks`, `PullRequestChecks`, the run tab's `open-failed-job` and
  `show-tests`, the Checks template in `PullRequestDetailView.axaml`, `CheckLinksTests`, `CheckClickTests`.
- **The summary**: `PullRequestRules.ChecksSummary` and `OptionalFailed`, `PullRequestPresenter.ChecksBadge` and
  `ToolTip`.
- **Re-queue**: `RequeueCheckTests`, `RequeueKeyTests`, `LogSafetyTests`, and the fixtures' answer for the `PATCH`.
- `PullRequestDetailView` lists a check's parts in `CheckEntry`; a new line under a check is a property there.
