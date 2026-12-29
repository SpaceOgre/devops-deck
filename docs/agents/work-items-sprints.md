# Work items and sprints

The sprint phase rules, the Sprints page, work items (rows, pane, actions) and which environment a work item is on.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. Every `--action` name it mentions is also in the [arguments table](running-and-screenshots.md#fixture-mode-and-app-arguments).

## Bulk folding the Sprints lists

The Sprints and Backlog lists put **Expand all** and **Collapse all** below the filters, with the same actions in the palette for the current view. Sprints folds the stories in the effective scope. Backlog folds both groups and stories. Collapse all leaves the selected story's group and groups with filter matches open. Stories that are forced open by the filter or scope keep showing the matching children. When collapse hides a selected child, its story takes the selection. These actions update the virtualized rows in a batch and keep fold choices in the same view memory as the individual chevrons.

## Sprints

`Features/Sprints/` holds the sprint rules with a small public contract, `Sprint` (id, name, path, dates),
`SprintRhythm` (whether the team has phases), `SprintPhase`, `SprintInPhase` (phase or none, dates, the phase's last day,
days left, `Title`), `LoadSprints` (reads the team's iterations) and `SprintPhaseRules`, and the Sprints page (see [Sprints page](#sprints-page)
below). The lists [share one read](platform.md#sync) of the iterations (`TeamReads`).

**Whether a sprint has a phase** only a profile with a `release` section says; `SprintRhythm.Of(profile)` is the one place
that decides. Without it (`SprintRhythm.None`) `SprintInPhase.Phase` and `PhaseName` are null: a running sprint is its name
and the days left until its **own** last day, two that overlap are both shown by start date, and one that is over is
neither listed nor its work items read. Lists use the words of `Title` and `Beside`, and `SprintRhythm.NoSprintText`. With
the section the phases below apply.

What it works out (`SprintPhaseRules.Relevant(sprints, today, rhythm)`), from the iterations' dates alone,
because `teamsettings/iterations?$timeframe=current` returns only one sprint when two overlap:

- An iteration without both dates is ignored. Days are calendar days: Azure DevOps sends midnight UTC, read as that
  date (`SprintPhaseRules.Day`); today is the local date from `TimeProvider` (`SprintPhaseRules.Today`).
- **Active**: its range holds today (first and last day included). It is in **development** until the next iteration
  by start date starts (development ends the day before), and in **test** from then to its own last day. With no later
  iteration started yet, it is in development.
- **Releasing**: ended, for `releasingDays` days after its last day: the profile's `release.releasingDays`, saved with
  the connection; 3 when left out. The backlog, Plan and Move to sprint list no sprint that is over
  (`SprintRhythm.WithoutReleasing`).
- Output order: releasing, test, development (each by start date). Future and older sprints are left out.
- Days left count today: 1 on the phase's last day ("last day"), else "N days left".
- Nothing about sprint length or overlap is assumed (`SprintPhaseRulesTests`). The profile's `sprintWeeks` and `testWeeks` are not used.
- All three phases at once need irregular dates, as the default fixture has (Sprint 22 ends 11 December with
  `releasingDays` 4, Sprint 23 is in test because Sprint 24 started on the 14th).

What must change together: a new phase rule needs `SprintRhythm`, `SprintPhaseRules` and its tests, `SprintInPhase` (text), the
work item group header and `fixtures/default/iterations.json` (keep all three phases at the manifest's `now`).

## Sprints page

The "Sprints" page (on the rail after Pull requests, and after Merge queue when the profile has one, unless the user
reordered it; followed by Releases when the profile has `versioning`; key `sprints`, `Icon.Sprint`, `RequiresConnection`) shows
every work item of the team in the relevant sprints, so the team's work is one look away. It lives in
`Features/Sprints/` (`SprintsFeature`, `SprintsViewModel`, `SprintBoard`, `SprintGroup`, `SprintFilter`,
`SprintFilterBar`, `SprintsKeyboard`, `SprintsView`) and composes the Work items slice's public contract
(`TeamWorkItemLists`, `WorkItemRules.Group`, `WorkItemRowViewModel` and `WorkItemRow` in the team style,
`WorkItemDetailViewModel` and `WorkItemDetailView`, `WorkItemKeyboard`, `IWorkItemPage`): the page is about sprints,
and the Work items slice already reads the Sprints slice's contract for its phases, so each slice uses only the other's
public types. The page is built from the shared list pieces ([adding a list slice](../../AGENTS.md#adding-a-list-slice)).

What it shows:

- One group per relevant sprint (releasing, test, development, from `SprintPhaseRules`), headed
  as on home (`Sprint 23 · test · 5 days left`) with the number of its items shown. In a group: each story, then its tasks and
  bugs, then the items without a story, as `WorkItemRules.Group` orders them on home. A story with children in two
  sprints heads its group in both.
- **Order** (here and on home): the stories of a sprint in the team's backlog order, the backlog configuration's order
  field (`WorkItemSnapshot.Order`, `WorkItemList.OrderField`, read with the batch already sent), then the id; a story
  without a value last. Tasks, bugs and items without a story stay by id. The field's name comes from the backlog
  settings (`TeamBacklog.TryEnsureAsync`, [shared](platform.md#sync)). The Sprints view waits for them; home never does: its
  first read uses the name only when already known, `WorkItemLists` reads it after that first read, and the order shows
  from the next read (at most a minute later). A read that fails leaves the lists by id and is tried again by the next
  caller.
- Rows are `WorkItemRow` in `WorkItemRowStyle.Team`: the assignee (avatar and name, or "Unassigned") on every row, and on
  a story its children's progress as a neutral badge before the state, "1/3 done" (tooltip and name, Plan view too: `StoryProgress.Description`): `WorkItemRules.Progress` counts the story's children in all the relevant sprints loaded, done meaning the
  state's category is Completed and Removed children left out, so no state name is assumed. Home's rows
  (`WorkItemRowStyle.Mine`) show no progress; the assignee shows on every row of both pages, mine too (home's rows hid
  it when it was me, which left line 2 empty and harder to read). The row is two lines (see
  "Work items"); the progress is on line 2 before the state, "1/3" when the row is narrow. `WorkItemRowLayoutTests`
  sweeps the page's rows (see [Work items](#work-items)).
- The sprint groups sit `Space.2` (8 px, as `Inset.ListGroupGap` between the pull request groups) apart, on home too, so
  a group's header is not read as the last two-line row's second line.
- **Story chevrons**: tasks and bugs start shown. Clicking a story's chevron or using Left / Right folds its children
  in that sprint. The story stays shown, counts still include its children, and closing over the selected child selects
  its story. The choice lasts for the session and is independent in each sprint. Item filters and Mine-only context
  stories keep matching children visible until the filter or scope changes. Both views use `VirtualizedListBox` to
  realize only the rows near the viewport. A story fold adds or removes its children as a single list change.
- **Scope**: Everyone (the default) or Mine (my items, with the story headers they hang under), a `ComboBox` at the
  start of the filter row; saved in `settings.json` as `sprints.scope`. Mine is a filter over the same list: no request
  of its own.
- **Filters** (in memory, combined, not saved; `SprintFilter`, `SprintFilterRules`, `SprintFilterBar`): a text box
  (every word in the title, ignoring case, or the id with or without `#`) and, behind "Filters · N", the sprint (all
  relevant ones or one), assignee (a `SearchPicker`, "Unassigned" first), type and state (both `SearchPicker`s over the
  values the loaded items carry). Each filter set is a `FilterChip`, Clear removes them all, `/` or Ctrl+F focuses the
  text box and Esc there gives the keyboard back to the row. A story header that does not match itself stays above its
  matching children (it is context, not counted). Group counts follow the filter, a sprint with nothing left is left out,
  and when nothing matches one line says so ("No work item matches the filters.").
- **Selection**: a filter or a scope change keeps the selected item when it is still shown (by id), else selects the first
  row shown; after a refresh a picked item that left stays (`RowSelection.Kept`; Backlog too). With nothing shown the focus goes back to the list.
- **Detail and actions**: the work item detail pane and its actions (move to a state, T next state, assign to me, open
  in the browser, copy id and link) on anyone's item, through the action pipeline. The page is an `IWorkItemPage`, so the
  palette lists the work item commands while a row is selected, plus "Sprints: show everyone", "show mine", "filter by
  title or id" and "clear filters".
- `--view sprints`; `--action scope:mine`, `filter:<field>=<value>` (`sprint`, `assignee`, `type`, `state`, `text`; an
  empty value removes it), `clear-filters`, `show-filters`, `select-work-item[:id]` (the first row, or that item), then
  the work item action names.

Data and requests (`LoadWorkItems.RunTeamAsync`, `TeamWorkItemLists`):

| What | Endpoint | Notes |
|---|---|---|
| Iterations | `GET {project}/{team}/_apis/work/teamsettings/iterations` | shared, as for my items |
| The team's areas | `GET {project}/{team}/_apis/work/teamsettings/teamfieldvalues` | Team Field Values - Get 7.1: the team field (usually `System.AreaPath`) and its values, each with `includeChildren`; shared |
| The team's items | `POST {project}/_apis/wit/wiql?$top=501` body `{"query": ...}` | `[System.IterationPath] IN (...)` over the relevant sprints' paths, `AND ([field] UNDER 'a' OR [field] = 'b')` for the team's areas, by id |
| Fields, parents, states, types | as for my items | at most 200 ids per batch; states and types from the same cache |

- **Which items are the team's**: those in the relevant sprints' iteration paths **and** the team's area paths (its
  team field values; `UNDER` when a value includes children, `=` otherwise), as a team's backlog and sprint boards
  choose them. When the team has no values, or a field name that is not a plain reference name, the query falls back to
  the iteration paths alone. Iteration paths only would show every team that shares the iterations. WIQL's `@TeamAreas` macro is not used: Microsoft documents it for the web portal only.
- **Cap**: at most `LoadWorkItems.MaxTeamItems` (500) items, the first by id: the WIQL asks for 501 (`$top`) so the app
  knows when more exist (`WorkItemList.MayHaveMore`), reads 500 in 3 batches and shows "Showing the team's first 500 work
  items by id. Filters apply to these." above the list.
- One `SyncSource` (`TeamWorkItemLists`, visible 60 s, background 5 min, key
  `wit/team-work-items/{projectId}/{teamId}`), shared per connection and leased by the page only while it is shown
  (`OnShown`/`OnHidden`): the page's data is not polled while another page is shown. Home's `WorkItemLists` is separate,
  so home's request count is unchanged.
- Calls per refresh with the default fixture: 15 the first time (iterations, team areas, WIQL, 2 batches, the states
  and type of 4 types, and once a connection the team settings and backlog configuration), then 3 at a poll and 7 at F5
  (`RequestCountTests.The_sprints_pages_team_items_take_15_requests_then_5`). In general: 1 (3 at F5, and the settings' 2), then ceil(n / 200) batches for n items (at most 3)
  and ceil(p / 200) for the parents outside the sprints, and a states and a type call per type not read in the last day.

What must change together: the team query: `LoadWorkItems.TeamWiql` and `RunTeamAsync`, `WorkClient.
GetTeamFieldValuesAsync` (`TeamFieldValues` DTO), `WorkItemsClient.QueryIdsAsync` with `top`, `SprintsRulesTests`,
`SprintsPageTests` and `RequestCountTests`. A filter: `SprintFilter`, `SprintFilterField`, `SprintFilterRules`
(`Matches`, `Choices`, `Chips`, `TryApply`), `SprintFilterBar`, the filter row in `SprintsView` and the tests. The team
row: `WorkItemRowViewModel.Update` (`WorkItemRowStyle`), `WorkItemRow` (its line 2), `WorkItemRules.Progress`
(`StoryProgress.Compact`), `WorkItemRowLayoutTests` and the home and Sprints screenshots. `fixtures/default` keeps, besides my items (home
unchanged): other people's items 4130 to 4145 in all three sprints: Noor Sample's story 4131 in Sprint 22 (1/2 done)
with an unassigned bug, children of mine and Robin Sample's stories by others (4130, 4134, 4145), Ivo Sample's story
4135 with children in Sprint 23 and Sprint 24 (the story in two sprints), a standalone bug (4139), Noor Sample's
long-titled story 4140 in Sprint 24 with three children (0/3 done), an unassigned task without a story (4144), and
Robin Sample's task 4150 under story 4110 (the side pane's item by id, also a team item). The
team's WIQL (`workitems/wiql-team.json`, matched by `$top=501`) answers their ids with mine, `teamfieldvalues.json` two
area paths, and every item answers the work item writes.

### Backlog view

The Sprints page has two views, **Sprints** and **Backlog**, chosen with the tabs where its title was (see
[Page views](shell-and-panes.md#page-views); Ctrl+1 and Ctrl+2, or the palette's "Sprints: show
backlog" / "show sprints", or `--action view:backlog` / `view:sprints`) and saved in `settings.json` as `sprints.view`
(`SprintsPageView`; a value the app does not know opens the Sprints view, as the Pipelines page's switch does). Each view
has its own list and selection and its own detail pane (the Work items slice's); `SprintsViewModel.Detail` is the shown
one, so the keys, the footer, the palette and the side pane follow the view shown. Only the shown view's list is leased:
the Sprints view's `TeamWorkItemLists` or the Backlog view's `BacklogLists`. It lives in `Features/Sprints/`
(`LoadBacklog`, `BacklogLists`, `BacklogRules`, `BacklogBoard` with `BacklogGroup`, `BacklogGroupHeader`) and reads the team's
backlog settings through the Work items slice's `TeamBacklog`. The levels
above: [Backlog levels](backlog-levels.md).

What it shows:

- **Backlog**: the team's requirement-level items (the types of the backlog configuration's `requirementBacklog`, so
  User Story with bugs at task level, User Story and Bug with bugs as requirements, Product Backlog Item in Scrum; never a
  type list in code) that are in no sprint, not completed or removed, in backlog order. "In no sprint" is
  `TeamBacklog.InBacklog`: the iteration path is the team's backlog iteration or under it, and none of the team's
  iterations (its sprints). So a story in another team's sprint, or in a sprint this team no longer selects, under the
  backlog iteration is on the backlog; its row says where it is on line 2 (`In Mobile team\Sprint 7`, the path below the
  backlog iteration: `BacklogRules.IterationNote`, the fixture's 4169), so it is not taken for unplanned. Backlog order is the configuration's `Order` type field (`Microsoft.VSTS.Common.StackRank` or
  `BacklogPriority`), ascending, then the id; with none (or a name that is not a plain reference name) by id.
- **Then one group per current and coming sprint** of the team (dated, not finished: `BacklogRules.Shown`), by start
  date: a current one headed as the Sprints view words it (`Sprint 23 · test · 5 days left · 30 Nov – 18 Dec`), a coming one
  `Sprint 25 · coming · 28 Dec – 15 Jan`, each with its number of stories. Past sprints are not shown.
  A team iteration with no dates that holds a story gets a group after the dated ones, `Ideas · no dates`, closed until
  opened and counted on its own in the count line ("…, 1 in sprints with no dates."), so no story shows nowhere (such
  iterations are still not move targets). The backlog and the current sprints are open, the coming ones closed until
  opened (a click on the header, which is one button with a chevron, or `--action backlog-group:<sprint name|backlog>`);
  the choice is kept per group until the page is closed. A closed group builds no rows.
- **Rows**: each story, as the Sprints view's two-line rows (`WorkItemRowViewModel.UpdateListed`, the team style, with the
  progress badge, "1/4 done", counted over all its children whether shown or not). Every story is **closed at first**
  (stories are what is planned); an open one is followed by its children (any type, by id,
  closed ones too, whichever iteration they are in). Which rows show is `BacklogRules.Rows` (`BacklogRow`: the entry,
  whether it has children to fold, whether it is open, whether that is forced). The rows of this view have a fold column
  (`WorkItemRowViewModel.SetFold`, `HasFoldColumn`; `Size.Control` wide, before the icon): a story with children has a
  chevron there (right closed, down open; its tooltip and name "Show the items under User Story 4160"), a story
  without has the column empty, and a child is indented `Inset.Nested` after it. The Sprints view's and home's rows have
  no fold column and are unchanged. Stories are moved within their group: [Rearranging the backlog](#rearranging-the-backlog).
- **Open and close a story**: a click on its chevron (which also selects the row, as any click does); **Right** with the
  list focused opens the selected story, and on an open one goes to its first child; **Left** closes it, and on a child
  goes to its story (the router's `FoldRow` route and `IPanePage.FoldSelection`; on every other page, and in the Sprints
  view, Left and Right stay the list's: see [the key table](shell-and-panes.md#pane-focus-and-keys)). The palette's page
  commands "Backlog: expand all" and "Backlog: collapse all" control groups and stories together. Which stories are open is kept by id in the page's
  `BacklogBoard` for the session (through a refresh, a switch to the Sprints view and back, and a move, so a moved
  story is still open in its new group) and never saved; a new connection starts closed. Closing the story of the
  selected child (chevron, Left or Collapse all) selects the story first, so the selection is never hidden; j/k go over
  the rows shown only. Selecting a hidden child by id (`select-work-item:<id>`, a link) opens its story.
- **Scope and filter**: Everyone / Mine and the text filter are the page's own (shared with the Sprints view); a story kept
  only for its matching children is context (greyed) and not counted, and is shown **open down to those children** while
  the filter or Mine keeps it (its chevron is off, its tooltip says why); clearing the filter shows it as the user left it.
  With Mine, a story that is itself mine follows its open state (closed at first, the count covering all its children;
  opened, only its children that are mine); a story that is not mine but has a child of mine is listed as context,
  open to that child. The Filters button, its pickers and chips belong to the
  Sprints view and are hidden here.
- **Count and cap**: one line "11 items: 5 on the backlog, 6 in current and coming sprints. Completed and removed ones
  are not listed."; at most `LoadBacklog.MaxStories` (400) stories ($top 401) and `MaxChildren` (1000) children ($top
  1001), each with its "Showing the first N" line. A team without a requirement level says so in place of the list.
- **List and selection**: one `VirtualizedListBox` scrolls group headers and the open groups' work item rows.
  Header buttons fold a group without entering the work item selection. A fold updates the affected group using the
  sections already prepared from the snapshot. A story chevron adds or removes its contiguous child rows with one
  collection change to the list. `ListSelection.Rows` highlights the work item picked by `RowSelection`;
  `Keep` after each change preserves the selected story on a refresh or move, even in a different group.

Data and requests (`LoadBacklog.RunAsync`, `BacklogLists`: its own `SyncSource`, key `work/backlog/{projectId}/{teamId}`,
visible 60 s, background 5 min, leased only while the Backlog view is shown; a new key, so no cache version):

| What | Endpoint | Notes |
|---|---|---|
| Iterations | `GET {project}/{team}/_apis/work/teamsettings/iterations` | as the Sprints view |
| Team settings | `GET {project}/{team}/_apis/work/teamsettings` | Teamsettings - Get 7.1: `backlogIteration` (its `path` relative to the project, `""` for the root) and `bugsBehavior` |
| Backlog configuration | `GET {project}/{team}/_apis/work/backlogconfiguration` | Backlog Configuration - Get: `requirementBacklog` / `taskBacklog` types, `backlogFields.typeFields.Order`, `workItemTypeMappedStates` (each type's states by category), the levels' `columnFields` (what the team calls its estimate) |
| The team's areas | `GET {project}/{team}/_apis/work/teamsettings/teamfieldvalues` | as the Sprints view |
| Stories | `POST {project}/_apis/wit/wiql?$top=401` | the requirement types `IN`, `UNDER` the backlog iteration, `NOT IN` the past sprints' paths, `State NOT IN` the completed and removed states (the configuration's; for a state it does not map, the type's own, from the states cache), the team's areas, `ORDER BY [order] ASC, [System.Id] ASC` |
| Their fields | `POST _apis/wit/workitemsbatch` | per 200, kept in the WIQL's order |
| Children | `POST {project}/_apis/wit/wiql?$top=1001` | `[System.Parent] IN (…the stories…)`, then a batch per 200 of those not already read |
| Parents | `POST _apis/wit/workitemsbatch` | the parents (a Feature) of the stories and children that the list does not hold, one batch per 200 and none when none is missing (`LoadBacklog.MissingParents`); kept in `BacklogList.Parents` and given to the rows as the Sprints view's parents are, for their name, title, icon and colour. A parent that cannot be read stays a bare id; no read per selection, F5 and a poll read it again with the list |
| States, types | as for my items, the parents' types too | the same cache |

Calls with the default fixture: 17 the first time (the 9 of a refresh and the states and type of 4 types; the parents' batch reads
the Feature 4090, story 4165's), then 9 at F5 (`RequestCountTests.The_backlog_view_takes_17_requests_then_9`) and 5 at a poll (`PageRequestTests`). Every list shares the team settings
and backlog configuration ([an hour, or until F5](platform.md#sync)), for Move to sprint and the order inside a sprint.
`RequestCountTests.The_sprints_view_reads_the_backlog_settings_once_and_the_backlog_view_reads_only_while_shown` pins it.
F5 on the Backlog view follows [the pane rule](shell-and-panes.md#shell): the list's 9 first (the Sprints view's list is not
read), then the selected story's pane once: its texts and relations, its comments and its child items (3)
(`RequestCountTests.F5_on_the_backlog_view_reads_its_list_then_the_selected_storys_pane_once`; `RefreshReadsTests`' case
`StoryOnBacklog`).
The order costs nothing extra: it is the stories WIQL's own `ORDER BY`, and the batches keep the WIQL's order (no
request per story, no order read of its own). The Backlog Level Work Items endpoint is not used: Microsoft documents only `{target: {id}}` for it, with no order,
filter or paging.

### Move to sprint

"Move to sprint…" (`WorkItemActions.MoveToSprint`, `move-to-sprint`, key **S**, `MoveWorkItemToSprint`) moves a
requirement-level item to a current or coming sprint or to the backlog. It applies to the selection in either view of
the Sprints page, its pane and a work item tab beside, and home's work item pane, once the team's backlog settings are
read (home reads them after its first list; before that, or when they cannot be read, it is off with "The team's backlog
settings are not read yet: they are read when the Sprints page is shown."). A task-level type is off with "Move to sprint moves User Story items; a Task moves with its parent
when the parent moves.", another type with "…; Feature is not on the team's requirement backlog.".

- **Targets** (`MoveWorkItemToSprint.Targets`): the team's current and coming sprints by start date (detail "test · 5 days
  left", or "starts Mon 28 Dec"), then Backlog (the team's backlog iteration), the item's own place left out. Backlog is
  left out only for an item in the backlog iteration itself: a story in another team's sprint under it is listed in the
  backlog group (see [Backlog view](#backlog-view)) and can still be moved back to it; its notice names where it was
  ("Moved User Story 4169 from Mobile team\Sprint 7 to the backlog.", `PlaceOf`). Two of the team's sprints with one
  name are titled with their parent ("Sprint 24 (Mobile)"). The pane's button and S open a picker in the palette
  (`IItemOpener.ShowChoices`: only the targets, the prompt "Move User Story 4165 to…"); the palette also lists "Work item:
  move to <next sprint>" (the first target starting after the item's sprint; from the backlog the first not in test, without phases the running one that started last) and
  "Work item: move to the backlog" when they apply; `--action move-to-sprint:<sprint name|picker title|backlog>` moves to
  that target (`MoveWorkItemToSprint.Find`), and refuses a name two sprints share, saying which titles to use.
- **Read fresh** (`MoveWorkItemToSprint.ReadAsync`): every move, on every surface, first reads the team's iterations and
  backlog settings (a target that is gone moves nothing), then the story's children: `LoadStoryChildren` (a WIQL by `[System.Parent]` with $top
  201, then a batch when there are any; more than 200 refuses the move), then the states of a child type the backlog
  configuration does not map (the states cache). A failed read moves nothing and says why. Pinned in
  `RequestCountTests.A_move_reads_the_storys_children_fresh_then_sends_one_patch_per_item_and_reads_the_list_again`.
- **Which follow: one function**, `MoveWorkItemToSprint.Split` (and its tests in `TeamBacklogTests`): a child on the
  requirement level itself (a story under the story) moves on its own; a closed one (Completed or Removed category)
  stays where it was done; an open one already in the target gets nothing sent ("Already in Sprint 24, so nothing is sent
  for it: Bug 4163."); every other follows. The category comes from the configuration's mapped states, else from the type's
  own states (`TeamBacklog.CategoryOf`); a state neither knows counts as open, and the dialog says so. The dialog's words
  come from its result.
- **No child follows**: direct (in `DirectActions.Names`): one `PATCH _apis/wit/workitems/{id}` with `test /rev` and `add
  /fields/System.IterationPath`, sent at once, "Moved User Story 4165 from the backlog to Sprint 25." (plus "Its 2 closed
  tasks and bugs stay in the backlog." when some do), and Undo: the same move back, testing the revision the answer gave.
- **Children follow**: confirmed (`ActionRequest.ForWrites`): the dialog lists every item that moves by id, title and
  state and, for a child not where the story is, where it is now ("(New, now in Sprint 22)"; the story last, with its own
  place), says how many closed ones stay, which are already there (`ChildSplit.Notes`, which the plan's review says too),
  and that there is no Undo, and shows each request.
  Confirm sends one PATCH per item (children by id, then the story), each with its own revision test: Microsoft documents
  `$batch` as not atomic ("Failed requests do not affect subsequent requests"), so it is not used. Any exit part-way (a
  refusal, the network, a cancel) is reported exactly ("Moved to Sprint 24: Task 4161. Not moved: Bug 4163, Task 4164,
  User Story 4160. Bug 4163 failed: …").
- **After a failure** (direct or confirmed, part-way or not) the action refreshes its list itself before the failure is
  shown, so a stale revision is not tried again; the pipeline refreshes only after a success. A refusal (the revision
  test failing, a rule, a missing item) is "Azure DevOps refused to move User Story 4165: it may have changed since it was
  read (revision 2), or it cannot be moved there. …".
- It never changes the state, the assignee or the order, and never moves an item it did not list. After a move the list
  shows it at once (`IWorkItemDetailHost.Moved` with each item's answered revision: `MovedOverlay`) until a read that
  **started after** the move is applied (`ReadMarks` on the team list and the backlog list), so a poll already under way
  cannot put it back and a second move tests the right revision. The Backlog view opens the group the story lands in (a
  coming sprint's is closed until opened), so the selection stays on it. A page left and shown again leases a new list,
  whose first read confirms the move (`MovedOverlay.Restart`, on every board when it leases).
- **Where it runs**: the Sprints page's two views, a work item tab beside (its targets from whichever list runs: the
  Sprints view's, the Backlog view's, else my work items'; after a move it refreshes all three), and home's pane: home's
  list reads the team's iterations as every list does, so its targets are the same. A move started on the Backlog view
  sends a waiting [rearrangement](#rearranging-the-backlog) first (`IWorkItemDetailHost.BeforeMoveAsync`).

What must change together: `TeamBacklog` (and `TeamBacklogTests`), `LoadBacklog`, `BacklogRules`, `BacklogBoard`,
`MoveWorkItemToSprint` (its `Split` is the one rule for which children follow), `MovedOverlay` and `Shared/Sync/ReadMarks`,
`WorkClient.GetTeamSettingsAsync` / `GetBacklogConfigurationAsync` and their DTOs
(`TeamBacklogDtos.cs`, `AdoJsonContext`), `WorkItemsClient.IterationPatch`, `BacklogViewTests`, `MoveToSprintTests`,
`RequestCountTests`, `DirectActionsTests`, `MovedOverlayTests`, `BacklogGroupHeaderLayoutTests`, `WorkItemRowLayoutTests`, and the fixtures
written by `tools/fixtures/make_backlog.py` (`teamsettings.json`, `backlogconfiguration.json`,
`workitems/wiql-backlog*.json`, `workitems/wiql-children-*.json`, items 4160 to 4173 in `workitems/batch.json`; run
`make_workitem_details.py` after it). The fixture's backlog: my story 4160 with an open task, a closed task, an open bug
at task level and a task in "Blocked" (a state the configuration does not map), Noor Sample's long-titled 4166 with one
task, the unassigned 4165 and two more without children; Sprint 25 holds Tove Sample's 4170 (a task and a bug) and my
4173.

### Rearranging the backlog

In the Backlog view the selected story moves **within its own group** (the
backlog, or one sprint): **Alt+Up / Alt+Down** one place, **Alt+Home / Alt+End** to the top or bottom (the palette's
"Backlog: move up / down / to the top / to the bottom"), or by **dragging** its row, where a line shows where it lands,
the list scrolls near its edges and Esc cancels. An open story moves with its tasks and bugs and lands
between stories; tasks and bugs are not moved on their own and stay by id. Another group is
reached with Move to sprint (S).

- **When it is sent**: the row moves at once. A key's move is sent when the presses pause for `ReorderPause` (0.8 s), so
  ten presses are one request; a drop at once; moving back to where it was sends nothing. A move of another story sends
  the first one first. A waiting move is sent when the view or the page is left and before the app exits. While another
  dialog is open or something is being sent it waits for it, and is then checked again. A move whose neighbours are gone
  or apart, or whose story [no longer stands where it started](backlog-levels.md#rearrange), is not sent and says so. **A list not shown, or read longer ago than a poll** (`BacklogLists.IsFresh`), is read
  before a move or Undo goes (`CheckNowAsync`). `parentId` is read just before
  the request, never from a poll. A
  drop is placed beside the same story in the list as it is at the drop; if that story has gone, nothing moves.
- **Closing** (`IHoldsSend`, `ExitGuard.SendBeforeExit`): the window says what it is sending, or to finish the
  open dialog first (also when it was hidden in the tray, which shows it). A failure is shown and the window stays. After
  `ExitSendLimit` (10 s, not counting an open dialog) it says the result is not known, and the next close quits. A plan
  being sent is waited for while its "n of m" moves (`ExitGuard.ExitStallLimit`).
- **A connection change or Disconnect** with a move waiting sends it to the connection it was made in, never the new one.
- **Direct** (`move-up`, `move-down`, `move-top`, `move-bottom`; Undo `restore-order`): "Moved User Story 4165 up 1
  place, now 2 of 5." Undo sends it back between the neighbours it had; when they are gone or apart,
  or the story was moved since or has another parent, nothing is sent.
- **Off, with the reason** as the footer's notice: no story selected; a task or bug; a list not read on this connection
  (a cached one may be days old); a text filter or Mine (stories are hidden); a list cut at its cap; no order field; a
  type that is not on the backlog level; the New user story form being read or open. A drag that cannot start says why
  only once the pointer leaves the pressed row, so a click that slips is still a click.
- **After a failure** the row goes back and the list is read again. A 4xx (or a sign-in page) says it was not moved; a
  5xx or no answer says it is not known whether it was. A 503 with `Retry-After` is retried as other PATCHes are: the
  same placement sent twice is the same place.
- **Until Azure DevOps shows it**: the list shows the move until a read **started after** it was accepted is applied
  (`ReadMarks`), so a poll already under way cannot put the row back.
- Only the order changes. The log has the action's name, never a title.

The request (`ReorderBacklogStory.Request` and `SendAsync`, used by the plan's send too; `WorkClient.ReorderAsync` /
`ReorderIterationAsync`):

| Group | Endpoint | Body |
|---|---|---|
| Backlog | `PATCH {project}/{team}/_apis/work/workitemsorder` | `ids` (the story), `parentId` (its own parent, 0 for none), `previousId`, `nextId` (0 at an end) |
| A sprint | `PATCH {project}/{team}/_apis/work/iterations/{id}/workitemsorder` | the same and `iterationPath` |

The drag is `Shared/Design/RowDrag` (`IRowDragHandler`, also Plan's; lists and drop line are the page's): a `DragCard`
follows the pointer, the cursor says what a drop would do (`RowDropKind`). `--action
move-up|move-down|move-top|move-bottom` moves the selected story (sent at once by the screenshot's wait; fixture mode
only) and `drop-line:<id>` shows the drop line above that story and sends nothing.

What must change together: `BacklogOrder`, `OrderQueue`, `ReorderBacklogStory`, `BacklogBoard.Reorder`, `BacklogMoveSend`, `SprintsViewModel.MoveRow`,
`PaneKeys.RowMoveFor`, `SprintsView` (the drop line), `RowDrag`, `DirectActions.Names`, the help topic,
`BacklogReorderTests`, `BacklogExitTests`, `BacklogOrderListsTests`, `BacklogDragWindowTests` and the fixtures' order values and `PATCH`
lines (`tools/fixtures/make_backlog.py`).

### Plan view

The third tab of the page (`view:plan`, saved like the others; `Features/Sprints/Plan*.cs`). Two lists side by side over
the page's full width, with no detail pane (`SprintsViewModel.HasList` is false; Enter opens a story beside), where
stories are moved into a **draft** that one review sends.

- **Sides**: each has a chooser with the backlog, every current and coming sprint and the latest finished one. The same
  place is never on both (it is listed, off). The finished sprint is a source only: nothing moves into it, its order is
  not changed, and its unfinished stories and their children are read only when it is chosen or the draft holds one of
  them (`LoadBacklog.RunSprintAsync`). The default is the backlog on the left and the next sprint to start on the right;
  the choice and the open stories are kept until the app closes. Two sprints of one name are told apart by their parent
  path, as Move to sprint's picker does. A finished sprint that cannot be read is asked for again only by F5 or by
  choosing it.
- A side lists its unfinished stories in backlog order with chevrons and "1/4 done". An open story says on each task and
  bug whether it comes along, stays or is already there (`MoveWorkItemToSprint.Split` to the other side). The right side
  counts stories per person and those without anyone. A story moved in says where it is from; the side it left counts
  "moved out". Moving it back takes it out of the draft.
- **Order**: a place is shown in the order that will result: a story moved in without a place stands at its backlog rank
  (`PlanRules.Baseline`), so the finished sprint's stories are merged by the order field too. A story is *placed* only
  while it stands elsewhere than that (`PlanDraft.Place`), and only placed stories get an order request. A story whose
  target sprint left the team's list is shown on its origin side again, with the mark. A renamed or moved target keeps
  its key, and the draft takes its new name and path (`PlanDraft.Rebase`).
- **Filter**: the filter box and Everyone / Mine apply to both sides. A ticked story the filter hides is not moved, and
  the side says how many are hidden.
- **Moving**: Space ticks; S moves the ticked stories of the active side, else the selected one, to the other side; H / L
  switch side (L on the right goes on to the side pane); Right / Left open and close; Alt+Up / Down / Home / End choose
  the order; Delete takes the selected story's change back; Ctrl+Enter reviews; Esc closes an open chooser, then clears
  the ticks. A drag does the same: across, several ticked at once, within a side, and onto a name in an open chooser
  (held over the chooser button, it opens; an open chooser covers its rows for a drop, `IRowDragHandler.Covers`). Stories
  only; a task or bug is not ticked, moved or ordered on its own. After S the row beside the moved one is selected; a held
  S, Space or Delete acts once; a drop-down that has the focus keeps every key.
- **Mouse**: a double click opens a row beside; the row's menu, Ctrl+C and O copy and open.
- **The draft** (`PlanDraft`, kept in `PlanStore` for the run): one for all sprints, never written to disk. **Nothing is
  sent while planning**, the order included: here a move is not the direct action of the Backlog view. It stays over the
  views, pages and a page made again.
  Discard asks when there is more than one. A refresh keeps it and marks what changed under a story (closed or gone,
  moved by someone else, already there, its sprint over, the stories it was placed between gone); such a story is left
  out of the send and stays. Moving it again decides.
- **Leaving**: closing the app (`ExitGuard.AskBeforeExit`), Disconnect and a switch of project or team
  (`ConnectionSwitcher.MayDropAsync`; dropped only once the switch is saved) ask first. A close while a dialog is
  open or something is being sent is cancelled and says so (`ExitNotice`) when there is anything to lose. A close never
  sends it (`IUnsentDraft`, `AppServices.Drafts`). S on a planned story in the Sprints or Backlog view asks which counts.
- **Review and send** (`PlanSend`, `PlanReviewForm`, action `send-plan`, always confirmed, never by Enter): reads the
  stories again and the children of the moved ones (within `LoadBacklog`'s caps, else nothing is sent), then shows the
  moves by target, one line per open task or bug that goes along, what Move to sprint's dialog
  says of those that stay or are unknown, what is left out and why, and the requests. A story that is there already is
  listed as taken out and leaves the draft. **Send reads again**: if anything it would send differs, nothing is sent and
  the review returns with the changes marked. There is **no Undo**. Per story: the open children first,
  then the story, each a `PATCH` with its revision test; then an order request per story the user placed, after reading
  again. Never `$batch`. Failures:
  - A story stops at its first failure and the others go on. A refusal (4xx) says that someone changed it,
    or Azure DevOps's words. Anything else
    (also a connection lost while the answer is read, `AdoErrorKind.Network`) says the result is not known.
  - 429, 401 and a sign-in page stop the whole send, said as they are; the rest is listed as not sent.
  - No order is sent next to a story that did not get where it was to go or whose order failed, or between neighbours
    that changed places. `parentId` is from the one read made before the order requests.
  - A request with no answer (the network) also stops the send: that story is "Not known", the rest "not sent".

  A task added under a story after Send's read stays behind. A
  story that was sent, or is there already, stays a neighbour in the drafted order (`PlanDraft.Leave`), so the next
  send places the rest beside it. An open bug on the requirement level under a story is named as not moved with it.

  Sent stories leave the draft; a story moved but not placed says so and stays with its place to send. The shown lists
  change at once and are read again.
- `--action`: `plan-left:<name>`, `plan-right:<name>` (a sprint's name or `backlog`), `plan-chooser:left|right`,
  `plan-tick[:id]`, `plan-move`, `plan-expand[:id]`, `select-work-item[:id]`, `plan-review`, `plan-sprint:<key>`.
  Nothing confirms the review.

What must change together: `Plan*.cs` and `Plan*.axaml`, `SprintsViewModel`, `SprintsView`, `SprintsKeyboard`,
`SprintsFeature`, `BacklogGroupHeader` (the "Plan" button), `LoadBacklog.RunSprintAsync`, `Shared/Actions/IUnsentDraft`,
`Shared/Design/RowDrag` (`OutsideAt`), `PlanDraftTests`, `PlanViewTests`, `PlanShellTests`, `PlanWindowTests`,
`LayoutWidths.PlanBothSidesFrom`, `PlanReviewSend` and the fixtures `wiql-finished*.json` (`tools/fixtures/make_backlog.py`; Sprint 22's
4101 and 4131).

### New user story

Creates a requirement-level item from the Backlog view: the button in the view's header, **C** (with the keyboard in the
page, not in a text box; nothing in the Sprints view), the palette's "Backlog: new user story" or `--action new-story`.
Off, with the reason, until a backlog list has been read on this connection (never from the cached one). The type is the backlog configuration's default requirement
type (the button says "New <type>"). It is always confirmed, never direct (`Features/Sprints/NewStory*.cs`,
`BacklogBoard.NewStory.cs`).

Read anew when the form opens (nothing while typing): the iterations, backlog settings and field values (the default area, else the first; none
fails with a notice), the type's fields (whether it has Acceptance Criteria), the open items of the level above stories
in the team's areas (the portfolio level with the lowest rank above the requirement one; at most 200, the last changed
first, with a note when there are more), and who is signed in (for "Me"). A failed read of the parents or the fields
narrows the form and says why.

Fields: Title (required, at most 255 characters); Where (the backlog, then the sprints Move to sprint offers); Place
(top or bottom of the backlog; off with a reason for a sprint, an empty backlog or no order field); Parent; Assigned to
(Nobody, Me, the people on the loaded items; team members are not read); Description (Write and Preview) and Acceptance
criteria, both sent as Markdown ([mentions](edit-work-item.md#mentions)).

**Review and create** shows what will be created and both requests, and checks the create with `validateOnly=true`; a
refusal shows Azure DevOps's message and leaves Create off. **Create** sends the create, then the reorder when Place
applies, between the first and last story of the backlog group in the newest list: a refresh applied while the dialog
is open that changes what would be sent needs the check again, with a warning. Nothing is retried, not even the create
after a 503 with `Retry-After` (`AdoHttp.PostJsonPatchOnceAsync`; a 429 is still retried, it was not processed). A 4xx
or a sign-in page says nothing was created; any other failure of the create says it may have been, and the form warns until a create
succeeds, the text is discarded, or the fields are emptied and the form closed. A failure after an accepted create is
logged by type and never reads as a failed create. A failed reorder is a part-way failure naming the new id. Afterwards the list is read
again, the story's group opened and the story selected (unless the user picked a row meanwhile); the notice says when the filter or Mine hides it.

What was typed when the form is closed without creating is kept in memory until the app closes; the notice has Discard.

What must change together: `NewStory*.cs`, `BacklogBoard.NewStory.cs`, `WorkItemsClient.CreateAsync` /
`ValidateCreateAsync` / `ListTypeFieldsAsync`, `WorkClient.ReorderAsync`, `NewStoryTests`, `NewStoryRulesTests`,
`NewStoryWindowTests` and the fixtures `write_new_story()` writes in `tools/fixtures/make_backlog.py`.

## Work items

`Features/WorkItems/` shows my work items in the relevant sprints. It has no page of its own: home composes its
public contract `WorkItemPanel` (groups and selection, `AutoSelect`), `WorkItemSections`, `WorkItemRow`,
`WorkItemDetailView` and `WorkItemKeyboard`; `IWorkItemPage` (`WorkItemDetail`) lets the palette read the page's
selection (`INavigator.CurrentPage`). The Sprints page composes the team's side: `TeamWorkItemLists` (the team's
items, see [Sprints page](#sprints-page)), `WorkItemRules.Group` with a filter and `Progress`, the row's `WorkItemRowStyle.Team`, and
`WorkItemDetailViewModel` over an `IWorkItemDetailHost` (the connection and the refresh after an action: `WorkItemLists`
or the Sprints page's board). For work items linked to something else (a pull request) it also exposes
`LinkedWorkItems` (reads given ids in one `workitemsbatch` call, with their types' states and colours from the same
cache), `LinkedWorkItem` and `LinkedWorkItemRow` (icon, title, id, state).

What it shows:

- One group per relevant sprint (the Sprints slice's order and phase), headed `Sprint 23 · test · 5 days left`
  with the count of my items. A sprint with nothing of mine says so.
- In a group: each story (header row, semibold) followed by its tasks and bugs (indented, `Inset.Nested`), by id;
  then the items without a parent, or whose parent is not a story, by id. A story that is not mine but has children of
  mine is still the header and shows its assignee. A story with children in two sprints heads its group in both; in
  the sprint that is not its own its line 2 says why, "User Story in Sprint 23" (`WorkItemEntry.StorySprint`, the story's
  own sprint by name: a shown sprint's, else one of the team's other sprints by the team's name for it; an iteration
  that is none of the team's sprints, such as the project's root or another path, or no path at all, says "User Story in the backlog"
  (`WorkItemRules.Backlog`);
  `WorkItemRowViewModel.SprintNote`; `WorkItemRulesTests.A_story_shown_outside_its_sprint_names_its_own_sprint_or_the_backlog`), its title is greyed (`Text.Muted`, as Azure DevOps greys a parent from
  another sprint or the backlog; the icon and state keep their colours), and so does its
  tooltip ("It is in Sprint 23, and heads the items under it in this sprint too."). Fixture: 4135.
- Each row (`WorkItemRow`, the same on home and the Sprints page) is 48 px (`Size.Row.Double`) on two lines, as the pull
  request row (one line cut the titles). Line 1: the type's icon
  (`WorkItemRules.IconKey`) in the type's colour from Azure DevOps (see **Type
  colour**), the title (semibold on a story), the id (mono) and the age since the last change. Line 2, starting under
  the title (`Inset.UnderTitle`): the assignee (avatar and name on every row of home and the
  Sprints page alike, mine too; "Unassigned" without an avatar), then at the right the environments the item reached as
  badges ("Test v2.7.1", with a profile whose environments name a `workItemField`; see **Environments of a work item**
  below), a story's progress (Sprints page) and the state as a `StateLabel` (a dot in the state's colour and its name in
  neutral text, as Azure DevOps shows it). A row with nothing else has only its state on line 2. A task or bug under its
  story is indented by `Inset.Nested` on both lines, so a story (flush, semibold, with the story icon) and its children
  are told apart by place and weight, not colour. The tooltip is type, id and full title (and the environments).
- **Give-way order** (each line a `PriorityRowPanel`): line 1 only trims the title (icon, id and age always whole).
  Line 2 gives way: (1) the "User Story in Sprint 23" note, gone at once (the tooltip keeps it); (2) the environment badges,
  to their compact form (the last environment by name, `FitSwitch`; the tooltip names them all), then gone; (3) the
  assignee, whose name trims down to the avatar and then goes with it (one part, so an avatar never shows without its
  name's slot); (4) the progress, to its compact form ("1/3", `StoryProgress.Compact`), never gone; the state label
  never gives way. Down to 300 px (the list pane's minimum less
  its insets) the badges go compact and the titles trim; the assignee and the progress give way only on a narrower row.
  `WorkItemRowLayoutTests` sweeps the gallery's samples (`WorkItemRowSamples`: a team story with progress and two
  environments, its task with three environments and a long title, an unassigned bug, a story not mine on home, a task
  of mine on home with its assignee) and the fixtures' rows on both pages over `LayoutWidths.Sweep(1600, 300)` (the samples
  on to 120 px, overlaps only): nothing overlaps or leaves the row, icon, id and age whole on line 1, the state whole on
  line 2, the avatar whole in front of its name or gone with it, line 1 trims only its title, and a child's lines share
  their indent (line 2 starts 24 px right of line 1, line 1 24 px in).
- Other work item rows stay one line: a pull request's linked work items
  (`LinkedWorkItemRow`), the work item pane's child items and its Environments table are their own controls.
- Detail pane (see **The pane** below): on top, always shown, the header, one row of buttons, the facts and the tags; then
  two tabs, **Overview** and **Discussion** (the comments, newest first).
- The sprint line of an item (`WorkItemRules.SprintLine`, the one rule for a listed row and a side pane tab): from the item's
  own iteration, never the group it is listed in; a relevant sprint with its phase, "Sprint 23 ·
  test · 5 days left", another of the team's sprints by its plain name, "Backlog (no sprint)" for the project's root, no
  path, or the team's backlog iteration (`TeamBacklog.BacklogIterationPath`, ignoring case, below the project too, such as
  `Sample Project\Web team`; a path below it keeps its path; the backlog iteration is known only once the team's settings are
  read (`TeamBacklog`), so the line is worked out again when
  they arrive, and a side pane tab reads them itself when it would show a path)), and any other path's last part.
- Keys: j/k or the arrows move across the groups (on home, across pull requests too), T moves to the next state, M
  assigns to me, Shift+E edits it, N writes a comment (on the Discussion tab, which it shows), 1 and 2 switch tabs (also on the number
  pad), O opens in the browser (Enter focuses the detail pane). The same actions are palette commands ("Work item: move
  to Active" for each allowed state, "assign to me", "comment", "show overview" / "show discussion", "open Task 4150
  beside" for the parent and each child, "open in browser") and `--action` names (`next-state`, `state:<name>`,
  `assign-to-me`, `new-comment`, `tab:overview` / `tab:discussion` (or `tab:1` / `tab:2`), `open`). Assign to me and a
  move to a state are direct (sent at once, Undo in the toast; see [Direct actions](actions.md#direct-actions)), except a
  move to a completed or removed state (Closed, Done, Removed), which asks first; so their `--action` names (and
  `state:<name>`) run only in fixture mode.

**The pane** (`WorkItemDetailViewModel`, `WorkItemDetailView`, `LoadWorkItemDetails`, `WorkItemText`,
`LoadWorkItemChildren`, `WorkItemChild`, `LoadWorkItemDiscussion`, `WorkItemCommentRow`, `AddWorkItemComment`,
`WorkItemMentions`, `WorkItemPaneData`, `WorkItemTab`). What was decided, and why:

- **The top** (`WorkItemPaneTop`, the [detail pane pieces](design-system.md#detail-pane-pieces)), one order on every surface:
  - **Header**: the type's icon in its colour, its name semibold (`PaneHeader.IsKindStrong`) and the id, muted: the item's
    own type is the clearest thing there, and its parent's, a small icon and a muted note among the facts, is weaker. The time is
    the last read, in the waiting colour when a read failed or the list is two minutes newer (`IWorkItemDetailHost.LastRead`).
  - **Needs attention**: only an environment field that disagrees with what runs (**Disagreement**, below).
  - **Buttons**: the **state** (its menu has every state of the type, each in its colour, in workflow order), **Next: Closed**
    (only with a next state), **Assign to me** (while nobody has it; else in More), **Move to sprint…** (else in More, with why not), **Edit…** ([its own guide](edit-work-item.md)), **Comment**, More (Send
    to Claude…, Copy id, Copy link, Open in browser). In a narrow pane Comment goes to More first, then Edit, then Move to sprint, then
    Assign to me. Without known states, and for another project's item, the header says the state.
  - **Facts**: assigned to, sprint (its days left only while it runs, by its own dates, without the phase; a story listed outside
    its own sprint adds "Listed here for the items under it in Sprint 24."), parent; then, from the item's own read, priority,
    estimate, remaining work, area (below the project), created and changed (the exact time in the tooltip). The list's stand
    first, so nothing moves when the others come, and the grid keeps room for those (`FactsGrid.IsFilling`). What an item does
    not have is left out.
  - **The estimate's field and its name are the team's**: `backlogFields.typeFields` (`Effort`, `RemainingWork`) name the
    fields and the levels' `columnFields` what the team calls them ("Story Points", "Effort"; else "Estimate" and "Remaining
    work"). `TeamBacklog.Sizes`; when no list read them, the pane does, once per connection (2 requests); a failure leaves the two
    facts out until F5.
- **Overview, in this order**: the description without a heading, folded when long (what was opened stays so on its row), the other
  texts, **Where it runs**, the children, the pull requests.
- **Tabs, not one long page**: the top stays and the rest splits into Overview and Discussion (`TabBar`): in a 400 px pane a
  long story would push its comments out of reach. A new selection shows Overview; N and
  `new-comment` show Discussion first.
- **Formatted texts** (`WorkItemText.Of`): the description (`System.Description`), `Microsoft.VSTS.Common.
  AcceptanceCriteria`, `Microsoft.VSTS.TCM.ReproSteps` and `Microsoft.VSTS.TCM.SystemInfo`, each shown only when it has
  text, through `MarkdownView` with the pull request pane's rules (the same pipeline, `DescriptionImages` (now in
  `Shared/Connection/`) for images, links only http(s) and only on a click, `#123` chips, person mentions). Which format:
  the field's entry in the item's `multilineFieldsFormat` (`markdown` or `html`, ignoring case) when Azure DevOps sends
  it; else **the stated rule**: a text holding a tag of a common HTML element (`HtmlMarkdown.LooksLikeHtml`: `<div>`,
  `<p>`, `<br>`, `<a …>`, `<b>`, lists, tables, headings, …) is HTML, any other Markdown; such a guess shows a muted line
  under the text (`WorkItemText.FormatNote`). HTML goes through `HtmlMarkdown` (see [Markdown](markdown.md#markdown)); one that cannot be translated (over
  500,000 characters, or anything failing) falls back to `HtmlText.ToPlainText` with the old note. Before the texts are
  read the row's description shows as plain text (no flash of nothing); the list's batch is unchanged.
- **Children** (`LoadWorkItemChildren`): the item's `System.LinkTypes.Hierarchy-Forward` relations, in the order Azure
  DevOps lists them (`WorkItem.ChildIds`), each from a running list when one holds it (my work items, then the team's:
  no request), the rest in one `workitemsbatch` (`LinkedWorkItems`, plus a states and a type call per type not read in
  the last day). A row: the type's icon in its colour, title, id, the assignee's avatar and name ("Unassigned"), the
  state (`StateLabel`). The heading is the types' own names ("Task and Bug") with "2 of 3 done" by the states' categories, removed
  ones not counted; "3, 1 could not be read" when a linked one was not returned (`WorkItemChild.Heading`, `CountText`). They are on the pane's link cursor after the parent: a click and Enter open beside
  (`workitem:<id>`), Ctrl+click and Shift+Enter the browser.
- **Pull requests** (`LoadWorkItemPullRequests` and `LinkedPullRequest` in Core; `WorkItemPullRequests.cs`: `WorkItemPullRequestRow`,
  `WorkItemPullRequestsRule`), the last section of the Overview tab, with its count
  ("Pull requests 5"). Links into other repositories are read too, so that an abandoned one can be told:
  - **One row per pull request link**, in the order the item's relations list them (`WorkItemGitLinks.Of`, once each), for
    every connection: it does not depend on deploy targets or `versioning`. A row (one line, `TitleFirstRowPanel`): the
    pull request icon, the title, `!id`, the repository's name when it is not `versioning.repository` (ignoring case;
    without `versioning`, on every row once the read ones span more than one repository:
    `WorkItemPullRequestsRule.ShowsRepository`) and a state badge: **Active** (running tone), **Draft**, **Completed**
    (succeeded tone), **Abandoned** (neutral). An abandoned row's title is muted (`IsMuted`). No pull request link: "No
    pull requests linked." The repository's name goes with the id and is never cut: in a narrow pane (the 440 px side
    tab) only the title gives way, with an ellipsis, the same on every row. `PullRequestSectionLayoutTests` sweeps it.
  - **Reads** (`LoadWorkItemPullRequests.ReadAsync`): every linked pull request in the project, in any repository, is
    read with one Get Pull Request By Id (`GET {project}/_apis/git/pullrequests/{id}`, repository-agnostic), at most
    `RequestGate.PerRefresh` (6) at once (one slow read holds only its own row), only for the selected item, the first
    `MaxReads` (20) in link order. The rows show at once with "Reading…" and fill in as each answer lands. Past the cap a
    row says "Not read: only the first 20 linked pull requests are read" and still opens beside by its id; the
    Environments section reads those of the versioned repository itself (below), and what it reads shows here too. One in
    **another project** is not read: "In another project: not read", muted, opens in the browser
    (`WorkItemEnvironmentsRule.WebUrl`); its link's key names its project, so the same id in two projects is two links. A
    read that **fails**, in any way (an Azure DevOps error, no answer, a timeout, an answer that cannot be read), keeps
    its row: "Could not be read", muted, the reason in its tooltip; F5 reads it again. Only a stop ends a read without
    an answer, and a stopped read never leaves a row "Reading…" (the rows show what was read last, or none).
  - **Kept, and how fresh**: the answers are kept with the item's pane data (`WorkItemPaneData.PullRequests`) while its
    revision stays, so selecting it again reads nothing. A pull request's state changes without the work item's revision
    changing, so the item selected again more than `LoadWorkItemPullRequests.MaxAge` (5 minutes) after its read reads them
    again; F5 reads them at once. Another revision
    (an edit, a refresh that changes the item) and F5 keep the rows read before until the new answers replace them.
  - **Links**: the rows are on the pane's link cursor **after the children** (parent, children, pull requests): Enter or a
    click opens one beside (`pullrequest:<id>`), Shift+Enter or Ctrl+click the browser; the palette lists "Work item:
    open !4870 beside" for each one in the project. No new key.
  - **Shared with Environments**: the Environments section waits for this section's answers
    (`WorkItemPaneData.WhenPullRequestsReadAsync`) and works its changes out from them (`LoadWorkItemEnvironments.Changes`,
    no request), then reads only what the cap left unread that it needs (`ReadRemainingAsync`): every pull request of the
    versioned repository past the 20th, or every one in the project past it while the versioned repository is not known,
    with no cap, as it read them before this section existed (a review finding on #103: the cap must not change its
    answer). So the bound per selection is 20 reads for the section plus one per further pull request of the versioned
    repository.
- **Discussion** (`LoadWorkItemDiscussion`): Comments - Get Comments, newest first (`order=desc`, as the work item form
  shows it), at most `MaxComments` (50); deleted comments left out; "8 older comments: open the work item in the browser
  to read them." when Azure DevOps's `totalCount` says more exist (no paging: the browser has them). Each comment: the
  author's avatar and name, its age (the time as tooltip) and its text through the same path as the description, its
  format from the comment's `format` (else the stated rule). Rows are kept by comment id (`KeyedListDiffer`,
  `WorkItemCommentRow.Update`), so a reload after a write keeps every row and its `MarkdownView`.
- **Comment** (`AddWorkItemComment`, N, `new-comment`): `ActionRequest.ForWriteWithMessage` (the dialog with Write and
  Preview, Ctrl+Enter sends), sent as **Markdown** (`?format=markdown`, body `{"text": …}` from `WorkItemsClient.
  CommentBody`): what the app's own preview shows is what Azure DevOps keeps, and Markdown is what the work item form
  writes once a team turns it on. Then the list refreshes and the discussion is read again. [Editing](pull-request-threads.md#editing-a-text) your own.
  [Suggesting](pull-request-threads.md#suggesting-while-typing).
- **Links in the texts** (`WorkItemTextLinks`, `OpenLinkCommand` and `OpenLinkInBrowserCommand`, both taking the
  `Uri` the view passes): a link to the web page of a work item (`{organisation}/{project}/_workitems/edit/{id}`, also
  without the project and the board, backlog and query pages with `?workitem={id}`), a pull request
  (`{organisation}/{project}/_git/{repository}/pullrequest/{id}`) or a run (`_build/results?buildId={id}`) of the
  connected organisation (its own host and base path, `AdoOrganization.Owns`) and project (by name or id), read by the
  shared `Shared/Items/ItemAddresses` that the palette uses too (every form in [Quirks found](quirks.md#quirks-found) under
  **Item addresses**), opens that item beside, as automation writes
  them in HTML comments ("… triggered by Task 12345"); Ctrl+click opens the address in the browser. Any other http(s)
  address (another or a look-alike host, another organisation or project, another page) opens in the browser. Decided
  from the address alone, no request (`WorkItemTextLinksTests`; every text's links are clicked in a headless pane by
  `WorkItemPaneLinkTests`).
- **Mentions** (`WorkItemMentions`): `#123` work items as chips (from the running lists, the children, else one batch
  for those nothing holds; a click opens beside, Ctrl+click the browser); `!123` stays text (a pull request is read by
  id only in the pull request pane); people (`@<GUID>`, and Azure DevOps's HTML mentions once translated) through
  `Shared/People/MentionedPeople`, the pull request pane's rule moved there (the assignee, the comments' authors, the
  signed-in user, the people read by id, else one Identities read: the token's second exception, unchanged).
- **Loading**: one `SelectionLoad` each (`Details`, `Children`, `Discussion`, `MentionedWorkItems`, `MentionedPeople`),
  for the selected row only; each has its loading line ("Loading the formatted texts…"), its error line and an empty
  line ("No description.", "No child items.", "No comments yet."). What was read is kept on the row
  (`WorkItemRowViewModel.PaneData`) while its revision (`rev`) stays: selecting it again reads nothing; a list refresh
  that brings another revision reads it again. F5 (`WorkItemDetailViewModel.RefreshInPane`, the rule in
  [Shell](shell-and-panes.md#shell); the page's selection and a tab beside) reads it again whatever the revision: the
  texts and relations and the comments (2), then the child items no list holds, the mentions not read yet and the
  Environments section's pull requests (its checks are kept; the deploy targets and tags poll themselves), each once,
  also when the list's answer in the same F5 brings a new revision (that answer's loads run first and the pane leaves
  them: `RequestCountTests.F5_on_a_work_item_…`); an Environments read still running from before F5 is stopped, so its
  answer cannot overwrite what F5 cleared (`F5_reads_a_work_items_pull_requests_again_…`); after F5, a move and a new
  revision read as always (`After_F5_and_a_move_…`, `After_F5_on_a_work_item_beside_…`). What
  shows stays until the new answer replaces it. `WhenIdleAsync` for tests and screenshots.

Requests per selection (`WorkItemPaneTests`, `RequestCountTests`): 2 (the texts and relations, the comments), plus 1
batch when a child is in no running list, plus 1 batch when the texts mention a work item nothing holds (plus a states
and a type call per type not read in the last day), plus 1 Identities read when they mention a person nothing names;
selecting it again 0. With `fixtures/default`: Task 4114 2, User Story 4101 4. Home's and the Sprints page's list
requests are unchanged (the list's batch is not).

Data and requests (`WorkItemsClient`):

| What | Endpoint | Notes |
|---|---|---|
| Iterations | `GET {project}/{team}/_apis/work/teamsettings/iterations` | all of them; [shared](platform.md#sync), at most 10 minutes old |
| My items | `POST {project}/_apis/wit/wiql` body `{"query": ...}` | `[System.AssignedTo] = @Me AND [System.IterationPath] IN (...)` over the relevant sprints' paths, by id |
| Fields | `POST _apis/wit/workitemsbatch` body `{"ids", "fields", "errorPolicy": "omit"}` | at most 200 ids per call; id, type, title, state, assigned to, iteration path, `System.Parent`, changed date, `System.ChangedBy` (for notifications), description |
| Parents | the same, for parent ids not already read | so items group by story |
| States of a type | `GET {project}/_apis/wit/workitemtypes/{type}/states` | workflow order and category; cached per type |
| Type | `GET {project}/_apis/wit/workitemtypes/{type}` | its `color`; read right after its states and cached with them |
| Change state | `PATCH _apis/wit/workitems/{id}` (`application/json-patch+json`) | `test /rev`, then `add /fields/System.State`; after a failure of this or Assign to me the list is read again, so the next try has the right revision (`WorkItemUndo.UpdateAsync`) |
| Assign to me (direct) | the same | `test /rev`, then `add /fields/System.AssignedTo` with my unique name from `connectionData`; Undo: `test /rev` (the answer's), then `add` the earlier assignee's unique name (`WorkItemSnapshot.AssignedToUniqueName`, read from `System.AssignedTo.uniqueName`) or `remove /fields/System.AssignedTo` |
| One item's texts and relations | `POST _apis/wit/workitemsbatch?api-version=7.2-preview.1` body `{"ids":[id],"errorPolicy":"omit","$expand":"all"}` | selected row only; every field, `relations` and `multilineFieldsFormat` (`WorkItemsClient.GetDetailsAsync`) |
| Comments | `GET {project}/_apis/wit/workItems/{id}/comments?$top=50&order=desc&$expand=reactions&api-version=7.2-preview.4` | selected row only, one page; [reactions](reactions.md) |
| Comment | `POST {project}/_apis/wit/workItems/{id}/comments?format=markdown&api-version=7.2-preview.4` body `{"text": …}` | `WorkItemsClient.CommentBody` |

- One `SyncSource` (`WorkItemLists`, visible 60 s, background 5 min), shared per connection by every page that shows
  it (a lease each); each `WorkItemPanel` diffs the groups and rows in place with `KeyedListDiffer`, so a refresh keeps
  the selection and scroll position.
- Calls per refresh: 1 (iterations, when due), then nothing more when no sprint is relevant; else 1 WIQL, ceil(n / 200) batch
  calls for my n items, ceil(p / 200) for the p parents not among them (none when there are none), and one states call
  and one type call per type not read in the last day. With the default fixture: 12 the first time, then 3, and 6 at F5 (the settings too). The type
  is read one at a time, not with the list call (`workitemtypes`), because that answers every type of the process
  with its whole form layout (`xmlForm`), hundreds of kilobytes, for a colour per type.
- `WorkItem.Fields` is the client's one dictionary (`IReadOnlyDictionary<string, JsonElement>`, since custom fields
  vary per project), read through typed accessors (`Type`, `State`, `AssignedTo`, `Parent`, `GetString`, `GetDate`,
  `GetIdentity`). Identity fields come as an object with `displayName` and `id`.
- `WorkItemStatesCache` keeps each type's states and colour in the snapshot store (`wit/states/{projectId}/{TYPE}`,
  `WorkItemTypeStates`) and, one per connection, in memory, and asks again after `MaxAge` (1 day). An entry written before the colour was read
  (`WorkItemTypeStates.IsCurrent` false, see [Sync](platform.md#sync)) still reads, and is read again at once rather than shown without
  its colour for a day. State names are never hardcoded.

Rules (`WorkItemRules`) and where they come from:

- **Type colour** (`WorkItemRules.TypeColourOf`): the type's `color` as Azure DevOps sends it (hex without `#`,
  `009CCC`), the colour teams know their stories, tasks and bugs by. It colours the outline icon only, never text,
  through `ColourIcon`, which keeps it when it reaches 3:1 against every surface a row sits on (app, panel, raised,
  hover, selected) in the current theme and otherwise darkens it (light theme) or lightens it (dark theme) in its own
  hue until it does (`IconColour.Readable`), so a yellow task stays yellow-ish and still shows on white. Without a
  colour (none sent, unreadable, translucent) the icon is `Text.Secondary`.
- **Story**: the requirement level of the Agile (`User Story`), Scrum (`Product Backlog Item`) and CMMI
  (`Requirement`) processes, by type name. A custom process with another name groups nothing (its items stand alone).
- **State colour**: the colour Azure DevOps gives the state, the states call's `color` (hex without `#`, `007acc`),
  so states of one category ("Active" and "In review" are both in progress) are told apart as in Azure DevOps.
  `WorkItemState.Color` keeps it as sent (cached with the states); `WorkItemRules.ColourOf` reads it with
  `HexColour.Parse` (6 or 8 hex digits, with or without `#`). A missing or unreadable colour, or a state the states
  call does not list, falls back to the category's status (`WorkItemRules.Status`): in progress running, resolved
  waiting (to be verified), completed succeeded, proposed and removed neutral. Shown on rows, in the detail header
  and on each "Move to" button (a `ColourDot` as the `ActionButton`'s `Leading`).
- **Next state** (T): the state after the current one in the type's workflow order, skipping removed states;
  unavailable at the last state. Moving to a removed state is a danger action. A move is direct unless it goes to a
  completed or removed state (`ChangeWorkItemState.AsksFirst`) or from a state the type does not list; Undo moves it
  back, testing the revision the answer gave, so a change made in between fails instead of being overwritten.
- **Mine**: `System.AssignedTo`'s `id` equals the signed-in user's id. "Assign to me" is unavailable on my own items.
- Every write tests `/rev` first, so an edit made since the refresh fails (Azure DevOps answers an error the toast
  shows) instead of being overwritten.

What must change together:

- The state colour: `WorkItemState.Color` (cached; optional, so states cached before it still read),
  `WorkItemStatesCache.Map`, `WorkItemRules.ColourOf` and `Status`, `WorkItemRowViewModel.StateColour` and
  `StateStatus`, `WorkItemStateOption`, the row and detail views (`StateLabel`, `ColourDot` through
  `HexColourBrushConverter`), and the states files in `fixtures/default/workitems`.
- The type colour: `WorkItemTypeInfo` (the client's DTO), `WorkItemTypeStates.Color` and `Version` (bump
  `CurrentVersion` when what an entry holds changes, so older entries are read again), `WorkItemStatesCache`,
  `WorkItemRules.TypeColourOf`, `WorkItemRowViewModel.TypeColour`, `ParentIconKey` and `ParentTypeColour`, the row and
  detail views (`ColourIcon`), `IconColour` and its tests, and the `type-*.json` files in `fixtures/default/workitems`.
- A new row or detail field: `LoadWorkItems.Fields` and `Map`, `WorkItemSnapshot` (cached as JSON through
  `WorkItemsJsonContext`), `WorkItemRowViewModel.Update`, the row or detail view, and `fixtures/default/workitems`.
- A new action: [the list](actions.md#a-new-action), in `WorkItemDetailViewModel` and `WorkItemKeyboard`, with its
  palette entry in `WorkItemsFeature`. Change state is the exception: one action per state of the selected item, so its
  buttons are `StateOptions`, built per selection, and `state:<name>` goes there. A work item is named
  `WorkItemSnapshot.Name` (`Task 4211`) everywhere.
- `fixtures/default` keeps, at its `now`: Sprint 22 releasing with a story in Ready to verify (4101, the first work
  item row; next state Closed) and its closed task and resolved bug; Sprint 23 in test under Robin Sample's story 4110
  (not mine) with the long title (4112, in In review) and a new bug, plus the orphan task 4114 (Active); Sprint 24 in
  development with an active story, a removed task and a bug (4124) whose parent is a feature. The states are an
  invented process: New (grey), Active (blue) and In review (purple) in progress, Resolved (orange) and
  Ready to verify (yellow) resolved, Closed (green), Removed (white); the bug's New has no colour, to show the fallback.
  The types' colours: User Story blue (`009CCC`), Task yellow (`F2CB1D`, darkened on the light theme), Bug red
  (`CC293D`) and Feature without one (the neutral fallback, on 4124's parent line).
- The pane's top: `WorkItemPaneTop`, `WorkItemDetails.Facts` (`WorkItem`'s field names), `BacklogSizeFields`, the view and
  `WorkItemPaneTopTests`, `WorkItemPaneTopViewTests` (every width); the facts' fixtures: `add_facts` in
  `make_workitem_details.py`, the `columnFields` in `make_backlog.py` and `make_other_team.py`.
- The pane: a text field (`LoadWorkItemDetails.SectionFields`, `WorkItemText`), the format rule (`WorkItemText.Of`,
  `HtmlMarkdown.LooksLikeHtml`) and `WorkItemPaneTests`; children (`WorkItem.ChildIds`, `LoadWorkItemChildren`,
  `WorkItemChild`, the view's `ChildLinkTemplate`); the discussion (`WorkItemComment` DTOs, `LoadWorkItemDiscussion`,
  `WorkItemCommentRow`, `AddWorkItemComment`, `WorkItemDetailsClientTests`); a tab (`WorkItemTab`, `WorkItemKeyboard`,
  the palette in `WorkItemsFeature`, the footer hints in `MyWorkView` and `SprintsView`); the fixtures
  (`tools/fixtures/make_workitem_details.py` writes `workitems/details.json`, `workitems/comments/` and the manifest's
  "Work item pane" block: 4101 a Markdown description with every element and Markdown acceptance criteria, 4110 an HTML
  description with every allowed tag and refused ones and HTML acceptance criteria, 4103 unmarked HTML repro steps and
  system info, 4120 an unmarked HTML description, 4124 an unmarked Markdown one; comments on 4101 (Markdown, HTML, a
  mention, a deleted one), 4110, 4150 and 4112 (50 of 58); run it again after changing it, never edit its outputs).
- Opened by id (`workitem:4150`, see [Side pane](shell-and-panes.md#side-pane)): `WorkItemItemTab`, its row from `WorkItemLists` when it holds the
  item, else the team's list (`TeamWorkItemLists.Peek`), else `LinkedWorkItems.LoadWithStatesAsync`; then
  `WorkItemRowViewModel.UpdateAlone` with the sprint and phase a running list knows (else the iteration's name) and its
  parent from a running list or one more batch (see [Side pane](shell-and-panes.md#side-pane)). An id Azure DevOps returns nothing for is the
  tab's error ("Azure DevOps returned no work item 4199: …"). Fixture: 4150 (Robin Sample's, not in my lists; its
  parent 4110 is read by the second batch). The pane's link is the parent (`WorkItemDetailViewModel.Links`).

### A work item of another project

Read-only, as states, team and profile are the connected project's (`WorkItemRules.OtherProjectOf`); a pull request or
run elsewhere is refused (`AnsweredProject`). A new loader calls `LoadWorkItems.OwnNamesAsync` (a renamed project; renamed
while the app runs: restart). **Every write checks**, and an item whose project is not known is not written:
`WorkItemsClient` before a change or comment, a reorder in the read it makes anyway, a new story by offering no such
parent. Fixture: 4190.

### Tags of a work item

The pane shows the item's tags (`System.Tags`, `TagNames.Parse`) under its title with the same chips, **+ Tag** (Shift+T,
"Work item: add a tag…" and "Work item: remove tag X") and picker as a
[pull request](pull-requests.md#tags). They come with the pane's details read, not with the lists, and are
carried to the next revision until that one's details arrive. `ChangeWorkItemTags` reads the item's tags and revision
again (`workitemsbatch` for `System.Tags`), changes only the one tag (the others keep their case and order) and patches
with `test /rev`; the value is the tags joined with "; ", and the field is removed with the last one. A refusal with the
revision moved since the read is read and tried once more. A second failure with another status (403, a server error) is
what is said; with the same status, or when the revision had not moved or the read after the refusal fails, the first
refusal is. Until the details are read the tags are unknown and
"+ Tag" is off.
Fixtures: `tools/fixtures/make_workitem_details.py` (`TAGS`), `workitems/tags.json` and `workitems/tags/`;
`ChangeWorkItemTagsTests`.

### Environments of a work item

Which environment a
work item is on, in two parts with different costs.

**Row badges** (`WorkItemEnvironmentFields`, `EnvironmentBadge`, `EnvironmentBadges`; no request of their own):

- The fields are the profile's `environments[].workItemField`, in promotion order (`WorkItemEnvironmentFields.Of`).
  When the profile names any, they are added to the `workitemsbatch` calls the lists already make (home's, the Sprints
  page's, an item read by id, the pane's children: `BatchFields`); when it names none the batch is exactly as before
  (`LoadWorkItems.Fields`, the same list) and nothing is shown. Read into `WorkItemSnapshot.Deployed`
  (`DeployedField`: environment, field, value, colour; null without fields). No cache version: the work item list keeps
  no part of an older value, and a cached list without them shows no badges until its first refresh.
- **What a value means** (decided): the field holds what a deploy step wrote when the item
  first reached that environment, the run or the version that brought it (`v2.7.1`, `20261212.1`). Any text counts as
  there; empty or missing is not there. The app never writes these fields.
- **A badge** per environment with a value, in promotion order, in the tone of the profile's colour (`EnvironmentTone`:
  one of the four badge colours, else a neutral badge with the colour as a `ColourDot`, as the
  Deployments and Releases pages show them): "Test v2.7.1", the value cut at 16 characters with "…". Tooltip: "On Test
  since v2.7.1, as the deploy step wrote it in Custom.OnTest.", one line per environment, also at the end of the
  row's tooltip.
- **Row layout**: the badges are on the row's line 2, before the progress and the state; their compact form shows the
  last environment reached by name only ("Prod", tooltip all of them). They are the first part of line 2 to give way
  (see [Work items](#work-items), **Give-way order**); `WorkItemRowLayoutTests` sweeps rows with 1, 2 and 3 environments.

**The pane's section "Where it runs"** (also called the Environments section here; `WorkItemEnvironmentsPane`, `WorkItemEnvironmentsRule`, `LoadWorkItemEnvironments`,
`WorkItemGitLinks`, `EnvironmentChangeRow`), on the Overview tab after the texts, for the selected item only:

- **In short first**: a badge per environment (`EnvironmentChip`): "Prod v2.7.1" in the environment's colour when all of it is
  there, else neutral, "Test: partly", "pending", "Demo: not yet", "not known"; the tooltip says why. What could not be read is
  said beside them. **Show the changes** opens the table (closed at first, then as the user left it).

- **When**: only for a connection with deploy targets **and** `versioning` (`WorkItemEnvironmentsRule.Applies`; "does A
  contain B" answers only on the versioned repository, `CommitAncestry`), and only for an item whose relations (read by
  the details call, no request more) hold a pull request or commit link. Otherwise the section is absent.
- **The rule** answers "which environment is this work item on" from what is deployed, not from the fields. Pure
  functions in `WorkItemEnvironmentsRule`; `LoadWorkItemEnvironments.CheckAsync`
  asks the checks. `WorkItemEnvironmentsTeamRuleTests` holds one test per point below.
- **What a change is** (`WorkItemGitLinks.Of`, `WorkItemEnvironmentsRule.IsAlsoLinked`): a pull request in the versioned
  repository. The links read are `ArtifactLink` relations to `vstfs:///Git/PullRequestId/…` and `vstfs:///Git/Commit/…`
  (`ArtifactUris.TryParse`), once each; another git link (a branch) is counted in a note, any other artifact ignored. A
  pull request's state, target, merge commit (`lastMergeCommit`) and close date come from the Pull requests section's
  read (above: no request of its own); one in another project, or in another repository than `versioning.repository`,
  is not checked; one left unread is "not read" (`ChangeStatus.NotRead`: "!5001 was not read" where it makes a column not
  known), never "could not be read". Its changes are worked out from the kept reads on every answer (`LoadWorkItemEnvironments.Changes`), so
  reads kept before the versioned repository was known are classified once it is. **Commit links are never changes**
  (stray "fixed in commit" links, and the merge commit a completed pull request may leave): they go on one quiet line
  under the table, "Also linked, not counted: commit c41310b2, commit b41010c3 (another repository).", and a commit that
  is a listed pull request's merge commit says so ("commit 47760e5f (!4776's merge commit)", `MergeCommitOf`).
- **What the table shows** (`WorkItemEnvironmentsRule.IsInTable`, `LooksAt`): only the changes it looks at, the versioned
  repository's pull requests that are not abandoned (merged, open, completed without a merge commit, or not read), so
  nothing is listed twice: every pull request with its state is under Pull requests. When some are left out, a muted
  line under the table says how many it looks at: "Looks at 2 of 5 pull requests: the merged and open ones in
  orders-api. All 5 are under Pull requests."; while the versioned repository is not known (the version tags could not be
  read) the table looks at every repository's, and the line says "… the merged and open ones in every repository, since
  the versioned repository is not known yet. …". The rule (which count, the roll-up, the cells) is unchanged.
- **Which pull requests count** (`BranchOf`, `Counts`): merged into `versioning.mainBranch` (ignoring case) or a release
  branch (`versioning.releaseBranch`, compared without case). A merged pull request into any other branch is "not in main
  yet · merged into feature/archive-search": no cells, never counted, never "partly".
- **What runs where** (`WorkItemEnvironmentsRule.Runs`): per environment in promotion order, the newest current
  deployment of the counted targets (those whose `app` is the versioning repository, else every target; tag and branch
  targets alike) and its commit (a redeploy's: its source run's); also their in-flight deployments (`Incoming`: waiting,
  deploying, queued; also the runs that wait at an environment or are queued for it before it has their tag, and
  runs found only through a pending approval) and their earlier successful ones (`History`: a run whose stage at this
  environment succeeded, even if a later stage was rejected), from the Deployments slice's `TargetDeployments`.
- **A cell** per counted pull request and environment: one "does A contain B" (Diffs - Get) between what runs there and
  the merge commit: ✓ in, "–" not in, "?" not known (nothing read too). **No request** when the pull request was merged more than a minute
  after the run that took the deployed commit was queued (`CannotContain`, `MergeSlack`): its merge commit did not exist
  then. For a redeploy that is its source run, when that run is among the runs read (`DeploymentAt.BuiltFrom`,
  `BuiltFromOf`), else the redeploy's own queue time (later, so it only asks more). **Every cell is checked first**; then,
  in a second pass, a cell not there checks the in-flight deployments, newest queued first, so what is on its way never
  takes the budget a cell needs: when one holds it the cell shows that version with a
  waiting, running or (queued) neutral dot ("v2.8.0", tooltip "v2.8.0 (run 20261214.3), waiting for approval, does.") instead of the dash,
  and the overall line says "On its way to Test: v2.8.0, waiting for approval, contains !4777.", or "v2.8.0 may go to Prod and
  contains !4777." when only that is known (`Deployment.MayGoTo`).
- **The roll-up is per target branch** (`Summary`, `BranchCells`): the counted pull requests are grouped by target branch
  (release branches first, then main). On an environment the item is **on** when, for at least one branch with no open
  pull request, every merged pull request into it is there: a hotfix is on Prod once its release branch fix is, while its
  port to main waits for the next minor version. **Pending** ("pending" in the column, never a disagreement) when a
  branch has every merged pull request there but **an open pull request into it** keeps it from counting: "What is merged
  into release/2.7 is on Test and Prod, but !4774 into it is still open, so it is not all there yet." (one sentence per
  branch and its open pull requests, naming only the environments it is pending on). **Not known** when a
  branch has unknown cells and none not there, or when it has a pull request that **cannot be checked** (`IsUnchecked`,
  `BranchCells.Unchecked`): one completed into it without a merge commit, or one that could not be read (it may be open
  into, or merged into, any branch, so it makes every branch not known, and with nothing else counted the environment
  too). Such a branch is never on or pending, and the reason is said: "Not known for Prod: !4802 is completed, but Azure
  DevOps sent no merge commit to check." (the column's tooltip says it too). Where a branch is not all there anyway it
  stays partly or off. **Partly** when no branch qualifies but some merged pull requests are
  there, counted within the **closest branch** (`Closest`: the highest share there, then the most there, then one without
  an open pull request, then release branches before main): "Partly on Test (1 of 2 pull requests into main)". Else
  **off**. Coming counts as not there yet.
- **Ports** (`IsPort`): a pull request into main (merged or open) on an item that also has one into a release branch is
  a port: "port to main · goes out with v2.9.0" (or "· first in v2.8.0" once tagged), its cells' tooltips say so, and the
  roll-up never makes it an undeployed half.
- **The version** a pull request first shipped in (`VersionCandidates`): among version tags of the right kind only
  (`x.y.0` for one merged into main; for one merged into its release branch, that line's tags, its `x.y.0` included: a fix
  merged before the line's first release goes out with it), dated from a minute before its merge, the oldest by date that
  contains it, of at most 4 ("first in v2.7.1"). **Not tagged yet** (`Expected`, once every candidate was answered and none
  holds it, and no other tag of its kind is dated after the merge or undated where it could be newer; a later tag asked
  and found not to hold it says nothing: a change on main merged after the release branch was cut goes out with the next
  minor, though that line's `x.y.0` is tagged later): on main "not tagged yet · v2.9.0, expected at the code freeze Mon 28
  Dec" (the first sprint whose freeze is after its merge day and whose version is still expected,
  `SprintVersions.NextFreezeAfter`; without sprint versions, or without a `release` section in the profile, "expected in v2.9.0", `VersionRules.NextMinor`). The **merge
  day** is the merge's calendar day in the user's time zone (`MergeDay`, as "today" is for the sprints), and the **freeze
  day itself is frozen**: the freeze is the day the next sprint starts and `SprintPhaseRules` puts the sprint in test, so
  a merge on it goes out with the sprint after. On a release branch "expected with the next patch v2.7.2"
  (`VersionRules.NextPatch`), or "expected in v2.9.0" while the line has no tag yet. The row's metadata trims in a narrow change
  column, so the overall line says it too (`NotTaggedText`): "!4776 is not tagged yet: v2.9.0, expected at the code freeze
  Mon 28 Dec.", a port "!4772 ports it to main and is not tagged yet: …".
- **Since when**: where the item is on, the deciding branch's pull requests are checked against the earlier deployments
  there, newest first, at most 4 (`MaxEarlierDeployments`); the last that holds them all first brought it: "On Test and
  Prod (since v2.7.1, run 20261209.1)", with "or earlier" when the oldest deployment read holds it too or the walk
  stopped. A deployment queued before a merge costs no request, so this is usually free.
- **The overall line** "On Test and Prod (since …). Not on Demo." with pending, partly, not known and what is on its way
  named; with nothing counted: "No pull request of it is merged into main or a release branch yet, so it is on no
  environment."
- **The table** (`EnvironmentTable`, `EnvironmentTableRow`, `EnvironmentColumnsPanel`): the header and the change rows
  share one change column, as wide as the widest change needs (icon, title, id, state and version) up to
  `Size.EnvironmentTable.Change.Max` (560), and the cells (and the column headers above them) follow it after `Space.2`.
  Each environment column is as wide as its header badge or widest cell needs, at least `Size.ReleaseCell` (in a fixed
  column a long environment name was clipped mid-word). The table is
  left-aligned and never wider than `Size.EnvironmentTable.Max` (760: the change column's 560, the gap and three
  environments), so on a wide pane the cells stay beside their change. In a narrower pane (the 400 px side pane, narrow mode's stage) the change column gives way
  first, down to `Size.EnvironmentTable.Change.Min` (120). Inside the change, the status is never trimmed: it has two forms,
  the full state with its version (`EnvironmentChangeRow.Metadata`, the panel's `Badges` role) while the title fits whole
  beside it, else the one word from `EnvironmentChangeRow.ShortState` (`open`, `merged`, `port`, `abandoned`; the panel's
  `CompactBadges` role), and the title trims beside the short form. The short form goes only when the title is at
  `Size.EnvironmentTable.Title.Min` (80, the readable minimum; `TitleFirstRowPanel.MinimumTitleWidth`) and there is still
  no room. Both forms keep the full state as their tooltip. `RowFit.ComputeTitleFirst` gives the order; the pull request
  and work item rows keep `RowFit.Compute`. The change's icon and id always show. Then
  the widest environment columns narrow, to one level and never below `Size.ReleaseCell`
  (`EnvironmentTable.Fit`), and their header badge trims with an ellipsis (`Badge.TextTrimming`); the column's tooltip
  starts with the environment's name. When the columns at `Size.ReleaseCell` still do not fit beside the change column's
  minimum,
  the change column gives way again, down to `Size.EnvironmentTable.Change.Floor` (80: its icon and id), and below that
  the columns share what is left. A coming cell's version trims with an ellipsis in a narrowed column (the cell's
  tooltip says it whole); the other cells' text is one character. Nothing is clipped. `EnvironmentTableLayoutTests` sweeps the pane
  (long names, four and five environments, the real window at 1000 px); `EnvironmentTableFitTests` covers how the
  columns narrow.
- **Disagreement** (`WorkItemEnvironmentsRule.Disagreements`): the pane's attention box, and a muted line under the table,
  when the row's field and the live answer
  differ: "The work item says it is on Demo since v2.7.1, but the live check finds it is not there." (or "only part
  of it", or "… does not say it is on Prod, but …"), then the field's name. A "not known" or a "pending" never disagrees, nor does
  an item with nothing counted (a feature branch); with the per-branch roll-up a hotfix with its port agrees.
- **States and notes** (`EnvironmentChangeRow.StateText` and `VersionText`, `LoadWorkItemEnvironments.Notes`): "merged
  into release/2.7", "port to main", "not in main yet · merged into …", "open into release/2.7: not merged yet", "open into feature/x: not counted", "completed, but Azure DevOps sent no merge commit: not
  checked", "in another project: not read", "not in the versioned repository: what is deployed is not built from it",
  "could not be read: …"; notes for links that are not a pull request or commit, "What runs on Demo is not known: the
  runs read do not say." or "… since v2.7.1 was run again." (also its cells, never "not on Demo"), a deployment whose commit is unknown, checks that failed ("its cell says not known; the next selection
  asks again") and the cap ("Stopped after 30 checks, the most one selection makes: the cells not checked say not
  known.", `CommitAncestry.MaxChecksPerSelection`: cells, what is on its way, versions and since when share it, in that
  order, each pass over every change before the next).
- **Story roll-up** (decided): none. A story shows its own links only: its children's badges are on their own rows, and their live
  answers would cost each child's reads and checks on every selection of the story.
- **Links**: the table's rows are not on the link cursor (each pull request is one stop, its Pull requests row); a click
  on one puts the cursor on its Pull requests row and opens it beside (`WorkItemDetailViewModel.OpenChangeAsync`),
  Ctrl+click the browser.
- Whether the answers of the badges and of the section are right against Azure DevOps is not checked (see "Quirks
  found", **Work items and sprints**).
- **Data and leases**: the pane leases `DeploymentLists` and `ReleaseLists` only while the selected item has git links
  and its page is shown (`WorkItemEnvironmentsPane.IsPageVisible`, from `WorkItemPanel`, `SprintBoard` and the item tab),
  and lets them go when another item without links is selected, the page is hidden or the pane is disposed; a side pane
  tab lets them go once its answer is in (`ReleasesLeasesWhenDone`). So nothing is polled while hidden or for an item
  without links. The pull requests and the check answers are kept with the item's pane data while its revision stays
  (failures are not kept); a refresh of either list works the cells out again, reading only checks not yet answered.

Requests per selection, with `fixtures/default` on the Sprints page (`RequestCountTests.A_work_items_environments_take_its_pull_requests_and_checks_once_and_the_lists_while_selected`
and `Each_environment_case_reads_its_pull_requests_and_only_the_checks_it_needs`); "before" is the rule before this one,
worked out from the same fixtures:

| What | Requests (checks before → now) |
|---|---|
| An item without git links (4101, 4133) | none more than its pane's own (2) |
| 4131 the first time | 45: its pane's 2, the deploy targets' 30, the version tags' 6, its 3 pull requests and 4 checks: Test and Prod's commit, v2.7.1's tag, the hotfix v2.7.2 queued at Demo, and run 9123 that "since when" walks back to on Test (5 before: the commit link against two commits, one failing, and !4785 against Demo's) |
| 4131 again (the lists were let go in between) | the lists' refreshes (13 and 2), no pull request and no check (before: the 1 check that failed) |
| 4132, hotfix and port | 2 pull requests, 3 checks: Test and Prod's commit, v2.7.1's tag, v2.7.2 queued at Demo (5 before) |
| 4139, open follow-up | 2 pull requests, 3 checks, the same three (3 before) |
| 4134, feature branch | 1 pull request, no check (3 before) |
| 4130, not tagged yet, merge commit link | 1 pull request, 1 check (2 before) |
| 4136, waiting for approval | 1 pull request, 3 checks (3 before: the same count, now the in-flight runs, v2.8.0 waiting on Test and queued at Prod, v2.7.2, and the v2.8.0 tag instead of three runs already deployed) |
| 4137, pull requests across repositories | 5 pull requests (the two in older repositories too: before the Pull requests section, 3), no check: !4870 was merged after every run read was queued and after the last tag |
| While an item stays selected | the two lists' refreshes on their visible intervals; checks only for new deployments |

In general: one pull request read per linked pull request in the project, any repository, the first 20 by the Pull
requests section and the versioned repository's past them by the Environments section (once per revision, and again
when the item is selected more than five minutes after the read), and at most
30 checks per selection (counted pull requests × environments not ruled out by queue time, in-flight deployments where a
cell is not there, up to 4 tags of the right kind per pull request, up to 4 earlier deployments per environment it is
on), and the two lists while leased (the Deployments and Releases pages share them).

Fixtures (`tools/fixtures/make_workitem_environments.py` writes the fields into `workitems/batch.json`,
`workitems/environments/` and the manifest's "Work item environments" block; `make_workitem_details.py` adds the items'
links from its `LINKS`; run both again after a change, the first one first, never edit their outputs): fields on 4101
(Test and Prod v2.7.1), 4102 (Test and Prod), 4103 (Test), 4111 (Test `20261212.1`), 4131 (Test, Prod and Demo v2.7.1:
Demo disagrees), 4132 (Test and Prod) and 4139 (Test); none elsewhere. The links (at the manifest's "now" Test and Prod
run v2.7.1, Test since run 9115; Demo v2.7.0; v2.8.0 waits for approval on Test and is queued at Prod; the hotfix v2.7.2
waits for approval at Prod and, with v2.7.1 and v2.8.0, is queued at Demo: the deployments of
[the Deployments fixtures](deployments-releases.md#deployments-and-releases)):

- 4131: !4785 completed into release/2.7 (merge commit `e47901a2`, in Test and Prod's commit, first in v2.7.1, since run 9115 on Test, on its way to Demo in v2.7.2), !4786
  abandoned, !4787 open into main (a port), a commit on orders-api and one on billing-web (also linked), !77 in another
  project and a branch link.
- 4132, a hotfix with its port: !4771 into release/2.7 (in v2.7.1: on Test and Prod) and !4772 into main, merged after
  v2.8.0 was tagged: "port to main · goes out with v2.9.0".
- 4139, an open follow-up: !4773 into release/2.7 (in v2.7.1) and !4774 still open into it: pending on Test and Prod.
- 4134, a feature branch: !4775 merged into feature/archive-search.
- 4130, not tagged yet: !4776 into main, merged after v2.8.0 ("v2.9.0, expected at the code freeze Mon 28 Dec"), and a
  commit link to its own merge commit.
- 4136, waiting for approval: !4777 into main, first in v2.8.0, held by v2.8.0 waiting on Test and queued at Prod (a
  queued deployment's dot is neutral, as on the Deployments page).
- 4137, the Pull requests section: five links in this order, !1203 in orders-legacy (abandoned), !4870 into main
  (completed 14 Dec 09:20, after every run was queued: "not tagged yet", no check), !388 in customer-portal-old
  (abandoned), !4871 (abandoned) and !4872 (a draft, open into main). Environments looks at !4870 and !4872.
- 4138, a failed and a slow read: !4873 answers 500 ("Could not be read"); !4874 answers after 30 s (the manifest's
  `delay`), so a screenshot shows it "Reading…". Tests never wait for it: `DefaultFixtures` turns the handler's
  `HonoursDelays` off (`Task_4138s_delayed_read_answers_at_once_in_tests`).

Every other page's request counts are unchanged (no auto-selected first row has links).

What must change together: the fields or badges: `WorkItemEnvironmentFields`, `WorkItemSnapshot.Deployed`,
`LoadWorkItems.Map`, `LinkedWorkItems`, `WorkItemRowViewModel.Environments`, `WorkItemRow.axaml`,
`WorkItemEnvironmentRulesTests`, `WorkItemRowLayoutTests` and `WorkItemActionsTests` (the batch body); the rule:
`WorkItemEnvironmentsRule`, `LoadWorkItemEnvironments` and `WorkItemEnvironmentRulesTests`; the section, its links and
leases: `WorkItemEnvironmentsPane`, `WorkItemDetailViewModel`, the view's `ChangeLinkTemplate`, `WorkItemsFeature`'s
subject commands, `WorkItemEnvironmentsPaneTests` and `RequestCountTests`; the DTO fields read (`GitPullRequest.
LastMergeCommit`, `ClosedDate`); the table's layout: `EnvironmentTable`, the `Size.EnvironmentTable.*` tokens and
`EnvironmentTableLayoutTests`; the rule: `WorkItemEnvironmentsTeamRuleTests`, and the Releases contract it reads
(`SprintVersions.NextFreezeAfter`, `VersionRules.NextMinor`, `NextPatch`); the fixtures as above; the look:
`docs/design/sprints-*.png`.
