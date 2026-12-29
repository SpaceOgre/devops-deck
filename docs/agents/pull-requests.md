# Pull requests guide

The Pull requests page, its rows, and the pane with everything but the checks, the threads and the diff, which have
guides of their own. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first.

| You touch | Read also |
|---|---|
| A check, its link, tests, Re-queue, Make optional | [pull-request-checks.md](pull-request-checks.md) |
| A thread, a like, a reply, a mention, suggesting people | [pull-request-threads.md](pull-request-threads.md) |
| The Files tab, the tree, a diff, comments in it, one commit's changes | [diff-viewer.md](diff-viewer.md) |
| The queue's place and words | [merge-queue.md](merge-queue.md) |

`Features/PullRequests/` is the page, second on the rail, and the pull request half of home. Home, the [Merge queue
page](merge-queue.md) and a tab in the [side pane](shell-and-panes.md#side-pane) show the same pane, so a change of
the pane is seen in four places. Every `--action` name is in the [arguments
table](running-and-screenshots.md#fixture-mode-and-app-arguments), every key in the [key
table](shell-and-panes.md#pane-focus-and-keys).

## The page's groups

Across every repository of the page's project, or of [all projects](projects.md#a-page-over-all-projects) (`PullRequestProjects`),
where each row says its project and one view and filter work on all:

- **Needs my review**: active, not a draft, not mine, and I am a reviewer **by name** who has neither voted nor
  declined. A group I belong to does not count: the search by reviewer matches direct reviewers only.
- **Created by me**: my active ones, drafts included.
- **Other** (this page only, collapsed): the ones I review that are drafts or that I voted on. Its rows load no checks
  or comments until selected ([Details of one selected row](#details-of-one-selected-row)).
- A line **expands or collapses all** (the page's Other group; the Comments tab's resolved group and earlier replies
  in the threads its filter shows; an open diff's threads; the file tree). The palette names the list it acts on. The
  tree keeps the open file's folders and what a filter matches open, and moves a hidden cursor to its nearest visible
  folder.

## Views and filters

- **Views** (`PullRequestViews`; home has none): **Mine** (the groups above), **All active** (every active one of the
  project, one flat list, newest first, at most `LoadPullRequests.MaxAllActive`, with a line that says when it was
  cut) and the user's **saved views** (a name for a scope and its filters). All active is flat because the repository
  is on every row and is a filter; headers per repository would say it a second time. Its rows load no checks or
  comments, as Other's.
- A saved view is not called "Mine" or "All active". Saving under a name that exists replaces that view, and the
  dialog says so; renaming to another view's name is refused, and Delete asks first. Views are the user's, in `settings.json` (`pullRequestViews`), never in a profile. The page starts
  on the view shown last. The dialog is the page's own, not the action pipeline: nothing is sent.
- **Filters** (`PullRequestFilter`, `PullRequestFilterRules`, `PullRequestFilterBar`) work in memory on the rows
  loaded: every word of the text in the title, or the id; repository, author, reviewer, target branch, tag, draft, and
  Flagged by me. Each one set is a chip that removes it. The filter and its rules over `PullRequestSnapshot` are in Core,
  where [the phone](android.md#pull-requests) uses them too; `PullRequestRowFilter` is what the desktop's rows add.
- A change of filter or view keeps the selected pull request when it is still shown (by id, also across views), else
  selects the first row (`RowSelection.Keep`, once the change is applied). Switching to All active before its first
  answer waits for the rows.
- The filter box and the buttons share one row, or two when the list is narrow (`PullRequestFilterRow`); Tab follows
  what is shown. `/` is read as typed text, so it works on layouts where it needs Shift.

## Abandoned pull requests

A tick in the Filters panel, off by default, adds a last group: those abandoned in the last 30 days. Not on
home and not on the Merge queue page.

- **It adds a group and hides no row**, so it is not a narrowing filter (`PullRequestFilter.Narrows`: the empty lines
  ignore it), but Clear and its chip turn it off. Mine lists those I created or review by name, All active every one
  of the project, a saved view follows its scope and its other filters. A built-in view has no filters, so choosing
  one turns the tick off.
- **Its rows are greyed and its pane is read-only.** Every write but Reactivate is off with one reason
  (`PullRequestRules.AbandonedReason` through `PullRequestRules.Closed`). A key and `--action` start the same bound
  actions, so they send nothing either; the palette lists none of them (`PullRequestActions.OnAbandoned`) and the
  footer leaves their keys out (`PullRequestDetailViewModel.IsReadOnly`). Viewed marks still work: they are kept in the app.
- **An earlier direct write's Undo is refused** once the pull request is completed or abandoned
  (`ActionRequest.UndoBlocked`, asked when Undo is pressed). `PullRequestLists.Latest` looks at the row's snapshot and
  at every list the connection holds then; one that reads it closed wins. One abandoned while the tick is off is not
  known to be closed: Azure DevOps answers for it.
- **Reactivate** (`ReactivatePullRequest`) is the one write it takes. It asks first, never direct: it notifies
  reviewers and may evaluate votes and policies again, and the dialog says so with "may", since that is not
  documented. Send reads the pull request by id first; when it is no longer abandoned nothing is sent. The palette
  lists it on an abandoned one only, where the selected thread's Reactivate would otherwise read the same.
- **After Reactivate the selection stays**: the row is active at once, and is held until each held list has been read
  after the write (`PullRequestPanel.FollowReactivationAsync`); it is given up when another row is selected or a read
  fails. A row's own refresh reads the abandoned list for an Abandoned row (`PullRequestLists.RefreshFor`).
- **Abandoned while selected.** With the tick off it leaves its group at the next refresh, as a completed one, and stays as a kept row while it is selected (`RowSelection.Kept`, read by id). With the tick on,
  the selection waits for a read of the abandoned list that **started after** the active list dropped it
  (`AbandonedPullRequestLists.RefreshNowAsync`): an answer already on its way may be older than the abandoning, so it
  decides nothing. The wait ends on that read's own outcome, never on the list's last error: found, the pull request
  stays selected in Abandoned; not found (completed instead) or not read, it stays in its place as a kept row. A filter or scope change gives the wait up; on a hidden page the wait starts when the page is shown
  again.
- **One row per pull request**: while the lists are out of step it shows in the active group only (`ApplyFilter`).
- The 30 days are cut when a value is shown as well as when it is read, so a list from disk shows none older.

## The row

`PullRequestRow`, two lines (`Size.Row.Double`), the same on every view, group and on home. Line 1 is what people scan and
say: status dot, title, id, age. Line 2 starts under the title: author (not on mine), repository, target branch, tags, a pencil with the number of my
[drafts](draft-comments.md), my flag, then the badges.

- **The dot**: neutral for a draft, failed for a conflict or a removal from the merge queue, else the [checks'
  summary](pull-request-checks.md#which-checks-count).
- **What gives way** (`PriorityRowPanel`, `FitSwitch`): line 1 trims only the title. Line 2 drops the flag, then tags,
  target branch and repository, then the badges take their compact form, and last the author, whose picture and name
  go together. The pencil stays: a draft forgotten is a comment nobody gets. `PullRequestRowLayoutTests` sweeps the widths with every gallery sample.
- **Target branch** (`PullRequestPresenter.TargetNote`): shown only when it is not the repository's default. The
  default is the list's own `repository.defaultBranch` when the answer has it, else read with the project's
  repositories, once a day (`RepositoryDefaultBranches`); while unknown, `main` stands for it. A repository missing
  from that list reads it again at most once an hour. Each of these reads asks Azure DevOps, and
  [the releases and the forms](platform.md#sync) use its answer.
- **Unresolved comments** counts what the pane shows as unresolved ([which threads
  show](pull-request-threads.md#which-threads-show)), so the two agree. **Review state** badges are only Approved and
  Changes requested; a waiting row says nothing.

A new field of the row: `PullRequestSnapshot` (cached as JSON, `PullRequestsJsonContext`), `LoadPullRequests.Map`,
`PullRequestRowViewModel.Update` with its text from `PullRequestPresenter`, its place in a line's `GiveWay` order,
`PullRequestRowSamples`, `PullRequestRowLayoutTests`, the fixtures. A badge also needs its compact form and a tooltip.

## The pane

`PullRequestDetailViewModel` with its parts, each a class of its own: `Checks` (`PullRequestChecks`), `Comments`
(`PullRequestComments`), a diff and its files (`DiffFiles`). What a part reads is in its `Loads`; the pane's one
`Loads` holds them, so a new selection stops it and the pane disposes it.

- [The header, the attention box and the one row of buttons](#above-the-tabs) stay on top of four **tabs**: Overview,
  Comments, Files, Commits. Overview comes first because it answers "can this merge?": the description (a long one folded
  with **Show all**, `FoldedContent`; opened, it stays open for that pull request), then checks beside reviewers
  (`SectionPair`), then work items. The reviewers' heading says how many approved, and under it stands each reviewer policy
  in Azure DevOps' own words, never "1 of 2": whose vote counts is the policy's to say.
- **A pull request opens on Overview at the top; going back to one shows the tab it was left on** and each tab's
  scroll place (`PullRequestPaneMemory`: the last 50, in memory). One tab kept across pull requests was tried and
  dropped: with it, moving down the list read the Files or Commits of every row passed. A refresh never
  changes the tab. The view restores the scroll place once the tab is tall enough, unless the user scrolls first.
- **A key never acts on a thread the user cannot see**: from another tab the thread keys show Comments, and what is
  sent at once waits for a second press ([Thread actions](pull-request-threads.md#thread-actions)).
- **Before the threads are read** the Comments tab shows the row's unresolved count as "2/…", never as a total.
- Commits: newest first by commit time (the endpoint's order is not documented), 20 shown of at most 100 read. A click
  shows [the commit's changes](diff-viewer.md#one-commits-changes) in the pane; its web address is
  `OpenInBrowser.CommitUrl`, which gives none for an id that is not 40 hex digits.
- **Opened by id** (`pullrequest:4821`, `PullRequestItemTab`): its row from a list when one holds it, else
  `LoadPullRequests.ByIdAsync`. One read by id may be completed or abandoned (`PullRequestSnapshot.State`): every
  write is then off with its reason.
- Home and the Merge queue page compose `PullRequestPanel`, `PullRequestSections`, `PullRequestDetailView`,
  `PullRequestKeyboard` and `IPullRequestPage`: the slice's public contract. Keep their shapes.

A tab: `PullRequestTab` and `PullRequestTabs`, `PullRequestKeyboard`, the palette entries in `PullRequestsFeature`,
the view's `TabBar` and scroll viewers, `PullRequestKeyHints`, `PullRequestTabsTests`. A new action: [the list in the
actions guide](actions.md#a-new-action); here its descriptor is in `PullRequestActions`, its line in
`PullRequestDetailViewModel` (a thread's in `PullRequestComments`, a check's in `PullRequestChecks`) and its key in
`PullRequestKeyboard`.

### Above the tabs

`PullRequestPaneTop` (the pane's `Top`) says what shows; the actions, their checks, words and requests are the pane's own.
The pieces are the design system's ([Detail pane pieces](design-system.md#detail-pane-pieces)).

- **The attention box** (`PullRequestAttention.Of`, in Core): at most three lines, the most important first, whose status is
  the box's colour. In order: closed, or a draft (each stands alone); merge conflicts; required checks failed or expired;
  who rejected it or waits for the author; which reviews it waits for; required checks running or waiting; the merge queue's
  words; and, only when nothing stops it, that it is approved with the required checks passed. Only what was read is said:
  before the details are read that may be nothing, and then there is no box. Optional checks and open comments are not in it.
- **The buttons**, coloured first: **Reactivate** alone on an abandoned one, **Publish** on a draft (votes and auto-complete
  off, with the reason under the row), **Set auto-complete** on my own, else **Approve**. A completed one has only More.
- **The vote is one button.** Without a vote of mine a click approves (the dialog asks first) and the arrow has the other
  votes. With one it says it ("Approved", "You rejected") and only opens the menu: that vote is ticked and **Reset my vote**
  is last. A vote Azure DevOps reset is no vote, so it is Approve again.
- **Auto-complete is on** opens who set it, with which merge strategy, and Cancel.
- **More**: Mark as draft (my own), Flag or Remove flag, Send to Claude, Copy id, Copy link, Open in browser, and what did
  not fit in the row. A completed one has **New tag…** first ([its merge commit](tags.md#the-parts)); nothing else writes on a
  closed one. The Merge queue page's own actions stand first.
- **The note** at the right, on my own only (`PullRequestPresenter.OwnNote`): the place in the merge queue, else that my own
  vote does not count, when the branch's policy says so.
- **"Read 10:30"** stands out, with "press F5", when the pane is more than two minutes older than the list or tab that holds
  it (`IPullRequestDetailHost.LastRead`), or a read failed; not while it is being read, and never on a closed one.

A new action: a button in `PullRequestDetailView.axaml`'s row or a line of `PullRequestPaneTop.More`; `PullRequestPaneTopTests`
fails while one is in neither. Also there: `PullRequestAttentionTests` (the box) and `PullRequestPaneTopViewTests` (every state
from 400 px, also with large text).

## What is read, and when

Each read below is a `SelectionLoad` or a list's; `RequestCountTests` holds how many requests each step takes, and a
change of those numbers is a decision.

- **Lists**: Mine's two searches (`PullRequestLists`), All active (`AllPullRequestLists`) and Abandoned (one per
  scope, `AbandonedPullRequestLists`), each shared per connection by every page that shows it. All active and
  Abandoned are leased only while shown, so they do not poll otherwise.
- **Details for the rows shown** in Needs my review and Created by me, at most 50, six at a time, after the lists:
  threads, statuses, policy evaluations. A failed one fails that refresh: the old list stays and the error shows above
  it. Created by me reads less at a poll: [Details kept between refreshes](#details-kept-between-refreshes).
- **On selection**: the linked work items (with those mentioned, in one batch), the threads when the list had none,
  the description when the list's was cut (Azure DevOps cuts it at 400 characters), mentioned pull requests no list
  holds.
- **When a tab is first shown**: commits, or the files (iterations, the latest one's changes, the threads tracked to
  it). They are kept on the row until the list's next refresh, and then read again only while their tab is shown.
- **F5** ([the rule](shell-and-panes.md#shell)) reads what this pane read or failed to read, each once: what the
  list's row does not bring, the opened tabs' reads, and an open file or commit only when that read failed, since what
  was read is fixed by its commit ids. The list's refresh reloads the selected row first, and the pane leaves what was
  started since F5's mark (`SelectionLoad.StartedSince`).

### Details kept between refreshes

`PullRequestDetailReads` (one per connection, in memory) keeps the threads, statuses and evaluations last read of each of
**my own** pull requests. A poll reads them again only when

- the list's row differs: title, votes and reviewers, a push, draft, auto-complete, merge result, tags (`RowOf`);
- they would get older than five minutes before the next poll of a shown page (`MaxAge`);
- a pane or a shown tab has the pull request (`IPullRequestDetailHost.Shows`);
- something outdated them: F5 and Refresh (`PullRequestLists.RefreshAll`), a run of it that a run list saw start or
  finish (`ListSightings`);
- it was written to, from the page, the merge queue or a tab (`Written`): then at every poll until one that started a
  minute after the write (`SettleTime`), as Azure DevOps may answer at first with the policies from before it.

What moves by itself is read at every poll all the same (`Moving`): statuses and evaluations while a check runs, or waits
with a run or for a posted status, and the statuses of one in the merge queue. The list says nothing about **comments and
finished checks**, so:

- **Needs my review is always read whole.** It waits for me, and nothing in it may be a minute late.
- On my own, a new comment (the count on the row and the "Activity" notification) can show up to five minutes late while
  the page is shown, and up to about nine when it was left (the next poll, five minutes later, reads everything). A hidden
  window's notification read uses nothing kept, and comes after everything kept has expired (`MaxAge` is under
  `SyncSchedule.HiddenInterval`), so the row has the comment a toast spoke of once the window is shown.
- A failed read is not kept.
- **No write goes by kept details.** Re-queue and Make optional are off with them, until the pane's own read is in.
  Auto-complete (the merge strategies allowed) reads the evaluations itself then, one request (`FreshPolicies`), and an approval
  ([whether it counts](#whether-my-approval-counts)) always does. Auto-complete does so too for a row whose details were never read or
  failed (`DetailsLoaded` false: All active, Other, C pressed before the pane's read is in), as "not read" is not "no
  policy"; a row with its own details costs none. Auto-complete is not asked for when the read fails, the approval says that it is
  not known whether it counts, and no dialog opens once the pull request is no longer the one the pane shows. What else a write checks
  (votes, draft, auto-complete, tags) is the list's row, read at every poll. A new write that uses checks, policies,
  statuses or threads needs one of the two.
- A row with kept details has `PullRequestSnapshot.DetailsReadAt`: it is stamped with that time, not the list's, and a
  pane that selects it reads its own (`NeedsDetails`), as does a tab beside. `ChecksReadAt` is the same for the checks
  alone: a hidden tab's dot follows a check that a poll read again.

The phone passes no `PullRequestDetailReads` and reads everything, as before.

### After a write

- **From the page**: the list the row came from is read again (`PullRequestLists.RefreshFor`).
- **From a pull request beside**: it is read by id once (`WrittenPullRequests`), for the tab and for its row in every
  running list, in the group it now belongs in, or out of them when it is closed. The other rows wait for their next
  refresh, and the list's "Updated" does not move. A list whose refresh was on its way is read once more after it, as that
  answer may be from before the write; until then it leaves the written row as it is (`WrittenRows`). When the read by id
  fails, the list the row came from is read instead (my lists and All active when it was read by id).
- **Writes that change other rows at once** still read a whole list: any write to a pull request that is in the merge
  queue, was in it or joined it (auto-complete, priority, a vote) reads the queue while its page shows
  (`WrittenPullRequests.Read`), and Reactivate reads the active and abandoned lists.

### Details of one selected row

A row whose snapshot has `DetailsLoaded` false (Other, All active, past the first 50, Abandoned) loads them when
selected (`LoadPullRequests.DetailsAsync`). They are kept until the list's next refresh. A refresh drops them from
rows not selected; the selected one keeps showing its own, marked outdated, and reads them again once. A failure shows in the pane and leaves the
row as it was. Until they are
loaded nothing that needs them is said: the checks have no count (never "0"), and the review state comes from the
votes alone.

### Endpoints

Reads: `GitClient` (pull requests, threads, statuses, iterations, changes, commits, labels, repositories, blobs,
items; `GitClient.ListPolicyEvaluationsAsync`: the evaluations, with the merge strategy's and the reviewer policies'
settings). Writes, each
built by one method so that the dialog shows what is sent:

| What | Built by | Note |
|---|---|---|
| Vote | `PUT …/reviewers/{me}` | 10, 5, 0, -5, -10; adds me when I am no reviewer |
| Auto-complete | `PATCH …/pullRequests/{id}` | always names a merge strategy; the empty GUID cancels |
| Publish, draft, reactivate | `GitClient.DraftBody`, `GitClient.ReactivateBody` | |
| Thread, line comment, reply, status, like | `GitClient.NewThreadBody`, `GitClient.LineThreadBody`, `GitClient.ReplyBody`, `GitClient.ThreadStatusBody`, `GitClient.LikesPath` | |
| [Description](pull-request-threads.md#editing-a-text) | `PATCH …/pullRequests/{id}` with only `description` | read and compared first |
| Flag | `PATCH …/reviewers/{me}` with only `isFlagged` | adding me first: `PUT` with `vote` 0 |
| Label | `POST` or `DELETE …/labels` | tags, and the queue's priority |
| Re-queue | `GitClient.RequeuePolicyEvaluation` | no body |

## Review state

`PullRequestRules.Review` and `ReviewWait`, the one rule for rows and pane:

1. **Changes requested** when anyone who has not declined voted -5 or -10.
2. Else **waiting** while a required reviewer has not voted, or an enabled, applicable, **blocking** reviewer policy
   has not passed. A non-blocking one (reviewers added automatically as optional) never makes it wait.
3. Else **approved** when anyone approved, or a blocking reviewer policy passed. Else waiting for "an approval".

- The author's approval counts here; whether it counts for completion is [the policies' to say](#whether-my-approval-counts), and the
  evaluation already says whether it passed.
- What it waits for, in words, is empty until the evaluations are read: "an approval" could turn into approved when
  they come.
- Reviewer policies are lines under the reviewers, never checks.

**The reviewer flag** (Azure DevOps' `isFlagged`; read here as "I have started looking at this"),
`FlagPullRequest`:

- On a pull request I review, Flag and Remove flag are [direct](actions.md#direct-actions). A declined reviewer may
  flag and stays declined.
- On one I do not review, Flag **asks first**: it adds me as an optional reviewer. The reviewers are read once before that; when I have become one since, **nothing is sent**, because the dialog
  showed another request. A team of mine as reviewer does not make me one,
  and the author is as anyone not reviewing.
- Never a vote, `isRequired` or `hasDeclined` with it. An answer without `isFlagged` is unknown, not "not set": only
  an explicit other value withholds Undo.
- The row shows the flag at once (`MarkFlagged`), so a second press before the refresh does not send again.

### Whether my approval counts

One rule for both apps, in Core (`ApprovalCountRules`, `ApprovalCount`, the words in `VoteRules`). It is read from the policy evaluations of
**this** pull request, always read right before the question of an approval (a row's own can be as old as its list, or from the last start), and from nothing else: not another pull request, the profile or a default.

- Only policies that are enabled, not deleted, blocking and apply to it say anything: the minimum number of reviewers, and the reviewers that are added automatically.
  Each has its own "Allow requestors to approve their own changes", so they can disagree, and both are told. The second says something of mine only when I am named in it. One that names only persons among the pull request's reviewers, and not me, says nothing;
  with a group, or an id that is not among them, it is not known.
- **"Counts toward the 2 approvals that main needs"** is said on my own pull request only when every setting that could say no was read, and none does. A setting that the answer
  leaves out is **not known, never "off"** ([quirks.md](quirks.md)): then the text says that the approval shows on the pull request, and no more.
- Said when it is certain: it does not count because I made the pull request, or because I pushed last (`blockLastPusherVote`, also on somebody else's); it may not be enough where every push
  needs an approval by somebody else and I pushed. Who pushed is read (the iterations, one request) only when a policy asks it.
- A read that fails says "Not known whether it counts". The vote can be sent all the same: Azure DevOps records it and decides.
- After the vote the evaluations decide what is shown, not this rule.
- The settings read: `minimumApproverCount`, `creatorVoteCounts`, `blockLastPusherVote` and `requireVoteOnEachIteration` of the first, `creatorVoteCounts` and `requiredReviewerIds` of the
  second. Learn documents that the last pusher's vote does not count with the option on, even when requestors may approve their own changes.

## Drafts, auto-complete and the merge

- **Drafts**: Azure DevOps disables voting on a draft, so votes and auto-complete are off with a reason that says who
  can publish it. Publish and Mark as draft are for the author only; marking as a draft removes every vote, and
  publishing notifies the required reviewers and starts the policies: the dialogs say it. When a draft can be published and
  what is said of it is `PublishRules` in Core, for [the phone](android-writing.md#publishing-a-draft) too.
- **The merge strategy is always sent, and never the app's own idea** (`MergeStrategyRules.Decided`): without one Azure
  DevOps uses a merge commit, which a squash-only policy blocks. In order: the pull request's own (the deprecated
  `squashMerge` counts only without a policy, as Microsoft Learn says: `MergeStrategyRules.Own`); the only one the target branch's policy allows (what every required
  one allows; optional ones only narrow it, `MergeStrategyRules.FindPolicy`); the profile's `pullRequests.defaultMergeStrategy`. One the
  policy forbids decides nothing. The dialog names it and why.
- **When nothing decides it, the dialog asks** (`AutoCompleteForm`): what the policy allows, else all four, in Azure
  DevOps' names and order, each with what it does. Nothing is chosen beforehand; until then there is no request and Confirm is
  off. The choice is not kept. `--action merge-strategy:<name>` chooses.
- **After the merge** (`AutoCompleteRules.Options`, in Core for the phone too): the pull request's own completion options, else the user's in
  Settings (`AutoCompleteDefaults`). The web remembers the user's last choice, but no documented REST call reads that,
  so the app keeps its own. The dialog says both options and where they come from; the line in the
  "Auto-complete is on" menu names none, since an option named without on or off reads as on.
- **Merge queue**: a place shows only when the profile names the queue's status context. `MergeQueueStatus` reads the
  queue's text as the profile describes it ([The queue in the profile](merge-queue.md#the-queue-in-the-profile)),
  `MergeQueueState.Of` says where the pull request stands,
  and every row and pane shows that. In the queue means active, published **and** with auto-complete set; without
  auto-complete only a removal or a failure shows. The queue's own required policy is hidden from the checks, so either
  turns the dot failed.

Change together: a strategy with `PolicySettings`, `PullRequestSnapshot.MergePolicy`, `PullRequestSettings` and
`profiles/example.profile.json`; an auto-complete option with `AutoCompleteDefaults`, the Settings page and
`SettingsStoreTests`; the queue's text with `MergeQueueReader`, `MergeQueueStatusTests`, `MergeQueuePlace`,
`MergeQueueStateTests` and `PullRequestPresenter.DescribeQueue`; the review state with `ReviewStateTests` and the
badge's tooltip.

## Tags

Azure DevOps' labels, as chips under the buttons with a × and **+ Tag** (`TagPullRequest`, `Shared/Tags/`: `TagEditor`,
`TagEditorView`, the same on a work item).

- **Null is not empty.** An answer without `labels` means not known (whether the list always sends them is
  [unverified](quirks.md#quirks-found)): the selected row then reads them once, other rows show none, and + Tag is off
  with its reason.
- **Only a close the person chose adds** what is ticked (`TagEditor.Commit`): Esc, a click outside in the window, +
  Tag, Create. The focus going elsewhere, another page or selection, the window losing the focus, all discard. The
  popup therefore has no light dismiss of its own.
- Each ticked tag is a direct action of its own, and every send asks again whether the pull request still takes
  writes, also after its reads.
- **A tag is only created after asking.** Before an add, a list of the project's tags older than five minutes is read
  again (an unused tag is deleted after three days), and a tag it lacks goes to the create dialog. The list is read
  again just before a create, and a name that exists in another case is not created. `add-tag:x` by name follows the
  same rule. A known limit: a tag deleted since the list was read is made again without asking.
- **When the project's tags cannot be read**, those seen in the app are offered, the picker says why, and it offers no
  new tag.
- The merge queue's priority label is neither offered nor removable here. A completed or abandoned pull request
  shows its tags without buttons.

Change together: `GitClient.ListLabelsAsync`, `PullRequestRules.Tags`, `PullRequestSnapshot.Tags`,
`LoadPullRequests.TagsAsync`, the row view model (`LoadedTags`, `NeedsTags`), `MentionsAndTagsTests`,
`TagPullRequestTests`, `TagEditorTests`.

## Fixtures

`fixtures/default/pullrequests/`; the manifest maps each. A new case goes on the pull request that already has its
kind:

| Pull request | What it is for |
|---|---|
| !4821 (mine) | threads of every kind, likes, mentions, tags, three iterations, nine files of every change, a run and a web page as checks |
| !4809 (mine) | the rich Markdown description, a failed build with a reason and tests, Re-queue |
| !4817 (mine) | approved by its author, a squash-only policy, reviewers added automatically |
| !4826, !4833 | flagged by me; an optional check that failed; the crowded row, 23 commits, a long thread |
| !4819, !4824 | Other: voted on, a draft |
| !4840 to !4851 | only in All active; !4840 has a newer run in the merge queue |
| !4712, !4779 to !4783 | abandoned, one of them too long ago to show |
| !4760 | completed, only by id |

`fixtures/stress/` (`tools/fixtures/make_stress.py`) has the large ones: !5101 threads, !5102 1,000 files, !5103 long
files.
