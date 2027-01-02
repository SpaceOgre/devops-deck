# Ways to deploy guide

Deploying a branch, and the guards that every way to production shares, and what the app knows of what runs now. The targets, the page and the dialogs they belong
to are in [Deployments and Releases](deployments-releases.md). The root [AGENTS.md](../../AGENTS.md) rules apply: read it first.

## The plan of a deployment

What a deployment decides and says has no window: it is in Core, for the desktop's dialogs and any other app. The dialogs
(`DeploymentForm`) hold the choices and send; they say nothing of their own.

- **What may be chosen**: `DeploymentActionRules` (`DeployCheck`, `RedeployCheck`, `RollbackCheck`, `Modes`, `Versions`,
  `PartsOf`, `Sources`, `FirstSource`, `RollbackRuns`).
- **What it does** (`DeploymentPlan`: `DeployPlan`, `AppDeployPlan`, `RedeployPlan`, `RollBackPlan`): the environments and what
  each runs now, the facts, the warnings, the names to type, whether it reaches production, what is missing, and the body.
  A plan is one set of choices: another choice is another plan. It reads and sends nothing. A choice its mode does not offer,
  or parts that are not the mode's, is a `Problem` with no body: never the mode's own ref or the pipeline's defaults instead.
- **Right before the send** (`DeployLastLook`): the one order in which everything shown is compared again, for the very plan the
  person saw, never one built again from fresh targets. A plan with a `Problem` never passes. An app gives it the reads
  (`IDeploymentReads`); a plan of a branch asks for the branch's commit itself, so it cannot be sent without that. A target
  missing from the second read could not be compared, and nothing is sent. Only `NothingChanged` lets it be sent.
- **After it**: `RunAnswer` says whether the answer names a run. Only such a `RunStarted` can be shown on its targets
  (`Announce`) and said (`StartedText`). `SendFailure` says what a failure means.

What must change together: a plan, its dialog, `DeployPlanTests`, `RollBackPlanTests`, `DeployLastLookTests` and the tests of
the dialogs.

## Deploy from a branch

A deploy mode says what may be chosen ("some deploys should only be from tags"). `ref` is
`"tag"` (a version, as before), `"branch"`, `"any"` (a version or a branch) or a full `refs/…` (always that one, as before).
`"branch"` and `"any"` need `branches`, the names allowed, and may name `defaultBranch`, the one suggested first. A mode
without them offers no branch, so every older profile means what it did. An older app refuses a profile with `"branch"` or
`"any"`; `branches` beside another ref is ignored and kept.

In Settings › Team profile, choosing one of the two first allows the mode's fixed branch, or the main one, and another choice
removes the property (the form keeps the names until it is closed).

- **The patterns** (`BranchPatterns`, Core): a name, or one with `*` for any text (slashes too); case counts, as in Git;
  everything else is literal. A name with a character that cannot be seen (formatting, blank letters, variation selectors)
  or that is no valid Unicode is never allowed. `*` alone allows every branch: Settings warns, nothing more. Checked at three places by the same `DeployMode.AllowsBranch`: the list, what is typed, and
  the send. A branch's name is untrusted text: shown as it is, escaped as one query value, never read as a pattern.
- **The field** (`DeploySourceField`, a `ComboField`): the allowed branches, `defaultBranch` first, then the newest commit
  first, each with its commit's age and author; for `any` the versions (at most 10, more by typing) and the branches under
  their own headings. Text that is no allowed branch says why. A name that is both a version and a branch must be picked from the list (it is
  then kept as a full ref); a `defaultBranch` with a version's name starts as the branch, as a full ref. A read of the
  branches that failed leaves **Read the branches again** under the field.
- **Reads** (`DeployBranches`, Core, shared with [the phone](android-deploying.md#a-branch)), only once a mode that offers branches is chosen: Definitions - Get (which repository the
  pipeline builds), one Refs - List per different start of the patterns (at most 10, else one for every branch; 1000
  names each), then the commits in batches of 100 when there are at most 300 branches: no request per branch. When a list
  was cut, the field says so and a typed name is read alone, 400 ms after typing pauses. A repository outside Azure Repos
  has no branches here, with the reason.
- **What is shown is what is deployed**: the dialog names the branch and its latest commit (title, short id, author, time)
  in plain words. Check reads the branch again first (`PrepareDryRunAsync`), shows a newer commit with "has moved since",
  and the dry run and the run both name that commit (`version` beside `refName`). Right before the send
  (`DeployPlan.LookAtSourceAsync`) the body's own branch is held against the mode's patterns and read once more: moved, gone,
  unreadable or not allowed means nothing is sent (`ActionNotSentException`) and a new dry run is needed. So does a profile
  or connection changed since the dialog opened, asked before and after that read, for every way
  (`DeployLastLook`: a version, a fixed ref, an app's own pipeline, Redeploy and Roll back too). When Azure DevOps answers that the run has
  another commit, the toast says so and the page shows the one that is built; when it names none, the toast says that.
  The order before a send, for every run queued: the connection, what runs there now (that read can take 30 s), the branch,
  the connection again, the send. The branch's read stays the last one.
- **Production**: a branch has no version, so it cannot be compared with what runs now (`DeployGuards.AgeOf`), unless
  that is the same commit of the same branch; the dialog says which, is a danger one, and always asks for the production
  environment's name (every one's, for several). The other way round, a version over a branch on production, asks for it too. A mode with a fixed ref (`refs/heads/main`) is as before:
  the profile chose the branch, not the user, and no name is asked for while what production runs is known.
- **The branch's own pipeline file** decides where the run deploys: "production" in the dialog is the mode's `environments`,
  and a branch whose YAML has a production stage would reach production from a mode for Test without the name. The dialog
  says so among the branch's facts (`DeployPlan.Facts`), and the help topic advises a branch check on the production
  environment and narrow patterns. Not built: reading the stages from the final YAML the dry run answers with.
- **Requests**: 1 definition, 1 to 10 refs and 0 to 3 commit batches when such a mode is first shown; Check 1 refs (and 1
  commit when it moved) and the dry run; Confirm what [Compared again at Confirm](#compared-again-at-confirm) says, 1 refs and the run.
- **Never logged**: a branch's name, a commit's title or author (`LogSafetyTests`).
- **Fixtures**: mode Trial (`branch`, main, release/* and feature/*, to Test) and `deployments/branches/`.

What must change together: `BranchPatterns`, `ProfileValidation`, the Deploy form's fields (`DeployModeEditor`) and
`BranchPatternsTests`; the field and `DeployFromBranchTests`; the body's commit, `DeploymentsClientTests` and
[Quirks found](quirks.md#quirks-found).

- **Already on its way** (`QueuedRunPlan.QueuedAsWell`): the dialog names what waits or runs on each environment it
  deploys, or may go there, and every run whose stages could not be read, since those may be deploying too; one that
  has finished (`UnknownRun.IsFinished`) as "Whether run 9200 deployed Test is not known".

## A run started elsewhere

- **Another person's run** with none of the targets' run tags, read without a tag: CI and every other run of the pipelines
  come with it, so a stage it has not reached (pending, which the timeline mapping reads as queued) counts only when its
  `templateParameters` tell where it goes (`DeploymentOverlay.EnvironmentsOf`: an app's own pipeline by its entry, only at
  the main branch, a tag or, when it is the pipeline the modes queue, a branch one of them allows; a redeploy by its environment parameter; the deploy pipeline by the modes whose parameters
  other than parts, and ref, fit). When several modes fit, only the environments none of them deploys are ruled out, and
  those not every one of them names are said as unsure (`DeploymentOverlay.MayGoTo`, `Deployment.MayGoTo`: "may go to Prod" in
  place of "queued", until the run reaches it; it then supersedes no approval, and never stands before what is sure: it is last in `Incoming` and
  in `WorkItemEnvironmentsRule.Runs`, and a version's cell is `MayCome` only without another attempt there); a mode
  that sets no parameter of its own fits every run at its ref, so it adds its environments but tells nothing alone. It is
  asked of the run and the profile on every apply, tagged or not: a run shows the same whenever it was first seen, and an
  applied profile changes it at once. When the parameters do not tell, only the stages it has reached show, and an
  unreadable timeline adds no "unknown" note. Untagged targets list every run and are as before.
- **A run of `refs/pull/…`** is never told: a stage of it that ran deployed (it counts as any other), one it has not
  reached, or that was cancelled before it started, shows nowhere, on tagged and untagged targets alike. On a target of a
  pipeline without stages (`__default`) it never counts: every run has that stage, so a validation would show as deployed.
- **A timeline that could not be read** leaves a run that has not started queued (it has done nothing yet); one already
  running keeps its error ("unknown" on the target), sent from here or not, never "queued".

## What is known to run now

- **What runs now, kept by its run** (`DeploymentList.Running`: the target's key and a run's id, ids alone, so valid in a
  cache of any version): only the newest runs by queue time are listed, so a rollback, or production's last deploy, drops
  out of them behind later runs. While no list holds that run it is read by id, until a newer success takes its place
  (`LoadDeployments.RunningOf`). A failed read, or one Azure DevOps answers without (its retention deleted the run), keeps
  it as it was read before (a deleted one says "the run is no longer in Azure DevOps": `DeployRunSnapshot.IsDeleted`);
  known by its id alone, a deleted one is given up. It must still count for the target
  (`Counts`): after a profile change it may not. A run read outside the lists says nothing of how far back they go
  (`IsOutsideTheLists`, `ReleaseAttempts.Coverage`). **Not seen**: a rollback made elsewhere, of a run outside the lists, that
  started and ended while the app was not reading. The page then shows the version from before the rollback, and the
  guards compare with it.
- **Runs missed** (`LoadDeployments.MissedOf`, `DeploymentList.Missed`): the targets are read only while a page or an
  approval needs them, so after two weeks a list can hold only newer runs. When no list of the target holds its kept run and
  one of them came back full (`$top` runs) with its oldest run queued after `ReadUntil` (the newest queue time any list
  had held; the server's times, never this computer's clock), what ran between them is not known: `Current` is null and
  `LastKnown` is the kept run, shown as "not known" on the row and "not known (v2.8.0 on 1 Dec 09:12, later runs not all
  read)" in dialogs. It stays so until a success is in a list of the target. A run queued after that oldest one (its tag
  is not there yet) is behind no gap.
- **Not known, never "nothing deployed"**: a target without a success among the runs read shows "not known"
  (`TargetDeployments.Current` null; the work item pane too), and so does one with runs missed or a stage run again. `RunsNow` keeps the reasons apart. An older version cannot be
  told from a newer one then, so on production the environment's name is typed (Deploy, Redeploy, a rerun, Approve).
- **A pull request's run** among the unfinished ones costs its timeline at each refresh while it runs, as every run that
  `Counts` does, and nothing once it has finished without reaching a target. Its queue time counts for `ReadUntil`.

### A stage that was run again

A run's timeline has a stage's latest attempt alone. While v2.7.1's rerun runs, waits, failed, was cancelled or was
skipped, v2.7.1 may still be what runs there, by an earlier attempt, so the version before it is never said to. One
rule (`RerunRules`), for the targets, every guard and the Releases page's calendar:

- **Not known** from the time that run was queued until the rerun succeeds, or another run does that
  finished after the rerun began (`Deployment.BeganBy`; not known when it began: not settled): "not known since v2.7.1 was run
  again" everywhere, with the last known version where there is room. A run that was only queued later settles nothing: the
  earlier attempt may have been approved, and have deployed, after it. The guards treat it as every "not known".
- **Known after all** by how the attempts before ended (`DeployStageSnapshot.Earlier`): a success is what runs there (its
  `Attempt`, and `LatestAttempt` for a retry), and when none succeeded, what ran before does.
- **How they are known**: what the list held when the stage was run again (also for a rerun sent from here), at no request.
  Else the timelines of the attempts before, which the stage names (`previousAttempts`), the newest that is not known first, back
  to a success or the first (`RerunRules.NextToRead`): one request a run and refresh, only while a target is not known without
  it, and kept for good. A 404, or a record that does not say how it ended, is not asked for again
  (`AttemptBefore.IsUnreadable`), and nothing before it is: it would settle nothing. Any other failure is asked for again, after
  what the run's other stages need (`AttemptBefore.Tries`).
- **The run's own timeline got no answer**: its stages as last read are kept (`DeployRunSnapshot.StagesBefore`). It changed since,
  or had not finished, so it may have deployed: what runs is "not known since v2.7.1's run could not be read"
  (`NotKnownRunUnread`), whatever its stage had done, never the version before. The run is read again until it answers; a
  success of another run after its last known change (`Deployment.ChangedAt`) settles it too, as some never answer. "1 run
  could not be read" stays. A finished run that did not change keeps its stages. While the app shows its own rerun of one
  stage of such a run, the others stay unread (`DeployStageSnapshot.IsUnread`).
- **A run Azure DevOps deleted** (`DeployRunSnapshot.IsDeleted`) keeps what was known of it and is not asked for again. One
  that a target runs is carried over from a list of version 2 too.
- **Run again where it runs** (an earlier success is known): the card, the version's cell ("now") and its page all say it runs
  there, and the page and the cell's tooltip what the later attempt does (`EnvironmentLine.RunAgainText`).
- **Redeploy** chooses no run while it is not known, on any environment, and says why; the rerun's own run is among the choices
  once a success of it is known.
- **A rerun that was skipped** is in no other part of the details, so it has its own ("Run again"), and the card opens it.
- The run is read by id once no list holds it, so that it stays the reason.
- **Documented** (REST 7.1): a record's `previousAttempts` (`attempt`, `timelineId`, `recordId`) and Timeline - Get with a
  `timelineId`. **Assumed, never seen**: that they lead to how a stage's earlier attempt ended. If they do not, it stays not known.

`fixtures/run-again` shows both ends: Prod is not known, Demo is known by its earlier attempt.

## What is assumed

- A chosen branch's commit (`resources.repositories.self.version` beside `refName`): the 7.1 page lists `version` (a
  string) in the request with no description, and in the answer too; that it pins the run to that commit is assumed. It is
  how Microsoft's own command line sends `az pipelines run --commit-id` (checked 2026-12-22). What `previewRun` does with it is not
  documented. So the app does not rest on it alone: it reads the branch right before the dry run and right before the send
  and sends nothing when it moved, and it compares the commit in the answer, and says so when
  there is none. Not seen on a real
  organisation. Between the last read and the send the branch can still move; then `version` decides.
- A pipeline's repository (Definitions - Get, `repository.id`, `name`, `type`): `TfsGit` is taken as Azure Repos, and the
  repository is assumed to be in the connected project; one in another project fails to read (404) and offers no branch. The [phone](android-deploying.md#a-branch) also reads
  `repository.url`, assumed to be `…/{project}/_git/{repository}` (without the project when both have one name), and offers none of another project's.
- The redeploy pipeline's ref: the profile names none, so the run is queued at `refs/heads/{versioning.mainBranch}`
  (`main` without it); that the redeploy pipeline lives in that branch is an assumption of the app. Without a ref Azure
  DevOps takes the pipeline's default branch, so both send the same run unless the default branch differs. Revisit when
  the profile can name a ref per pipeline.
- An app's own pipeline queued as it is (`deployments.appDeploys`, body `{}`, its dry run `{"previewRun":true}`): Runs -
  Run Pipeline marks no field of the body as required (checked against the 7.1 page on 2026-12-17), so an empty body is
  documented as allowed; that Azure DevOps then runs the pipeline's default branch with each parameter's default, and
  that a dry run with nothing else answers as one with a ref does, is assumed (as Run pipeline in the web UI does), not
  seen. Not verified against Azure DevOps; the fixture answers are invented.
- That a mode's `environments` are the environments one run deploys stage by stage (so a Release deploy from Test goes
  on to Prod, and the dialog is production) is [ext].
- Refs - List: `filter` is "starts with" (so `filter=tags/v` returns every tag starting with `v`), `peelTags` fills
  `peeledObjectId` for annotated tags only (a lightweight tag's is absent or empty), `$top` "cannot be bigger than 1000".
  Its answer has no commit date or author. Branch statistics - List has them, but documents no filter or paging and counts
  ahead and behind for every branch, so the app reads the branches' commits in batches instead.

## Every way to production

The same result needs the same guard, whichever button leads to it. A new write that can start or approve a run gets its
row here, with its guards, before it is merged: `WaysToProductionTests` reads the sources, `WriteScopes` and this table,
and `DeployGuardTests` checks the guards. Where the table says the environment's name, it is every
production environment's that the action may take back (`TypedNames`), typed as the box's label writes them ("Prod-EU and
Prod-US"); the line under the box says to type it exactly as written.

"Older" and "cannot be compared" are one rule, `DeployGuards.AgeOf`, for Deploy, a rerun and an approval (through
`DeployGuards.ApprovalGuardOf`); Redeploy has its own list of sources (`DeploymentActionRules.IsOlderSource`):

- Both have a version: the lower one is older.
- The same commit of the same ref: not older.
- Anything else cannot be compared, and is never called newer: what runs there not known (no success in the runs read, runs missed since, or a stage run again), a version over a branch,
  another branch, and **another commit of the same branch**. A run can be queued at any commit (Deploy from a branch names
  one, and so can the web), so the run queued later may have the older code; its queue time is not used.
- In words: a run is "newer" only by a higher version (`SupersededDeployment.IsByVersion`, `NewerRunSnapshot.IsByVersion`);
  one that only came later is "queued later" in the warnings and tooltips, and "Later run" in the badge.
- A run of the target whose stages could not be read makes "not older" unknown, whether it has finished or not: a finished
  one may be what runs there now.

| Way | Action | Says what runs now | On production | Older over newer on production | Cannot be compared | Sent twice |
|---|---|---|---|---|---|---|
| Deploy a version | `deploy` | per environment | Enter never confirms | the environment's name typed | on production the environment's name; a dry run is always needed first | never |
| Deploy a branch the user chose | `deploy` | per environment, and the branch's latest commit | Enter never confirms | the environment's name always typed | the same: always typed; a dry run is always needed first, and the branch is read again right before the send | never |
| Deploy a mode's fixed ref, or an app's own pipeline | `deploy` | per environment | Enter never confirms | does not apply: the profile chose what is deployed, and there is no version to compare | the environment's name when what runs there is not known; a dry run is always needed first | never |
| Redeploy | `redeploy` | the target | Enter never confirms | the environment's name typed | a source not newest counts as older; the environment's name when what runs there is not known | never |
| Roll back | `roll-back` | the target, and the later stages that may run again | Enter never confirms | the environment's name always typed, also for a later stage's or one that shares the stage | the same: always typed; [stages that are not known count as production](#rules-of-single-ways) | never |
| Rerun failed jobs, Retry stage or jobs (a run of a deploy pipeline) | `rerun-failed` | per target of the failed stages and those after them | Enter never confirms | the environment's name typed | on production the environment's name; no target read or found: the first failed stage's name (the pipeline's, for the implicit stage); a failed stage that fits none beside one that does is only named in the warning | never |
| Rerun one stage's failed jobs, or Retry stage (a run of a deploy pipeline) | `rerun-stage-failed` | per target of the stage and of those that may run after it | Enter never confirms | the environment's name typed | on production the environment's name; no target read or found: the stage's name; stages that only may follow and fit none: one sentence, and Enter never confirms | never |
| Rerun one whole stage, also one that succeeded (the same) | `rerun-stage` | the same | Enter never confirms | the environment's name typed | the same | never |
| Approve, in a list or opened beside | `approve-deployment` | the verdict of every target the stage deploys | Enter confirms, unless it is older or cannot be compared | Enter never confirms, the environment's name typed | on production the environment's name; no target waits for it: the stage's name (the pipeline's, for the implicit stage); it cannot be answered until the approval and the targets are read | never |
| Approve on the phone | `AnswerApprovalAsync` | the same, with every part of it read in this visit | Android asks who it is, always | the environment's name typed, then Android asks | as Approve; read and compared again after Android's yes, and not sent when anything differs | never |
| Deploy or Redeploy on the phone | `StartRunAsync` | per environment, read again after Android's yes and not sent when anything differs | Android asks who it is, always | the name of each production environment always typed (`QueuedRunPlan.NamesAlways`), another app's too, also without anything older; one [not known](#rules-of-single-ways) counts as production | the same: always typed; a dry run is always needed first | never |
| Roll back on the phone | `RollBackAsync` | the target and all it may reach, read again after Android's yes and not sent when anything differs | Android asks who it is, always | the name of each production environment it reaches or may reach always typed (`RollBackPlan.NamesAlways`); a later stage that is no target's counts as production | the same: always typed; there is no dry run | never |
| Tag a version on the phone | `CreateTagAsync` | as Create a tag, with every target that tags are deployed to where it is not known, read again after Android's yes and not sent when anything differs | Android asks who it is, always | the name of each production environment it may deploy to always typed (`TagPlan.NamesOf`), also over nothing older; with what it deploys not known, of every production of the profile | the same: always typed, [unless the last tags show that it starts nothing](tags.md#when-no-name-is-typed) | never |
| Reject | `reject-deployment` | the same | starts nothing | starts nothing | as Approve; on the phone Android asks who it is | never |
| Run new, from a run or a pipeline | `run-new`, `pipeline-run-new` | does not apply | refused for a pipeline the profile deploys with (`DeployPipelines`); any other is not known to deploy | does not apply | does not apply | never |
| Queue a pull request's check again | `Re-queue a check` | names the targets its pipeline's stages deploy, and says that what runs there was not compared; nothing for a pipeline with none | Enter never confirms | not known: the next column | the environment's name typed when one of those targets is production | never |
| Create a tag | `create-git-tag`, `create-git-tag-message` | each target of a deploy pipeline that the last tag of its kind started; when that is not known, each the profile deploys tags to; none when all those pipelines build other repositories ([what is not covered](tags.md#the-dialog-of-any-tag)) | Enter never confirms | the environment's name typed | the environment's name typed, [unless the last tags show that it starts nothing](tags.md#when-no-name-is-typed) | never |
| Cancel a run | `cancel-run` | does not apply | starts nothing | does not apply | does not apply | may be: the same result |

**A run the profile does not allow** (`DeployGuards.NotAllowed`), started in the web for example: a rerun and an approval
warn "The profile does not allow this branch for Prod." (or "this tag", "a pull request's code") when no mode for that
environment deploys from the run's ref (`DeploymentRules.DeploysFrom`), on any environment. It is a warning only, with
no name to type of its own. A redeploy is judged by its source; a run of another pipeline than `deploy.pipeline`, or an
environment without a mode, says nothing.

**No production environment** (`ConnectionProfile.NoProductionWarning`): every guard here depends on a profile
environment marked `production`, so with deploy targets and none marked, a line above the targets on the Deployments page
and one at Environments in Settings › Team profile say that nothing is guarded.

Not a write that starts a run, and so not guarded: completing a pull request, after which a pipeline's own trigger may
run (its approvals still apply). "Never sent twice": the real run, a stage's retry, an approval and a re-queue are not
sent again after a 503 with `Retry-After` (`AdoHttp.PostOnceAsync`, `PatchOnceAsync`, `PatchOnceWithoutBodyAsync`); the dialog then says that it is not known
whether it arrived. A dry run starts nothing and is retried.

### Compared again at Confirm

Deploy, Redeploy, Roll back, a rerun and Approve (Reject starts nothing): just before the request, what each target runs is
compared with what the dialog said. Deploy, Redeploy and Roll back compare the runs on their way there too (the ids of
`Incoming`, those that only may go there included), and stop at a run whose stages could not be read since, which may have
deployed something newer. Roll back compares the targets of the later stages, and those that share its stage, as well as its own,
and reads its run again, always ([what has to be the same](#rules-of-single-ways)).
`DeploymentLists.ReadLatelyAsync` gives the targets:

| Where it deploys | Read at Confirm | Requests |
|---|---|---|
| production (any environment of the dialog; a roll back's later stages too) | always, right then | one read of the targets ([its requests](deployments-releases.md#deployments-core)) |
| elsewhere | only when they were read more than a minute ago (`MaxAge`), or came only from the cache | none, or the same one read |

A read takes at most 30 s (`MaxWait`), and opening a dialog never forces one. Changed, or not read: nothing is sent, the
toast says what runs there now or why it is not known, and the dialog has to be opened again
(`DeployLastLook`, the reruns' `readAgain`, `IDeployTargetSource.RequireSameAsync`). What
took the stage's name because nothing could be compared is not compared again. `DeployConfirmTests` checks each.

### Rules of single ways

**A roll back** (`RollBackPlan`) of a run that was not read is refused: an unknown run is not a finished one. So is one whose stages
were not read, or do not have the target's: the dialog counts every target its pipeline may deploy as reached, and says why it cannot be sent.
Right before the send the run and its stages are read again (`LoadDeployments.RunAgainAsync`, 2 requests, `RollBackPlan.LookAtSourceAsync`): finished still, the same
stages in the same order, each at the same attempt with the same result. Anything else, or not read, sends nothing. One list says what else it reaches (`Reached`), for
the warnings, the names, what is compared and what is shown as started.

**A rerun** (`RerunFailedJobs.Deploys`: a run of one of the profile's deploy pipelines; one that validates a pull request
only when a stage that runs again is a target's, which the stage decides and never the ref alone)
reads the targets before its dialog opens (`RerunStarter`, `IDeployTargetSource`, implemented here by
`DeployTargetSource`; the pane says "Reading what runs now where … deploys…", and leaving the page stops it). It uses the
targets a page holds when they were read at most a minute ago, else reads them (the targets' own requests), then the run
by id when no list holds it (1) and a redeploy's source (1). What it reaches (`DeployGuards.RerunDeploys`): the
targets of the failed stages and of every stage after the first of them, since the timeline does not say which stage
depends on which. An older version elsewhere than on production warns and turns to the danger style, as Deploy does. "Has
v2.8.0 waiting for approval already" names a deployment that is there for sure, never one that only may go there
(`Deployment.MayGoTo`).

**One stage again** (`RerunStage`) has the same rules by the same code (`RerunGuards`), however the stage ended. It reaches
the stage and [what may follow it](pipelines.md#actions-on-a-run). Right before the send the run and its stages are read again as
for a roll back (`IDeployTargetSource.RequireSameRunAsync`, `RunAsShown`, 2 requests): not finished, or a stage with another
result or attempt, sends nothing. Once sent it is among the app's started runs (`StartedRuns.AddRetry`), so what it puts
back is not called current before its new attempt has been read. What may follow (`StartedRun.MayFollow`) is at once shown as
what may go there (`DeployStageSnapshot.MayRun`), until a later read shows that it began or that the run ended. Roll back names
none. Of a target that only such a stage reaches the warnings say "may".

Rerun failed jobs says nothing of later stages that fit no target: there they are every later stage, not what waits for it.

**A pull request's check queued again** (`RequeueCheck.MayDeploy`) is judged as a rerun of a pull request's run is, by the
stage: a target counts when its pipeline is the check's and its stage is one of the pipeline's named stages. Whether that
stage runs for a pull request is the pipeline's own condition, which the app cannot know, so the dialog says "if they run".

What must change together: an action's rule or reason (`DeploymentActionRules`, the action's `Check`,
`DeploymentActionsTests.Each_action_says_why_it_does_not_apply`); a body (`DeploymentActionRules.DeployRun` or
`RedeployParameters`, `PipelinesClient.RunBody` or `PlainRunBody`, `BuildClient.RetryStage`, the manifest's `body` texts,
`DeploymentActionsTests` and `AppDeployActionsTests`); a choice (`DeploymentForm`, the form's `Fill`, `DeploymentFormView`, the arguments above);
the production rules (the table above, `DeploymentPlan.Names` and `DeploymentPlan.IsOnProduction`, `ActionRequest`'s `ConfirmsOnEnter` and `RequiredName`, `DeployGuardTests`, `ActionPipeline.IsTypedName`,
`ConfirmDialog.PrimaryTakesEnter`, `ActionFormTests` and `ActionFormDialogTests`); what is logged (`LogSafetyTests`);
the profile fields they read (`DeploymentSettings.cs` and `DeploymentProfileTests`); what shows before a read
(`StartedRuns`, `DeploymentOverlay`, `QueuedRunPlan.Announce`, `StartedRunsTests`).

What must change together: the row (`DeploymentTargetRow`, `DeploymentTargetRowViewModel`, `DeploymentPresenter` and
`DeploymentTargetRowLayoutTests`); the detail pane's links (`DeploymentTargetDetailViewModel.LinksOf`, its view and
`DeploymentsPageTests`); a target action (`DeploymentActions`, `OpenDeployTarget`, `DeploymentsKeyboard`, the detail
view's buttons); an approval judged by the targets (`IApprovalTargets`, `ApprovalLists.UseTargets`, `ApprovalRules.WithTargets`,
`DeploymentApprovalTargets`, `DeploymentRules.ApprovalVerdictOf`, `ApprovalRulesTests`, `LoadDeploymentsTests`); the
page's requests (`RequestCountTests`).
