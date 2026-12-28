# One organisation and its projects

How a connection is built so that it can hold more than one project of an organisation, and what every change must do to
keep two projects apart. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. The app holds up to four: [My work](home-connect-settings.md#my-work-with-several-projects) and the notifications
cover all of them, Pull requests and Pipelines [all or one](#a-page-over-all-projects), the other pages [one at a time](#the-project-a-page-shows). Another is added in [Settings › Connection](home-connect-settings.md#the-list-of-projects) or from the notice of a [link to one of its items](#a-link-to-a-project-that-is-not-chosen); `fixtures/two-projects` has two.

## The two objects

- **`OrganisationSession`** (Core) is what every project of the organisation shares: the transport, so one token and one
  rate limit; the clients that know no project; who is signed in, asked once; the people learned from any answer. The
  transport tells one listener about people. With one per project only the last made would learn, and pictures would go
  missing without an error.
- **`ActiveConnection`** (Core) is one project on a session: its id, team, profile, own clients, `Memory` and `Key`. It gives
  the session's members too, so code that has a row's connection needs nothing else. The constructor that takes a transport
  makes a session of its own: a connection that replaces another (a profile applied, Clear stored lists) starts with nobody
  learned.

What is kept per project hangs on the `ActiveConnection` object: leases (`ConnectionShared<T>`), `SessionMemory`,
`SharedRead<T>`, and every `ConditionalWeakTable` keyed by it. Never keep something of a project in a static keyed by the
organisation: states, areas, iterations and repositories differ per project.

## Adding and removing a project

`ConnectionService` holds them: `Session`, `Projects` (`Primary` first; `OrganisationSession.Projects` is the same list for code that has a connection only) and `Now(connection)`, a project's connection as it is
now, null once the app no longer works with it.

- **`AddProject`** saves the project and puts it on the session there is. It sends nothing. **`RemoveProjectAsync`** takes it
  out of the settings with its hidden runs, ends its connection, stops its sources (`SyncEngine.StopProjectAsync`) and then
  deletes its lists and what was notified (`ISnapshotStore.DeleteProjectAsync`); `ProjectKey.Owns` says which are its. Both
  raise `ProjectsChanged`, which says what happened to which project (`ProjectsChange`), and never `Changed`, which drops every page and tab. The other projects' connections stay the same
  objects. The first project is not removed this way.
- **A deletion ends the connections first** (Disconnect, Clear stored lists, a removal, another organisation): every one the
  project had since the last deletion, as they share one `StoredLifetime`. One replaced by a token, a team, a profile or
  another project may still be reading, perhaps for the person before. What is read outside a sync
  source gives `Ended` to the store with what it writes (`DailyList`, `WorkItemStatesCache`): a write is before the deletion or not at all, and who asked still gets the answer.
- **What is open of a removed project closes** (`ChangedProjects`, on `ProjectsChanged`): its tabs, also in the main area, its rows
  in the palette's Recent, and an open palette. It would go on reading, and store again what was deleted. A dialog on it
  closes; a comment typed in its text field is saved as a draft where a draft can hold it, else the dialog stays to copy from
  and sends nothing (`RemovedProject`). **A dialog with a form closes with what was filled in**, unasked: Run new's branch and
  values, and a work item's fields being edited.
- **What the removal of one project leaves**: its comment drafts and viewed marks, which Disconnect does delete; and what the
  token was seen to do, and the choices kept for the project in the settings, as Disconnect does. Disconnect removes every project.
- **A new session takes every project along**: the first project's profile applied and Clear stored lists make all connections again on one
  session, because the transport tells only the last session about people. A new token or team does it on a new transport.
- **Saved** as `SavedConnection.MoreProjects` (`SavedProject`: project, team, `Follow`, profile) beside the first project's
  fields, which are as before; with one project it is not written. A version from before it reads the file and works with
  the first project. When that version writes the file, the others are gone from it: they are added again by hand, their
  stored lists stay until Disconnect or Clear stored lists. No project has a token of its own.
- **Reading them forgives**: an entry this version cannot read costs that entry only, and an unknown `Follow` reads as
  `Everything` (`MoreProjectsConverter`). A file that cannot be read is replaced by the defaults, connection and all.
- **Connecting to one of the others** (Change project, Connect) changes places: it becomes the first with its
  own profile, unless one was given (also one without sections), and the one before is listed in its place with its own. Undo
  puts both back. Open: Connect without a saved token says of a listed project too that the first one's profile is removed.
- **How much of one is shown** (`Follow`: everything, or only what needs me) is changed by `SetFollow`: the connection stays the
  same object, `ProjectsChange.FollowChanged` is raised, and who reads `ActiveConnection.Follow` reads it again.
- **Refused access** is known per project (`AccessKeeper`): the first one's in `AppSettings.Access`, the others' in
  `MoreAccess`. `AccessSettings.Of` with a project's key gives that project's, and a removal takes it along.

## Whose connection

- **A row, a list, a pane or a tab** uses the connection it was made with (`Lists.Connection`, the one its constructor got).
- **A page of one project at a time** is made with `FeatureContext.RequireConnection()`, the [project shown](#the-project-a-page-shows),
  and keeps it for good: another project is another view model. Nothing that is sent asks which project is shown: it may
  have changed since the dialog opened.
- **`ConnectionService.Primary`** is for the app itself: Settings › Connection. Team profile has [a project of its own](#each-projects-own-profile). Code that has a row
  and asks `Primary`, or `ShownProject`, would act on another project once there are two.
- **A dialog that asks for the connection as it is now** asks `ConnectionService.Now` with its own. It sends only while that
  has the transport (and for a deploy the profile) it was opened with, so a project added meanwhile stops nothing, and a
  new token or a removed project does (`SecondProjectTests`).
- A project's profile and its id stay on one object and are not passed apart, so a deploy cannot offer another project's
  targets.

## Each project's own profile

A profile is applied to the project it was written for, never to another. `ProfileEditorProjectsTests` has every case, over the settings file.

- **Settings › Team profile holds one project** (`EditedProject`), by its id: the draft, its pick lists, Apply, Import, Export and
  every text ask it, and none asks `Primary`. It starts with the project the other pages show and follows them until one is
  chosen in its own row or it has a draft; what is chosen there leaves the pages alone. With changes that are not applied the
  row's other projects are greyed. The view takes the focus when a pressed button goes away with it, so Alt and a number go on working.
- **`ConnectionService.ApplyProfile(project, …)`**: the first project's as with one project (`Changed`). Another's changes its own
  entry of `MoreProjects` and nothing else in the file, makes only its connection again on the same session, and raises
  `ProjectsChange.Replaced`. Who holds something per project swaps that project's: its kept pages and side tabs close
  (`ChangedProjects`), a page of all projects and My work make its panel again in its place, its notification leases are taken again.
- **Apply changes nothing and says so** when the profile kept is no longer the one the draft began with (an import meanwhile);
  Discard then shows the new one. A project that is gone takes its draft along.
- **A draft stays with its project** when projects are added, removed, renamed, made the first or connected again. Only where there is
  one project before and after does it go along to another, kept profile, as it always did.
- **A file** (`ConnectionSwitcher.ImportAsync`) for the project shown, or naming none, goes to it. For another connected project it
  asks, naming both, applies it there and shows it. For one that is not here nothing changes, and the notice says where to
  add it. Connect's own import shows no project, so it always asks. No import changes which project is first or a project's team, and the notice names the
  file's other team. With one project it is `ApplyAsync`, as before.
- **What asks before a profile is lost** (`KeptProfile`) names the project whose changes are not applied, and Disconnect every project with a profile.

## The project a page shows

Every page but My work and Settings (whose Team profile has [its own](#each-projects-own-profile)) shows one project at a time (`PageDefinition.IsOfOneProject`), and two of them [all](#a-page-over-all-projects) too:

- **A new one** sets that, takes `RequireConnection()`, gives its `Projects` and has a `ProjectRow` under its toolbar.
- **The row** is My work's (`ProjectRow`, a `CountPill` each), bound to the window's one `ProjectSwitch`,
  without All on a page that has none, so Alt+2 is the first project on every page. Alt+1 changes nothing there and the footer says which keys choose. The
  palette has "Show Billing Engine" for each, and `--action only-project:1|2|3|4`, or an id, works on every page with the row, also Team profile. With
  one project there is no row, key or command, and nothing is saved. The keys go to the new list's selected row from any pane, also
  the side pane; over an item in the main area or under a full-page diff they do nothing and say why. The footer names them once, first to give way.
- **Which one** is `AppServices.Shown` (`ShownProject`), one for all these pages, saved as `shownProject` by its own id while there
  are several: another first project leaves it. Null is "nothing chosen yet": the first. A project removed is forgotten; a start
  that cannot read the token forgets nothing. My work's
  row narrows My work alone.
- **The place in each project** is its page's view model: `OpenPages` keeps one per page and project while the app runs, with its
  view, filters, selection and what is typed. After a restart only the project is remembered. What is saved for all
  projects (a view, the scope, the days, the saved pull request views) a kept page takes over as it is shown
  (`IPageLifecycle.OnShowing`); only the pull request view chosen stays each project's own, as its filters do. A change of the project's connection drops its pages, as with one project.
- **What a kept page costs**: it is read as seldom as any page left, about 5 requests a minute for a project whose pages were all
  opened, and nothing for one not opened (`ProjectPagesTests`).
- **The rail is steady**: it has every page that any of the projects has, whichever is shown (`FeatureRegistry.AvailablePages`), and
  so have "Go to", `go:` and `--view`. A page the project shown does not have (no section in its profile, or refused by Azure
  DevOps there) opens for the first project that has it, and the row says which (`ProjectPages.Bring`). In the row a project
  without the page shown is greyed (`ProjectChoice.WhyNot`, its tooltip and name for a screen reader, `PageDefinition.WhyNotFor`);
  its key, palette command and `--action only-project` say the reason in the footer and stay on the page. The row follows what
  is known without a restart. A start whose "Start on" page the project lacks opens its start page, and the footer says why.
  The app's own changes of page never change the project.
- **A project that shows only what needs me** is in the row and its pages open as any other's; none of them is read before that.
- **The side pane's tabs** stay: each has its own project.
- **"Show in …", a notification's summary, a kept plan and Edit on a wiki page beside** open the page for their own project (`NavigateTo(page, project)`).
- **A plan** (`PlanStore`) is one per project; what asks before it is lost names the project.

`ProjectPagesTests` has the rules, `ProjectWritesTests` every kind of write sent while another project is shown, both over
`CopiedProjects`: projects that share every number, so only the address tells a right write from a wrong one.

## A page over all projects

Pull requests and Pipelines have **All** as the first choice of the row (Alt+1, "Show all projects", `--action only-project:all`):

- **It is a page of its own** (`PageDefinition.CreateForAll`), kept by `OpenPages` like one project's, with a panel per project:
  the same panel, on the same leases, as the page of that project (`ProjectPanels`). So nothing is read twice, a refresh of one
  project moves nothing of another's, and every action of a row starts in its own project's panel, with its connection.
- **One of everything for all**: the scope, the filter with its saved views, the days and "Other" are set in every panel
  (`PullRequestProjects`, `PipelineRunProjects`); the choices of a filter come from all rows. Which pipelines are hidden
  stays each project's own, and the picker names the project of each. The page holds the filter's text, so a project that comes back gets it.
- **A project has two panels then**, its own page's and the one here, so a panel never keeps a copy of what is saved: it follows the
  settings, and a change is made to what is saved (`ProjectPipelineRunPanel.SetHidden`), else one page undoes the other's.
- **The groups** are My work's (`ProjectGroups`, `ProjectGroupsView`): one heading per kind with one count, the rows project by
  project, each with its `ProjectChip`. A "Show more" row is one project's. The Pipelines view and the Library are the
  projects' lists one after the other (`ProjectEntries`), whose headings name the project.
- **One selection** over all (`JoinedSelection`), j/k through every row. The detail pane is that of the project whose row is
  selected (`ProjectPanels.Showing`). What a person chose for the whole pane goes along to the next project's (`ProjectPanels.TakeOver`:
  viewed files and resolved threads hidden, a log's times and steps); the tab is [each pull request's own](pull-requests.md#the-pane).
  The automatic choice goes to the first row as projects answer, until the person picks a row or goes into the pane.
- **A project that fails, is refused or waits** says so in a line with its name, and the others show. None waits for another.
  A token that is not accepted is every project's, so it is said once and names none (`ProjectGroups.TokenOnce`). A list that was never read has no count.
- **What is remembered**: that a page shows All is kept for that page alone (`AppSettings.PagesOfAll`), and the project the other pages show
  stays. Choosing a project there ends it and is a choice for them too. A page stays on All when something is opened there for one
  project ("Show in …"), as All has that row. With one project left it is forgotten.
- **What begins without a row** names its project: "Run pipeline in Billing Engine: …" in the palette, one for each. `run-pipeline:`
  waits until the pipelines of every project are read; with a number that several have, or while one's cannot be read, it starts
  nothing, and the footer says to choose the project first.
- **Another page that gets All** gives `CreateForAll`, panels that are `IProjectPanel` (or `IEntriesPanel`), and does what a page
  [beside others](#the-load-of-several-projects) has to.

`AllProjectsTests` has the rules, `AllProjectsStateTests` what two panels of a project share, `AllProjectsWindowTests` the widths and keys, `AllProjectsLoadTests` the requests, and
`OneProjectRequestsTests` that one project alone asks for as much as before there was All.

## Searching every project

The palette's [search](shell-and-panes.md#palette-search) asks each project by itself: one request per source and project, at that
project's own address (`AdoOrganization.IsSearch` takes one project). With several, the project shown comes first in each group, every row
begins with its project's name, and opens in it. A group shows ten rows shared between them, but at least three of each
(`PaletteSearch.HitsOf`), and "All … in the browser" is one row per project. What a project has to say (searching, no results, no access) names it; what
all say is said once. `PaletteSearchProjectsTests` checks it.

## Items, links and writes

- **An item names its project only when that is not the first** (`ItemRef.Project`; null is the first project's, or the app's
  own, as a help topic). So with one project every reference, tab, toast tag and text is as before, and one without a project
  from an older version is found. As text it is `workitem:4102@{project id without dashes}`, which `--action open-beside:` takes. Make one with `ActiveConnection.Item`, or the kind's `RefOf` and `ActiveConnection.ItemProject`;
  `ItemProjectSourceTests` finds one made without.
- **Opening one**: `FeatureContext.For` gives the item's own connection (`ConnectionService.Of`), or nothing when its project is
  gone: then the footer says so. Never fall back to the first project, where the same number may be another item.
- **A number typed in the palette** is looked for in the project shown, then, when it is not there, in the others
  (`PaletteItems.PeekAsync`: at most one read more for each). The row names the project, and the item opens with that project's
  connection. Enter waits for that read (`PaletteItems.WaitsForRead`); an address, and any number with one project, opens at
  once. One of a project the app does not work with opens read-only, with the reason.
- **A palette command that means one project** names it when there are several: "New tag in Billing Engine…", the one shown first.
- **An address** (`ItemAddresses.Parse` with the connection of where it stands) is an item only on the organisation's own host
  and of a project the app works with, by name or id. Any other goes to the browser as before. `ActiveConnection.Beside` is
  the other project by name or id.
- **A write names its project** (`ActionRequest.Connection`, from `BoundActions` or `ActionRequest.On`) and is made with that
  connection's clients. While there are several, the pipeline refuses one that
  names none (`WriteWithoutProject`). It refuses any, and its Undo, once the project is removed; another first project meanwhile
  changes nothing. It does not compare the request's address with the project: that they agree comes from the connection both
  are made with (`SecondProjectItemsTests`, `SecondProjectTests`). `TokenAccess` keeps what was seen for
  that project. A work item is written by its number alone, which is the organisation's: its address names no project.
- **Notifications** are checked, remembered and forgotten per project (`NotificationService`). A toast carries its project, so
  one whose project is gone since opens nothing and the footer says why. An older version opens nothing for a newer toast.
  With several projects its title ends with the project's name, and a click on a summary opens its page for its own project,
  or My work with that project alone when that page is My work. Work items are not checked in a project that shows only what needs me. What it costs is in the
  "Hidden" column of [their load](#the-load-of-several-projects).
- **The dialog of an action names its project** while the app works with several (`ActionRequest.ShownProject`, a line of its own
  under the subject), whatever the settings: a new write needs only its connection. A direct action has no dialog.
- **A deploy offers its own project's targets only**: every list, form and guard of the Deployments slice takes them from the
  profile of the connection it was made with (`SecondProjectTests` has both projects with a target of the same name).

## A link to a project that is not chosen

An item of the organisation in a project the app does not work with opens in the browser and is never read here with another
project's rules. The notice then says where it is and offers **Add this project** (`AddLinkedProject`, `PageOffers`):

- **Offered for** a work item, pull request or run whose address names such a project, by name or id, decided from the address
  alone: from a pasted link, a work item's text, a check, a linked pull request, or Open in browser. Not for a page the app
  could not show anyway (a commit, a pipeline), and not with four projects: then the notice only says where the item is. A link in a
  pull request's description or comment opens in the browser whatever its project, so it offers nothing.
- **Pressed**, it reads the projects and that project's teams (2 requests, or more pages of them) and adds it with its own team
  (`ConnectionSwitcher.DefaultTeam`), without a profile, followed as "What needs me". The notice names the team and has Undo,
  which removes the project again. Pressed after the app was connected to another organisation it adds nothing. An Undo still
  offered is never lost to either notice. While it reads, "Adding …" stands where a send says so (`PageOffers.Doing`), and
  other actions go on.
- **The name in the address** can be anyone's words: the notice has it on one line, in quotes, cut at 64 characters and without
  what hides or turns text (`AddLinkedProject.Quoted`).
- **Renamed in Azure DevOps**: the app knows a project by the name it had when it was added, so a link with the new name opens in
  the browser. Add this project then finds its id among the app's own and says so, and how to go on.
- **Removing it later**: the palette's "Remove Billing Engine from this app", one for each project but the first, or the project's
  menu in Settings: it asks and then does what Undo does (`ConnectionService.RemoveProjectAsync`). The question names what was
  typed and not sent for the project and goes with it (`IUnsentDraft.UnsentIn`), and that comment drafts stay. Undo of adding asks too when something was typed, and
  removes nothing, and says so, once the project is the first one.
- **A project that was the app's first one earlier** may have stored lists and hidden runs from then: Undo and Remove delete them too.

## What showing several projects starts from

- **All projects' lists**: for each of `ConnectionService.Projects` take the lease the page takes for one
  (`ConnectionShared<T>`, `XxxLists.Acquire(connection, sync)`), again on `ProjectsChanged`. Every lease is requests of its own:
  with one project they are as before, with several see [their load](#the-load-of-several-projects).
- **A row says its project**: `IPaneSubject.Ref` has it in `ItemRef.Project`, and its lists' `Connection` has the name. Row
  view models take it when they are made (`project`); keys of rows of several projects need it too, as a run and an approval
  of two projects may be sorted side by side.
- **Removing a project** goes through the pipeline, so no form with text of it (Run new, Edit of a work item) is open meanwhile.
- **A send of several requests** (`PublishDrafts`) is checked for a removed project before the first one only: the rest are
  still sent when the project is removed meanwhile.
- **What an action opens afterwards** (the run it started) names its project by `ActiveConnection.ProjectId`, never by
  `ItemProject`: another project may have become the first since. Opening accepts the first project's id too.

## The load of several projects

A page that shows several projects at once sets `Lease.IsBeside` on its leases for all but the one in front (the first, or the
one the user chose). A page that shows one project sets nothing. My work sets it, and [a page over all projects](#a-page-over-all-projects). `ProjectPace` (`ActiveConnection.Pace`) is the rule, `SyncSchedule` and `SyncSource` apply it:

- **In front, or alone**: every list on its own interval, as with one project. One project costs no request more.
- **Beside, followed whole**: each interval times the number of projects followed whole (at least 2), at most 2 minutes
  (`ProjectPace.Longest`).
- **Beside, only what needs me**: every 2 minutes, with everything a row shows. Its work items are not leased at all.
- **Turns**: at most two lists of the projects beside are read at once in the whole organisation (`ListsAtOnce`), so also for
  background and hidden polls of every project but the first. What is asked for (F5, after a write) and the first read of a
  list no page has shown beside (a dialog may wait for it) take no turn. One that still waits for its first turn when the page
  is left waits on.
- **Little left of the rate limit**: a list beside waits for the reset (at most four times its background interval), the one in front only slows down.
  A first read waits for a `Retry-After` only, and so does the one after a hidden window is shown again of a list with a
  lighter hidden read. After a `Retry-After` those beside wait 10 seconds more.
- **An open item** in a tab is as fresh as with one project: it counts only on a list in front (`ISyncSource.IsInFront`), so
  beside a list it is read by id each minute, and opened by id when the row is a minute old (`ItemTab.MayTakeFrom`).

Requests a minute, every project as busy as `fixtures/default` (the first with it whole; W: followed whole, N: only what needs
me), all notifications on, over 20 minutes on a fake clock. "Before" is each project read as if alone, and "At once" moves by two or so from run to run.
"Hidden" has the notifications of every project checked, as the app does.

| Beside the first | My work, before | My work | Another page (without its own) | Hidden | At once, before | At once |
|---|---|---|---|---|---|---|
| none | 66 | 66 | 10 | 2.3 | 20 | 20 |
| N | 110 | 81 | 17 | 4.6 | 38 | 32 |
| W | 132 | 100 | 19 | 4.6 | 46 | 30 |
| N N N | 200 | 112 | 32 | 9.2 | 77 | 32 |
| W N N | 221 | 131 | 34 | 9.2 | 84 | 32 |
| W W N | 242 | 131 | 36 | 9.2 | 76 | 32 |
| W W W | 263 | 129 | 38 | 9.2 | 81 | 32 |

With notifications off the hidden window asks for nothing, and the rest is the same to within 2 a minute. `ProjectLoadTests`
holds My work to 140 a minute for four projects; measure again with `ManyProjects` after a change to a list of My work.

The other pages with All, four projects followed whole, measured in the same way (without notifications). "F5" is the requests of one, "one" a page of one project:

| Page | F5, one | F5, four | A minute, one | A minute, four |
|---|---|---|---|---|
| Pull requests, mine | 24 | 95 | 21 | 48 |
| Pull requests, all active | 6 | 9 | 26 | 54 |
| Pipelines, runs | 10 | 31 | 14 | 25 |
| Pipelines, pipelines | 2 | 5 | 2 | 4 |
| Pipelines, library | 2 | 8 | 0.2 | 0.8 |

`AllProjectsLoadTests` holds them to 60 a minute.

What a page that sets `IsBeside` has to do itself:

- **Say that a list waits**: one that has nothing stored and waits for its turn shows neither "Loading…" nor a reason
  (`IsRefreshing` is false until it is read), so its project's block would look empty (`ProjectGroups.State` makes the line).
- **Expect to wait**: `WhenLoadedAsync` on a list beside completes after its turn in the queue. Whoever needs it at once asks
  with `RefreshNowAsync`.
- **Its detail pane** shows the selected row as its list has it, up to 2 minutes old. Only an open tab reads by id.

## Stored keys

- **`ProjectKey`** (`ActiveConnection.Key`) builds every key the desktop app stores for a project: `Source` and `TeamSource` for
  the snapshot store, its text and `Team` for the settings. The phone app has a store of its own and writes its own keys.
  `TokenAccess` stores per organisation and names the project inside the value, as its id with dashes.
- **The texts never change**: they are in people's settings and stores, and another text loses what is there.
- **`ActiveConnection.CacheKey`** is the organisation alone. Stopping and deleting work on it, and so do people and the token.
  `ProjectKeyTests` lists the files that use it, and the list only shrinks.

What was stored before there could be several projects is **the first project's** (`ActiveConnection.IsFirst`), and stays where
it is: nothing is moved at the start, so an older version on the same files finds it too.

| Stored | How two projects are apart |
|---|---|
| Comment drafts, viewed marks | under the organisation, by the repository's id and the pull request's number: a repository is of one project |
| Runs hidden from My work | `HiddenRun.Project`; without one it is the first project's |
| What was notified | `ActiveConnection.NotificationsKey`: the organisation for the first project, `ProjectKey`'s text for another |

- **Another first project**: runs hidden without a project get the name of the one before
  (`PipelineRunSettings.WithHiddenRunsOf`). The notification memory remembers whose it is (`notification_first`) and is asked at
  each check (`INotificationMemory.UseFirstProjectAsync`), so a change nobody saw counts too: the one before is kept under its
  own key, listed or not, and the new first one brings its own.
- **Back in a project** within 14 days (`KeepFor`) after its last check, what came meanwhile is told once. After more its memory
  is gone and the first check is silent, as for a project never checked: weeks of old news help nobody.
- **An older version on the same files** keeps its project and all that is stored for it. When it writes the settings, the
  other projects are gone from them, and the runs hidden in those count as the first project's.
- `tests/DevOpsDeck.App.Tests/Upgrade/one-project` is a data folder the last version before this wrote (`UpgradeTests`).
  Never make it anew with later code.

What must change together: a new list or stored value takes its key from `Key` through a function whose name ends in `Key`
and whose first parameter is the connection, which `ProjectKeyTests` finds in the compiled code; a new member of the session
is given on `ActiveConnection` too; a new field of a profile's sections goes into `SavedProject` as well.
