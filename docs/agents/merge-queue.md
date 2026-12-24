# Merge queue

The Merge queue page (`Features/MergeQueue/`): the merge queue in order, per repository and target branch, with
the pull request slice's own pane on the selection and Make priority / Remove priority. The root
[AGENTS.md](../../AGENTS.md) rules apply: read it first. Reading the queue's status is the pull request slice's: see
[Merge queue place](pull-requests.md#drafts-auto-complete-and-the-merge).

## The queue in the profile

Azure DevOps has no merge queue, so each team's is its own. **The code holds no queue's words**: the profile's
`mergeQueue` section (`MergeQueueSettings`) says what its texts mean, and the app says of the queue only what is stated
there or what Azure DevOps shows (auto-complete, labels, a status's state). Its fields and an example are in the
[help topic](help.md#help-topics), `Topics/merge-queue.md`. What must stay true:

- **The queue's sentence is shown as posted** (`MergeQueuePlace.Sentence`), never rebuilt; the app's own words appear
  only where there is no status that counts, and "Merge queue: " before a text the profile does not describe.
- **The first entry of `statuses` that fits counts** (`MergeQueueReader`): its state and its text, and for `placed` a
  place of 1 or more whose `suffix`, when named, is the number's own. A status none fits is in the queue as far as it
  goes, without a place (`IsAsWritten`).
- **An expression comes from a file and runs on the UI thread** (`MergeQueueExpression`): no backtracking, a time limit,
  and running out is no match. One made is kept (at most 200), as the form checks all of them on every key. `ProfileValidation` refuses, with its line, what cannot be read or names an unknown part.
- **A failed status is a removal only when an entry says so.** Another failure keeps its failed tone, and stays visible
  on a pull request without auto-complete (`MergeQueueStanding.Failed`, "Queue failed"), because the queue's own check is
  left out of the checks.
- **Without `statuses`** everything shows as posted, and the page has one line that says so, with the help and Hide
  (`MergeQueuePanel.IsNotDescribedShown`, hidden for the connection). **Without `joinedBy`** no text says how a pull
  request joins or leaves; without `runTag` no run is called the queue's.
- **What a cached list holds is read with the profile of that time**: applying a profile makes a new connection, and a
  change of what `MergeQueuePlace` means raises `LoadPullRequests.ListVersion`, part of the three lists' cache keys.

## The form

Settings › Team profile › Merge queue (`MergeQueueForm.cs`, `MergeQueueFormView`) shows every field of `MergeQueueSettings`, and
`statuses` as rows (`MergeQueueStatusRow`) in the order they are tried. The file's format is as before.

- **A text is written without a regular expression** (`MergeQueueText` in Core, `MergeQueueTextField`): as the queue posts
  it, with a word in braces where it changes: `{place}`, `{suffix}`, `{priority: express}` (its spaces count),
  `{activity}` and `{anything}`. `{{` is a brace. It is a plain text box, so the keyboard and a screen reader have it
  as any other; the parts are tinted over it (`TextHighlights`), and the Part menu puts one in at the caret. Another
  word in braces counts as text, with a line that says so, so the draft is always what the box shows.
- **An expression the form cannot show exactly is never rewritten**: `MergeQueueText.FromExpression` knows only what
  `ToExpression` writes and spellings that mean precisely the same (`\-` for `-`); any other stays in a monospace box, marked as an
  expression. It becomes a text only with "Show as text with parts", offered once it can. `MergeQueueTextTests` tries both
  ways, also with generated texts. A new part is added to `MergeQueuePieceKind`, both ways there, the menu and the help.
- **On your pull requests now** (`MergeQueueReadings`) and "Fits 4 now" on each row: what the form as it stands makes of the
  texts the app has already read (`PostedStatuses`: every read of a pull request's statuses goes through it and keeps the
  latest per check, in memory, at most 300 pull requests). It sends nothing, and reads with `MergeQueueStatus.Find`, the
  page's own code. The texts are other people's: plain text, never logged. At most 50 are listed, all are counted.
- **A closed pull request leaves that box** by what a list proves (`PostedStatuses.Listed`, no request added): one missing from
  every active pull request of the project (All active, the Merge queue page), when that list was not cut at 300, or from
  all I created, once it was in it. The lists I review are filtered and prove nothing. Without such a proof, one not seen active for
  an hour while others were (`MaxBehind`) is left out, and the box says when they were read.
- **It follows the reads only while it is on the screen** (`MergeQueueForm.IsShown`, set by `ProfileEditorViewModel`), and
  a refresh is one update (`PostedStatuses.Gather`): a new loader that reads statuses gathers them too. What was read
  belongs to the connection's `Memory`, so another person, or the same after a Disconnect, starts with none of it.
- An entry of `statuses` that is `null` becomes one with the first change; a number or text there is changed as JSON only.
- Every key checks and tries all of them, so `MergeQueueExpression.Read` keeps the expressions it made (25 ms a key with 50
  rows and 300 pull requests in a Debug build, 130 ms without).

## The page

- **When it exists**: only for a connection whose profile has a merge queue (`mergeQueue.statusContext` not blank:
  `MergeQueueFeature`'s `IsAvailable`, `Needs` "a profile with a merge queue (mergeQueue.statusContext)"), and only
  while its switch in Settings › Pages is on (`MergeQueuePageSettings.ShowPage`, on by default, saved
  per user in `settings.json` as `"mergeQueue": { "showPage": false }`; `PageDefinition.IsSwitchedOn` and
  `Switch`, see [Shell](shell-and-panes.md#shell)). Its rail entry comes by default right after Pull requests
  (`Icon.MergeQueue`). Turning the switch off takes the page off the rail at once and drops
  its view model, so its lease ends and it reads nothing more. The pull request rows' own queue place (the "Queue 2nd"
  badge) is unchanged either way.
- **Who is in it** (`MergeQueueState.IsQueuedByAutoComplete`): an active, published (not draft) pull request with
  auto-complete set, also before the queue has posted on it. A status that means `left` or `removed`, and one older than
  the auto-complete (`MergeQueuePlace.Since` before `Joined`), count as not yet picked up, since it may have been put
  back; the pane and tooltips then say both: "Not yet picked up by the queue. Its last word, 2h ago: …". One that means
  `left` or `removed` and is newer is out, and not listed. Without `joinedBy` nothing is said of joining: "No status from
  the queue yet" (`NoStatusText`, `NoNewerStatusText`), and a place is never too old. Statuses that could not be read show "Where it stands is
  not known" (`MergeQueueStanding.NotKnown`). So the page has no failed group: a removed pull request has no
  auto-complete and is not listed (its row on the Pull requests page says "Removed from queue" in the failed tone, only
  while it is active; a completed or abandoned one shows nothing). See [Quirks](quirks.md#quirks-found).
- **Groups**: the queue is per repository and target branch (places count from 1st in each), so there is one group per
  queue, titled `repo → branch` (`MergeQueueRules.QueueKey`), sorted by repository then branch. Inside a group
  (`MergeQueueRules.Order`, the queue's own order): placed pull requests by place; then the others (waiting, not yet
  picked up) priority first, then by when they joined (oldest first), then by id. A pull request that left the queue (merged, abandoned,
  auto-complete cancelled) is not shown.
- **Row** (`MergeQueueRow`, 48 px, two lines with `PriorityRowPanel`): line 1 the status dot, the place badge ("1st",
  "–" without a place), the title, the id and the age in the queue; line 2 under the title the author's avatar and name
  ("You" in the title style on mine), what the queue is doing (the text's `activity`, capitalised; the whole text without one), the repository and
  "→ branch", and at the right the **Priority** badge (the queue says so, or the pull request carries the profile's
  priority label) and **Yours**, and before them a flag when I flagged the pull request (the pull request slice's
  `FlaggedByMe`, see [The reviewer flag](pull-requests.md#review-state); !4833 in the fixtures) and the pencil with the
  number of my [draft comments](draft-comments.md), which never gives way.
  Narrow, line 1 trims only the title; line 2 gives way the flag first, then the target branch, then the repository,
  then the author; the activity trims last and never goes. `MergeQueueRowLayoutTests` sweeps every fixture row.
- **Tone** (`MergeQueueState.Tone`, through the badge and status tokens, the same on the Pull requests page): succeeded
  and failed by the status's state; for a pending one running with a place, waiting for a place whose activity fits
  `waitingActivity` and for `waiting`; neutral for not yet picked up and a text the profile does not describe.
- **Age in the queue**: since it joined (`MergeQueuePlace.Joined`): the published date of the last system thread
  `AutoCompleteUpdate` with `CodeReviewAutoCompleteNowSet` 1. Without one (or when its threads could not be read) the
  join time is not known (`Joined` null); the order and the age then count from the creation date
  (`MergeQueueRules.Joined`), and the tooltip says which ("Opened 3d ago (when auto-complete was set is not known)"),
  and since when the queue's status has said what it says (`MergeQueuePlace.Since`, the latest status's creation date).
- **What it covers** (`MergeQueuePanel.ScopeText`, a line under the toolbar): the project, how many pull requests are
  queued, and how many active pull requests in how many repositories the read looked at ("All repositories in Sample
  Project · 8 queued of 21 active pull requests in 4 repositories"; `MergeQueueRules.ScopeText`). At the read's cap
  (300) it says "8 queued among the newest 300 active pull requests, in 12 repositories", since older ones are not
  looked at. After a failed refresh the counts are from the last good read, and the line starts "As read at 09:41 (the
  last refresh failed): " (`MergeQueueLists.StaleSince`); other pages keep only "Updated 09:41" and the error banner for
  this, but this line states counts as facts, so it says when they are from. The counts come from the list's answer
  (`PullRequestList.LookedAt`), no request of their own; a queue cached by an older version has none until its next
  read, and the line then gives only the queued count.
- **Empty** (`MergeQueueRules.EmptyText`): when nothing is queued in any repository, "Nothing is queued in any repository
  of Sample Project: none of its 21 active pull requests is in a queue.", then how one joins (with `joinedBy`), else what
  the page lists. It says what is counted, not why. At the cap and after a failed refresh it says so, as the scope line does.
- **Known queues** (`MergeQueueKnownQueues`, per connection, in memory, across the page's leases): a queue that held a
  pull request since the connection was made (the cached queue shown at start counts), and the queue chosen in
  settings, stays as a group when it empties: its header with 0, a line and a **Forget** button
  (`MergeQueueGroupViewModel.IsEmpty`, `EmptyText`, `ForgetCommand`). The line is "Empty: nothing in this queue now."
  for a queue seen holding something, and for a chosen queue not seen since the connection was made "Nothing seen in this
  queue since the app connected; it is shown because you chose it. If its repository or branch is gone, forget it."
  Whether a repository was renamed or a branch deleted is not in the queue's read (the list names only repositories
  that have active pull requests, `RepositoryDefaultBranches` keeps repositories by id and is read only when needed, and
  no branch is read), so the page cannot drop a gone queue by itself; Forget (or the palette's "Merge queue: forget the
  empty queue …", `--action forget-queue:<repository> -> <branch>`) drops it until a pull request joins it again, and
  when it was the chosen one shows all queues and removes the saved choice. Nothing else can name a queue without a
  request: Azure DevOps has no list of a merge queue's queues, and the profile's `mergeQueue` has no list of
  them. A new connection starts with none but the chosen one: a restart,
  Clear stored lists and Settings › Team profile's Apply each make a new connection (the known queues and join times start
  over), while the saved choice, kept per project in `settings.json`, stays.
- **Queue choice** (`MergeQueuePanel.Queues` and `SelectedQueue`, a drop-down beside the filter box): "All queues · 8"
  (the default), then each known queue with its count ("orders-api → main · 4"), so a queue not shown still says what it
  holds. One queue chosen shows that group alone, with a line under it when others hold pull requests
  (`MergeQueueRules.HiddenText`: "4 more pull requests queued in 2 other queues: choose All queues to see them."). The
  choice is saved per project in `settings.json` (`mergeQueue.chosen`: `MergeQueuePageSettings.ChosenIn` and
  `WithChosen`, by [the project's key](projects.md#stored-keys)), never in the profile; All queues removes the entry. An entry that is
  null or lacks its project, repository or branch (a hand-edited file) is ignored. The choices are updated in place on
  a refresh (`UpdateChoices`: moved and inserted under the bound box); a value the box writes back while they move is
  ignored, and the choice is announced again afterwards, so the box and the groups agree (`MergeQueueKeysTests`).
- **Keys of the drop-down**: it keeps its own keys like a text box (`ListKeyboard.HandleKey` leaves a `ComboBox`'s keys
  to it, on every page: Up and Down choose, Alt+Down opens, Enter and Esc as the control does); Esc in the closed
  drop-down goes back to the selected row.
- **Filter** (`MergeQueuePanel.FilterText`, `MergeQueueRules.Matches`): words split on any white space; each must be in
  the repository, the target branch, the title, the id or the author, compared ignoring case and accents ("Bjork"
  finds "Björk"; the Pull requests page's text filter ignores case only). A queue's name as the header shows it
  ("orders-api → main", or with "->") matches that queue's pull requests; a word starting with "!" or "#" matches the id
  only, and a lone "!" or "#" (an id being typed) filters nothing yet. Groups with no match are left out, and "No pull
  request in the queue matches the filter." shows when none matches. The choice's counts stay what each queue holds.
  Not saved (as on the other pages). `/` or Ctrl+F focuses it and Esc there goes back to the selected row, except in
  the pull request pane's file tree and a diff that is shown, which keep their own find keys; with the detail pane
  focused on a diff shown, Ctrl+F opens the diff's find, and while a diff loads, failed or shows none it is the filter's
  (`PullRequestPaneFind.Takes`, shared with the Pull requests page; `MergeQueueKeysTests`).
- **The user's pick through a choice or a filter**: a row exists for every queued pull request, shown or not, and is
  updated only when a read gives it a new entry (`MergeQueueEntry` compares by value: the same snapshot object and
  value records), so choosing a queue or filtering moves rows, refreshes only their ages, and leaves the selected pull
  request's pane as loaded. The pull request the user picked (a click, j/k, `select-pull-request`) stays theirs: while
  the filter or the queue chosen hides it nothing is selected (no other row is chosen, nothing loads) and the detail pane
  says "!4851 is not in the list as filtered or as the queue chosen shows it; it is selected again once it shows."
  (`MergeQueuePanel.HiddenPickText`); shown again, it is selected again with what its pane had loaded (no request:
  `RequestCountTests`). j/k while it is hidden picks a shown row instead. Before the user picks, the first row shown is
  chosen, as on the Pull requests page (whose rule is the first row shown, with no pick kept); a pick that leaves the
  queue (merged, or auto-complete cancelled) stays in its place, uncounted and read by id after each refresh, until another
  is selected, a filter or queue is chosen or the page is left (`RowSelection.Kept`); it cannot be given priority, and the
  attention box says "No longer in the merge queue", with the queue's own words when it removed it. The priority actions act on the selection as before.
- **Detail pane**: the pull request slice's own (`PullRequestDetailView` on an inner `PullRequestDetailViewModel` whose host
  is `MergeQueuePanel`), given the queue's words (`PullRequestPaneTop.SetQueue`): its
  [attention box](pull-requests.md#above-the-tabs) always says the queue's sentence (`MergeQueueDetailViewModel.QueueLine`)
  and note, with the Priority badge. More starts with Make priority or Remove priority, and **Last queue run** (the latest
  status's `targetUrl`, opened through `ActionRequest.OpenInBrowser`, off without one). The selection is the page's own
  `RowSelection`; the inner pane's follows it. `SubjectContent` is the inner pane, so the palette's pull request commands act
  on it; the page's keys are the pull request kind's (`MergeQueueKeyboard`).
- **Footer and palette**: the one footer with the pull request kind's keys and the filter's `/` (`HasFilter`). The page's
  palette commands (`MergeQueueFeature.Commands`, only on this page): "Merge queue: show only orders-api → main" for each
  other known queue (and "show all queues" when one is chosen), each with its count, "Merge queue: forget the empty queue
  …" for each empty one, "Merge queue: filter by repository, branch, title, id or author" (`/`), "clear the filter"
  while filtered, then the selection's priority commands.

## Data and requests

What the app already read before this page: the Mine lists load each own row's statuses (so a queue place shows on
my pull requests), All active loads none. The queue holds pull requests outside my lists, so the page needs a read of
its own, and it is the cheapest correct one:

- `LoadPullRequests.MergeQueueAsync` (owned by the pull request slice, which owns reading the status): active pull
  requests of the project (Get Pull Requests By Project, `searchCriteria.status=active`, 100 a page: 1 to 3 calls, at
  most `MaxAllActive`, 300), keeping those that are published with auto-complete set (the list carries both); the
  repositories' default branches when the list does not carry them (shared, `RepositoryDefaultBranches`, at most once a
  day); then for each of those its statuses (one call each, 6 at a time, `RequestGate`) and, unless its join time is
  known under the same key, its threads for when it joined (one call; always for a last word of left or removed, since
  setting auto-complete again does not change the key). `MergeQueueJoinTimes.For(connection)` keeps the
  join times in memory per connection for the app's session, across the page's leases (so a return to the page reads
  no threads again), holding at most the queued pull requests (one that leaves the queue is forgotten, so its join time
  is read again when it comes back). The key (`KeyOf`) is what the list says that changes when auto-complete is set
  again (who set it, the completion options) plus the queue's latest status id: the list carries no "auto-complete set
  at", so cancelling and setting it again by the same person with the same options between two reads is seen only once
  the queue posts on it again, which costs one threads call per new queue status. Without a status context it reads
  nothing.
- **A failed read** (`ReadQueuedAsync`, `AdoApiException` per pull request): a pull request whose statuses fail keeps
  its row as not known; one whose threads fail keeps its status, its join time not known and not cached (read again on
  the next refresh). The page says how many (`MergeQueuePanel.NotReadText`: "2 pull requests in the queue could not be
  read in full: what is missing shows as not known."). Only when every statuses read fails (signed out, no access,
  offline) does the refresh fail, with the page's error line.
- One sync source (`MergeQueueLists`, cache key `git/pullrequests/v2/merge-queue/{projectId}`), shared per connection with
  `ConnectionShared`; the page holds its lease only while it is shown (`IPageLifecycle.OnShown` / `OnHidden`), so the
  queue is polled every 60 s while the page is on screen and not at all otherwise (no lease, no polling, nothing in the
  background). Nothing reads it before the first frame.
- Requests: the first refresh of the app's session 1 + 2 per queued pull request, every later one 1 + 1 per queued pull
  request plus one threads call per pull request that joined or got a new queue status since (with `fixtures/default`,
  8 queued of 21 active: 17, then 9; a second visit to the page: 9 per refresh; `MergeQueuePageTests` checks them). A
  team with 60 active pull requests of which 10 are queued makes 21 calls the first minute and about 11 each minute
  after while the page is shown. The scope line, the known queues, the queue choice and the filter add no request
  (`RequestCountTests.The_merge_queue_page_reads_17_and_its_choice_and_filter_read_nothing_with_the_users_pick_hidden`).
  Selecting a row loads the pull request pane's own data as it does elsewhere (details, description, threads, commits,
  work items; see [Pull requests](pull-requests.md#what-is-read-and-when)).
- Why not one call: Azure DevOps has no "statuses of many pull requests" read, and the list's answer carries no
  statuses; a status in the queue's context is the only place the queue says where a pull request is.
- **Iterations**: a status carries `iterationId` (documented on `GitPullRequestStatus`; kept on `MergeQueuePlace` as
  `IterationId`) but the page does not compare it with the pull request's latest iteration: that needs one more call
  per pull request, and the case it would catch (a removal from an older push) is already covered: a pull request with auto-complete set again and an old status counts as not yet picked up.

A pull request's checks also name the queue's own runs: `mergeQueue.runTag` in the profile, see [A newer run than the check's](pull-request-checks.md#a-newer-run-than-the-checks).

## Make priority and Remove priority

- **What they send** (`MakePriority`, `RemovePriority`, one file each; direct, `ActionRequest.ForDirectWrite`: sent at
  once, each the other's Undo, see [Direct actions](actions.md#direct-actions)): Make priority adds the profile's `mergeQueue.priorityLabel` to the pull request,
  `POST {org}/{project}/_apis/git/repositories/{repositoryId}/pullRequests/{id}/labels?api-version=7.1` with
  `{"name":"<label>"}` (`GitClient.AddLabelAsync`); Remove priority deletes it by the label's id when the pull
  request's labels gave one (`MergeQueuePlace.PriorityLabelId`), else by its escaped name,
  `DELETE …/pullRequests/{id}/labels/{label id or name}?api-version=7.1`, no body (`GitClient.RemoveLabelAsync`): a name
  with "/" would be `%2F` in a path segment, which Azure DevOps may refuse (see [Quirks](quirks.md#quirks-found)). Undo of Make priority deletes the label by the id
  the add answered with (by name when it gave none); Undo of Remove priority adds it by name. The
  toast says when it counts (`PriorityChecks.WhenItCounts`) as far as the profile does: in the queue its `priorityNote`;
  without auto-complete, with `joinedBy`, "it joins the queue once auto-complete is set". After either, the queue is read again.
- **When they are off, and why** (`PriorityChecks`): no priority label in the profile ("The profile's merge queue has no
  priority label (mergeQueue.priorityLabel)."), the pull request is closed, the queue removed it (it is not waiting
  in it), and for Make priority the label is already there; for Remove priority the label is not there (when the queue
  says priority without the label, the reason says the label is not what made it so). The label is matched ignoring
  case.
- **Not a tag like the others**: the pull request's [tag picker](pull-requests.md#tags) neither offers, adds
  nor removes the priority label; typing its name points to Make priority and Remove priority.
- **Auto-complete** (the pull request slice's Set and Cancel auto-complete): with `joinedBy` in the
  profile their confirm texts say what they do to it (`MergeQueueNote`), then its `joinNote`: Set joins the queue of that
  repository and branch (a draft once published); Cancel leaves it and loses the place (nothing
  when its last word is left or removed). The requests are unchanged.
- **No key**: the selection's kind is the pull request kind (A, C, 1–4 and the rest are taken, and the same kind is
  shared with home and the side pane), so no free key fits both; they are lines of the pane's More and the page's
  palette commands ("Merge queue: make priority", only while it can run). `--action make-priority` and
  `remove-priority` send at once, so they run only in fixture mode.

## Notifications

None yet. "You are next" (my pull request reaches 1st) and "removed from the queue" (mine gets the removal status)
would need the
queue read while the page is not shown: a `NotificationFeed` lease in the background (the same source at its
`BackgroundInterval`, 5 minutes, which costs 1 + one call per active pull request each time), two rules over the
previous and new snapshot (mine and place 1 now but not before; mine and removed now but not before; the queue's
removed pull requests are not in the page's list, so that rule would read my own rows' statuses), memory of what
was notified per pull request, and a switch in Settings › Notifications; see [Notifications](people-notifications.md#notifications).

## Fixtures

`fixtures/default` has an invented queue, the "release train" (`release-train/position`, label `express`; tests have the
same one as `SampleMergeQueue`), one status per kind its section describes; the manifest's comment lists them. Into
orders-api → main !4840 (1st, express, cleared, succeeded; carries the label), !4821 (mine, 2nd, follows !4840), !4833
(waiting; carries the label) and !4826 (auto-complete set, no status: not yet picked up); into billing-web → main !4842
(1st, running), !4851 (2nd, waits for its turn) and !4817 (mine, waiting for two policies); into orders-api →
release/2026.12 !4848 (1st, running). Out of the queue: !4850 (removed, failed) and !4846 (left), both without
auto-complete. Join times: `threads-autocomplete-4842.json` and
`-4851.json`, and set / cancel / set threads in `threads-4826.json` and `threads-4833.json`; the others fall back to
their creation date. `label-added.json` and `label-removed.json` answer the POST and DELETE of `express` on
the nine in or near the queue. `--view mergequeue`, `--action select-pull-request:<id>`, `make-priority`,
`remove-priority`, `open-queue-run`, `queue:<repository> -> <branch>` or `queue:all`, `forget-queue:<repository> -> <branch>`, `filter:<text>`, `clear-filters` (see
[Fixture mode and app arguments](running-and-screenshots.md#fixture-mode-and-app-arguments)).

What must change together:

- A field of the section: `MergeQueueSettings`, `ProfileValidation`, `ProfileDocument.FromConnection`, its
  [form](#the-form) (`MergeQueueForm`),
  `ProfileAddressRuleTests`, the help topic, and the example profile with its two copies in the fixtures.
- How a status is read: `MergeQueueReader`, `MergeQueueStatus` (the pull request slice) and `MergeQueueStatusTests`, `MergeQueueState` (who is
  in the queue, standing, tone) and `MergeQueueStateTests`, then `MergeQueueRules` (`Entries`, `Order`, `Activity`,
  `Status`) and `MergeQueueRulesTests`.
- The read: `LoadPullRequests.MergeQueueAsync`, `MergeQueueJoinTimes`, `MergeQueueLists` and the request counts in
  `MergeQueuePageTests`.
- The toggle: `MakePriority`, `RemovePriority`, `GitClient.AddLabelAsync` / `RemoveLabelAsync` (and
  `PullRequestLabelCreate` in `AdoJsonContext`), the manifest's label entries, `MergeQueuePageTests` and `GitClientTests`.
- When the page exists: `MergeQueueFeature` (`IsAvailable`, `IsSwitchedOn`, `Switch`), `MergeQueuePageSettings`, its row in
  Settings › Pages (`PagesViewModel`; `merge-queue-page:on|off` does the same) and `SettingsStoreTests`.
- What the page covers and shows: `MergeQueueRules` (`ScopeText`, `EmptyText`, `HiddenText`, `Matches`, `Groups` with the
  known queues), `MergeQueueKnownQueues`, `MergeQueuePanel` (choice, filter, rows, the user's pick), `FindKeys` and the
  drop-down rule in `ListKeyboard` (with `MergeQueueKeysTests`), `MergeQueuePageSettings.Chosen`,
  `PullRequestList.LookedAt`, `MergeQueueFeature.Commands`, and `MergeQueueScopeTests` with the count in
  `RequestCountTests`.
