# Deployments and Releases guide

The Deployments core and page, Deploy / Redeploy / Roll back, the release rules and the Releases page.
Deploying a branch, and the guards every way to production shares, are in [Ways to deploy](ways-to-deploy.md).
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. Every `--action` name it mentions is also in the [arguments table](running-and-screenshots.md#fixture-mode-and-app-arguments).

## Deployments and Releases

Two pages: **Deployments** (rail, after Pipelines; the state of each environment of each app, with Deploy, Redeploy and
Roll back) and **Releases** (rail, after Sprints; each relevant sprint's version and its tags per environment). Both exist
only when the connection's profile has their sections, and are otherwise absent from the rail, the palette and `--view`,
not empty.

What they are made of, each in its own section (without a view: in [Core](core.md)):

- **The profile**: the `environments`, `deployments` and `versioning` sections and the `release` fields, read and
  checked, kept with the connection and shown in Settings (see [Secrets, connection and profiles](platform.md#secrets-connection-and-profiles)), and
  `PageDefinition.IsAvailable` (see [Shell](shell-and-panes.md#shell)).
- **The client calls** (see [Deployments and Releases client](platform.md#deployments-and-releases-client)).
- **The Deployments core** (`Features/Deployments/`, `DeploymentLists`: each deploy target's state) and **the release
  rules** (`Features/Releases/`, `ReleaseLists`: versions, dates, sprint→version, a line's releases, a version's
  contents, "does A contain B"). One version parser serves both slices: `Shared/Profiles/VersionNumber` and
  `VersionNames` (`TryParseTag`, `FromRef`, `TagOfRef`, the release branch); the Deploy dialog's `DeployVersion(Name,
  Version)` is only a choice value. `ReleaseAttempts` turns the core's `TargetDeployments` into the Releases page's
  `EnvironmentAttempt`s.
- **The Deployments page** (`DeploymentsFeature`): the approvals waiting for me above the targets, the detail pane's
  links opened beside, a deploy stopped by a rejected approval called "rejected", and home's newer-run warning taken from
  the targets; with **Deploy, Redeploy and Roll back**, their dry run and production rules, over the
  two-phase action shape in `Shared/Actions/` (`ActionForm`, see [Actions](actions.md#actions)).
- **The Releases page** (`ReleasesFeature`, `IsAvailable` on `HasVersioning`).
- **Which environment a work item is on** (see [Environments of a work item](work-items-sprints.md#environments-of-a-work-item) under [Work items](work-items-sprints.md#work-items)): the profile's
  `environments[].workItemField` fields as badges on the rows, and an Environments section in the work item pane that
  checks the item's merged pull requests and commits against what runs on each environment (`DeploymentLists`,
  `ReleaseLists`, `CommitAncestry`).

Not done: gallery sections for the
deploy target row and the release row (both are swept by layout tests and shown on the committed page pictures).

### Deployments core

`Features/Deployments/`, no Avalonia types: `DeploymentLists` (the per-connection data), `LoadDeployments` (what it
reads), `DeploymentRules` (the target rules), the cached models (`DeploymentList`,
`DeployRunSnapshot`, `DeployStageSnapshot`, `SourceRunSnapshot`, `DeploymentsJsonContext`), the models a page binds to
(`TargetDeployments`, `Deployment`, `SupersededDeployment`, `UnknownRun`, `RollbackPolicy`); a version is a
`Shared/Profiles/VersionNumber` read by `VersionNames`. Public contract for steps 4, 5, 7 and 8: `DeploymentLists`
(`Acquire`, `Peek`, `Targets`, `Target(key)`, `TargetsChanged`), `TargetDeployments`, `Deployment` and
`DeploymentRules`. It reads the Pipelines slice's public
`TimelineIndex`, `RunState` and `PipelineRunRules.Map`. Everything comes from `ActiveConnection.Profile`: apps,
environments, pipelines, stages, run tags, parameters; nothing is hardcoded.

- **Data**: one `SyncSource` (`DeploymentLists`, visible 30 s, background 5 min, key `deployments/{projectId}`), shared
  per connection through `ConnectionShared<DeploymentLists>`. The value cached is what was read (`DeploymentList`: the
  runs, each with its stages and their states, and the redeploy sources), never the target states: those are worked out
  on every apply (`DeploymentRules.StateOfAll`), so a rule change applies to a cached list at once. A connection without
  targets (`HasDeployments` false) reads nothing: `LoadDeployments.RunAsync` returns `DeploymentList.Empty` without a
  request.
- **Keep what cannot change**: a completed run's stages are kept while its `lastChangedDate` and finish time are the same
  and the previous list's `Version` equals `DeploymentList.CurrentVersion` (3: each run's stages with their state, a
  waiting stage's approval id, a failed stage's `StoppedBy` and `CheckUnread`, and what is known of the attempts before a rerun;
  2 had none of those) and none of its stages has `CheckUnread`; a run not completed is read every time; a redeploy's source run is kept for good. A list
  of another version is not shown (the targets show empty until the refresh) and nothing of it is kept but `Running`,
  `ReadUntil` and `Missed`.
- **What runs now** is kept by its run, and may be not known: [What is known to run now](ways-to-deploy.md#what-is-known-to-run-now).
- **Failures**: a failed runs list fails the refresh (the old list stays, `Error` says why); a failed timeline leaves
  that run's deployment unknown (`DeployRunSnapshot.TimelineError`, listed as `TargetDeployments.UnknownRuns` on each
  target it counts for) and the next refresh reads it again; a failed source read labels the redeploy "redeploy of 9071"
  until the next refresh tries again; an approval that stopped a stage and could not be read leaves the stage plain
  failed (`CheckUnread`, never "rejected" without knowing it) and its run is read again at the next refresh.

| What | Endpoint | Notes |
|---|---|---|
| A run tag's runs | `GET {project}/_apis/build/builds?definitions={ids}&tagFilters={tag}&queryOrder=queueTimeDescending&$top={n}` | one per run tag (ignoring case): the pipelines of every target with that tag, `$top` the most `runs` any of them asks for |
| An untagged pipeline's runs | the same without `tagFilters`, `definitions={id}` | one per pipeline of the untagged targets |
| Runs waiting for an approval | `GET {project}/_apis/pipelines/approvals?$top=100&$expand=steps` then `GET {project}/_apis/build/builds?buildIds={ids}` | the project's pending approvals (`ApprovalRules.ListTop`), then in one the runs of the targets' pipelines they wait in that no list found (`LoadDeployments.WaitingRunIds`; none: no second call); a failure of either leaves those runs out and fails nothing (`IsPartial` says so) |
| Timelines | `GET {project}/_apis/build/builds/{id}/timeline` | each run that counts for a target (pipeline, `when`); kept as above; 6 at a time (`RequestGate`) |
| Redeploy sources | `GET {project}/_apis/build/builds?buildIds={ids}` | one call for the sources no list found and no earlier refresh read |
| Stopping approvals | `GET {project}/_apis/pipelines/approvals/{id}` | `7.1`; each approval check (`Checkpoint.Approval`) that did not pass on a failed target stage of a timeline just read (`DeploymentRules.ApprovalChecksToRead`), through the same gate; kept with the stage |
| An attempt before a rerun | `GET {project}/_apis/build/builds/{id}/timeline/{timelineId}` | only while what a target runs is not known without it: [A stage that was run again](ways-to-deploy.md#a-stage-that-was-run-again) |
| What runs now, and runs on their way | the same by-id call as the runs waiting for an approval | the ids of `Running` and the runs last seen on their way (`DeploymentOverlay.IsOnItsWay`) that no list found; at most 1 by-id call for all three |
| Unfinished runs | `GET {project}/_apis/build/builds?definitions={ids}&statusFilter=notStarted,inProgress&queryOrder=queueTimeDescending&$top=50` | every target's pipelines, without a tag filter, merged with the lists by id; a refusal leaves the tagged lists and reads the ones found before by id (see [quirks](quirks.md)) |
| A run sent from here | `GET {project}/_apis/build/builds/{id}` | only while no list holds it (`StartedRuns.Sent`), one each; 404 drops it |

### Shown before a read says it

A pipeline tags a run from its first stage, so a tagged list does not hold a just-queued run. Three things fill the gap
(`StartedRuns`, one per organisation and project in `ActiveConnection.Memory`, kept while the app runs, also through an
applied profile and Clear stored lists; `DeploymentOverlay`, pure rules applied on every apply, never to the cached list):

- **A run sent from here** (Deploy, Redeploy, an app's own deploy): from the answer and the dialog's choices, the targets
  of the chosen environments that the run `Counts` for show it as queued at once (`QueuedRunForm`, then
  `DeploymentLists.ShowStarted`, which does nothing before the first list). Once a list or the by-id read holds it, that
  read is shown, its parameters laid over the sent ones (Azure DevOps may leave out what equals a default); an empty
  timeline still queues the chosen environments' stages. A stage it has not reached on an environment that was not chosen
  does not count. Dropped when the run has finished or was cancelled, or on 404. Only an answer from Azure DevOps counts
  as sent: a sign-in page (203) is none.
- **A rollback** queues the target's stage of that run (attempt + 1) until a read that started after the send
  (`ReadMarks`) shows the new attempt; that read is then shown, and the entry goes when the attempt finished (or after 20
  minutes without it).
- **Another person's run** with none of the targets' run tags, a run of `refs/pull/…` and a timeline that could not be read:
  a stage counts only when it was reached, or when the run says where it goes. The rules are in [A run started
  elsewhere](ways-to-deploy.md#a-run-started-elsewhere).

A deployment asked for on purpose (a rerun stage, or a run sent from here to that target's environment:
`Deployment.IsOnPurpose`) stays incoming also when what runs now is newer (a deploy of an older version). One waiting for
approval keeps the approval's warning; when what supersedes it is the same version, the warning says another run of that
version and that approving deploys the same one. While a run sent from here is unfinished and a page shows the list, it is
read every 15 s, for at most 20 minutes after the send (`SyncSource.Hurry`); hidden windows, pages not shown and the rate
limit are as always. A refused read of the unfinished runs keeps those the last one found, read by id in one call.

An answered approval shows here at once too (`DeploymentOverlay.WithAnswers`, see
[Deploy approvals](deploy-approvals.md)).

Requests with `fixtures/default` (`RequestCountTests.The_deploy_targets_take_31_requests_then_14`): 31 the first time (5
lists for 9 targets, the unfinished runs, the pending approvals, 1 run by id they name (the hotfix 9129), 19 timelines, 1 source, 3 stopping
approvals: a124 timed out, a125 and a123 rejected), then 14 (the 5 lists, the unfinished runs, the pending approvals, 9129 by id and
the 6 runs not completed). A run sent from here costs one more per refresh while no list holds it. In
general: one list per run tag and per untagged pipeline, the pending approvals and 0 or 1 call for the runs they wait
in, then one timeline per counting run not kept (and one per approval that stopped a target stage of it), then 0 or 1
for the sources. A realistic team takes about 75
the first time (mostly timelines) and 8 to 11 a refresh; `runs` per target is the knob. With
the approvals' list running, what both read is [read once](deploy-approvals.md#what-is-read-and-when).

Rules (`DeploymentRules`), each a pure function tested in `DeploymentRulesTests`:

- **A stage's state** (`StateOf`, `Stages`): completed and succeeded (with or without issues) is succeeded; failed is
  failed (an approval that timed out or was rejected too); cancelled or abandoned is canceled; any other completed result
  (skipped) is not run; a stage not completed in a completed run is not run; otherwise an in-progress
  `Checkpoint.Approval` of the stage (found through `TimelineIndex.ChecksOf`) makes it waiting (with the approval's id),
  an in-progress stage running, anything else queued.
- **Which runs count** (`Counts`): a run of one of the target's pipelines meeting its `when`. The run tag is **not** a
  condition: it only finds runs (the list per tag), and a run found by any target's tag, any untagged pipeline's list or
  a pending approval counts for every target whose pipelines and `when` it meets (a Release run tagged only "Test" while it
  waits there counts at Prod, queued until its Prod stage runs). Why: a run tags itself from a job inside the stage
  (see [Quirks found](quirks.md#quirks-found)), so a run waiting at or failing before a stage has not its tag yet. It also meets
  its `when` (`MeetsWhen`): `when` is one map (every parameter must match, `MeetsAll`) or a list of maps, the
  alternatives (any one group must match whole; an empty list matches nothing, and the reader refuses it); each
  parameter's value as queued, else the default for the run's own pipeline (`DeploymentSettings.DefaultsFor`: its
  `pipelineParameterDefaults` entry, then `parameterDefaults` for the names it does not set), ignoring case; neither
  known: not met. A run deployed the target when its timeline has a stage with the target's
  identifier (ignoring case) that ran (anything but not run): one **deployment**, timed by the stage's finish, else start,
  else the run's queue time.
- **Label and version**: the tag's name when the run ran from `refs/tags/…` (`v2.8.0`), its version when it matches
  `versioning.tag` (`VersionNames.FromRef`: case counts and no leading zeros, as for the Releases page's tags); else `branch @ 1a2b3c4` (7 characters), the branch alone without a commit.
  A run of the profile's redeploy pipeline deployed its `sourceRunParameter` run's artifacts again, so it takes that run's
  label and version (`DeploymentRules.SourceRunOf`; `Deployment.RedeployOf`).
- **Newer** (`IsNewer`): a higher version; with equal versions, or when either has none, the run queued later (the higher
  id on equal times).
- **Per target** (`StateOf`, a `TargetDeployments`): `Now` (a `RunsNow`) is the newest successful deployment by time (a rollback, a
  rerun finishing last, counts), or why it is not known; incoming the running, queued and waiting deployments no successful one is newer than,
  newest queued first; failed the newest finished deployment when it failed or was cancelled; the history the successful
  ones, newest first, one per run; superseded the in-flight deployments a newer success supersedes (left out of
  incoming), and each waiting one that a newer in-flight one supersedes (`SupersededBy`, still incoming: approving it
  is pointless). Of the newer ones, a newer success wins (the deployment approving would overwrite), else the newer
  running, then waiting, then queued, then the highest version and the latest queue time; "newer" is `IsNewer` (both
  versions read and different: the higher; else the later queue time).
- **A part-only run** (`OnlyParts`): a run of the profile's deploy or redeploy pipeline that left out a part the profile
  ticks by default (its part parameter as queued, else the defaults for the run's pipeline, else the part's `default`,
  else on) and deployed at least one: `Deployment.OnlyParts` and `PartsNote` ("API only", "Docs site only"). The parts are
  those of the run's mode when one can be told (`ModeOf`: the first mode that sets parameters, all of which the run had,
  and whose ref is the run's (`DeploymentRules.DeploysFrom`): a tag for a mode that offers versions, a branch its
  patterns allow for one that offers branches, the same branch otherwise; then `DeploySettings.PartsOf`: the mode's
  own `parts`, else `deploy.parts`), else `deploy.parts`; for a redeploy pipeline (the root's or an app's,
  `RedeployFor(pipeline)`), that redeploy's parts.
- **Shared stages and rollback**: `SharesStageWith` lists the other targets on the same stage identifier
  of a same pipeline; `RollbackOf` is refused with `rollback: false`, allowed with `true`, and left out refused when the
  stage is shared (`RollbackPolicy`).
- **Approvals**: `SupersededApproval(targets, approvalId)` gives what supersedes the deployment waiting for
  an approval, by these rules, and `ApprovalVerdictOf(targets, approvalId)` puts it as the approvals' `NewerRunSnapshot`:
  null when no target waits for that approval (the pipeline's own rule stands), else the newer run or none. See
  "Deployments page" for how home and the page use it.
- **What stopped a failed stage** (`StoppedBy`, `DeployStop`): read as the Pipelines slice reads it
  (`PipelineRunRules.FailedChecks` and `StoppedBy`, its public contract): a rejected approval is `Rejected`, a timed-out
  one `TimedOut`, another check `CheckFailed`; `Deployment.IsRejected`. The page calls the first "rejected" in the
  neutral tone (a decision, not a fault), the others in the waiting tone, and a plain failure "failed".

`fixtures/default/deployments/` (invented; the timelines of 9124, 9125 and 9130 to 9132 are the Pipelines slice's own)
answers the nine targets at the clock: orders-api Test current v2.7.1 (9119), v2.8.0 waiting for approval a131 (9131),
failed `main @ 6d7e8f9` (9124), a redeploy of v2.6.1 (9112 of 9071, read by id) in the history, and a docs-only run
(9126, `deployApi: false`, `includeDocs: true`) that counts only for "orders-api docs" (which shares `deploy_test` and
has `rollback: false`, and shows "Docs site only"); Prod current v2.7.1, the hotfix v2.7.2 (9129, `deployWeb: false`:
"API only") waiting for approval a129 and tagged only "Hotfix", so found only through the pending approvals and read by
id, v2.8.0 queued (9131, tagged only "Test"), v2.7.1 of 9115 waiting for a115 and superseded by the current 9119 (9115
found by the Test tag), `main @ 3c4d5e6` rejected (9123, approval a123), and in its history the hotfix v2.6.4 (9134,
29 Nov, tagged "Hotfix" and "Prod", `deploy_demo` skipped; `timeline-9134.json`), which went to Prod straight from v2.6.2,
so the Releases page shows v2.6.3 skipped there; Demo current v2.7.0, failed v2.7.1, with
9129, 9115 and 9131 queued; web Test current 9132, 9133 deploying; web Prod current 9118, 9132 and 9130 waiting (9132
superseded by 9133 on its way, 9130 by 9132) and 9125 rejected (failed); web Demo current 9105, failed 9118; search-indexer
(its own pipeline, 54, `deployments.appDeploys`; source `branch`, no run tag: its own list, `runs-search-indexer.json`)
Test current 9161 (`main @ 4b5c6d7`, its Prod stage skipped), 9160 before it, and Prod current 9160. The profile also
shows the newer forms without changing what the older fixtures answer: the docs target's `when` is two alternatives
(`includeDocs: true`, or `environment: Docs`, which no run has), pipeline 53 has its own default (`deployWeb: false`, the
part's own default there too) and the Docs mode has its own parts (one, "API reference"). Their manifest lines are one block at the end of the manifest; they name more
parameters than the approvals' newer-run entries, which they never match. For the Deployments page's links beside, there is each
deploy run by id (`buildIds={id}`, answered by the list file that holds it: the tab keeps the run with its id) and
approval a131 by id.

What must change together: what a cached run or stage holds or means (`DeployRunSnapshot`, `DeployStageSnapshot`,
`DeploymentRules.Stages`): bump `DeploymentList.CurrentVersion` and say what the new number means; a rule:
`DeploymentRules` and `DeploymentRulesTests` (and `LoadDeploymentsTests` when the fixtures' states change); what is read:
`LoadDeployments` (`Queries`), the fixtures' manifest block and `RequestCountTests`; a profile field the rules read:
`DeploymentSettings.cs` and the rules' tests; the version pattern: `Shared/Profiles/VersionNames` and `VersionNamesTests`
(the Releases slice reads it too).

- **Stages seen** (`DeploymentStagesSeen`, a public contract for Settings › Team profile): the stage identifiers and names
  the stored deploy runs had (`deployments/{projectId}` in the snapshot store), one per pipeline and identifier, read with
  no request; the Deployments form offers them as a target's Stage. Empty until the Deployments page has read once.

What must change together: a profile field: its record in `Profile.cs` or `DeploymentSettings.cs`, `ProfileValidation`
(and its error test in `DeploymentProfileTests`), `Profile.ConnectionProfile` when the kept form differs,
`profiles/example.profile.json`, `fixtures/default/manifest.json`'s connection, the field list above, and
`SettingsStoreTests` when it is kept; a `deployments` field also needs its place in Settings › Team profile's Deployments
form (`DeploymentsForm.cs` or `DeployForms.cs`, the property table in
[Settings › Team profile](home-connect-settings.md#settings--team-profile), and `DeploymentsFormTests`' `Full` sample). A new kept section: `ConnectionProfile`, `SavedConnection` (an optional parameter
at the end, so older files read), `FixtureConnection`, `ConnectionProfileText` and Settings' connection block.

### Deployments page

The "Deployments" page (key `deployments`, `Icon.Deployment`, on the rail after Pipelines, `RequiresConnection`;
`DeploymentsFeature`, `DeploymentsViewModel`, `DeploymentsView`) shows the state of each environment of each app, with the
approvals waiting for me above. It exists only while `DeploymentsFeature.IsAvailable` (`ConnectionProfile.HasDeployments`):
otherwise it is absent from the rail, the palette and `--view` (see [Shell](shell-and-panes.md#shell)). It is built from the shared list pieces
(`PageToolbar`, `ErrorBanner`, `ListPaneSplitter` with the shared width, `ListSelection`, `PaneFrame`s, the key router
with the right-click menu and Copy id / Copy link, `PaneFooter`, the side pane: an `IPanePage`).

- **Approvals first**: the Pipelines slice's `ApprovalPanel` and `ApprovalGroups`: "Waiting for you" and the closed
  "Waiting for others" (see [Deploy approvals](deploy-approvals.md)), with A and X and the approval pane. One selection across the page (as home's): the first
  row until the user picks one; j/k go from the approvals into the targets (`RowSelection.Move`).
- **Targets**: one group per app (`DeploymentAppGroup`, the profile's order), each target a [card](deployment-cards.md) or, in a
  narrow list, a row in the profile's order (`DeploymentTargetRow`, `DeploymentTargetRowViewModel`, one line, 32 px): a status dot (failed when the
  last finished deployment failed; running or waiting while one is incoming; succeeded with a current one), the
  environment as a `Badge`, the current label (mono; "not known" muted) with the current run's part note when it
  left parts out ("Docs site only", muted small), then at the right the incoming badge ("↑ v2.8.0 waiting", "↑ v2.7.2
  deploying", "↑ v2.8.0 may go to Prod" when that is not sure, "↑ v2.7.2 waiting · API only" for a part-only run, "+1" for more), the last attempt that did not deploy ("failed v2.7.1",
  "rejected main @ 9a3b7d8" neutral, "approval timed out …" and "check failed …" in the waiting tone, "cancelled …"
  neutral), "N superseded" and the age of the current deployment. Narrow, they give way in this order: the part note goes,
  then superseded, the failed badge then the incoming badge go compact ("Rejected", "↑ v2.8.0"), then the label trims; the dot, the
  environment and the age stay (`DeploymentTargetRowLayoutTests`, 1600 to 300 px with every fixture target).
- **Environment colour** (decided): the profile's `colour` decides, whatever the environment is called
  (`EnvironmentTone`). Orange `#E07B39`, green `#3FA34D`, teal `#2BA39A` and slate `#64748B` are a badge in that
  `Environment.*` tone, which reaches AA in both themes; any other colour is a neutral badge with a `ColourDot` before
  it, so a colour from data never colours text (the rule for work item colours); no colour is a neutral badge.
- **Filter** (in memory): one text box (`/` or Ctrl+F; Esc goes back to the row) matching every word in the app, the
  environment and the current, incoming and failed labels; a filter that hides the selected target selects the first
  target shown, and one that hides every target says "No deploy target matches the filter.". The approvals are not
  filtered.
- **Detail pane** (`DeploymentTargetDetailViewModel`, `DeploymentTargetDetailView`): the app and environment, the current
  deployment ("deployed 11 Dec 16:02 · who · redeploy of 9071 · API only"); the box (`Attention`): one line per waiting
  deployment that a newer one supersedes (`SupersededLines`, the approval's warning words: "Approve that one instead"), then
  the last attempt when it did not deploy, with its run as a button when it comes first; the buttons; the facts: where it comes from
  (`SourceLine`: the stage, pipelines and run tag), whether a rollback is offered, the shared-stage note; then its links in reading order (one `LinkCursor`): Current, Incoming (each run,
  then the approval it waits for), Last attempt that did not deploy, Superseded (those a newer success supersedes; the
  waiting ones show among the incoming, "superseded by v2.8.0, waiting"), History; last the runs whose timeline could not be read. A run is `pipelinerun:<id>` and an approval `approval:<guid>`: a click
  or Enter opens it beside, Ctrl+click or Shift+Enter the run's results page in the browser.
- **A target whose pipeline has no stages** (its `stage` is Azure DevOps's implicit `__default`; see
  [the implicit stage](pipelines.md#stages)): the app never prints that name and says "the
  pipeline's jobs" (`DeploymentPresenter.IsImplicitStage`): the source line ("The jobs of pipeline 61 (no
  stages) · runs found by the tag Test"), the empty line, the shared-stage note, the rollback line, Roll back's check,
  dialog, warning, facts and sending line. The one place it still appears is the request itself: Roll back's preview
  shows the request as it is sent, to `stages/__default`. `ImplicitStageTargetTests`.
- **Actions** (`DeploymentActions`, `OpenDeployTarget`): O opens the current deployment's run in the browser; Copy id
  copies the current label (what people say is deployed: `v2.7.1`), Copy link the current run's address; each is off
  with a reason when nothing is deployed. All three are in More. Deploy…, Redeploy… and Roll back… (see [Deploy, Redeploy and Roll back](#deploy-redeploy-and-roll-back)) are the buttons, with a line
  per action that is off saying why. The kind is `DeploymentsKeyboard.Kind` ("deploy target", O only: the three have no
  key, see below); A and X on a target are refused with the router's notice.
- **Palette**: on this page only (`AddPageCommands`) "Deployments: filter by app, environment or version" and, while
  filtered, "clear the filter"; on a target's detail view model (`AddSubjectCommands`) its actions and "Deploy target:
  open … beside" for each link. Approvals keep their own.
- **Data**: the page leases `DeploymentLists` only while it is shown (released in `OnHidden`, so it never polls in the
  background) and `ApprovalLists` for its life, as home does. Requests with `fixtures/default`
  (`RequestCountTests.The_deployments_page_takes_its_two_lists_and_nothing_once_hidden`): 43 when first shown (the
  targets' 31, the approvals' 11, who I am once), 21 per refresh (14 and 7).
- **Decision 10, the newer-run warning** (`IApprovalTargets` in the Pipelines slice, implemented by
  `DeploymentApprovalTargets`): the Pipelines slice must not read the Deployments slice, and Deployments already reads
  Pipelines (`TimelineIndex`, `RunState`, `PipelineRunRules`), so the contract points that way: `ApprovalLists.UseTargets`
  takes an `IApprovalTargets` and `ApprovalRules.WithTargets` lets it decide an approval's `Newer` when it knows the
  approval (a target waits for it): the newer deployment of the same target, or none; an approval no target knows keeps
  `ApprovalRules.Newer`. Where both apply the targets' verdict wins: it knows versions, redeploys across pipelines and
  runs the pipeline's rule never sees (found by another tag or through an approval), and it says a newer run that has
  not reached the stage yet (`NewerRunProgress.Queued`), which the pipeline's rule leaves out. The two agree on the order
  (a success over one in flight, running over waiting); the verdict brings its own warning (`NewerRunSnapshot.Warning`,
  `DeploymentRules.SupersededWarning`) naming the target and both versions: "Prod runs v2.7.1 (deployed …, run 9119).
  Approving deploys v2.7.1 over it." or "v2.8.0 also waits for approval at Prod (run 9131). Approve that one instead,
  unless this one must go first.". The cached `ApprovalList` stays what was read. On the Deployments page the targets are the
  page's own lease. On home (`MyWorkViewModel.ApprovalTargets`) a connection with deploy targets leases `DeploymentLists`
  only while an approval waits for me (`IsNeeded`), so home costs nothing more when none waits; when one waits, home
  reads the targets too (31 the first time, 14 per refresh while shown, every 5 minutes otherwise), and until they are read
  the pipeline's rule shows. `ApprovalRulesTests` checks both ways, `LoadDeploymentsTests` the verdicts on the fixture.
- `--view deployments`; `--action select-target[:<app>/<environment>]`, `select-approval`, `select-superseded-approval`,
  `filter:<text>`, `clear-filters`, then `open`, `copy-id`, `copy-link`, `focus:detail`, `next-link`, `open-link`.

### Deploy, Redeploy and Roll back

The three writes of the Deployments page, one file each (`DeployToTarget`,
`RedeployTarget`, `RollBackTarget`) over `DeploymentActionRules` (when each applies, the bodies, the versions, the
sources), the [plan](ways-to-deploy.md#the-plan-of-a-deployment) (what is said and checked) and `DeploymentForm` (the form's choices, `FormChoiceGroup` and `FormPart`, drawn by `DeploymentFormView`). The
forms that queue a run (`DeployForm`, `AppDeployForm`, `RedeployForm`) derive from `QueuedRunForm`: the request, the dry
run, the send and the run shown on its targets at once are there alone; Roll back reruns a stage and has its own send. Each
is a two-phase action (`ActionForm`, see [Actions](actions.md#actions)): a dialog of choices, a dry run where Azure DevOps has one, then the
send. Nothing in the profile is assumed beyond what it declares: modes, parameters, parts, environments and pipelines are
the profile's, and a template parameter the profile does not name is never sent.

- **Where**: buttons Deploy…, Redeploy… and Roll back… in the target's detail pane (`ActionButton`, off with the reason
  as tooltip and as a line under them), the palette ("Deploy target: deploy…", "redeploy…", "roll back…" on the target's
  detail view model) and `--action deploy`, `redeploy`, `roll-back`. **No key** (on purpose): each opens a dialog that
  queues a deploy, and one stray key should not start that; nothing in the key
  table changes.
- **Deploy** (`DeployToTarget.Check`): off without `deployments.deploy` ("The profile has no deployments.deploy section,
  …"), when the deploy pipeline is not one of the target's pipelines ("The profile's deploy pipeline (51) is not one of
  web/Prod's pipelines (50), so Deploy does not deploy it.": the fixture's web targets) and when no mode deploys to the
  target's environment ("No deploy mode of the profile deploys to Demo."). The dialog: **Mode** (the profile's modes that
  list the target's environment, or list none; the first is chosen), **Version** (tag modes only; for branches see
  [Deploy from a branch](ways-to-deploy.md#deploy-from-a-branch); the versioned
  repository's tags, read through the Releases slice's `ReleaseLists` (`DeployVersions`), with the versions the targets'
  deployments carry, newest first, each with "now on Test, Prod"; the newest is chosen), the **parts** (checkboxes, each
  ticked as the target's `when` says, else as its `default`, else ticked; with `when` alternatives every part reads the
  same one, the first the chosen mode's own parameters do not contradict (`DeploymentActionRules.GroupFor`), so the
  ticks together describe a run that counts for the target; when the run as chosen would not count there (it meets no
  alternative, the deploy pipeline's defaults filling what it leaves out), the first fact says so
  (`DeployPlan.NotCountedNote`: "This run would not count for orders-api docs on Test: …"); with none ticked the dialog says "Tick at least
  one part to deploy: …" and Check and Confirm stay off, `DeploymentActionRules.DeploysNoPart`: a part the mode's own
  parameters set counts by the mode's value, not its checkbox; a profile with no parts deploys whatever the pipeline
  does), and the facts: per environment the mode
  deploys, in promotion order, what runs there now and what replaces it ("Prod (production): v2.7.1 (run 9119) →
  v2.8.0"), that each stage's checks and approvals still apply, and who Azure DevOps records as the requester (the
  token's user). It warns when the version is older than what an environment runs (and turns the dialog to the danger
  style), when a deployment is in flight on the target, and when a tag is not its line's newest patch. A mode's ref is
  `tag` (the version's `refs/tags/…`), `branch`, `any` or a full `refs/…`; anything else
  refuses with a reason. The body (`PipelinesClient.RunBody`): `resources.repositories.self.refName` and `templateParameters`: the mode's parameters,
  then each part not already named (`"true"`/`"false"`).
- **Parts per mode**: a mode with `parts` shows those (`[]`: none, and then nothing-ticked never applies), one without
  shows `deploy.parts` (`DeploySettings.PartsOf`). Changing the mode rebuilds the checkboxes: a part the user ticked or
  unticked keeps that tick by parameter across changes, also through a mode that does not show it; an untouched part
  starts at the chosen mode's own default (`DeploymentActionRules.PartsOf`), and "Tick at least one part" applies to the chosen
  mode's parts.
- **An app with its own pipeline** (`deployments.appDeploys`, `AppDeploySettings`): for a target whose app has an entry
  covering its environment (`DeploymentSettings.AppDeployOf`: the entry's `environments`, or left out every environment
  the app has a target on), Deploy queues that pipeline **as it is**: no ref (Azure DevOps runs the pipeline's default
  branch) and no template parameters, body `{}` (`PipelinesClient.PlainRunBody`), its dry run `{"previewRun":true}`. The
  entry wins over `deployments.deploy` for those targets, and the profile is refused when a deploy mode offered on
  another of the app's environments (through the shared deploy pipeline) also deploys one the entry lists: one run of the
  shared pipeline would deploy the app there past its own pipeline ("… deploys web on Prod with its own pipeline, but
  the deploy mode "Release" deploys Test and Prod in one run of the shared pipeline: …"; give the own pipeline the other
  environment too, or leave that environment out of the mode). A redeploy run is read by its pipeline
  (`DeploymentSettings.RedeployFor`), so the profile is refused when an entry's `redeploy` and the root's (or an earlier
  entry's) name one pipeline with other parameter names. `DeployCheck`: off when the entry's pipeline is not one of the
  target's ("The profile deploys search-indexer with its own pipeline (60, deployments.appDeploys), which is not one of
  …"); an app with an entry for other environments only uses `deployments.deploy` elsewhere. The dialog
  (`AppDeployForm`) has no mode, version or parts: it says what it queues ("Queues search-indexer Deploy as it is: no
  ref, …"), per environment the entry deploys what runs there now ("Prod (production): main @ 2e3f4a5 (run 9160) → what
  the pipeline's default branch has now"), that approvals still apply and the requester, warns when a deployment is in
  flight, and keeps the dry-run gate and production rules (Enter never confirms when an environment it deploys is
  production; no name to type, as there is no older version to choose). Opening it reads no version tags. **Redeploy**
  for such a target uses only the entry's own `redeploy` (`DeploymentActionRules.RedeployOf`); without one it is off
  ("The profile deploys search-indexer with its own pipeline and gives it no redeploy (its deployments.appDeploys entry
  has none), …"). **Roll back** works as for any target. A run of the entry's redeploy pipeline is labelled from its
  source run as the root's is (`RedeployFor(pipeline)`).
- **Redeploy** (`RedeployTarget.Check`): off without `deployments.redeploy`, when the redeploy pipeline is not one of the
  target's, and when no deployment to the target in the runs read succeeded. **Source**: the target's history, one entry
  per source run (a redeploy counts as the run it redeployed), the current one chosen. **Parts**: the profile's
  `redeploy.parts`, ticked unless their `default` is false; at least one must be ticked, and a part the source run had
  off (its parameter as queued, else `parameterDefaults`) is refused ("Web was off in run 9126 (deployWeb: false), so it
  built nothing to deploy again. Untick it."); a source whose parameters were not read (a redeploy's source, read by id
  without them) warns instead. The body: `environmentParameter` = the target's environment, `sourceRunParameter` = the
  run's id, then the parts; queued at `refs/heads/{versioning.mainBranch}` (`main` without it): the profile names no ref
  for the redeploy pipeline (an assumption, in [Quirks found](quirks.md#quirks-found)). Any source other than the newest
  deployment to the target is older (`DeploymentActionRules.IsOlderSource`, with or without versions): it warns ("… is
  not the newest run deployed to Prod: v2.7.1 (run 9119) is. …"), turns the dialog to the danger style and, on
  production, needs the environment's name typed. A source need not carry the target's run tag (the tag only finds runs).
- **Roll back** (`RollBackTarget.Check`): off with `rollback: false` ("The profile says rollback: false for
  orders-api docs/Test."), when the stage is shared and the profile does not say `rollback: true` ("orders-api/Test
  shares its stage deploy_test with orders-api docs/Test: a rollback would take them back too, …"), and with no earlier
  successful deployment. **Run**: the target's history without the current run, **no default**. A run that
  has not finished is refused. It sends Stages - Update on the target's stage of that run, `{"state":"retry",
  "forceRetryAllJobs":true,"retryDependencies":false}` (`BuildClient.RetryStage(allJobs: true)`): the stage runs again
  with all its jobs and that run's artifacts. It has **no dry run** (Azure DevOps has none for a stage retry; the dialog
  says so) and is always the danger style. The facts: nothing is rebuilt, database migrations are not undone, the
  stages after it that Azure DevOps may run again (see below), the stage's approval is asked again, and who requests it.
  Whether a stage's retry runs the later stages again is not known ([Quirks found](quirks.md#quirks-found)), so the
  dialog never says that they stay as they are: it names the chosen run's later stages with the targets they deploy
  ("Azure DevOps may run the stages after it again: Deploy to Prod (web · Prod, production) and …"), and when one of them
  deploys to production the dialog has the production rules with that environment's name (`RollBackPlan.Names`).
- **The dry run**: Deploy and Redeploy run Runs - Run Pipeline with `previewRun: true` and exactly the body
  the dialog's button would send (`PipelinesClient.PreviewRunAsync`), from the dialog's **Check (dry run)**. It enables only once
  it accepted exactly what it would send; any change of choice after it disables it again ("The choices changed since the dry
  run: check again …"); a refused one shows Azure DevOps's safe message ("Azure DevOps refused the dry run; nothing else
  was sent. …") and nothing else is sent.
- **Production** (`ConnectionProfile.IsProduction`): a dialog is production when an environment it deploys
  to is: Deploy when any of its mode's environments is (so a Release deploy from Test is production: it goes on to Prod),
  Redeploy when the target's environment is, Roll back when the target's or a later stage's is. Then **Enter never confirms** (the confirm button takes
  Space or a click, not half a double click; `ConfirmDialog.PrimaryTakesEnter`, `CarefulPress`), the dialog names app, environment, version or run, requester
  and what happens next (approvals). **A name to type** (`ActionForm.RequiredName`): Roll back on production, and what
  [Every way to production](ways-to-deploy.md#every-way-to-production) says of Deploy and Redeploy, need the environment's name typed exactly: ordinal
  (case counts), white space at either end ignored (`ActionPipeline.IsTypedName`). Elsewhere the dialog confirms as
  every dialog does (Enter on Confirm), with no name.
- **The keyboard** starts on the form's first choice, never on Confirm (`ConfirmDialog.FocusFirstChoice`); Esc cancels;
  Ctrl+Enter is not bound in these dialogs.
- **After a send**: the toast names the run ("Started orders-api Deploy run 20261214.4 (run 9150): v2.8.0 to Test, Prod,
  Demo.", "Rolling back orders-api · Prod to v2.7.0: Deploy to Prod of run 9109 runs again with all its jobs.") with a button
  **Open run 9150 beside** (`ActionResult.FollowUp`), and the deploy targets, my runs and my approvals refresh (those
  running).
- **When the send fails** (`SendFailure.Of`, for all four): a refusal (4xx) or a sign-in page says "Nothing
  was started. …". Anything else (no answer, a timeout, a 5xx, an answer that could not be read or names no run) says "It
  is not known whether orders-api Deploy started a run: no answer came back. It may have started. Look at the pipeline's
  runs before sending it again; the dialog needs a new dry run first." (Roll back: "… whether the rollback of orders-api ·
  Prod started …", look at the run). A passed dry run then no longer counts, the lists are read again at once
  (`ActionFailedException.ReadAgain`), and no target is shown as queued, since nothing is known.
- **Requests**: opening Deploy reads the version tags only when no page leases `ReleaseLists` (6 on an empty store, 2
  after: a lease held until its first value, then let go); Redeploy and Roll back read nothing to open. Check: 1 (`POST
  {project}/_apis/pipelines/{id}/runs` with `previewRun`); Confirm: 1 (the same without it), or 1 `PATCH
  {project}/_apis/build/builds/{id}/stages/{stage}` for Roll back; then the refreshes. No other page's count changes.
- **Arguments**: after `deploy`, `redeploy` or `roll-back` the dialog's choices fill as a user would: `mode:<name>`,
  `version:<tag>`, `branch:<name>`, `find-branch:<text>` (opens the branch list with that typed), `source:<run id>`,
  `run:<run id>`, `part:<parameter>=on|off`, then `check` (the dry run) and `type-name:<text>`; `--screenshot` waits for the
  dry run and the branches' reads. None of them sends.
- **Fixtures** (`fixtures/default/deployments/`, the manifest's Deploy block, matched by `body`): orders-api Deploy (51)
  answers a dry run (`preview-accepted-51.json`), refuses a Hotfix dry run with the docs part ticked (HTTP 400, an
  invented `PipelineValidationException`: `preview-refused.json`) and starts run 9150; the redeploy pipeline (53) answers
  a dry run and starts 9151; the stage retries of 9109, 9080, 9125 and 9118 succeed and web's 9105 on Test is refused
  (retention, `retry-refused.json`). The orders-api docs target (shared stage, `rollback: false`) and the shared
  orders-api/Test show the two refusals; Prod is production. search-indexer Deploy (54) answers the dry run with body
  `{"previewRun":true}` (`preview-accepted-54.json`) and the run with body `{}` (`run-started-54.json`, run 9162); its
  entry has no redeploy, so Redeploy is off there with the reason. The runs those writes answer as started (9150, 9151,
  9162) read by id as queued and untagged with their stages pending (`run-*.json`, `timeline-*.json`; 9151 is also !4809's failed check, whose timeline answers), and
  `runs-unfinished.json` answers the unfinished runs.

### Release rules

`Features/Releases/` holds the rules the Releases page and the work item
environments need, and the data they read. No Avalonia types; the slice uses the Sprints slice's public
contract (`Sprint`, `SprintPhaseRules`) and the Work items slice's (`LinkedWorkItems`, `LinkedWorkItem`,
`WorkItemRules.IsStory`), and nothing of `Features/Deployments/`. Everything here is part of its public contract.

- **Versions** (`Shared/Profiles/VersionNumber`, `VersionLine` and `VersionNames`, shared with the Deployments core;
  `VersionRules` orders a slice's `VersionTag`s): a tag is a version when it matches the profile's
  `versioning.tag` (`v{major}.{minor}.{patch}`, with or without `refs/tags/`): literal text exactly (case counts, as in
  git), a placeholder 1 to 9 digits without a leading zero. Anything else (`v2.8.0-rc.1`, `v2.8`, `v2.08.0`) is not a
  version and is ignored, never an error. Versions compare numerically (2.10.0 above 2.9.0); a line is `major.minor` and
  `x.y.0` starts it. `versioning.releaseBranch` (`release/{major}.{minor}`) is read and written the same way
  (`TryParseReleaseBranch`, `ReleaseBranch`); `TagName` writes a version back. The tag list is narrowed to the pattern's
  literal prefix (`filter=tags/v`).
- **Freeze and expected Prod** (`ReleaseDates`, `SprintDates`), on calendar days as "Sprints" reads them: the freeze is
  the day the next sprint by start date starts when it starts inside this one (after its first day, on or before its
  last: the moment `SprintPhaseRules` puts it in test), else `release.freezeFallback`'s weekday of its last week (the
  seven days ending on its last day; a sprint shorter than a week gets its start day, never a day before it). Expected Prod is the first `release.prodDay` after its last day (never the last day
  itself). Either left out (or unreadable): Monday. Sprints without both dates are left out.
  Shown: `SprintDates.KnownFreeze` and `KnownProd`, null without a `release` section.
- **Sprint → version** (`SprintVersions.Assign`, `SprintVersion`), only with `versioning.perSprint: true`: a sprint's
  line is the `x.y.0` tag dated within `freezeWindowDays` (`[-3, 7]`, both ends included) of its freeze; the nearest
  (sprint, tag) pairs are taken first (ties: the earlier tag, then the earlier sprint), each tag to one sprint only. A
  sprint without one gets a derived line (`IsExpected`): one minor above the nearest earlier anchored sprint in freeze
  order, one more per sprint between; with none earlier, counting down from the nearest later one; a minor below 0
  gives none. Undated tags and patches anchor nothing. The major never changes in a derivation.
- **What is not tagged yet goes out with** (for the work item pane's Environments section): `SprintVersions.NextFreezeAfter`
  (the first sprint, in freeze order, whose freeze is after a given day and whose line is still expected),
  `VersionRules.NextMinor` (one minor above the highest line with an `x.y.0` tag, when no sprint says) and
  `VersionRules.NextPatch` (one patch above a line's highest tag, the line's `x.y.0` without one). The work items slice reads them
  through `ReleaseLists.SprintVersions` and the value's `Tags`; nothing else of the slice.
- **A version's state** (`LineReleases`): on one deploy target, from its `EnvironmentAttempt`s (environment, version,
  `DeployAttemptState`, time). With no attempt of the version, it claims only what the runs read show
  (`RunsCoverage`, below): **not in the runs read** (`NotInRunsRead`, a "–") when the runs read there start after the tag (or the tag has no date, or nothing was read
  there); else **skipped** (`IsSkipped`) when the environment went from a lower patch of its line straight to a higher
  one (a success of each there, the lower first: a hotfix passed it), else not run. With an attempt: the latest
  attempt's state, but a failure or cancel after an earlier success of that version is succeeded; superseded when it
  waits or is queued while a higher version succeeded there. **An environment** (`EnvironmentLine.Of`) is its targets put
  together: the one that needs attention most speaks for it, in `RunLine.Weight`'s order (failed, timed out or a check failed, on its way,
  rejected, cancelled, deployed: a decision taken never hides what is still open; what a higher version has since passed on its own target comes after deployed). Only when no
  target has an attempt are they looked at as one. `NewsOf` (`RunNews`) says what the tag's row
  may claim: `Ran` (an attempt somewhere), `NotYet` (none, and tagged less than a day ago: `NotYetFor`), `Never` (none,
  and every environment's runs read reach back to the tag) or `OutsideRunsRead` (none among the runs read, which do not
  reach back to it on some environment: the row says nothing, the pane says how far back they go). Turning runs and
  stages into attempts is `ReleaseAttempts`, over the Deployments core's `TargetDeployments`; `ReleaseAttempts.Coverage`
  gives `RunsCoverage`: per counted target the oldest queue time among its deployments read (not an unfinished run, which is read however old it is, nor one read only because a
  redeploy names it as its source), and per environment the latest of
  its targets' (the environment is covered only where all its targets are); an environment with a target that has no
  deployment read, or a run whose stages could not be read (it may have deployed any version), covers nothing. Why: only the newest runs per target are read (`DeploymentRules.DefaultRuns`), so
  "no run" is only known back to the oldest of them.
- **Without a `release` section** a running sprint (`ReleasePhase.Running`) is headed "Sprint 23, 5 days left · v2.8" over
  "last day Fri 18 Dec · w51".
- **Which sprints are shown** (`ReleaseSprints.Shown`, `ReleaseSprint`, `ReleasePhase`), from the relevant sprints
  (`SprintPhaseRules.Relevant`, worked out on every apply) and the sprints' dates. The phase is the Sprints slice's, with one change: when no next
  sprint starts inside a sprint, its freeze is `release.freezeFallback`'s day, and from that day it is in **test**, not
  development (the Sprints page keeps its own rule). Test starts on the freeze day itself. A sprint whose releasing
  days are over stays, as **not on production yet**, while its line has a tag and some production environment has no
  succeeded deployment of its `x.y.0` or a later version (`ProductionAttempts.Missing`; the note names those missing).
  Production (decided): the cells' environments the profile marks `production` (`ConnectionProfile.IsProduction`), all of
  them; one with no deployment in the runs read is not checked (`Unread`), and the page says so in a line above the
  groups (`ProductionAttempts.Why`, the board's `ProductionText`): "Prod-US has no deployment in the runs read, so it is
  not checked for releases that have not reached production." With none marked, or none with a deployment read, nothing
  is kept and the line says why ("No environment the cells show is marked production in the profile, …"; "Nothing was
  deployed to Prod in the runs read, …"). Only once the deploy targets are read; a profile without deploy targets
  never keeps a sprint and shows no line. Earlier and later sprints open on demand, kept by id (`opened`): the nearest sprint
  not shown before the first relevant one, or after the last (`NextEarlier`, `NextLater`; `MoreEarlier`, `MoreLater`
  count what is left on each side), so the sprints between a slipped one and the current ones can be opened, and an
  opened sprint stays when a slip comes or goes; from the sprints already read, so opening one reads nothing. They are
  **ended** or **planned**. The groups run oldest sprint
  first (ended, not on production yet, releasing, test, development, planned), the order a release moves in; within a
  group the versions are newest first (see the Releases page).
- **A version's commits** (`VersionRanges`, `VersionRange`, `RangeEnd`): `x.y.0` from the previous `x.y.0`, a patch
  from the previous tag of its line, what is not tagged yet from the newest `x.y.0` to `mainBranch` (`NextOnMain`) or
  from a line's newest tag to its release branch (`NextOnReleaseBranch`). The first version has no range. A tag end is
  sent as its commit (`GitVersionDescriptor.Commit`), a branch end by name. **The window** (`EarlierWindow`,
  `PatchWindow`), one rule for the ports check and for where a hotfix is listed: an `x.y.0`'s window runs from the
  previous `x.y.0`'s tag time, excluded, to its own, included; main's next range (`VersionRange.IsMain`) from the newest
  `x.y.0` to now. Consecutive windows meet, so a dated patch of an older line is in exactly one. A patch or a release
  branch's next range has none. When the start or end tag has no date, the window is not known (`Unknown`), and undated
  patches of a line with dated tags are counted (`Undated`), never ignored.
- **A version's contents** (`LoadVersionContents`, `VersionContents`, `VersionContentsRules`), on demand for the
  selected version only (a `SelectionLoad`), never in a poll; F5 reads the shown version's again (`again`, the
  range's commits, the artifact query, the work items and their stories: 4; the earlier patches' commits stay kept), the
  contents shown until the new ones replace them (`ReleaseDetailViewModel.RefreshInPane`, the rule in
  [Shell](shell-and-panes.md#shell); `RequestCountTests.F5_on_a_version_…`; a version whose range is not fixed yet is
  read again by the page's refresh with the new tags, and the pane, which runs after it, leaves it:
  `F5_on_a_version_still_being_tagged_…`): the range's commits (at most
  `MaxCommits`, 1000, then `MayHaveMoreCommits`), each earlier patch's commits (oldest first, at most
  `MaxEarlierPatches`, 12, of `MaxEarlierPatchCommits`, 500, each; oldest first because main's window stays open: the
  patches read before stay read and the cap leaves out only the newest, so a refresh never changes which old ones were
  checked). `EarlierCheck` counts every patch of the window: checked, past the cap, with no range (no tag of its line
  before it), with no date read, and the reason the window is not known, so the pane says how many were not checked and
  why instead of leaving them out silently; `PortCount` is how many
  work items the `x.y.0` carries that one of them released first), one Artifact Uri Query for all of them (`ArtifactUris.Commit` with the project's
  and the repository's ids), then the work items through `LinkedWorkItems` and the stories their tasks and bugs hang
  under. `Fold`: a story heads its group, an item whose parent is a story goes under it (`IsLinked` false when the story
  itself is not linked), anything else stands alone, by id. `LeaveOutEarlier`: ids an earlier patch released go to that
  patch (`ReleasedEarlier`), each to the first patch that has it. Commits linked to nothing are counted
  (`UnlinkedCommits`). A range between two tags never changes, so its contents (and an earlier patch's commits) are kept
  in memory for the run; a range ending at a branch is read every time. Without the repository's id, commits are counted
  and the work items not read (a `Note` says so).
- **"Does A contain B"** (`CommitAncestry`): Diffs - Get between them; A contains B when the merge base is B (compared
  ignoring case); a commit contains itself with no request. Answers are kept in memory for the run (a failure is not
  kept), never in `snapshots.db`; one request serves all who ask for a pair, so a caller's cancel ends only its own wait.
  `MaxChecksPerSelection` (30) is the cap of the work item environments.
- **Data** (`ReleaseLists`, `LoadVersionTags`, `ReleaseData`, `VersionTag`): one `SyncSource<ReleaseData>` (visible
  60 s, background 5 min, key `git/version-tags/{projectId}/{repository}`) through a `ConnectionShared<ReleaseLists>`,
  with the sprints and the version tags (name, version, object id, commit id, annotated, date), cached through
  `ReleasesJsonContext` (`UseStringEnumConverter`). `ReleaseLists` works out `SprintDates`, `SprintVersions` and the
  `Relevant` sprints on each value, and holds the connection's `Contents` and `Ancestry`. Dates come from an annotated
  tag's own date, else the commit's committer date; only the newest `MaxDatedTags` (30) versions are dated, and dates are
  kept by the tag's object id across refreshes (`ReleaseData.CurrentVersion` 1: "sprints, version tags with their dates by
  object id, and the repository's id"; a cached value of another number is read again in full). An annotated tag whose
  object is gone (404) stays undated; any other failure fails the refresh (the old value stays). **Nothing is read for a
  connection without `versioning`**: `LoadVersionTags.RunAsync` returns `ReleaseData.None` with no request, and
  `ReleaseLists.Acquire`, `LoadVersionContents.RunAsync` and `CommitAncestry.ContainsAsync` throw.

Requests (`RequestCountTests`, `LoadVersionTagsTests`, `LoadVersionContentsTests`, `CommitAncestryTests`):

| What | Call | Requests |
|---|---|---|
| Iterations | `GET {project}/{team}/_apis/work/teamsettings/iterations` | [shared](platform.md#sync): at most 1 in 10 minutes, and at F5 |
| The repository's id | `GET {project}/_apis/git/repositories` | 1, only when the value has none (first load, a cache of another version, not found); shared, and read again at F5 |
| Version tags | `GET {project}/_apis/git/repositories/{repository}/refs?filter=tags/{prefix}&peelTags=true&$top=1000` | 1 per refresh (1 per 1000 tags, at most 2) |
| Lightweight tags' dates | `POST …/repositories/{repository}/commitsbatch` `{ids}` | 1 per 100 new tags among the newest 30, once |
| Annotated tags' dates | `GET …/repositories/{repository}/annotatedtags/{objectId}` | 1 per new annotated tag among the newest 30, once, 6 at a time |
| A version's commits | `POST …/commitsbatch?$top=1001` `{itemVersion, compareVersion}` | 1 per selection (0 for a range between tags read before) |
| An earlier patch's commits | `POST …/commitsbatch?$top=501` | 1 per older line's patch in an `x.y.0`'s window (usually 0 to 5, at most 12), once |
| Work items of the commits | `POST {project}/_apis/wit/artifacturiquery` | 1 per 500 commits |
| The work items and their stories | `POST _apis/wit/workitemsbatch` (and each type's states and type not read in the last day) | 1 or 2 |
| Does A contain B | `GET …/repositories/{repository}/diffs/commits?baseVersion=B&…&targetVersion=A&…&$top=1` | 1 per pair, once per run |

With `fixtures/default`: the first load 6 (iterations, repositories, tags, one dates batch for the 4 lightweight tags,
2 annotated tags), then 1 per poll (the tags) and 2 at F5. v2.8.0's contents: 5 (its range, v2.7.1's, one artifact query, the
work items, their stories; 9 since the fixtures hold five older lines' patches in its window) once the work item types'
states are in the store, as the work item lists leave them (17 on an empty store), then 0; main since v2.8.0: 4 each
time. The report's 3 to 6 per selection holds.

Fixtures (`fixtures/default/releases/`, one block in the manifest): orders-api's tags v2.6.0, v2.6.1, v2.6.2, v2.7.0
(annotated, 30 Nov), v2.7.1 (9 Dec), v2.8.0 (annotated, 14 Dec 08:05) and v2.8.0-rc.1 (ignored), so Sprint 21 is v2.6,
Sprint 22 v2.7, Sprint 23 v2.8 and Sprint 24 v2.9 (expected) at the manifest's `now`; and the line 2.6 hotfixes v2.6.3
(28 Nov: no run went out from it, and Prod skipped it), v2.6.4 (29 Nov, deployed to Prod by run 9134), v2.6.5 (2 Dec),
v2.6.6 (4 Dec), v2.6.7 (10 Dec) and v2.6.8 (11 Dec), so line 2.6 has nine tags (the "Show more" case), Sprint 22 lists
four older-line hotfixes and Sprint 23 four, and v2.8.0's window holds five older lines' patches (v2.6.5 to v2.6.8 and
v2.7.1). The commits batch answers by its query, and where one query has several answers by a text of the body: a batch
by ids gives the lightweight tags' commits, `$top=1001` the ten commits of v2.7.0..v2.8.0 (also main's next range: every
range read answers them), `$top=501` v2.7.1's two, whose hotfix released Bug 4103 (left out of v2.8.0, which carries its
port), and `$top=501` with v2.6.5's to v2.6.8's commit one unlinked commit each (`commits-patch-older.json`). The artifact query links them to work items 4102, 4130
(under story 4101), 4110 and 4111, 4112 (its tasks), 4124 (under a feature: alone), 4139 and 4103; two commits are
unlinked. Two Diffs answers: v2.8.0 contains v2.7.0's commit (the merge base in upper case) and not v2.7.1's.

What must change together: a version rule: `VersionNames` (in `Shared/Profiles/`, also the Deployments core's) and
`VersionNamesTests`, or `VersionRules` and `VersionRulesTests`; a date rule: `ReleaseDates` and
`ReleaseDatesTests` (and `ProfileValidation`'s check of the field); the mapping: `SprintVersions` and
`SprintVersionsTests`; a cell rule: `LineReleases` and `LineReleasesTests` (and the core's attempts, when composed);
ranges and contents: `VersionRanges`, `VersionContentsRules`, `LoadVersionContents`, their tests and `RequestCountTests`;
what a cached value holds: `ReleaseData`, `VersionTag` (bump `ReleaseData.CurrentVersion` and say what the new number
means), `LoadVersionTags` and `LoadVersionTagsTests`; the fixtures: the manifest's Releases block and
`fixtures/default/releases/`.

### Releases page

The "Releases" page (key `releases`, `Icon.Release`, on the rail after Sprints, `RequiresConnection`,
`IsAvailable` on `HasVersioning`, `Needs` "a profile with a versioning section") shows each relevant sprint's version and
where its versions are deployed. It lives in `Features/Releases/` (`ReleasesFeature`, `ReleasesViewModel`, `ReleaseBoard`,
`ReleaseGroup`, `ReleaseGroups`, `ReleaseHead`, `ReleaseCalendar`, `ReleaseRowViewModel`, `ReleaseCellViewModel`, `ReleaseAttempts`,
`ReleaseDetailViewModel`, `ReleaseActions`, `OpenVersion`, `ReleasesKeyboard`, the views `ReleasesView`, `ReleaseRow`,
`ReleaseDetailView`), over the release rules above and the Deployments core's public contract (`DeploymentLists`,
`TargetDeployments`, `Deployment`). It is built from the shared list pieces as the Sprints page is: `PageToolbar` (Refresh,
"Updated"), `ErrorBanner`, `ListPaneSplitter` (the shared `ListPaneWidth`), `ListSelection`, `RowSelection`, the key router
with the right-click menu and Copy id / Copy link, `PaneFrame`s, the one `PaneFooter` (no filter box), and the side pane
beside it (`IPanePage`).

What it shows:

- **The head and calendar** (`ReleaseHead`, `ReleaseCalendar`, `ReleaseCalendarPanel`): scrolls with the list, reads
  nothing, folds (`releases.headFolded`; folded by default above `ReleaseHeadViewModel.UnfoldedEnvironments`
  environments). Phases are in `Phase.*`. **Nothing is claimed that is not known** (`EnvironmentHistory` and its tests,
  `DeploymentList.ReachedSince`): a stage run again keeps only its latest time, so what ran between is left empty (the same `RerunRules`).
  A version is "in test" only when an environment that is not production has it (`ReleaseHead`).
- **One group per shown sprint** (`ReleaseSprints.Shown`, under Release rules), headed on one line: sprint and line
  (`v2.9 expected` for a derived one), phase, days left and the environments. Its dates line
  (`ReleaseGroups.DatesLine`) shows **only where the calendar does not draw the sprint**: opened by the
  user, or the head folded. A slipped sprint adds a note saying which environment it has not reached.
- **Show an earlier sprint / Show a later sprint**: a button above the first group and one below the last
  (`ReleaseBoard.ShowEarlier`, `ShowLater`, shown while `MoreEarlier`, `MoreLater`), the nearest sprint not shown each
  click, by the clock at the click. Under each, **Hide earlier sprints / Hide later sprints** puts all that was opened at
  that end away (`ShownSprints.OpenedEarlier`, `OpenedLater`). Neither reads anything; tags beyond the newest 30 stay
  undated.
- **Rows are versions** (`ReleaseGroups.Build`): with `perSprint`, the line's tags newest patch first
  (`VersionRules.OfLine`), then one row for what is not tagged yet: the next patch on the line's release branch
  (`release/2.7` since v2.7.1, only when `releaseBranch` is set), or, for the line right after the newest `x.y.0`, the
  coming `x.y.0` on `mainBranch` since that tag, expected at its sprint's freeze ("next · main since v2.8.0 · freeze
  Mon 28 Dec · w53"), or, for an expected line further ahead, its `x.y.0` with the expected day and no range ("next ·
  expected Mon 11 Jan · w2, after v2.9.0"; its pane says there is nothing to read until the line before is tagged). Without
  `perSprint`, the tags dated within the sprint, newest first. A next row is muted, has no cells, and its key is
  `next:2.8.1`. A group without rows says why (`ReleaseGroups.EmptyText`).
- **How many** (decided): a group shows its newest `ReleaseGroups.ShownTags` (5) tags, and the selected one when it is
  older (a new tag never pushes the selection out of sight), then the next row, then "Show 4 older versions"
  (`ReleaseGroup.ShowMoreOrFewer`; kept by sprint id, `ReleaseBoard.ShowAllOf`, until the page closes or "Show fewer
  versions" in its place). `select-version` (and
  `ReleaseBoard.Reveal`) shows the group's older versions first when the version is behind them.
- **Hotfixes on older lines** (`ReleaseGroups.OlderLineHotfixes`, decided): a patch of a line no shown sprint has, below
  the sprint's own line, is listed under the shown sprint whose line's window holds it (`ReleaseGroups.WindowOf`: the
  tagged `x.y.0`'s window, or main's for the line right after the newest `x.y.0`; the same window its ports check reads,
  so a patch is never under one sprint and checked against another's version), in its own small list headed "Hotfixes
  on older lines", newest first, after the sprint's own rows. A patch whose window's sprint is not shown is under none. Its row reads "v2.6.5 · hotfix on v2.6"; its pane's context "Sprint 23 · hotfix on v2.6".
  Opening the line's own sprint moves them back to it. The selection runs through them after the sprint's own rows.
  Those no deploy run went out from (`RunNews.Never`) fold into one line that opens them; the selected one stays.
- **A row** (`ReleaseRow`, a `TitleFirstRowPanel`, 32 px): the tag icon, the version (mono, the title), when it was tagged
  ("tagged Mon 14 Dec", metadata; "tagged Sat 28 Nov · no deploy run" when no run of the deploy targets went out from it
  and the runs read reach back to its tag on every environment, `RunNews.Never`; "· no deploy run yet" when tagged less
  than a day ago; nothing when the runs read do not reach back to it; a next row "next · release/2.8 since v2.8.0, not tagged yet") and one cell per
  environment (`Size.ReleaseCell`, 64 px each, as wide as its column header). The date trims then goes; the cells and the
  version stay (`ReleaseRowLayoutTests` sweeps 1600 to 300 px). A version **on its way** has an edge and its icon in its
  sprint's phase colour (`ReleaseRowMarks.Edge`), never a tinted row.
- **Environment colour** (decided): the names over the cells are `Badge`s in the tone of the profile's colour, with a
  `ColourDot` beside a neutral one, as the Deployments page shows it (`EnvironmentTone.Of` and `ColourOf` in
  `Shared/Profiles/`); a cell is a
  `StatusDot` with its glyph in the version's state there (`Status.*`), or a muted "–" where nothing deployed it. The
  version an environment runs now says "✓ now" there, filled with the environment's colour.
- **Cells** (`ReleaseAttempts`): only targets deployed from tags count, and of those the ones whose `app` is
  `versioning.repository` (ignoring case); when no target's app is the repository, every tag target counts. Each counted target's deployments with a
  version become `EnvironmentAttempt`s (a stage state's `NotRun` is none). **A cell is the pane's fact** (one
  `EnvironmentLine`), so list and pane have the same words and colours: a rejection is neutral in both. Its tooltip names
  the targets where they differ ("failed on web, deployed on api"). A target without the version leaves the cell deployed
  (decided); the tooltip says so. Skipped is a muted "skipped" in place of the "–". The environments are the profile's, in promotion order, that a counted target names. **With `versioning` but
  no deploy targets** the versions show without cells or headers, and nothing of the Deployments core is leased or read.
- **The version pane** (`ReleaseDetailViewModel`; its top `ReleasePaneTop`) ([detail pane pieces](design-system.md#detail-pane-pieces)): sprint and line,
  name, "Tagged Mon 14 Dec 06:10 UTC", commit. **The box** (`ReleaseAttention`), the first that
  applies: "In Prod, but failed on Demo", when, "Open the run"; "Waits for approval on Test"; "Not tagged yet"; that no deploy run went out, or none among those read. **More** alone in its row. **A fact per environment** (`EnvironmentLine`; none for a next version, or without
  deploy targets): the state, when, and a click opens the run beside (not on the link cursor). "In X" only where
  X is known to run all of it now (`ReleaseAttempts.RunningNow`); a line per target (`TargetFact`, with its app where X has several, also one without it once another had it); no box for a failure a higher
  version passed since on the same target (alone in its environment, its cell stays failed); the words are `DeploymentPresenter.FailedWord`'s; a success keeps its own time and run (the whole one's, when only parts went out again), "Later attempt: failed, …"
  under it; a wait says "Run queued …", as its start is not read. The time stands out when the versions, the deployments or the contents could
  not be read.
  **What is in it**, read on demand (`ContentsLoad`, a `SelectionLoad`): the counts at the heading ("7 work items · 10 commits"), the
  work items as links, those under a story standing in from it (`ItemLink.Under`; the tooltip names it), which are the
  pane's link cursor (`IPanePage.Links`), and **under the list** what the counts leave out: commits linked to no work item, the cap's line or the rules' note, work
  items not shown to me, "Released earlier in v2.7.1: 4103", and for an `x.y.0` with older lines' patches in its window
  the ports it carries and what was not checked and why (`VersionContentsRules.EarlierText`). What is a story:
  [`TeamBacklog.IsStory`](backlog-levels.md#where-the-levels-come-from); contents grouped before the team's levels were known are grouped again
  once they are, and only a head not read yet is read. A failed read is the pane's error line and leaves the rest.
- **Actions** (`ReleaseActions`, `OpenVersion`): **Open in browser** (O): the tag in the repository's files,
  `{organisation}/{project}/_git/{repository}?version=GT{tag}` (a next row: its branch, `GB{branch}`; the web's own address
  form, not a documented API); **Copy id**: the tag's name (`v2.8.0`; off on a next row: "v2.8.1 is not tagged yet, so it
  has no tag to copy."); **Copy link**: the address Open opens. The page's one write is [a new tag](tags.md).
- **Keys** (`ReleasesKeyboard.Kind`, the kind `version`): O only; j/k, Enter, Esc, h/l, F6, Ctrl+C and the side pane's keys
  are the router's.
- **Palette** (`AddSubjectCommands`, only while the version pane is a subject and the page exists): "Version: open in
  browser", "copy id", "copy link", and "Version: open Task 4130 beside" for each work item of the contents.
- **Waiting for the deployments**: with deploy targets, no group shows until they are read (or their read failed), so a
  slipped release never pops in above the rows and moves the first row, the selection and the scroll
  (`ReleaseBoard.IsWaitingForDeployments`; a cached snapshot counts as read). **One clock**: each apply reads the clock
  once and works out the relevant sprints, phases, days left, calendar, slips and "not yet" from it.
- **Selection**: the first row until the user picks one; a refresh of either source keeps the selected version (by key) and
  its contents (a range between two tags is not read again; one ending at a branch is read again on each release data
  refresh); with nothing selected the focus goes back to the list. `--view releases`, `--action select-version[:<name>]`,
  `show-earlier-sprint`, `show-later-sprint`; `--now <time>` (fixture mode) shows the fixtures on another day, such as
  `2026-12-24T09:30:00Z`, where Sprint 23 has slipped.

Data and requests (`ReleaseBoard`): `ReleaseLists` and, when the profile has counted targets, `DeploymentLists`, both
leased only while the page is shown (`IsPageVisible`), and neither polls while the window is hidden (no notification kind
leases them). With `fixtures/default` (`RequestCountTests.The_releases_page_takes_50_requests_then_16_and_a_version_9_then_none_and_opening_a_sprint_none`):

| What | Requests |
|---|---|
| First show | 50: the version tags' 6, the deploy targets' 31, and the first row's contents (v2.7.1) on an empty store: its range, the artifact query, the work items, their stories, the signed-in user (once per connection) and 4 types' states and type (once a day): 13 |
| A refresh | 16: the tags' 2 and the targets' 14 (the selected version's range is between tags: not read again) |
| Selecting a version | 9 for v2.8.0 (its range, the commits of the five older lines' patches in its window, the artifact query, the work items, their stories), then 0; a next version 4, again on each release data refresh; one with no range yet 0 |
| Showing or hiding an earlier or later sprint, older versions | 0 |
| Window hidden | 0 (`The_releases_page_reads_nothing_while_the_window_is_hidden`) |
| Without deploy targets | the tags' and the contents' only: no build request |

The Deployments page's lease is the same one: `DeploymentLists` per connection.

What must change together: which sprints and their phases: `ReleaseSprints` and `ReleaseSprintsTests`; the groups and rows: `ReleaseGroups`, `ReleaseRowViewModel`, `ReleaseRow`, `ReleaseGroupsTests`,
`ReleasesPageTests` and `ReleaseRowLayoutTests`; the head and calendar: `ReleaseHead`, `ReleaseCalendar`,
`ReleaseCalendarPanel`, `ReleaseHeadTests`, `ReleaseCalendarTests` and `ReleaseCalendarViewTests`; which targets count: `ReleaseAttempts` and `ReleaseGroupsTests`; the pane:
`ReleaseDetailViewModel`, `ReleasePaneTop`, `ReleaseDetailView` and their tests; an action: `ReleaseActions`, `OpenVersion`,
`ReleasesKeyboard`, the palette in `ReleasesFeature` and `ReleasesPageTests`; the key: `ReleasesKeyboard` and
`PaneKeysTests`; what is read: `RequestCountTests`; the look: `docs/design/releases-{dark,light}.png`.
