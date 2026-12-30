# Connect, home and Settings

The Connect page, home (My work) and the Settings page.

The Settings header has a **← Back** button. It returns to the page shown before Settings, retaining the cached
page selection and restoring its focused pane when visible. Switching Settings pages does not change the return
target. A previous page turned off meanwhile gives the start page instead (see [Shell](shell-and-panes.md#shell)). If
Settings was the initial page or the previous page is no longer available for the connection, Back leaves Settings open.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. Every `--action` name it mentions is also in the [arguments table](running-and-screenshots.md#fixture-mode-and-app-arguments).

## Connect and My work

- **Token scopes** (`Shared/Connection/TokenScopes`, the one list; Connect shows it under the token field, and messages
  that name a scope take `TokenScope.Label` from it): needed to connect and work are Code (Read & write), Build (Read &
  execute), Work Items (Read & write) and Project and Team (Read); optional are Pipeline Resources (Use), Identity (Read),
  Graph (Read), Test Management (Read), Wiki (Read), Wiki (Read & write) for [editing it](wiki.md#editing), Variable Groups (Read; Read, create & manage to edit one) and Code (Read, write & manage), which only a new tag's message needs
  ([The message](tags.md#the-message)). Each entry says what it is for and what is missing without it.
  The needed or optional split is read from what the app calls and Microsoft Learn's scope lists, not tried with a
  narrowed token. A new endpoint under a scope that is not listed adds it.

- **Connect** (`Features/Connect/`) is for the first connection and for Settings' **Switch…**: three steps, one at a time, in
  one centred card (`ConnectStep`). Changing the project, team or token of the connection there is happens in
  [Settings › Connection](#settings--connection), never here: that organisation typed in step 1 is answered with where to go.
  1. **Organisation**: an address or any link of it (`AdoOrganization.TryParse`, both address forms), or **Use a profile
     file…**. Next sends nothing.
  2. **Sign in**: an access token, or [the Azure CLI](azure-cli.md#the-screens). For a token what to tick, the optional ones on demand and the user's own tokens page (`TokenGuideView`, shared with the
     Replace dialog). **Check it** asks who the token belongs to and which projects it sees (2 requests).
  3. **Project and team**: who is signed in, what will be missing (`ConnectAccess`), two `SearchPicker`s (typing filters,
     Up/Down and Enter pick) and the last button, "Open DevOpsDeck" or "Switch to …". A project is picked by itself only
     when it is the only one, the profile file's, or the one before.
- **What a step says**: an error shows at the step it belongs to (an organisation that is not found goes back to step 1; a
  refused token, no answer and no projects stay at step 2; a project without teams at step 3), and what was typed stays.
  Another organisation in step 1 empties the token field: a token pasted for one is never sent to another. Back, or leaving,
  drops an answer still on its way.
- **Nothing is saved before the last button**: with Switch… the connection, its token and its stored lists stay, and leaving
  (Cancel, or any other page) forgets what was typed. On the first start leaving forgets only the token. The last step names what is then removed (`ReplaceNotice`: the token,
  the team profile by its name, changes to it that are not applied, the stored lists, the hidden runs) and offers the
  profile's export. A plan that is not sent is asked about first (`ConnectionSwitcher.MayDropAsync`).
- **What will be missing** is read once for the project picked, after its teams, with the reads of
  [Checking the token](platform.md#checking-the-token) and the token that is not saved yet; another project stops it. "Why?" names
  each refused scope. It never keeps anybody from going on. The result is kept with the connection when it is saved
  (`TokenAccess.Keep`), so nothing is read twice; saved before the check ended, the connection is checked by itself.
- **A connection whose token is gone** (`ConnectionService.WithoutToken`: removed from the secret store, or it cannot be read)
  opens step 2 with why, and picks the project and team there were. Its team profile and stored lists stay when the
  project does; for another project, or with a profile file, the last step says that the profile goes; with another person's token
  it says that the lists are removed and read again.
- **A profile file** for another organisation fills in the first step, so only the token is left, and is applied by the
  last button; its text is kept with the connection (`SavedConnection.ProfileDocument`). With another project than the one
  it names it is not used, and the last step says so (`ConnectViewModel.ImportNotice`). Left before the last button, a
  notice says it is not applied. One for the organisation in use is applied at once, as Settings › Team profile's **Import…** does
  (`ConnectionSwitcher.ImportAsync`, [with several projects](projects.md#each-projects-own-profile) for the one it names; that Import… opens Connect with a file for another: `ConnectionSwitcher.Start`, taken once).
  A profile is made for its project, so when that project is not found, cannot be read or has no team you can see,
  `ApplyAsync` changes **nothing** and the notice says why; a team that is not found keeps the one in use (or takes the
  project's own) and is named. A team profile there already is replaced only after "Replace the team profile …?", with its
  export offered (`ConnectionSwitcherTests`).
- **The token** is in its field and the secret store only: never in a message, a log or another bindable text
  (`ConnectViewModelTests` looks). What the store calls itself is what the page says ("It is kept in …").
- `--action connect` presses Next or Check it, never the last button; the other names, and `--no-connection` for the first
  start, are in [the arguments](running-and-screenshots.md#fixture-mode-and-app-arguments).
- `Features/MyWork/` is the home page: who is signed in, the project and team, "Waiting for my approval" (first, and
  left out when none wait: the Pipelines slice's `ApprovalPanel`, see [Deploy approvals](deploy-approvals.md)), my pull requests ("Needs my
  review" and "Created by me", composed from the Pull requests slice's `PullRequestPanel`), "My pipeline runs"
  ("Running" and "Failed", composed from the Pipelines slice's `PipelineRunPanel`) and "My work items",
  composed from the Work items slice's `WorkItemPanel`: one group per relevant sprint (releasing, test, development),
  headed `Sprint 23 · test · 5 days left`; without a `release` section in the profile `Sprint 23, 5 days left`. One selection across the page: the four panels run with
  `AutoSelect = false` and `MyWorkViewModel` keeps it (the first row of the page until the user picks one; selecting
  a row of one kind clears the other kinds' selections). A picked row that leaves its block stays
  (`RowSelection.Kept`). Requests per refresh, until it is final: a pull request none while my lists have it, else
  four or five; an approval six; a run or work item one. The detail pane on the right shows the selected approval
  (`ApprovalDetailView`), pull request (`PullRequestDetailView`), pipeline run (`PipelineRunDetailView`) or work item (`WorkItemDetailView`); the
  list/detail divider and its saved width stay. j/k and the arrows move across approvals, pull requests, runs and work items
  (`MyWorkView`, `ListKeyboard` with the four panels' `RowSelection`s chained by `RowSelection.Move`, in the page's
  order) while the list has the focus; the other keys go to the selected kind's keyboard map (`MyWorkKeyboard.MapFor`:
  `ApprovalKeyboard`, `PullRequestKeyboard`, `PipelineKeyboard`, `WorkItemKeyboard`), and a key of another kind is
  refused with a notice (see [Pane focus and keys](shell-and-panes.md#pane-focus-and-keys)); the footer's hint
  names A and X (approve, reject) while an approval is selected, R (rerun failed, or retry stage) while a run is, else T
  (next state). Home is an `IApprovalPage`, an `IPullRequestPage`, an `IPipelineRunPage` and an `IWorkItemPage`, so
  the palette offers the actions of whichever kind is selected. `--action select-work-item` selects the first work
  item, `select-failed-run` the first failed run, `select-rejected-run` the first rejected one, `select-running-run` the
  first running one (and waits for its stages), `select-approval` the first approval and `select-superseded-approval` the
  first with a newer run. With all four blocks the home list is taller than 1440 x 900 in the default fixture and scrolls (the
  work items continue below Sprint 23). There is no Work items page on the rail; the team's work items are the
  Sprints page (see [Sprints page](work-items-sprints.md#sprints-page)), and the Pipelines page (see [Pipelines page](pipelines.md#pipelines-page)) shows the whole project's runs,
  home only mine.
- **Home's blocks** (`HomeBlocks`: `approvals`, `pullrequests`, `runs`, `workitems`) can be ordered and turned off in
  Settings › Pages. `MyWorkViewModel` creates only the shown blocks' panels, so a block that is off is not read for home
  (the pull request, pipeline and work item panels are null then), and j/k follow the shown order. A change builds home
  again (`PageDefinition.Shape`). The empty detail text and the key map (`MyWorkKeyboard.ShownKinds`) name only the shown
  blocks' kinds, so a key of a kind that is off does nothing. With every block off the page says where to turn them on.
  A block Azure DevOps refuses to show goes too, in place ([Limited access](limited-access.md#where-it-shows)).
  The `runs` block's row also has "Show failed runs for" (1, 3, 7 days, or until I hide them, at most 30 days;
  `pipelineRuns.failedRunDays`), which Reset to default puts back to 3; hidden runs stay hidden. A failed run can be
  [hidden on this computer](pipelines.md#hiding-a-run-on-my-work).
- Settings is a pane page without a list (`IPanePage`, `HasList` false; see
  [Pane focus and keys](shell-and-panes.md#pane-focus-and-keys)): something opened beside it (a help topic) shows in the
  side pane, with the one footer and the page's focus frame; with nothing open beside, the page shows neither.

## My work with several projects

With one project the page is as above. With [several](projects.md) (`MyWorkViewModel.HasSeveralProjects`) it shows all of
them together, or one:

- **`HomeProject`** is one project's part: the four panels on its own connection, without the blocks Azure DevOps refuses
  there, and without work items when it shows only what needs me. Every one but the project in front (the one chosen, else the first)
  is read less often (`Lease.IsBeside`, [their load](projects.md#the-load-of-several-projects)).
- **`HomeGroups`** (a `ProjectGroups`, as [the other pages over all projects](projects.md#a-page-over-all-projects) have) puts the panels' rows under one heading per kind, project by project in the order of the row above. It holds no
  rows or selections of its own, so a refresh of one project moves nothing of another's. A sprint is a group per project.
  Under the rows a `ProjectNote` says what a list has to say: it failed, or waits to be read. A group never looks empty while one waits.
- **A row says its project** with a `ProjectChip`, only with several: first on line 2 of a pull request and a work item;
  approvals and runs have two lines then (`ApprovalProjectRow`, `PipelineRunProjectRow`). It gives way before the title does.
  With one project chosen no chip shows, on rows, headings or notes (`ProjectChip.Hidden` over the groups, from
  `MyWorkViewModel.ShowsOneProject`); the rows keep their project and their two lines.
- **The row of projects** (`ProjectRow` with a `HomeProjectChoice` each; [the other pages](projects.md#the-project-a-page-shows) have it too): All, then each project, with how much needs me there
  (approvals, reviews and failed runs, by kind in the tooltip); "…" until something is read. When a list failed or is refused the
  number is the known one, a sign beside it says that it is not complete, and the tooltip names what is missing of which project. Choosing one hides the others'
  rows, reads nothing away, and is not kept after a restart, nor when a project is added or one is left. A chosen project that shows only what needs me, with only the work items block on, says so with "Show everything". Alt+1 is All, Alt+2 the first project, and so on, with the focus on the list's
  selected row afterwards. `--action only-project:all|1|2|3|4`, or a project's id.
- `HomeProjectsTests` has the rules, `HomeProjectsWindowTests` the keys and the widths.

## The Settings page

- **Menu** (`SettingsMenu`, a `SideMenu` of `SettingsTab`s): *You*: General, Pages, Notifications; *Azure DevOps*:
  Connection, Team profile; *This computer*: Folders and editor, Claude; and About. Up, Down, Home and End show the page
  at once, Tab goes into it. `--action tab:general|pages|notifications|connection|profile|localfolders|claude|about`;
  `tab:token` (the former tab) shows Connection. An action of one page (`token:scopes`, `claude-template:story`) shows
  that page first.
- **Folding** (`SettingsLayout`, read from the tokens by `SettingsView.LayoutFrom`): the menu becomes the button "All
  settings" when the page beside it would get less than `Size.DetailPane.Min` (680 px in all: only beside a help topic,
  since the window is never narrower than 900), and on the two wide pages (Edit as JSON, the Deployments form) when
  they would get less than their full width. In the drop-down Up and Down only move; Enter shows the page.
- **Every page is one view model and one view** (`GeneralSettingsViewModel`, `NotificationSettingsViewModel`,
  `ConnectionSettingsViewModel`, `AboutSettingsViewModel`, …) that `SettingsViewModel` owns. Each is built of
  `SettingCard`s with `SettingRow`s ([Setting rows](design-system.md#setting-rows)): a name, one short line, one
  control. A longer explanation is a help topic behind the "?" (`general-settings`, `notifications`, `your-token`,
  `what-is-stored`, `open-in-editor`, `team-profile`). What is sent, stored or removed is said in the row, the dialog or that topic; a
  text that leaves a row goes to its topic, never away. All pages have one width (`Size.PaneContent.Max`); the two wide pages have the whole pane.
- **General**: the theme (Windows, dark, light; applied at once); "When I close the window" (Exit or Keep in the tray,
  `window`; see [Tray and background](people-notifications.md#tray-and-background)); the two auto-complete switches
  (`autoComplete`, per user and not in a profile: "Delete the source branch", on by default, and completing the linked work
  items, off by default; what Set auto-complete asks for when a pull request has no completion options of its own); and
  **Show technical details** (`showTechnicalDetails`, off by default, for the app and not per connection; `--action
  technical-details:on|off`; the palette's "Show technical details" or "Hide technical details"; see
  [Plain words and technical details](actions.md#plain-words-and-technical-details)).
- **Notifications**: see [Notifications](people-notifications.md#notifications).
- **About**: what the app is (icon, name, version and commit, that it is unofficial, **Copy version details**), the version on
  offer and the updates ([what the person sees](updates.md#what-the-person-sees)), "The app" (what is new, the source code,
  Report a problem, the licences), "What leaves this computer", then the data folder and the log folder with **Open** (see
  [Logging](platform.md#logging)). The words, the addresses and the copied text are in Core (`Shared/About/`), shared with the
  phone app:
  - The links open the browser on a tap and nothing is filled in: the new-issue page gets no title, body or version. What is
    new is the release's own page for a downloaded version, else the list of releases.
  - **Copy version details** holds the app, the version, the commit, the system and, on a phone, its maker and model, and
    nothing about the connection (`VersionDetails`; `AboutTests` holds the exact text).
  - **Show** opens the licences beside the page (`LicencesTab`, the local kind `licences`; Ctrl+C copies all). The LICENSE
    and `THIRD-PARTY-NOTICES.md` are embedded in the app and read off the UI thread when asked for; `LicenceText` cuts them
    into pieces, and the view draws only those it shows. It joins the full lines of a licence text, which changes only where
    a line breaks.
  - A change to what the app sends, and where, changes "What leaves this computer" and the phone's sentences (`AboutWords`).

## About and the licences on the phone

- The last row of the phone's Settings is "About DevOpsDeck" with the version, also in a debug build. Its page (`AboutView`)
  has what [Settings › About](#the-settings-page) has, with the same words and addresses, and "What leaves this phone". "What is new"
  opens that version's page in a released app, else the list of releases. A newer version, the switch and Look now are
  [the updates' guide's](updates.md#on-the-phone).
- **Licences**: a row for each part (`LicencesView`), and one part's packages and texts with "Copy all of it"
  (`LicenceTextView`), six pieces drawn at a time, read from the APK.
- **The phone's notices** are `THIRD-PARTY-NOTICES-PHONE.md`, a file of its own because the two apps ship different
  packages, embedded under the desktop's resource name. `tools/licences/make_notices.py` writes it from the newest Release
  build of the phone app (restore, then build), and skips it, saying so, when there is none.
  - A package with .NET code is listed when the trimmed assemblies (`obj/…/linked`) hold one of its own, or when it brings
    a native library. It cannot see which part of a listed package is left.
  - Every Xamarin package is listed: the Java code in it is in the APK's own code files, which are not looked into.
  - The fast tests have no Android workload: they see a referenced package that is missing or at another version, not a
    change among the packages it brings along (`ThirdPartyNoticesTests`). Run the script after every upgrade that touches
    the phone.
- **Grammars**: the APK is trimmed with the desktop's `TextMateGrammars.Substitutions.xml`
  ([code colours](markdown.md#markdown)), so both ship the same grammars under the same licences.

- **Pages** (`PagesViewModel`, `PagesTabView`): "Start on" with the pages that are on, a row per page and per
  block of home (a `ReorderRow` without Remove, class `card`: a `Switch`, Move up, Move down, Alt+Up / Alt+Down), and "Reset to default" (everything on, the app's order, start on My work, the merge
  queue switch on). A page the connection does not have is greyed with what it needs (`PageDefinition.Needs`). The merge
  queue's row is the one place of its switch (`mergeQueue.showPage`). Everything is saved and applied at once; moving a
  row keeps the focus on its button (the other one at the list's end). `--action page:<key>:on|off|up|down`,
  `block:<key>:on|off|up|down`, `start:<key>`, `reset-pages`. Rules: [Shell](shell-and-panes.md#shell).

## Settings › Folders and editor

The links between repositories and clones on this computer, Search your folders and what opens a file:
[Local folders](local-checkouts.md#where-it-shows). The repositories are read only while the page is shown.

## Settings › Claude

Where a prompt opens and the prompt texts, one row each with its box opened by Edit (`ClaudeSettingsViewModel`,
`ClaudeTextRow`; a text is saved when its box is left); see [Send to Claude](send-to-claude.md).

## Settings › Connection

`ConnectionSettingsViewModel`, `ConnectionSettingsView`. Cards: where the app is connected, [the sign-in](azure-cli.md#the-screens) (**Change…**, `--action sign-in:change`), the token, what is stored on
this computer, and leaving. Opening the page sends nothing.

- **Switch…** opens Connect for another organisation (`ConnectionSwitcher.Start`; `--action switch-organisation`). The current connection stays until Connect's last step.
- **The projects** have a card of their own, [below](#the-list-of-projects). The first project's team and team profile belong to it;
  **Change…** in its menu (`ChangeProjectPrompt`, `ChangeProjectViewModel`, `ChangeProjectOverlay`; `--action project:change`): a dialog
  where all three are chosen together. It reads the projects and the current project's teams when it opens, and a project's
  teams when it is picked. Nothing is used before Change; Cancel changes nothing.
  - A team profile is made for one project. For **another project** the dialog asks "Keep the team profile?", with **Remove
    it** chosen and the export offered; **another team** keeps it without a question. A kept profile is written with the new
    project and team (`KeptProfile.Align`), and so is an unapplied draft of it; with a removed profile its draft goes too.
  - `ConnectionSwitcher.SwitchAsync(project, team, keepProfile)` saves it with the same token and stored lists, and the
    notice offers **Undo**, unless something was lost: a removed profile or a dropped plan, which the notice names. With an
    unsent plan or [work item edits](edit-work-item.md) it asks "Discard your plan and switch?" first; when a profile goes too, the keyboard starts on "Keep the plan".
  - The keyboard starts in the project box, and Enter there never presses Change. The buttons stay in view in the least window; what is between them and the title scrolls.
  - Projects that cannot be read, or a project without a team you can see, say so in the dialog; Change stays off.
- **Replace…** (`ReplaceTokenPrompt`, `ReplaceTokenViewModel`, `ReplaceTokenOverlay`; `--action token:replace`): the new
  token is checked by itself before the old one is overwritten: `connectionData` and the projects, asked at the same
  time, where the one that fails stops the other. Every project of the connection is looked for in the list, by id (by name
  where no id is known). The first one missing: refused. Another one missing: the dialog names it, and a second press
  replaces the token all the same; the project stays in the connection. Cancelled or refused, the secret store and the
  stored lists are untouched (`ReplaceTokenTests`). Another person's token (by id, or by name for a connection saved without
  one) says whose it is and needs a second press, one for both notices; only then are the stored lists, which are the first
  person's, cleared and read again. The typed token is in the dialog's masked field only, and emptied when it closes.
  The field is read-only while the token is checked, and an answer for a token that is no longer in it saves and says nothing.
  Afterwards what the new token can do is checked by itself. Each press writes one line to the [log](platform.md#logging):
  the milliseconds of each request and of the save, and how it ended.
- **What it can do**: see below.
- **Stored on this computer**: **Clear stored lists** (`Features/Settings/ClearCache.cs`, of every project, each named, also the palette's "Settings: clear stored lists" while
  connected; `--action clear-cache` shows its dialog), not destructive: the dialog names what goes (this connection's
  stored lists, profile pictures and which runs were hidden) and what stays (the token, the
  connection, the settings), and `Send` is `ConnectionService.ClearCachedDataAsync` with `IAvatarSource.ClearAsync`: it
  stops the connection's sync sources, deletes its snapshots and pictures (`DeleteConnectionAsync`), clears the avatar
  memory, then puts the connection in place again as a new `ActiveConnection` (same token, organisation, project and
  team) and raises `Changed`, so the pages tied to the connection are recreated and their new sources load everything
  afresh without a restart; a toast says it is done. Use it after changing the token's scopes, or when something stored
  looks wrong. Both also delete the files written for [Send to Claude](send-to-claude.md), Disconnect after
  the token and the connection; the notice says when they could not be deleted.
- **Leave**: **Disconnect** is a destructive `ActionRequest` (`Features/Settings/Disconnect.cs`, `Send` is
  `ConnectionService.DisconnectAsync`; `--action disconnect` shows its dialog) whose text names what goes: the token,
  the saved organisation, project and team, the team profile when there is one, and the connection's stored lists. With a
  profile the dialog offers "Export the team profile first…" (`ActionRequest.Offer`, `KeptProfile.ExportAsync`), and the
  row says that the profile goes. [Draft comments](draft-comments.md#the-store) are counted in the text and deleted too. Changes to the profile that are not applied are named too (`KeptProfile.UnappliedInWords`, which
  Settings › Team profile answers). The keyboard starts on Cancel (`ActionRequest.StartsOnCancel`), so a quick Enter removes
  nothing. Connect says and offers the same before it replaces a connection (`ReplaceNotice`).

### The list of projects

`ProjectsCard`, `ProjectRow`: a row per project with its team, team profile and what a lighter one shows, and a "…" menu.

- **How much is shown**: Everything, or What needs me (`FollowText` has the words, `ConnectionService.SetFollow`). It applies at once. The
  first project always has everything, as the app starts with it: its second choice is off and the tooltip says why.
- **Add a project…** (`ChangeProjectPrompt.AskToAddAsync`, `--action project:add`): the dialog of Change with the project, its team
  and how much to show. Off with four projects, with the reason in its tooltip. The notice offers Undo.
- **The menu**: Change… for the first project; Remove… for another, which [asks first](projects.md#a-link-to-a-project-that-is-not-chosen).
  Another team for another project: remove it and add it again.
- `ProjectsCardTests` covers it.

### What the token can do

`TokenTabViewModel`; the data is `ConnectionService.TokenAccess` (`Shared/Connection/TokenAccess.cs`).
A token cannot list its own scopes, so the page says only what the app has **seen**, and "Not tried" otherwise.

- **Eight lines in plain words** (`TokenAbility`), one per scope but Project and Team, which is only in the table: a mark and
  always a word beside it (`TokenScopeRow.Word`): works, refused (with "Add it", the user's own tokens page), could not
  check, not certain, not checked. A tick only when a read proves the scope. Deploy approvals stay "not checked" until an
  approval was really answered, then "worked 12 Dec, not certain" with a neutral mark, since Build allows it too. The title
  and the word are texts of their own, so a screen reader reads both. Lines under them say what refused means, and that
  reading was tested and writing never is.
- **Show each scope** (`--action token:scopes`): the table (`TokenTabView`) of `TokenScopes.All` (the one list, shared with the Connect page): scope, access ("optional" where it is),
  what it is for, what is missing without it, and the result.
- **A check** sends the reads of [Checking the token](platform.md#checking-the-token): in Connect's last step, once by itself
  after Replace, else when **Check** (Check again) is pressed (also `--action token:check`; the palette's "Settings: your token" shows the table and sends nothing). Results: **Works**
  ("Read works" with "write not tested" for Code, Build and Work Items), **Refused** (401 or 403 on one read while the
  token itself is accepted: the scope is missing or the account lacks the permission), **Could not check** (no answer,
  5xx, throttled, anything else; with why), **Not certain** (the read works but other scopes allow it too), **Not
  checked** (nothing proves it). A token Azure DevOps does not accept (401, 403 or a sign-in page on `connectionData`)
  checks no scope and says so above the table. The result and its time are kept (see [Checking the token](platform.md#checking-the-token)); the page says "checked 12:41",
  with the day when it was another and the project when it was made in another. Leaving Settings stops a check started by
  the button, not one that started by itself.
- **Write access** is never tested. It shows as "Read and write" (or "Read and execute") with "you voted 21 Dec" after
  a real write through the action pipeline, or "Refused" after a 403 on one, until the token changes, Disconnect or
  Clear stored lists. A refusal after a write that worked is told beside it ("you voted 20 Dec; one write refused
  21 Dec"). A check newer than a refusal wins and keeps its date as detail; a check that this read was refused, or that
  the token itself is not accepted (then no green mark), wins over an older write that worked. See [What is kept of a write](platform.md#what-is-kept-of-a-write).
- **Open your tokens in the browser** (`OpenTokensPage`): `{organisation}/_usersSettings/tokens`, through the launcher.
- The token is never shown, not even partly.

## Settings › Team profile

The team profile of the active connection, edited in the app (`Features/Settings/ProfileEditor/`). It edits what the
connection keeps (the same model an import produces: `ConnectionProfile` and the profile's text,
`SavedConnection.ProfileDocument`), never a secret. How a change is checked, applied and exported, and the address rule:
[Profile editor: draft, apply and export](platform.md#profile-editor-draft-apply-and-export).

- **With several projects** a row chooses whose: [rules](projects.md#each-projects-own-profile).
- **No profile** (`HasNoProfile`): a card with what a profile adds (`ProfileEditorViewModel.NoProfileNote`) and two rows:
  **Import…** (`ImportAsync`, `--action import-profile`; also in the summary): a file for this organisation is applied with
  a notice (it asks before it replaces a profile), one for another opens Connect filled in; it waits while the draft has
  changes (`FileNote`). **Start an empty profile**: a draft with only the connection's organisation, project and team.
- **Summary** (`ProfileSections.Describe`, a `ProfileSummary`), in setting cards: **This profile** (its name, "For
  <organisation> · <project> · <team>", Import…, Export…, and the page's one **Edit as JSON**), **Work** (Release rhythm,
  Merge queue, Pull request defaults), **Deploying** (Environments, Deployments, Versioning), **Lists** (Watched
  repositories and pipelines, "not used yet": kept and exported, no page reads them) and, only when the file has such,
  **Other** (keys the app does not know, kept). A row says what is set in people's words, never the file's ("the Monday of
  its last week", "Tags like v2.8.0"), or "Not set:" and what is missing without it, on two lines at most with the whole in
  the tooltip, and the draft's first problem in the section; Environments also warns [that none is
  production](ways-to-deploy.md#every-way-to-production) (`ProfileSectionSummary.Warning`). **Edit…** opens the section's form, or the JSON at its line
  when it has none; the row's label is the same. What a section is for is not on the page but behind its "?"
  (`ProfileSections.HelpTopicOf`: "Deploy targets and deploying" for Environments and Deployments, "The team profile" for
  the rest; `OpenHelpCommand`, and `OpenFormHelpCommand` in a form; see [Help topics](help.md#help-topics)). Every form
  keeps **Edit as JSON** in its header.
- **Forms** (`ProfileForms.cs`): Environments (one `ReorderRow` per environment: name, work item field in monospace,
  `ColourChoice` of the design system's environment colours, or the profile's own colour kept as an extra swatch, and
  production; Add, Move up, Move down, Remove, Alt+Up and Alt+Down on a row; older-form `pipelineId`, `stageIdentifier`
  and `runTag` are kept and named under the row), Versioning (on or off, which is the Releases page; repository, tag
  pattern, main branch, release branch pattern, one minor version per sprint), Merge queue (below) and Pull
  request defaults (the default merge strategy). Each field writes the draft as it is typed and
  shows the draft's problem for its own property under it (`ProfileDraft.ErrorFor("environments[1].name")`); a problem
  of the section shows in an `ErrorBanner` above the rows. A form over a text that does not read says so and waits for
  the JSON to be fixed. The environment's work item field, Versioning's repository and the merge queue's check are pick
  fields (see Pick lists).
- **Merge queue form**: see [The form](merge-queue.md#the-form).
- **Deployments form** (`DeploymentsForm.cs`, `DeployForms.cs`, `ParameterList.cs`): on or off (the Deployments page;
  off keeps what it removed until the form is left, so on again brings it back), then three tabs. **Targets**: the apps
  (`deployments.targets` grouped by `app`, in file order) in a list on the left (`Size.AppList`; a dot on an app with a
  problem) with **Add an app** (`new-app`, one empty target on the first environment); the chosen app's name (a change
  renames `app` in each of its targets: one draft change), Move up and down (its targets move together) and **Remove the
  app** (asks: "Remove web and its 3 targets?"). Under it one card per environment of `environments`, in promotion
  order, then any target on an environment the profile does not list ("Staging (not in environments)"). A card holds the
  target, or "No target on Demo" with where a new one starts from: **An empty target**, **Copy from Test** (the app's own
  target there, with the environment's name replaced in `stage` and `runTag` in one pass, as a whole token only
  and in the case form found:
  `deploy_test` → `deploy_demo`, `TEST` → `DEMO`, while `develop` keeps its `dev`) or **Same as web** (that app's target on
  this environment, as it is). A target shows **Copy to the environments without a target** while the app has empty ones
  (the copies follow the environments' order, after the app's last target). An app is never renamed to another app's name
  (ignoring case, also on the way while typing): the field says so and the profile keeps the last name that was unique,
  so two apps never become one at the next reload. Under the name, **Deployed with**: the Deploy tab's pipeline and modes,
  or the app's own pipeline (its `appDeploys` entry, edited there; see the table). **Deploy** shows its modes as a list
  (name, and "version → Test, Prod · own parts") beside the one mode open, as Targets shows apps: the open mode stays
  open through edits and reloads (by place), follows a move, and an added mode opens; a mode with a problem marks its
  row. Advanced properties show only once used: a target without `when` says "Counts every run of the stage." with
  **Add a condition**, per-pipeline defaults are one link until there is a block, and a mode's own parts one link.
  **Deploy** and **Redeploy**: on or off
  each (on writes the least the reader accepts: `pipeline` 0, which the draft then reports, one mode `Release` at
  `"ref": "tag"`; the redeploy's `environment` and `redeployOf`), and their fields below. A mode's environments have
  their own **Every environment, production included** state (no `environments`, as the reader means it); unticking it
  lists every environment, and unticking a mode's last listed environment writes `"environments": []` with an error
  beside it (Deploy then offers the mode nowhere), never "every environment". A parameter row writes its value as the
  file had it (a number, `true`, an object) until that row is edited; names are compared exactly (two that differ only
  in case are both kept, with a line, since a run's parameter is matched exactly first, then ignoring case). Each field writes the draft
  as typed and shows its property's problem under it; text where a number belongs (`runs`) stops the whole file reading,
  so the field says it too. A property the form does not know is kept and named ("Also has note: kept as it is").
  A deploy mode gets a warning (never a problem: Apply stays on) when another mode sends exactly the same parameters
  (names and values, and the parts each offers) and deploys to an environment it does not list ("Sends the same
  parameters as Release, which deploys to Test and Prod. The pipeline may deploy there too."); modes with no parameters
  are compared only when one of them may be queued at the other's ref. A mode that offers branches warns when it reaches production. Error lines sit in a `Grid` or a vertical panel, never a horizontal
  `StackPanel`, which would cut them (`ProfileErrorLayoutTests`).

  | Property (`deployments.…`) | Where it is edited |
  |---|---|
  | `targets[].app` | Targets: the app list and the chosen app's name (renamed in each of its targets) |
  | `targets[].environment` | Targets: the card it sits in (a new target takes the card's environment; an environment's rename in the Environments form carries to it) |
  | `targets[].pipelines` | Targets: one pick field per pipeline (name shown, id stored), Add a pipeline, × |
  | `targets[].stage` | Targets: the Stage identifier pick field (stages seen in those pipelines' runs) |
  | `targets[].runTag` | Targets: Run tag (left out when empty) |
  | `targets[].source` | Targets: Deploys (Version tags, the default, or A branch; `"tag"` stays when the file wrote it) |
  | `targets[].when` | Targets: none ("Counts every run of the stage.", **Add a condition**; `"when": []` shows the same, with its problem above it), else name and value rows under "Counts a run when", one group per alternative (**Or when…** adds one, "or when", Remove on each of two or more); one group writes the map as before (an empty one leaves `when` out), two or more write a list of maps |
  | `targets[].runs` | Targets: Runs to read (left out when empty) |
  | `targets[].rollback` | Targets: Roll back (the default leaves it out, Always offered, Never offered) |
  | `parameterDefaults` | Targets: Parameter defaults, under the cards (for every app) |
  | `pipelineParameterDefaults[]` | Targets: under the shared defaults, one block per pipeline (its pipeline pick field, name and value rows, Remove), shown once there is one; **Other values for one pipeline…** adds one (the list is left out when the last block goes) |
  | `deploy` | Deploy: Offer Deploy |
  | `deploy.pipeline` | Deploy: Deploy pipeline pick field |
  | `deploy.modes[]` | Deploy: the modes list (Add a mode opens the new one) and the open mode's Move up, Move down and Remove the mode |
  | `deploy.modes[].name`, `.ref` | Deploy: the open mode's Name, and What it deploys, a list: `"tag"`, `"branch"`, `"any"`, or Always the same branch (a ref typed; a plain branch name is written as `refs/heads/<name>` and shows so once the field is left (`DeployModeEditor.CommitRef`); the field's error is its own, Edit as JSON keeps the reader's) |
  | `deploy.modes[].branches` | Deploy: Allowed branches, for a choice with branches |
  | `deploy.modes[].defaultBranch` | Deploy: Suggested first |
  | `deploy.modes[].parameters` | Deploy: the open mode's name and value rows |
  | `deploy.modes[].environments` | Deploy: the open mode's environment checkboxes (the profile's in promotion order, then any other it names, kept) |
  | `deploy.modes[].parts` | Deploy: the open mode's "Offers the parts below." and **Give this mode its own parts** (copies `deploy.parts`), or its own rows (as Deploy's; emptied it stays `[]`, none) and **Use the parts below** (removes `parts`) |
  | `deploy.parts[].parameter`, `.label`, `.default` | Deploy: Parts rows (Starts ticked: unticked writes `false`; ticked writes `true` only where the file had `default`) |
  | `redeploy` | Redeploy: Offer Redeploy |
  | `redeploy.pipeline` | Redeploy: Redeploy pipeline pick field |
  | `redeploy.environmentParameter`, `.sourceRunParameter` | Redeploy: the two parameter names |
  | `redeploy.parts[]` | Redeploy: Parts rows, as Deploy's |
  | `appDeploys[]` | Targets: the chosen app's **Deployed with**: "Its own pipeline, queued as it is" adds its entry (pipeline 0, which the draft reports), "The Deploy tab's pipeline and modes" removes every entry of the app. The first entry of the app shows; more entries for it (other environments) are counted, with "Choosing the Deploy tab's pipeline removes all 2.", and entries for an app with no targets are named, to edit as JSON. Removing an environment that holds an app's last target removes its entries too (the question says "tool has no other target: its own-pipeline Deploy goes too."); the unsaved-changes bar names each app whose entries go ("tool's own-pipeline Deploy removed", "2 own-pipeline Deploys of indexer removed") |
  | `appDeploys[].app`, `.pipeline` | the app chosen (its rename carries) and Its pipeline pick field |
  | `appDeploys[].environments` | left out: "Deploys wherever the app has a target." with **Only some…**, which lists the app's targets' environments, all ticked; **Everywhere the app has a target** removes the list again |
  | `appDeploys[].redeploy` | Deployed with's Redeploy: on or off and its fields, as the root's (written under the entry) |

  The version Deploy queues at is not a property of its own: it is a mode's `"ref": "tag"` (the dialog's version tag).
  The form writes `when` as one map while it has one group and as a list of maps from the second alternative on, so a
  profile that never uses "or" is written as before. Renaming an app renames its `appDeploys[].app` too, and removing an
  app asks "Remove search-indexer, its 2 targets and its own-pipeline Deploy?" when it has an entry, and removes it.
  In code, one editor owns each part of `deployments` and is the only one that reads or writes it: `AppDeploysEditor`
  owns `appDeploys` (a rename or removal of an app calls its `Rename` and `RemoveFor`, the Targets page shows its
  `ChoiceFor(app)`), `DeployEditor` owns `deploy` and which mode is open, `WhenEditor` a target's `when`. A page shows
  another part through that part's editor, never by reaching into the JSON itself, so two tabs never write one property
  in two ways.
- **Renames carry through**: an environment renamed in the Environments form renames the places that are its own
  (`EnvironmentReferences`: `targets[].environment`, `deploy.modes[].environments[]`, `appDeploys[].environments[]`,
  `release.productionEnvironment`; compared ignoring case and spaces), in the same draft change as the name. The draft keeps each rename for its life
  (`ProfileDraft.Renames`, `EnvironmentRenames`: the environment's slot, its name before, its name now, and the name its
  places hold), so a reload from another form's change, a move or a removal never loses whose targets are whose. A rename
  carries its places only to a name no other environment has, no other rename's places hold and nothing else names; until
  then they keep the last such name, the row says so ("2 targets and 1 deploy mode still name Pro: Prod is another
  environment's name …"), and they take the name as soon as it is free; renames waiting on each other in a ring (a swap
  of Test and Prod) take theirs together. An environment whose name another environment shares owns no places (removing
  it removes none). The row says "Renamed in 2 targets and 1 deploy mode too." and the bar "Test renamed to Staging in 2
  targets and 1 deploy mode": only what the rename path did is a rename (`ProfileChanges.Describe` takes
  `EnvironmentRenames.Pairs`, and keeps one only while the old name is gone and the new one is new); an environment removed and
  another added in its place, or a name changed in the JSON, is said as removed and added. Removing an environment that
  those places name asks first ("Prod is used by 1 target, 2 deploy modes and the release's production environment.", and
  "The Hotfix mode deploys only to Prod: it is then kept with no environment, and Deploy offers it nowhere until one is
  ticked." for a mode it would leave empty, and "search-indexer's own pipeline deploys only to Test: it is then kept with no
  environment, and Deploy queues it nowhere until one is ticked." for an app deploy entry; the row and the bar count app
  deploys too: "Renamed in 2 targets, 2 deploy modes and 1 app deploy too."): **Remove Prod and …** removes them with it in one change (such a mode keeps
  `"environments": []`), **Cancel** keeps all; one nothing names goes at once. Apps are named only
  by targets, so an app's rename is the targets' `app`. The JSON view stays literal: a name changed there changes only
  that text, and the targets that still name the old one are problems.
- **Pick lists** (`ProfilePickLists.cs`, `PickField.cs`; the view is the design system's `ComboField`): a field that
  takes a typed value and offers a list from Azure DevOps, filtered as it is typed (by name, value or detail). The value
  stored is what is typed or picked, except in a field that stores an id (the pipelines: a target's, Deploy's and
  Redeploy's), which writes only a picked option or a typed whole number: a name typed there only filters, and when the
  list closes a name that is exactly one pipeline's (ignoring case) becomes its id, while anything else leaves the stored
  id and says so ("“orders” is not a pipeline id: … The profile keeps pipeline 51 until then."). A value the list lacks is
  a warning beside the field ("Not among the project's
  pipelines read at 09:41: kept as typed. Check it, or the list is out of date."), never a block, and none is given
  while the list is unread or failed. A list that could not be read is one quiet line under the field ("Could not read
  the pipelines: … Type the value: it is kept as typed."). Lists are kept per connection (`ProfileLookups.For`) for
  the session in `ProfileEditorViewModel`, read only when a form that needs them opens (`ProfileSectionForm.Opened`) or
  a field's list opens the first time, never at start-up or in a refresh. A failed list is read again only when a form
  that needs it opens again, never when a field's list opens or is typed in; the stages (read with no request) are read
  again when a form opens while none were seen, so they appear once the Deployments page has read. Reads only, through
  the client, on the organisation's host:

  | List | Request | Read when | Kept | Requests |
  |---|---|---|---|---|
  | Pipelines (name shown, id stored) | the Pipelines slice's `PipelineDefinitions` (`GET {project}/_apis/build/definitions`) | the Deployments form opens | its snapshot, a day (see [Pipelines page](pipelines.md#pipelines-page)) | 1, or 0 while its stored list is fresh |
  | Repositories (by name) | `GET {project}/_apis/git/repositories` | the Versioning form opens | [shared](platform.md#sync), 10 minutes | 1 or 0 |
  | Work item fields (reference name; read-only ones left out, `Custom.` first) | `GET {project}/_apis/wit/fields` | the Environments form opens | the session | 1 |
  | Checks on pull requests (`genre/name`, the one on the most first) | none: `PostedStatuses` | the Merge queue form shows, and when more is read meanwhile | the session | 0 |
  | Stages (per pipeline) | none: the Deployments core's stored runs (`DeploymentStagesSeen`) | the Deployments form opens | the session | 0 |

  A target's Stage offers only the stages seen in its own pipelines' runs; with none seen it says "No stages seen in
  runs for this yet: type it." (a pipeline no target named before, or the Deployments page not opened yet). Azure DevOps
  documents no read of a YAML pipeline's stages that queues nothing (see [quirks.md](quirks.md#quirks-found), **Settings › Team profile pick lists**).
  `RequestCountTests` holds the counts; `fixtures/default/workitems/fields.json` answers the fields.
- **Edit as JSON**: the whole profile in a `CodeBox` (the app's own `TextBox`, monospace, with line numbers; no new
  package). The first problem is under it with its line ("Profile, line 31: …", from `ProfileLines`), its line number is
  marked in the gutter and the caret starts on it; "N more problems after it" when there are more. Forms and the JSON
  view edit the same draft: a form change rewrites the text, a JSON change refills the forms.
- **Unsaved changes bar** (`Inset.Bar`, above the tab's content): "Unsaved changes", what would change in plain words
  (`ProfileChanges.Describe`: "Deployments page appears · 2 environments changed · Merge queue removed · Test renamed to
  Staging in 6 targets"), the reason
  Apply is off ("Fix 3 problems before applying: the summary shows which sections have them."), **Discard** and
  **Apply** (`Apply` runs only while `CanApply`).
- **Export…** (summary, and the palette's "Profile: export"): writes the applied profile (never the draft's unapplied
  changes; the note under the button says so while there are any) to a file the user picks, `<name>.profile.json`.
- **Leaving with a draft**: the draft stays when the tab or the page is left (Settings is not tied to the connection, so
  it survives Apply and page changes); the first time a draft is left a toast says it is kept and not applied, with
  **Discard** on it (asked once per draft: `Left`, `--action profile:leave`). Closing the window with a draft (not
  Windows shutting down, not screenshots or probes) shows Settings › Team profile and asks once: "Exit without applying your
  profile changes?" (Discard and exit, or Cancel to keep them; `ExitGuard.AskBeforeExit` over `IHoldsDraft`).
  Local configuration, so nothing in this dialog is sent to Azure DevOps.
- **Palette**: "Settings: team profile" (while connected), and "Profile: export" and "Profile: edit deployments" (when the
  connection has a profile).
- **Actions** (`--action`, after `tab:profile` or on their own on the Settings page): the `profile:` names in
  [Fixture mode and app arguments](running-and-screenshots.md#fixture-mode-and-app-arguments). `profile:pick:<field>` opens a
  pick list on its form: `repository`, `field` (the first environment's), `pipeline` and `stage` (the chosen app's first
  target's), `deploy-pipeline`, `redeploy-pipeline`, `check` (the merge queue's). `profile:set` and `profile:remove` change
  the draft literally, as the JSON view does; `profile:rename-environment` does it as typed in the form, so what names it
  follows. Screenshots wait for the pick lists being read (`SettingsViewModel` is an `ILoadingPage`).
- **Layout**: the summary and the forms sit in a `ReadableWidth` (so at 900 px the rows wrap their fields, and on a
  wide window they stop at `Size.PaneContent.Max`); the JSON view and the bar use the full width.
