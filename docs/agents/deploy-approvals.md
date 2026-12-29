# Deploy approvals guide

The approvals that wait for me on home, and those that wait for others on the Deployments page. An answer here starts
or stops a deployment, so read the whole guide before a change. The root [AGENTS.md](../../AGENTS.md) rules apply:
read it first.

The rules are in Core, shared with the phone app; its own page, its question and its prompt are in
[Writing on the phone](android-writing.md#an-answer-to-an-approval). A change to a rule here changes both.

It is in `Features/Pipelines/`, not a slice of its own: an approval is a stage of a run that waits. Its public
contract is `ApprovalPanel`, `ApprovalSections` (home), `ApprovalGroups` (the Deployments page), `ApprovalRow`,
`ApprovalDetailView`, `ApprovalKeyboard` and `IApprovalPage`.

## Whose approval it is

- **Mine** (`ApprovalRules.IsMine`): pending; a step still pending is mine, or a group's and Azure DevOps lets me
  answer it; I am not a blocked approver; I have not answered it. On home the block is left out when nothing waits,
  except to say that it could not be read.
- **For others** (`ApprovalRules.IsForOthers`): every other pending one of the project. **Only the Deployments page
  shows them**; home, notifications, badges and the tray never count them. The longest waiting come first, at most
  `ApprovalRules.MaxOtherApprovals`; a cut list says how many of how many it shows, and when the project's list itself
  was cut (`ApprovalRules.ListTop`). The group starts closed and stays as it was
  left until the app closes; a selected approval of mine that moves into it on a refresh opens it.
- **May I answer one for others** (`ApprovalRules.CanApproveForOthers`): pending, not blocked, not answered by me, no
  step of mine still to come, and the permissions Azure DevOps returned for me include `update`. **Anything else is
  "Only see"**: `resourceAdmin`, `reassign`, names and group membership count for nothing.

## Never answered blind

- One, **mine or for others**, is answered only when its run, stage, resource and newer-run verdict come from a successful read **of
  the latest refresh in this session** (`ApprovalSnapshot.Details`, `ApprovalSnapshot.ResourceRead`). Else Approve and
  Reject are off everywhere (`ApprovalAnswerRules.Check`: buttons, keys, palette and `--action` alike), with the reason.
- A part that failed counts as not read. A failed refresh takes all of them back. **The cache never counts as read**:
  those marks are not cached.
- With deploy targets, their verdict must be from this session too, for an approval of a pipeline they cover
  (`IApprovalTargets.State`, `IApprovalTargets.Covers`). When no target waits for a pending one, targets read before it
  was first seen know nothing of it, so they count as not read for it (`IApprovalTargets.StateOf`,
  `DeploymentLists.IsReadSince`).
- While Azure DevOps refuses the runs the targets are not read at all
  ([Limited access](limited-access.md#what-is-kept-and-asked-again)). They then count as failed, not as "nothing to say"
  (`DeploymentApprovalTargets.State`), and the reason names the refusal (`ApprovalSnapshot.TargetsRefused`).
- An approval opened beside, also from a notification, follows the same rules: it is read by id or taken from the list,
  and its tab holds its own lease on the targets while the approval waits (`AppServices.DeployTargets`).
- Before the `PATCH` for others the approval is read again; no longer pending or allowed, and nothing is sent.

## Newer run

`ApprovalRules.Newer`: a later run of the same pipeline whose same stage deployed, is running, waits, or ran and did
not succeed. A stage that a check stopped or that was skipped deployed nothing and does not count. The furthest wins,
then the newest.

- The warning says what approving would do, in the pane and in both dialogs (`ApprovalRules.NewerWarning`). **This rule
  knows queue times only, so it says "queued later" and "may deploy older code", never "newer"**; only a higher version
  is newer (`NewerRunSnapshot.IsByVersion`).
- When a deploy target waits for the approval, the target's verdict replaces this rule and its words are shown as they
  are ([Deployments page](deployments-releases.md#deployments-page)). `ApprovalRules.WithTargets` is the one
  place that joins an approval and the targets, for the rows and for the side tab.
- **Which page's targets judge** (`ApprovalLists.UseTargets`): each opened page keeps its own `IApprovalTargets` while it
  is hidden, so the latest one that is needed (`IApprovalTargets.IsNeeded`) judges. One that is not needed is not read,
  and says `Reading`, never "read, and nothing to say". Without a verdict, a newer run that deployed to a resource the
  profile marks as production counts.

## Older, or not known, on production

`ApprovalAnswerRules.TakesBack`, from `IApprovalTargets.GuardOf`. The guards of every way to deploy are in one table:
[Every way to production](ways-to-deploy.md#every-way-to-production).

- When approving puts an older version over what a production environment runs or is being given, **or the two cannot be
  compared** (`DeployGuards.ApprovalGuardOf`; what that means is in the same place), Approve asks for the
  name of each such production environment, Enter does not confirm, and the dialog says what could not be compared.
- An approval of a deploy pipeline that no target waits for asks for the stage's name, whatever its resource is called.
- **Approve compares again at Confirm** (`IDeployTargetSource.RequireSameAsync`). Changed, or not read: nothing is sent.
  The rule is in [Compared again at Confirm](ways-to-deploy.md#compared-again-at-confirm). Reject starts nothing, so it
  does not compare.
- Reject never asks for a name.
- A run whose branch or tag the profile does not allow for that environment gets a warning only
  (`DeployGuards.NotAllowed`).

## Answering

`ApproveDeployment`, `RejectDeployment`, `AnswerApproval`.

- Always confirmed, never direct. The dialog says what starts or stops, how many approvals are still needed, and, for
  others, that the answer is recorded in my own name. Never a reassign or a bypass.
- Reject is a danger action: the stage fails, the later ones are skipped, the run ends as failed, and one rejection is
  enough.
- **The answer shows at once and is never sent twice** (`AnsweredApprovals`, per connection while the app runs): the
  buttons are off while it is sent and after it, also when the next read fails, and a list read that **started before
  the answer** does not bring the approval back. A failed send may be tried again; a sign-in page instead of an answer
  is a failed send.
- **Approved or Rejected only when the answer shows it** (`ApprovalAnswerRules.Shows`): it names this approval, with the
  answer sent, mine where it has steps. Anything else, also an accepted write whose answer could not be read, is "It is
  not known whether your answer was recorded": nothing is sent again by itself, and the lists are read again.
- A work item's and a pull request's side tab read their item by id after an action, never from a list's row.
- After either, the approvals and my runs refresh.
- **A picked approval that left the list stays** with the reason (`RowSelection.Kept`), and Approve and Reject are off
  for it, also before its own read says how it ended: [What the user reads stays](../../AGENTS.md#adding-a-list-slice).

## What is read, and when

`ApprovalLists`, one `SyncSource` per connection; `RequestCountTests` holds the counts.

- One list call; the app decides which are mine. Nothing waits for me: that one call is all.
- **Shared with the deploy targets** (`ApprovalRounds`): both lists poll every 30 s, and the second to ask within 15 s
  reads in the first one's `ApprovalRound`: its list, the runs by id and the timelines of unfinished runs. A finished run's
  timeline is always read anew, because the targets keep it for good. A list never gets the same round twice. F5, an
  answer, and a run the app started, reran or cancelled end the round, so nothing from before them is shown after. Answering reads
  the approval itself, never the round. A run both ask for is sent once or twice, by which of them asks first: a test of
  the count makes the order (`PageRequestTests`).
- For mine: their runs, newer runs per pipeline, timelines, and the resource and timeout once per approval. A failed
  part is unknown and the rest stands.
- **The others cost nothing more until their group is open** and the page shown (`ApprovalLists.WantOthers`). Then
  they are read after mine, on their own, so a failure there costs only the others.
- Opened by id: `ApprovalItemTab` from the list when it holds it, else `LoadApprovals.ByIdAsync`, which maps it as the
  list does.

## Rows and pane

- One stage can wait for several approvals (`DeployStageSnapshot.OtherApprovals`), each with the target's verdict.
- One stage can deploy several targets (`IApprovalTargets.TargetsOf`): the row says "orders-api and 1 more to Test", the
  pane and both dialogs name them all (`ApprovalRules.DeploysSentence`).
- With approvers in order, only those whose turn it is are asked; the rest are "then …".
- The instructions are plain selectable text, never rendered.
- "Newer run" (a higher version) or "Later run" (only queued later) is the only amber badge. Until a row's details are read it says so instead of "You can approve".
- A and X are Approve and Reject as on a pull request: keys may clash across kinds, never within one.
- An approval on [the implicit stage](pipelines.md#stages) speaks of the run's jobs, not of a stage.

**The pane** (`ApprovalPaneTop`, `ApprovalDetailView`), from the top:

- **The box above the buttons** (`ApprovalAttention.Of`), the most important first: it is answered or over; the newer run,
  with its button; why it cannot be answered; whom it waits for; what the targets warn of. Nothing is cut or left out. After
  my answer the warnings and the button stay while anyone can still approve it (`CanStillDeploy`), as they were when I
  answered if the targets are read no more (`ApprovalAnswer.IsJudged`, also when they judged that nothing supersedes it: no
  request), and a run that came after it is said by the approval's own rule; once it is over they go. How it ended wins over my answer: "It was rejected by …", never a success colour, on
  the row too. How many more are needed comes from the latest read that has my answer.
- **The buttons**: Approve, Reject (red words only: the filled red button is the dialog's), Open the run (beside). Approve is
  coloured only while it waits for me; for others they read "Approve for them…", at every width, and "Reject…". More: the copies and Open in
  browser (O).
- **What runs now and what comes** (`ApprovalTargetRow`), a row per target, once the approval is read in full; the verdict
  is the guard's own (`DeployGuards.ChangeOf`). Not known is said, never shown as newer. No known target: no card.
- **What is new** (below), the instructions, the facts (branch and commit always), the approvers, the run with its stages.

## What is new

`ApprovalNews` shows what the version coming has that the one running lacks. **It is information only**: no guard, check or
button reads it, and what could not be read says so.

- Only for a target whose app is the profile's `versioning.repository`, when both versions are tags of its pattern and the
  one coming is newer. Read once for each different version running.
- Read by `IApprovalContents`, which the Releases slice implements (`ApprovalContentsSource`), handed over by `AppServices`:
  Pipelines may not use Releases.
- Read after the selection has **rested a second** (`ApprovalNews.Rest`) with the pane and the window shown; leaving or hiding
  within it sends nothing, and it starts anew. Kept for each pair of tags. `IPaneRefresh.WhenReadAsync` ends the rest at once, for a screenshot or a test.
- Requests: the version tags, when no page holds them (6), the range, the same range the other way round, one artifact query
  and the work items; the stories above them once their level is known (`TeamBacklog.Known`; until then the items are flat,
  and no request asks for it). Then none; F5 in the pane reads the work items again
  (`What_is_new_in_an_approval_takes_5_requests_after_the_tags_and_none_when_refused`).
- The other way round finds what the running version got on its own line, such as a hotfix: named ("Already in v2.7.1: 4103"),
  not counted.
- [Refused](limited-access.md): with the repositories refused nothing is sent; with the work items refused only the commits
  are counted. Both say so.
- A work item Azure DevOps leaves out of its answer (deleted, or not shown to me) is counted and said; "linked to no work
  item" only when the artifact query gave none.
- The work items are links of the pane while they are listed and their card shows (Show them, `show-new-items`), so j/k walks them.

## What must change together

- **A field**: `ApprovalSnapshot` (cached, `ApprovalsJsonContext`), `LoadApprovals.Map`, `ApprovalRowViewModel`,
  `ApprovalRow` and `ApprovalTwoLineRow`, the pane, the fixtures.
- **Whose it is, or newer run**: `ApprovalRules`, `ApprovalRulesTests`.
- **An answer**: `ApprovalAnswerRules`, `ApprovalTargetRules`, `AnswerApproval`, its action's file, `ApprovalTests`, `AnsweredApprovalsTests`.
- **What the pane says first**: `ApprovalAttention`, `ApprovalPaneTopTests`; its layout: `ApprovalPaneViewTests`.
- **Fixtures**: a131 is mine; a130 mine through a group, with a newer run; a132, a115 (I may answer it) and a129 are
  others'. Each is also answered by id where a test or a side tab needs it.
