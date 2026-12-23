# Shell, pane focus and the side pane

The window (rail, page registration, palette, `FeatureContext`), the pane focus and key router, the side pane, Copy and the settings file.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. Every `--action` name it mentions is also in the [arguments table](running-and-screenshots.md#fixture-mode-and-app-arguments).

## Bulk fold commands in the palette

List-level bulk fold commands use page command registration. Pane lists use subject command registration so an item opened beside can fold its own list. Name the affected list in the command title. The shell's existing subject and pane labels distinguish two instances of the same list.

## Shell

`Shell/` is the window: a 48 px icon rail (`MainWindow.axaml`), the page area and the Ctrl+K command palette.
`MainWindowViewModel` holds the pages, the rail, the panes and F5; beside it `ShellCommands` builds the palette's entries,
`ShellActions` holds the window's own `--action` names and `ExitGuard` what a close asks or sends first.
A slice registers in its `XxxFeature.Register(ShellBuilder shell)`, called from one line in `Shell/Features.cs`
(the order of the lines is the rail's default order, which the user can change: see below):

- `shell.AddPage(new PageDefinition(key, title, "Icon.X", RailPlacement.Top, ctx => new XViewModel(...)))`. The
  slice owns its page key (`PullRequestsFeature.PageKey`); the shell names only home, connect and settings
  (`MainWindowViewModel.HomePage`, `ConnectPage`, `SettingsPage`). `--view` takes any registered key that exists for
  the connection, and its error lists those from the registry (`FeatureRegistry.ViewProblem`).
  `RailPlacement.None` keeps a page off the rail (reachable by navigation and the palette). Set
  `RequiresConnection` for a page that needs Azure DevOps (it redirects to Connect when there is none) and
  `RecreateOnConnectionChange` to drop its view model when the connection changes.
- **A page only some connections have** (the Deployments and Releases pages: a profile's sections): set
  `IsAvailable` (`Func<ActiveConnection?, bool>`, null while not connected; left out: always) and `Needs` (what it needs,
  completing "deployments needs …": `a profile with a deployments section`). Without it the page is **absent**, not empty:
  off the rail (`MainWindowViewModel` builds the rail again on every connection change, in registration order), out of
  the palette's "Go to", and `--view` says "--view: deployments needs a profile with a deployments section; expected
  home, …" and opens home. `NavigateTo` an unavailable page shows home (it never throws for a registered key); a
  connection change (another connection, an import, Clear stored lists, Disconnect) that takes the shown page away goes
  home, whether or not the page was dropped with the connection. The slice's palette commands from `AddCommands` must
  check the same condition (the shell does not filter them); those from `AddPageCommands` show only on the page itself. `MainWindowViewModel.Start` builds the rail once more, because the saved
  connection is loaded after the window's view model is built and without a `Changed` event (otherwise a
  conditional page would be missing until the next connection change). `ConditionalPageTests` proves it with a page
  registered only there (rail, palette, navigation, `--view`, a connection change both ways, disconnect).
- **Order, on and off, start page** (Settings › Pages, saved as `pages` in `settings.json`, `PageLayoutSettings`): every
  page with `RailPlacement.Top` is listed there (`PageDefinition.IsListed`), so a new page needs nothing for it: it
  appears after the page registered before it, on. Settings is always on; Connect is not listed. The order is the rail's
  and the palette's (`FeatureRegistry.OrderedPages`, `AvailablePages`). A page that is off is absent like an unavailable
  one: off the rail and "Go to", `NavigateTo` shows the start page, `--view` says it is turned off in Settings › Pages,
  and its view model is disposed (so its leases end and it reads nothing). What another page, the side pane or a
  notification feed needs is still read through their own leases, and every item kind still opens beside. The registry
  reads the settings through `FeatureRegistry.Settings` (set by `MainWindowViewModel` from the store; null: all on).
  A page with a switch of its own saved elsewhere (the merge queue's `mergeQueue.showPage`) sets `IsSwitchedOn` and
  `Switch`. A page whose view model is built from a setting (home's blocks) sets `Shape`: the view model is dropped when
  it changes. **The start page** (`FeatureRegistry.StartPage`) is the one chosen under "Start on" (home until one is),
  else the first listed page that exists and is on, else Settings. Turning off the page Settings was opened from keeps
  Settings shown, and Back goes to the start page. `--action go:<page>` navigates (tests and screenshots).
  `PageLayoutTests` covers all of it.
- `shell.AddView<XViewModel>(() => new XView())`: the view locator is this explicit map, no reflection.
- `shell.AddCommands(ctx => ...)`: palette commands that apply on every page (themes, Clear stored lists), rebuilt each
  time the palette opens.
- `shell.AddPageCommands(PageKey, ctx => ...)`: the commands of the slice's own page (views, scope, filters), rebuilt each
  time the palette opens and listed only while that page is shown (`PaletteCommandsTests`). They act on the page shown
  (`page.StartAction`), never navigate there.
- `shell.AddSubjectCommands((ctx, content) => ...)`: palette commands on one subject's detail view model (the list's
  selection or the side pane's tab, see [Side pane](#side-pane)); nothing for a content of another slice.
- `shell.AddItemKind(new ItemKindDefinition(kind, title, (ctx, id) => tab))`: a kind of item that opens by id beside the
  page (see [Side pane](#side-pane)); `create` gives null for an id the kind cannot read. A kind is registered once (a second one
  with the same name, ignoring case, throws). Its `Address` (the `ItemAddressKind` it shows), `Peek` (its palette row's
  read) and `PartAction` (the part of the item an address names) serve the palette's text mode (see
  [Palette text mode](#palette-text-mode)); one kind per `Address` (a second throws).
- `shell.AddNotificationKind(new NotificationFeed(kind, summaryPage, (connection, sync) => feed))`: a kind of notification
  (see [Notifications](people-notifications.md#notifications)); one feed per kind (a second one throws).

`FeatureContext` gives the slice `AppServices` (settings, theme, secrets, connection, sync, file dialogs, time, the
action pipeline `Actions`, the browser `Launcher` and `AnonymousHttp`, the client for images on hosts other than
the organisation's: no credential, no cookies, offline in fixture mode, see [Markdown](markdown.md#markdown)) and an `INavigator`, and `Notifications` (the window's `NotificationService`; the Settings page uses it). A page view model may implement
`IPageLifecycle` (shown/hidden), `IRefreshable` (F5 and the palette's Refresh), `ILoadingPage` (what
`--screenshot` waits for) and `IActionPage` (`StartAction(name)`: palette commands and `--action` start an action
on the page's selection through `INavigator.StartAction`). Shortcuts: Ctrl+K palette, F5 refresh, Ctrl+, settings,
Esc cancels a confirm dialog. **F5** (the window's own key-down handler, on the bubble route with handled events too, calls `RefreshKey`, so it works wherever the keyboard focus
is: a list, the detail pane, a diff, the file tree, a job log, a side pane tab, a text box being typed in, whose text
stays) runs `MainWindowViewModel.Refresh`: the page's lists (`IRefreshable`) and, while the side pane shows a tab, that
tab's item read from Azure DevOps again (`IItemTab.Reload`: a run beside the page with its timeline and job log, a work
item, an approval, a help topic), and an open job reads itself again (`IPaneRefresh`: the selection's job on the page,
and a run beside's once its run is read, joining the timeline read that brings the run's stages), so the palette's
"refresh the job" is F5 from any pane; with a job open on a page, its run's timeline is read by the lists and by the job,
one request more than the lists alone. `Reload` never shows a row a list read earlier: when a list the shown page polls holds
the item (`ItemTab.ShownListsHolding`, the sources whose `IsPageVisible` is set), it waits for that list's refresh
(`SyncSource.RefreshNowAsync`, the same refresh the page's F5 asks for, so the list is read once) and shows the new row;
otherwise it reads the item by id (`ReadByIdAsync`, one read). A listed pull request can share the conversation
the list fetched for its comment count. A diff may also need threads tracked to its iteration.

**F5 on a pane's on-demand reads** (`IPaneRefresh.RefreshInPane(since)`, the one rule): the pane reads again what it read
for its item on demand (`SelectionLoad`s) and shows, or what failed, never a tab not opened. The order is fixed:
`Refresh` takes the mark (`SelectionLoad.Mark()`; each `SelectionLoad.Start` is stamped, `StartedSince(mark)`), then runs
the page's refresh through `SyncEngine.RefreshedAsync`, which waits for every source that refresh asked (`RefreshNow`) to
apply its new answer; only then does the page's selection (`IPanePage.SubjectContent`) get `RefreshInPane`, and the side
tab's `Content` once those lists and its own `Reload` are in. So the list path (the selected row's reload of what is
outdated, a new revision's loads, a version's contents) always runs first, and the pane starts only what was not started
since the mark: each thing is read once per F5, read for the answer after the refresh. Nothing is kept on the pane past
that call, so a move to another row and a poll after F5 read as they always did. A load started before the mark and still
running (a slow read from a poll) is started again, so the refresh's answer is the one shown; a failed load since the mark
leaves the next poll free to read it again. A pull request beside read by id brings its details and threads with its read
(`PullRequestDetailViewModel.DetailsReadSince`), so the pane leaves them. The continuation is dropped when another F5 came
in the meantime (a press counter), the page's selection changed, or the tab was closed or replaced; a failed or stopped
list or tab read does not stop it. A work item's F5 stops an Environments read still running before it clears what that
read would write. What is shown stays until the new answer replaces it (no empty flash), and so do
the tab, the scroll position, the thread and link cursors, expanded threads, an open reply or comment box with its
draft, the open diff's cursor and find box, and a notice with its Undo. Per pane: the pull request's details (when the
list's row lacks them), its cut description by id, threads, linked work items and mentions missing, the Commits and Files
tabs' reads once they were opened, failed check reasons, a failed file diff or commit's changes (a read one is fixed by
its commit ids: see [Pull requests](pull-requests.md#what-is-read-and-when)); a work item's texts and relations, comments, child
items and Environments section (see [Work items](work-items-sprints.md#work-items)), also when the list brings a new
revision in the same F5; a version's contents (see [Releases page](deployments-releases.md#releases-page)); an open job (see
[Pipelines](run-logs-and-tests.md#a-running-job-follows-by-itself)). Approvals and deploy targets read nothing on demand (their lists bring all), and the
Pipelines view's recent runs are re-read by its own `Refresh`. The poll never calls it. The counts are pinned in
`RequestCountTests.F5_*`, what is kept in `PaneRefreshTests`.

**Shift+F5** and the palette's **Refresh focused pane** use the pane with the focus frame. The list refreshes the
page's sources, and the selection sees the new row as it would on a poll. The detail pane refreshes its own reads,
such as a PR conversation, a pipeline timeline or a job log.
A detail supplied entirely by a list, such as a deploy target, uses F5 to refresh its source. In the side pane,
Shift+F5 reads the active tab's item directly and refreshes its open content. It does not refresh the page's lists
or the selection. The shortcut respects the same dialog, palette and key-repeat rules as F5.

With a confirm dialog or a form open, an action being sent, or the palette open, F5 does nothing, so nothing
changes behind what the user is reading or answering; the palette's "Refresh" (listed whenever either part applies)
still refreshes; a held F5 counts once (its repeats, `KeyRepeat.IsRepeat`, are ignored: `MainWindow.OnRefreshKeyDown`),
but only within `MainWindow.RefreshRepeatWithin` (1 s, on the app's monotonic clock) of the last F5 key-down, because
a key-up that lands in another top level (a drop-down) never reaches the window and would make the next press look held.
`RefreshKeyTests` presses the real key in each of those places, presses twice quickly, closes a tab right after F5, and
loses a key-up. `RefreshReadsTests` calls what the key calls (`MainWindowViewModel.RefreshKey`), without a window, for a
work item on Sprints, a story on the backlog, a version, a merge queue row and a pull request beside, in a list or not.
Both use `Support/RefreshCheck`: it counts the requests against
the page's, the tab's and the panes' own reads (each at most once), and checks the tab and the pane show a changed second
answer; it waits on `SyncEngine.WhenSettledAsync` (every source parked with nothing asked of it)
and the shell being idle, never on the clock. A pane reads only after the lists are in, so
`MainWindowViewModel.WhenIdleAsync` first waits for the pane refreshes F5 left waiting (`RefreshIdleTests`): a settled
source does not mean they have run. A test that needs a key or a close to come before an answer holds that answer
(`CapturingHandler.Hold`), since a key press runs the dispatcher's jobs and an answer already in is applied then. The palette's last command is **Exit** (also found by "quit" and "close": a
`PaletteCommand`'s `Keywords`): it closes the window as its close button does, without a confirmation, through
`IAppExit` (`Shell/WindowExit` in the app), so `MainWindowViewModel` holds no Avalonia type and a test records the call. Icons named by a view model (`IconKey`) are drawn through
`Shared/Design/ResourceGeometryConverter`.

`IUrlLauncher` opens a web page: the window's Avalonia launcher, or in fixture mode `ConsoleUrlLauncher`, which
only prints the address to stderr (fixture links point at an invented organisation). `MainWindow.axaml` draws the
`ActionOverlay` (the confirm dialog and the result toast) over every page.

`AppServices.Log` is the log file (see [Logging](platform.md#logging)) and `AppServices.Folders` opens a folder in the file manager.

### Pane focus and keys

A PR's **Full-page diff** (Z, see [Diff viewer](diff-viewer.md#opening-and-closing)) temporarily gives the originating detail pane or side tab the content area. The shell
keeps the existing controls and view models in place, hides the other panes, and keeps pane-switching keys from
moving focus into them. Exiting restores the regular pane layout from the same visibility, width and tab state.
While it lasts `PaneFocus.IsExpanded` is true: the palette lists no pane or view command (in any of its [groups](#the-palettes-groups), only the
subject on screen; a page command or "Go to" leaves full page first), the footer names no pane
keys, and anything that opens or needs another pane calls `PaneFocus.EndExpansion()` first.

A page with a list and a detail pane (home, Pull requests, Sprints, Releases, Pipelines, Deployments) has two panes, three while the side pane has a tab, and
exactly one has the focus (`Shared/Panes/PaneFocus`: `Pane.List`, `Pane.Detail` or `Pane.Side`). It is the window's
(`MainWindowViewModel.Panes`, given to pages as `FeatureContext.Panes`), holds no Avalonia type, goes back to the list
whenever another page is shown (`Reset`), and back to the list when nothing is selected any more (the page does that:
a filter that hides every row, a refresh that removes the last one). `Focus(pane)` is a move by a key, an action or the
page, and raises `FocusMoved` so the view moves the keyboard focus into that pane (the selected row, scrolling to it
when it is outside a virtualized viewport, else the
`PaneFrame` itself, which can take the focus); `Follow(pane)` is the keyboard focus going there (a click anywhere in the
pane, Tab, a text box), which the view reports and nothing else moves. Going into the side pane from another pane
remembers that pane (`SideReturn`), where Esc goes back to.

**One router** (`Shared/Panes/PaneKeys`): `ListKeyboard.Attach` asks `PaneKeys.Route(focused pane, key, modifiers,
map)` for every key on the page (tunnelling, so the list boxes do not take them first) and `PaneKeys.Apply` does it.
**A held action key acts once**: Avalonia 12's key events say nothing of repeat, so `KeyRepeat` (attached to the main
window, tunnel, handled events too) keeps the held key (`HeldKey`: a key-down of the key that went down last with no
key-up since is a repeat; the window's deactivation forgets it), and `ListKeyboard.HandleKey` swallows the repeat of a
route of kind `Action` (holding T sent one PATCH per repeat before). j/k, the arrows and the other
moving keys still repeat. A headless test presses a key with `KeyPress` and `KeyRelease`: two `KeyPress` calls of one
key without a `KeyRelease` are a held key. Tests: `HeldKeyTests`, `KeyRepeatTests`.
Text boxes and drop-downs keep their keys except Ctrl+B and Ctrl+1 to Ctrl+3 (a `ComboBox`, open or closed, an `AutoCompleteBox`,
`SearchPicker`, `ComboField`, `CheckListPicker`: `ListKeyboard.IsDropDown`; their type-ahead letters such as l, F6, the
arrows, Enter; a test types "l" in Settings › Team profile's "Deployed with", and Esc in a closed drop-down goes back to the
page's row through the page's own handler), and so does a find row (`FindBox`: its text box, match case box and
buttons; `ListKeyboard.InFindBox`), and the palette and dialogs are outside the page, so they never reach it. A
page's `/` and Ctrl+F leave the keys of a control that keeps its own find (`FindKeys`: the pull request file tree, marked
with `FindKeys.HandlesFind`, a `FileDiffView` while its diff is shown (`HandlesFind` bound to `IsShown`), the diff and a
find row); the pull request pane's rule for both pages is `PullRequestPaneFind.Takes`. The list and the
detail pane share one subject, the selection, so the selection's action keys work in both; a key of another kind on the
page only (T on a pull request on home) is **refused** with a notice in the footer ("T does nothing on !4821: it is a
work item key. Keys act on the selection only."), never handed to another subject. The side pane's subject is its
shown tab (`SideKeyMap`: its name, its kind's keys and where Esc goes; the side pane view routes its own keys through
`ListKeyboard.HandleKey` with `SidePaneViewModel.KeyMap()`): there a key of another kind is refused the same way ("A
does nothing on Task 4150: it is a pull request key. Keys act on the side pane's tab only; Esc goes back."), never
handed to the page's selection. A kind may also refuse one of its own keys in the list (`KeyKind.ListNotice`): the pull
request kind's Q re-queues the check under the detail pane's cursor, so in the list it is refused with "Q re-queues the
check under the detail pane's cursor: Enter or l goes there, then j/k to the check." on every page that uses the kind
(Pull requests, Merge queue, home). Every key the router uses clears the notice; keys it does not use (letters no kind
maps) go on to the window as before. The table (`PaneKeysTests` checks each, and that no key falls through to another
kind in any pane, with and without a side pane; `SideTabKeysTests` sends the tab keys through a headless window):

| Keys | List focused | Detail pane focused | Side pane focused |
|---|---|---|---|
| j / k, Down / Up | move the selection (across lists) | move the link cursor (a notice when the pane has no links; on Comments, the threads; with a file's diff open, its line cursor) | move the tab's link cursor (the same notice) |
| Enter | focus the detail pane (was: open in the browser) | open the link under the cursor beside (see [Side pane](#side-pane); on Comments, the selected thread in its diff; on Files, the file's diff; in a diff, a gap under the cursor opens) | the same, in the tab: the item opens in a new tab right after it |
| Shift+Enter | nothing | open the link under the cursor in the browser (on the Files tab: the file in the browser; on Commits, Enter and Shift+Enter both open the commit's page: a commit has no tab) | the same, in the tab |
| Esc | left to the window (cancels nothing; Esc in the filter box goes back to the row) | back to the list (with a file's diff open: back to the Files tab, the focus stays; with the list hidden: stays, with a notice naming Ctrl+B) | back to the pane it came from (the detail pane, else the list; the detail pane while the list is hidden; a diff open in the tab closes first) |
| h / l | l: focus the detail pane (the side pane when nothing is selected) | h: back to the list (list hidden: refused, naming Ctrl+B); l: the side pane (side pane hidden: refused, naming Ctrl+Alt+B) | h: the detail pane (the list when nothing is selected and the list shows) |
| F6, Shift+F6 | round the panes shown: list, detail, side (a hidden pane is skipped) | the same | the same |
| Ctrl+Tab, Ctrl+PageDown / Ctrl+Shift+Tab, Ctrl+PageUp | the side pane's next / previous tab, and focus it (narrow: the strip's next / previous tab, the selection's tab included, which focuses the detail pane; side pane hidden: shows it on the tab it showed, and focuses it) | the same | the same |
| Ctrl+W | refused with a notice (it closes the side pane's tab: l or F6 goes there; narrow: "does nothing on the selection's tab"; side pane hidden: names Ctrl+Alt+B) | the same | close the shown tab |
| Ctrl+B | hide the list (the focus goes to the detail pane, or to the side pane when nothing is selected) or show it | hide or show the list | the same |
| Ctrl+Alt+B | hide or show the side pane (refused with a notice when nothing is open beside) | the same | hide it (the focus goes back where it came from, never into a hidden list) or show it |
| Shift+Z | the side pane's shown tab to the [main area](#an-item-in-the-main-area) (refused with a notice when nothing is open beside, or the side pane is hidden; narrow: refused on the selection's tab) | the same | the same; on the page's selection beside an item in the main area: back to the page |
| Ctrl+1, Ctrl+2, Ctrl+3 (number row or keypad) | choose the page's [view](#page-views), the one whose tab has that place, and put the focus on the list's selected row (the detail pane while the list is hidden); a page without views, or with fewer, leaves the key alone | the same | the same: the page's views |
| Space, S, H / L, Delete, Ctrl+Enter | in the Sprints page's [Plan view](work-items-sprints.md#plan-view): tick, move to the other side, switch side, take a change back, review and send (the view handles them before the router: `SprintsKeyboard` gives it `NoList`) | — | the tab's own keys |
| Left / Right | on the Sprints page: close / open the selected story, or go to its story / first task or bug (see [Sprints page](work-items-sprints.md#sprints-page)); elsewhere left to the focused control | on the Files tab and in the file tree beside a diff (F): collapse / expand the folder under the cursor, or go to its folder / first row (see [File tree](diff-viewer.md#file-tree)); elsewhere left to the focused control (a diff scrolls sideways, a tab bar moves) | the same, in the tab |
| Alt+Up / Alt+Down, Alt+Home / Alt+End | on the Sprints page's Backlog view: the selected story one place up or down, or to the top or bottom of its group (see [Rearranging the backlog](work-items-sprints.md#rearranging-the-backlog); `IPanePage.MoveRow`); a page without an order leaves them alone. In the Plan view they change the draft only | the same (the selection moves; the focus stays) | left to the focused control |
| O | the selection in the browser (with a file's diff open: that file) | the same | the tab's item in the browser (the same) |
| Ctrl+C, Ctrl+Shift+C | selected text (also in a diff: the lines without numbers or marks), else the selection's id / link | the same | selected text, else the tab's id / link |
| 1–4, A, S, W, X, U, G, Shift+G, C, Shift+C, P, D, N, R, E, Shift+E, V, Shift+J / Shift+K, F7 / Shift+F7, F8 / Shift+F8, B, F, Shift+V, Shift+W, Ctrl+Shift+Down / Ctrl+Shift+Up, Z, [Shift+O](local-checkouts.md#where-it-shows) (pull request), Shift+T (pull request and work item: [add a tag](pull-requests.md#tags)), T, M, N, S, 1–2 (work item), C (the Sprints page's Backlog view: [New user story](work-items-sprints.md#new-user-story)), R, Shift+X, F (run), A, X (approval) | the selection's kind | the same | the tab's kind |
| Delete (My work, a failed or rejected run) | [hide the run](pipelines.md#hiding-a-run-on-my-work) | the same | a tab's run is not offered it |
| a key of another kind only | refused, with a notice | refused, with a notice | refused, with a notice |
| `/`, Ctrl+F (Pull requests, Merge queue, and the other pages with a filter box) | the filter box | the filter box (with the keyboard focus in the file tree: the tree's filter box; in the detail pane or a diff with a diff shown, Ctrl+F the diff's find box; while it loads, failed or shows none, the filter box) | the filter box (in the file tree: its filter box; in a diff shown: its find box) |
| F3 / Shift+F3 | in a job log or a file's diff: the next / previous match (the view's own key, not a kind's, so one never refuses the other) | the same | the same |

With an item in the main area there is no list to go to, and the item is the detail pane: Esc and Shift+Z go back one
step, Ctrl+W goes back and closes it, h and Ctrl+B are refused with the reason (see [An item in the main
area](#an-item-in-the-main-area)). Shift+Z was free: no kind maps it (`PaneKeysTests`), Z alone stays the full-page diff,
and a text box keeps it as a letter.

Ctrl+Tab: Avalonia's keyboard navigation moves the focus on Tab whatever the modifiers, but the page's router tunnels
and takes Ctrl+Tab first while the side pane has a tab (`SideTabKeysTests`); without one Ctrl+Tab stays Avalonia's. In
a text box Ctrl+Tab and Ctrl+W are the text box's (it keeps its keys). Ctrl+W was free (no page, the palette or a dialog
uses it). Ctrl+B and Ctrl+Alt+B were free (no page, the palette, a dialog or a text box uses them). Ctrl+B also works
from a text box (it would only make text bold in a rich editor, and the filter boxes are plain); Ctrl+Alt+B stays the
text box's, because on some layouts (Hungarian, Polish) Ctrl+Alt is AltGr and AltGr+B types a character. Not checked: a
real keyboard on macOS, where Ctrl+Tab is the same and Cmd+W, Cmd+B would be the usual keys.

#### Page views

A page with more than one kind of view shows them as tabs where its title is (today Pipelines and Sprints; when a drop-down is used
instead: [Design system](design-system.md#rules)). The contract is `Shared/Panes/PageViews`: the page makes one from its
`PaneFocus`, a `show(index)` callback and the views' names (at most `PageViews.Max`, 3), returns it as `IPanePage.Views`
(null, the default, on every other page), binds it to `PageToolbar.Views`, and calls `Select(index)` whenever the view
changes for another reason (the setting at start, a palette command, `--action`). A tab's `Badge` is a short count or
text ("4 not sent"). `Choose` is what a click and Ctrl+1 to Ctrl+3 do: show the view, then `PaneFocus.FocusRows`, which
moves the keyboard focus to the list's selected row even when the list pane already had it (from a filter box), so the
list keys work at once; choosing the view already shown does the same. A click draws no focus ring (the tab's
`ClickCommand`); Ctrl+digit and Enter or Space on a tab do, and a held Ctrl+digit acts once.

**Enter and Space on a focused tab** go to the tab, not to the router, on a page's view tabs always and on a pane's
`TabBar` only while that tab is not the one shown: a clicked pane tab keeps the keyboard focus, and Enter there still
opens what is under the cursor. The side pane's item tabs are not covered by this rule. A detail pane's row of buttons and
an open menu have their own rule: [Detail pane pieces](design-system.md#detail-pane-pieces).

The keys are the router's (`PaneKeys.ViewFor`, `PaneKeyMap.ViewCount`, `KeyRouteKind.ChooseView`), not a kind's, so a
slice maps nothing. They pass text boxes, drop-downs and find boxes as Ctrl+B does (nothing else uses Ctrl with a
digit; the plain digits stay a pane's tabs). The palette and dialogs are outside the page, so the keys never reach a
page under them, and they do nothing while a pane is in full page. No footer hint names them: each tab's tooltip does.
Tests: `PageViewsTests`, `PageViewTabsTests`, `PipelinesViewTests`.

What must change together for a page that gets views: its `PageViews` and `IPanePage.Views`, `PageToolbar.Views` in its
view, `Select` where the view changes, the palette commands' `Shortcut`, its guide and those tests.

In a narrow window (see [Side pane](#side-pane)) the keys route exactly as in a wide one (`PaneKeysTests` checks every
router key against the wide table), except Ctrl+W in the list or the detail pane, whose notice names the selection's
tab, and Ctrl+Tab, which goes round the strip with the selection's tab first. What changes is what the stage shows: the
focus decides it, so h, Esc, F6 or Enter onto the detail pane shows the selection's tab, and l, F6 or Ctrl+Tab onto the
side pane shows the item tab.

**Link cursor** (`LinkCursor`, `IPaneLinks`, `CursorItem`): the detail pane's openable links, walked by j/k while it
has the focus, opened beside by Enter and in the browser by Shift+Enter; a click on one moves the cursor there and opens
it (Ctrl+click: the browser). Every pane has one (see [Side pane](#side-pane)): a pull request's checks that link
(a run, a page), then its linked work items, on its Overview tab (`PullRequestDetailViewModel.OverviewCursor`, `PaneLinks`), its threads on Comments, its files on Files and its
commits on Commits (`CommitCursor`);
a work item's parent, then its children (`WorkItemDetailViewModel.Links`); a run's pull request, then each stage's waiting approval and
its jobs (`PipelineRunDetailViewModel.Jobs`); an approval's run and newer run (`ApprovalDetailViewModel.Links`). A new
selection puts the cursor on none, a reload of the same one keeps it. A pane without links gives the notice. The cursor
row has the class `link-cursor` (`Surface.Selected`).

**The focus mark**: `PaneFrame` draws a 1 px frame (2 px on top, `Size.PaneFrame`) in `FocusRing` round the focused
pane, over its content; in the other panes the selected row and the link cursor turn neutral
(`Surface.Selected.Inactive`, styles in `Theme.axaml`). The footer (`PaneFooter`, one control for every pane page,
see [Side pane](#side-pane)) starts with a `PaneChip` ("Detail · !4821": the pane and what the keys act on,
`IPanePage.SubjectName`), then the focused pane's keys (list: J K move, Enter details; detail: J K links, Enter beside,
Shift+Enter browser, Esc list, or what the detail takes Esc for first: `PaneFooter.DetailEsc`, "stages" while a run's
job log is open), then O and the kind's keys; while the side pane has the focus the chip names its tab
("Side · Task 4150", `PaneFocus.SideSubject`) and the keys are J K links (not for a tab without a link cursor:
`IItemTab.HasLinkKeys`, false for a help topic), Enter beside, Ctrl+Tab next tab, Ctrl+W close
tab, Esc back (or the tab's `IItemTab.EscHint`), and the tab's own kind keys (`IItemTab.FooterKeys` through
`PaneFocus.SideKeys`: a run tab's R and F, a help topic's "Ctrl+C copy title"; none for the other kinds yet); then
Ctrl+B (not on a page without a list) and Ctrl+Alt+B with what they would do. `--action
focus:detail` / `focus:list` / `focus:side` set the focus (as Enter, Esc and l), `next-link` moves the focused pane's
link cursor (as j there), for screenshots.

**A page without a list** (Settings: `IPanePage.HasList` false, `PaneFocus.HasList`, `PaneKeyMap.NoList`): the side
pane opens beside it as beside a detail pane (the page is the detail pane's place: wide from
`PaneLimits.WideWithoutListFrom`, the stage below it), so a help topic sits beside Settings › Team profile. The page is the
"Page" pane (the chip says "Page · Settings"; `SettingsSubject` names the Settings tab shown, for the narrow strip). The
view calls `ListKeyboard.AttachPage(root, page, frame)` instead of `Attach`, and its footer and focus frame show only
while something is open beside (`SettingsViewModel.ShowsPanes`), so without a tab Settings looks and behaves as before.
On the page only the side pane's own keys are the router's (l, F6 and Shift+F6, Ctrl+Tab and its variants, Ctrl+W,
Ctrl+Alt+B), and only while something is open beside it (with nothing beside, no key is routed, Ctrl+Alt+B included);
every other key (j/k, the arrows, Enter, Esc, h, Ctrl+B, Ctrl+C, letters) stays the page's controls'. The palette shows
no list command on such a page and no view command at all while nothing is open beside it; with a tab it has "View:
focus the page" or "focus the side pane", and "hide / show the side pane". In
the side pane the keys are as in the table, and h, Esc and F6 go back to the page. The focus never goes to a list the
page does not have (`focus:list`, Ctrl+B and `hide-list` are refused), and the footer shows no list, link, Esc or Ctrl+B
hint on the page. `PageWithoutListKeysTests` and `HelpBesideTests` check it; `HelpBesideLayoutTests` lays it out.

**The keyboard focus around navigation** (`MainWindow`, its focus part): the router is attached to the page's own
view, so it only hears keys while the keyboard focus is inside the page. A page shown by a click on its rail button, by
Enter on it or by "Go to" in the palette used to leave the focus on the rail button or on the closed palette's box, and
on the first show nothing had it, so no router key did anything until a click in the page. The rules now:

- **After a navigation the user asked for** (`MainWindowViewModel.NavigateTo`: the rail, the palette, Ctrl+,, a button,
  a notification's click; `PageShown` with `ByUser`) and on the first show, `GiveFocusToPage` gives the page the focus
  when it is free: nothing has it (the window itself counts as nothing), what has it is gone or hidden, or it is on the
  rail. A page with panes: its focused pane (`PaneFocus.Focus(Focused)`: the selected row, else the list's frame; also
  while the list is still empty, and the keys work once the rows arrive). A page without (Connect), or without a list (Settings, unless the side pane has the focus): its first
  control that takes the focus, never its `PaneFrame` (Connect then focuses its organisation box itself;
  `SettingsPaneKeysTests` checks Settings with a help topic beside it). A text box, an open dialog and the
  side pane keep the focus.
- **After the app's own navigation** (`Show(..., byUser: false)`: the start, a connection change, a setting that took the
  shown page away) only a lost focus is picked up, never one on the rail; when the rail is built again (a page came or
  went) and the focused rail button went with it, the focus goes back to the rail (the same page's button, else the
  shown page's), so a user walking the rail with Up and Down stays there.
- **Focus ring or not**: a move no key started is made with `NavigationMethod.Pointer` (`GiveFocusToPage`'s
  `withoutRing`, `PaneFocus.Focus(pane, withoutRing)` and `MovedWithoutRing`, read by `ListKeyboard` and `SidePaneView`):
  after a click on the rail and whenever the app shows a page by itself (the start, `--view`, a connection or settings
  change), so a row or tab the user never touched shows no focus ring. After a key (Enter on the rail, the palette, a
  shortcut) the ring shows, and a Tab afterwards shows it as usual (`FocusReturnTests` checks Settings, home and Pull
  requests at start). Any key the page handles after that (j, k, the arrows, Enter, l) moves the focus the keyboard's way,
  so the ring shows from the first key on, not only after Tab. Whether a move shows the ring is read from the last input
  when the focus is given (`_pointerLast`), and a window that lost the activation forgets a click before it
  (`InputWentElsewhere`): what the user did in another app before Alt+Tab back is input this window never saw.
  When a virtualized row has no container yet, `ListKeyboard.FocusRow` scrolls to it and completes layout before
  giving the row focus.
- **The palette**: what had the focus when it opened is remembered; when it closes without a navigation (Esc, a command
  on the page) the focus goes back there if it is still shown (a filter box, Settings › Team profile's code box, a row, a rail
  button), else to the page as above. After "Go to" the navigation's rule applies.
- **A dialog** (`ActionOverlay`) gives the focus back to what had it when it opened; when that is gone or hidden (the
  palette's box, for an action the palette started) or was nothing, its `FocusFallback` does it as after the palette.
- **A held Enter**: Enter held through the user's navigation (on the rail, in the palette) repeats; the repeats are
  swallowed until it is released (another key, a click or leaving the window ends it too), so they never reach the new
  page's router (Enter there would move to the detail pane).
- **The rail**: Tab and Shift+Tab reach it, Up and Down (Home, End) move between its buttons, Enter opens the page. No
  key jumps to it.
- **Other chrome**: the toolbar's Refresh and the filter row are inside the list's `PaneFrame`, so the router hears their
  keys (Enter there is the router's: it focuses the detail pane); the side pane's tab strip routes its own keys
  (`SidePaneView`): Enter and Space on an item tab that is not shown show it, on the shown one they stay the pane's (as on
  a pane's section tabs), and on "+N" they open its menu (`ListKeyboard.PressesTab`, `SidePaneTabKeysTests`); the footer has nothing that takes the focus.

`NavigationKeysTests` (headless) checks each pane page by rail click, palette and Enter on the rail, from Settings and
from the page itself, the first show, a palette command and Esc in the palette, and the rail's keys.
`FocusReturnTests` checks a dialog the palette started (Confirm and Cancel), Esc in the palette back to a filter box and
to the profile's code box, no focus ring after a click and one after Enter, a page the app shows by itself, a page
without panes after the palette, a held Enter, and a first page still loading.

What must change together: a router key: `PaneKeys.Route` (and its doc comment), the table above, `PaneKeysTests`
(its `_routerKeys`), the footer (`PaneFooter`'s theme in `Controls.axaml`, `PaneFooterHints`, `PaneFooterGiveWay`). A new kind on a page: its `XxxKeyboard.Kind`, `MyWorkKeyboard.Kinds` (or
the page's map), and `PaneFocusTests`. A new link list in a detail pane: a `LinkCursor` on its view model, the page's
`IPanePage.Links`, a `link-cursor` class on its rows, and a test.

### Side pane

The items a pane refers to (a linked work item, a mention, a run) open beside the page instead of in the browser.

The page detail and remote item tabs share the same detail views and show **Updated HH:mm** for the most recent
successful fetch applied to the item. The tooltip includes the local date and explains that independently loaded
sections can have different fetch times. List-backed items inherit the source's fetch time. Selecting an item, opening
a local Help topic, and retrying a failed read do not create a new fetch time.

**Items by id** (`Shared/Items/`, no Avalonia types):

- `ItemRef(Kind, Id)`: one item, written `kind:id` (`ToString`, `TryParse`). Kinds and ids, each registered by its
  slice: `pullrequest` (`PullRequestsFeature.ItemKind`: the pull request id, unique in the project; `4821` or `!4821`),
  `workitem` (`WorkItemsFeature.ItemKind`: the work item id, unique in the organisation; `4102` or `#4102`),
  `pipelinerun` (`PipelinesFeature.RunItemKind`: the build id, `9117`, not the run name), `approval`
  (`PipelinesFeature.ApprovalItemKind`: the approval's GUID) and `help` (`HelpFeature.ItemKind`: a help topic's id,
  `deploy-targets`, or `index`; see [Help topics](help.md#help-topics)). An id belongs to the connection it was read on;
  a help topic belongs to none.
- `IItemTab` (`INotifyPropertyChanged`, `IDisposable`): `Ref`, `Name` ("!4760", "Task 4150", "web Deploy
  release-20261214.3", "Deploy to Prod of …"; a placeholder until loaded), `ShortLabel` (the id as people write it),
  `Title`, `IconKey` and `IconColour` (a work item's type colour), `Status` (a dot: the checks of a pull request, a
  run's state, an approval's), `IsLoading`, `ErrorText` (the tab's error line: "Could not load !4760: …", the
  `AdoApiException`'s safe message), `LoadedAt`, `Content` (the slice's own detail view model: `PullRequestDetailViewModel`,
  `WorkItemDetailViewModel`, `PipelineRunDetailViewModel`, `ApprovalDetailViewModel`, so the slice's detail view draws
  it), `Loaded` (a task for tests), `OnShown()`, `OnHidden()` and `Refresh()`.
- **Reads only when shown**: a tab reads nothing when it is built. `OnShown()` reads the item when it was never read or
  was read `ItemTabs.StaleAfter` (1 minute) ago or more; `Refresh()` reads it now. `OnHidden()` (another tab shown, the
  side pane hidden with Ctrl+B, a page without the side pane shown: `SidePaneViewModel.OnHidden`, called by the window)
  ends what `OnShown()` started: `ItemTab.IsShown` and `ShownChanged`. What the shown tab does after that is **Keeping up**, below.
- **A list's row first**: every read takes the row from the slice's running list when one holds it
  (`ConnectionShared<T>.Peek(connection)`, the lists' static `Peek`: no lease, so opening a tab never starts a list; which
  lists those are is in one place per slice, `RunningPullRequests.Of` and `RunningWorkItems.Of`),
  else reads the item by id. `ItemTab<TData>` is the shared base (`ReadAsync`, `Apply`).
- **The content's host**: each detail view model now takes a small interface instead of its lists class
  (`IPullRequestDetailHost`, `IWorkItemDetailHost`, `IPipelineDetailHost`); the lists implement it as before, and a tab
  implements it for one item, so its actions refresh the tab (and the list, when one runs).
- `INavigator.OpenBeside(ItemRef)` gives the tab, or null with a notice in the footer (`PaneFocus.Notice`): "Cannot
  open wikipage:12: no page knows that kind of item.", "… not connected to Azure DevOps.", "… 'abc' is not a work item
  id.". The tab opens in the side pane (below). **The one exception to "not connected"**: a kind registered with
  `ItemKindDefinition.IsLocal` (the app's own item, read from the app itself, never from Azure DevOps) opens without a
  connection, and its tabs stay open when the connection changes. Only `help` sets it; `HelpBesideTests` checks that
  every other kind is still refused without a connection and closed on a connection change. A new local kind needs a
  decision in review.
- What the side pane asks of a tab: `WhenIdleAsync()` (its content loaded, for screenshots), `Links` (the
  content's link cursor, j/k and Enter in the side pane) and `StartAction(name)` (the content's actions, keys and the
  palette while the side pane has the focus), each from the slice's detail view model.

Requests, each item in no list of mine (a running list's row costs nothing of its own; its pane then loads what it
loads for a selected row), all in `RequestCountTests` and `ItemTabsTests`:

| Kind | By id | Pane (first show) | Refresh |
|---|---|---|---|
| Pull request | 4: `GET {project}/_apis/git/pullrequests/{id}`, then its threads, statuses and policy evaluations (`LoadPullRequests.ByIdAsync`) | work item links (1, plus a batch when any) | 4 + links (the threads the read brought are shown, not read again) |
| Work item | 1 `workitemsbatch` and its type's states and type, unless read in the last day (`LinkedWorkItems.LoadWithStatesAsync`): 3, then 1; plus its parent when no running list holds it: 1 batch, and its type's states and type the first time (Task 4150: 6) | 2: its texts and relations, its comments (see [The pane](work-items-sprints.md#work-items) under [Work items](work-items-sprints.md#work-items)) | 1, plus 1 for the parent |
| Pipeline run | 1: `GET {project}/_apis/build/builds?buildIds={id}` | its timeline (1) | 2 |
| Deploy approval | 6: the approval with steps and permissions (`ApprovalsClient.GetWithPermissionsAsync`), its run, the pipeline's newer runs, the timeline, the check suite and its configuration (`LoadApprovals.ByIdAsync`) | none | 6 |

#### Keeping up

The tab the side pane shows reads its item again while the item can still change (`ItemTab.KeepUp`, `CanChange`), on the
lists' beat (`ItemTab.Beat`, one minute) and by `SyncSchedule`'s rules: nothing while the window cannot be seen (no
tab is a notification lease), not before a `Retry-After`, four times as slow while the rate limit is nearly used up.
Only the shown tab: not the others, not with the side pane hidden or another page without one, and nothing while an
action is being confirmed or sent (`ActionPipeline.IsBusy`, which covers a comment being written). A poll is quiet
(`SelectionLoad.StartQuiet`): no loading line, what is shown stays, and a failure is one error line that ends "Shown as
read at HH:mm." and does not blink. It is applied as a list refresh is, so the selection, scroll place, section tab, open
diff and typed text stay.

| Shown tab | Requests a minute | Not polled once |
|---|---|---|
| Pull request, no shown list holds it | 4: the pull request, threads, statuses, evaluations (5 with a priority label and no labels in the answer). Linked work items, mentions and people are not read; commits and files only when the source branch moved; tracked threads (1) only when the threads changed | completed or abandoned |
| Pull request a shown list holds | 0: the list's row | |
| Pull request, its merge queue or a newer run (see [Checks](pull-request-checks.md#a-newer-run-than-the-checks)) | +1: the merge ref's runs | |
| Work item | 1, plus 1 for a parent no list holds; 0 when a shown list holds it | never (a closed item can be edited) |
| Pipeline run | 2: the run and its timeline (an open running job's 30 s follow reads the timeline instead); 0 when a shown list holds it | finished |
| Deploy approval | the approval's read by id, less the timelines of runs that have finished (read once) | answered or timed out |
| Help | 0 | |

**An older row never replaces a newer one** (`ItemTab.Newest`, `IsCurrent`): of the lists that hold the item the tab takes
the newest of those that are shown, else the newest of the others, and only when it is not older than what is shown (a
read by id after a write, say). When the shown list's row is older, the poll waits for the list's next read, and reads by
id once the list has not been read for two minutes. A list's row of a pull request brings its threads too, so a new
comment shows with it. A run that has just finished keeps its stages until its timeline is read. A poll of an approval
reuses the timelines of finished runs only as long as the run's finish time is the same, and never keeps a failed read;
F5 reads them all.

**What a list has seen is used at once** (`ListSightings`, held in the connection's `Memory`; the run and pull request
lists report on every apply):

- A run of the shown pull request that a list shows as new, started or finished makes the tab read by id then, once per
  change. A hidden tab reads when it is next shown.
- A shown run tab whose run a list shows in another state reads then, also a finished one whose failed jobs were rerun
  (the same id runs again).
- An answer older than the one held is dropped, and nothing is read while an action is confirmed or sent, or before a
  `Retry-After` has passed: the next beat reads it.
- A hidden pull request or run tab takes its dot and title from a newer list row, with no request. Work item and
  approval tabs do not.

**The updated time** is that of the item's own state: tests, coverage, threads, commits, files, linked items, texts and
comments do not move it, and a pull request row whose checks are kept from an earlier read keeps that read's time. A
running run's "running for" stops counting at its read once the read is over two minutes old.

Fixtures (none of them in a list of mine): pull request !4760 (Ivo Sample's, completed, on docs-site), work item 4150
(Robin Sample's task under story 4110, in `workitems/batch.json`), run 9132 (`pipelines/runs-9132.json`) and approval
a132 (`pipelines/checks-c132.json`).

What must change together: a new kind: its `ItemTab<T>` in the slice, its `AddItemKind` line, the kind's key in the
list above, its fixtures, `ItemTabsTests` (from a list's row with no request of its own, by id, an error, refresh when
shown, dispose) and `RequestCountTests`. A change to `IItemTab` or `ItemTab<T>`: every slice's tab and `OpenBesideTests`.

**The side pane in wide mode** (`Shared/Items/SidePaneViewModel`, `Shell/SidePane/SidePaneView`,
`Shared/Panes/PaneLayout`, `Shared/Design/Controls/ItemTab` and `ItemTabStrip`):

- **One per window** (`MainWindowViewModel.SidePane`, no Avalonia types; `PaneFocus.Side` is it as an `ISidePane`):
  `Tabs` in order and the `Active` one. One item is one tab: opening an open item shows its tab (the new one is
  disposed). A new tab goes right after the shown one while the side pane has the focus, else at the end. At most
  `MaxTabs` (8): opening a ninth closes the tab shown least recently (never the shown one) and says so in the footer
  ("Closed Task 4150: at most 8 tabs stay open beside, so the one shown least recently went."). Close (the tab's ×, a
  middle click, Delete on the tab, Ctrl+W) shows the right neighbour, else the left; the tab's right-click menu has Close,
  Close others and Close all. A closed tab is disposed (its read stops). The last tab closed gives the focus back where
  it came from (the detail pane while something is selected, else the list).
- **Kept across pages**: the tabs stay while another page is shown; the side pane shows only on a page that implements
  `IPanePage` (`ShowsSidePane`; home, Pull requests, Sprints, Releases, Pipelines and Deployments, and Settings, a page
without a list: see [Pane focus and keys](#pane-focus-and-keys)). Showing a tab, or the page again, calls the tab's `OnShown()`, so
  an item read a minute ago or more is read again (**Items by id**); nothing polls. A connection change closes every tab
  but those of a local kind (`ResetConnectionPages`, `SidePaneViewModel.CloseAll(keep)`).
- **Focus**: opening an item focuses the side pane (on a pane page; `--action` on another page only opens it); a click
  in the side pane or on a tab focuses it. Its `PaneFrame` draws the focus frame, the shown tab's 2 px bar turns
  `Accent` (`Border.Strong` while another pane has the focus) and the footer's chip names the tab.
- **Content**: the slice's own detail view, found through the window's view map (`AddView<PullRequestDetailViewModel>`,
  `WorkItemDetailViewModel`, `PipelineRunDetailViewModel`, `ApprovalDetailViewModel`, each registered by its slice), so a
  pull request in the side pane is the Pull requests page's pane: its tabs, votes and keys (1–4 switch its section tabs
  while the side pane has the focus). At 440 px the vote buttons wrap onto three rows and the four section tabs fit.
  "Loading Task 4150…" while a tab is first read, and its `ErrorText` in an `ErrorBanner`.
- **Layout** (`PaneLayout.Compute`, a tested rule, applied by `MainWindow`): three columns (list, detail, side) when the
  page area is at least `PaneLimits.WideFrom` (1248 px: list 360 + detail 480 + side 400 + two 4 px dividers; a 1296 px
  window with the 48 px rail). The side pane keeps its saved width (`sidePaneWidth` in settings, `Size.SidePane` 440 by
  default, at least `Size.SidePane.Min` 400); the list gives way first (down to `Size.ListPane.Min`), then the side pane;
  the detail pane never goes under `Size.DetailPane.Min` (480). The second divider drags and saves `sidePaneWidth`
  (`Shared/Settings/SidePaneWidth`). Below 1248 px the layout is narrow (**Narrow mode**, below).
- **The strip** (`ItemTabStrip`, `ItemTabStripLayout.Compute`, a tested rule): tabs share the width, each up to
  `Size.ItemTab.Max` (220); while each gets `Size.ItemTab.Min` (160) they are full (icon, id, state dot, title, ×); else
  the shown one stays full and the others are compact (`Size.ItemTab.Compact`, 88: icon, id and state, no close button); else
  as many compact tabs as fit, the shown one always among them, and a "+N" button (`Size.ItemTab.Overflow`) whose menu
  lists the hidden tabs. At 440 px: up to 2 full, 4 with compact, 8 with "+5". Left and Right move between the tabs.
- `--action open-beside:<kind>:<id>` opens an item beside (several, in order: `open-beside:workitem:4150,open-beside:
  pullrequest:4760`) and `focus:side` focuses the side pane; `--screenshot` waits for the shown tab's content
  (`IItemTab.WhenIdleAsync`).
- Links from a pane open beside: **The links that open beside**, below.

**Narrow mode** (a page area below `PaneLimits.WideFrom`, 1248 px, down to the window's minimum,
`Size.Window.MinWidth` 900; `PaneMode.Narrow`):

- **Two columns**: the list and the **stage**, the detail pane's place. `PaneLayout.Compute` gives both: the list by the
  same rule as without a side pane (its saved `listPaneWidth`, giving way so the stage keeps `Size.DetailPane.Min`, never
  under `Size.ListPane.Min`), the stage the rest (`Side` equals `Detail`). The saved `sidePaneWidth` is not read nor
  changed, so widening the window gives back the three columns as they were. At 900 px: list 368, stage 480. Without an
  item tab the page is two columns as always.
- **The strip over the stage** (`SidePaneViewModel.StripTabs`): with an item tab, the side pane's strip is drawn over
  the top of the stage, and its **first tab is the list's selection** (`SidePaneViewModel.Selection`, a `SelectionTab`):
  named and drawn from the selected row (`IPaneSubject`: every pane page's row view model: pull request, work item, run, approval, deploy target, release version; a page gives it as
  `IPanePage.Subject`), following the selection and its data, "None · Nothing selected" without one. It is pinned (no
  close button: `ItemTab.IsPinned`, `:pinned`, shown in the gallery), not focusable (Left and Right walk the item tabs), and never
  counted in `MaxTabs` (8 item tabs and the selection's: 9 on the strip). Without item tabs there is no strip.
- **The focus decides what the stage shows** (`ShowsSelection`: narrow, a tab, and the side pane without the focus):
  while the list or the detail pane has the focus, the selection's tab is shown and the page's own detail pane shows
  under the strip (its bar `Accent` while the detail pane has the focus); while the side pane has it, the active item
  tab is drawn over the detail pane. So j/k in the list move the selection with the selection's tab shown (the list
  keeps working, and its selection is what the stage shows), and nothing about a tab changes
  when the focus moves: the active item tab stays active behind the selection's. A click on the selection's tab focuses
  the detail pane (the list when nothing is selected); a click on an item tab or in it focuses the side pane.
- **Keys**: as in a wide window (see [Pane focus and keys](#pane-focus-and-keys)): l and F6 from the detail pane go to the item tab, h and Esc
  from it go back (the selection shows). Ctrl+Tab and Ctrl+Shift+Tab go round the strip, the selection's tab included
  (`SidePaneViewModel.MoveTab` returns the pane to focus: the detail pane on the selection's tab, the list when nothing
  is selected, else the side pane). Ctrl+W in the list or the detail pane is refused: "Ctrl+W does nothing on the
  selection's tab (!4821): it shows the list's selection and stays. Ctrl+Tab or l goes to Task 4150."
  (`SideKeyMap.Stage`); in the side pane it closes the item tab, as before.
- **Crossing the threshold** changes nothing but the drawing: the focus, the tabs and the active one stay
  (`SidePaneViewModel.IsStage`, set by `MainWindow.LayOut`; `SidePaneViewModelTests` and `NarrowLayoutTests`).
- **How the window draws it** (`MainWindow.LayOut`, `Shared/Design/PaneStage`): the side pane's view is placed over the
  page's column, right-aligned at the detail frame's width (the frame `ListKeyboard.Attach` marks with
  `PaneStage.IsDetail`, so every page gets it with no layout code of its own; a divider drag re-places it), only its
  strip while the selection's tab is shown, whole otherwise; the strip's height goes to the page area as
  `PaneStage.TopInset`, which moves the marked detail frame down by that much. Pages changed for this: each exposes its
  selected row as `IPanePage.Subject` (one property, raised with `SubjectName`) and each row view model implements
  `IPaneSubject`; no page has layout code of its own.
- `--width <px>` (900 to 3840) renders a screenshot at that window width (see [Fixture mode and app arguments](running-and-screenshots.md#fixture-mode-and-app-arguments)).
  `NarrowLayoutTests` lays the real window out at the named widths between 1600 and 900 px (see [Which tests to run](../../AGENTS.md#which-tests-to-run-and-when))
  with each kind as the selection and as an item tab: the mode switches at 1296 px (checked at 1295, 1296 and 1297), the strip covers the detail pane's place and sits above it, and no action button or section
  tab leaves its pane or lies over another.

What must change together: the tab rules: `SidePaneViewModel` and `SidePaneViewModelTests`; the columns: `PaneLayout`,
`PaneLayoutTests`, `MainWindow.axaml.cs` (`LayOut`), `PaneStage`, `NarrowLayoutTests` and the `Size.*Pane*` tokens;
the selection's tab: `IPaneSubject` (on every kind's row), `IPanePage.Subject` on every pane page, `SelectionTab` and
`SidePaneView.axaml`'s strip; the narrow keys: `PaneKeys.Route` (`SideKeyMap.Stage`), `SidePaneViewModel.MoveTab` and
`PaneKeysTests`; the strip: `ItemTabStripLayout`,
`ItemTabStripLayoutTests`, `ItemTabStripPanel` and the `Size.ItemTab.*` tokens; a new kind's view in the side pane: its
`AddView` line and `ItemKindDefinition.Keys`; a page that shows the side pane: `IPanePage` and its footer's side lines (`SprintsSidePaneTests` and `PipelinesSidePaneTests` check the Sprints and Pipelines pages).

#### An item in the main area

A side tab's item can take the page's list and detail area, and go back to the same place (`Shared/Items/MainItemViewModel`,
`SidePaneViewModel.Main`; `Shell/SidePane/MainItemView`). The page stays the page shown and the rail stays; its list is
only hidden. No page has code for it.

- **Ways in**: Shift+Z, the button after the tabs, a double click on a tab, its right-click menu, and the palette ("Side
  pane: open Task 4150 in the main area"). Every kind of item tab, the help topics too.
- **Beside it** stands what the detail pane showed: the page's selection (`SidePaneViewModel.Selection`) is the first tab
  and is shown. With nothing selected there is no such tab, and the next item tab is shown, or nothing beside. Links in the
  item open beside, as everywhere.
- **The bar** above the item: `‹ Sprints` with Esc, which names what going back shows (the page, or the item that had the
  main area before), and `Show in Pull requests` at the right.
- **Back** (`Back`: Esc when nothing nearer uses it, the bar, Shift+Z) puts back the order of the tabs, the one shown and
  the focus; the list, its row, the hidden list, the widths and the scroll places were never changed. Tabs opened meanwhile
  stay, after the others; closed ones stay closed. Moving another tab over adds a step: the item before becomes the first
  tab, and is shown.
- **Leaving** (`Leave`): the rail, the palette's pages, a page's own palette commands and "Show in …" go back through every
  step first, so a page always comes back in the normal layout. Nothing of it is saved.
- **Closing** the item (Ctrl+W, its tab's × in a narrow window) goes back one step and closes it. Closing an item that had
  the main area before takes its step away. Close others and Close all are about the tabs beside. A changed or lost
  connection leaves the main area and closes the tabs as always; a help topic stays, as a tab.
- **The cap**: the item counts in `MaxTabs` as it did beside, and is never the one closed for room.

**The selection's tab** follows the rules of the narrow window's, with these answers:

- j and k move links, in the item and in the selection beside. The list's selection cannot change while the list is
  hidden: moving an item over makes the row the user's own (`MoveSelection(0)`), so a refresh does not replace it.
- Ctrl+Tab goes round the strip with the selection's tab in it, and in a narrow window the item's own tab too.
- Ctrl+W on it is refused: it stays. Shift+Z on it goes back to the page.
- A list refresh updates it, and a row the refresh took away is kept as in the normal layout (`RowSelection.Kept`). When
  the page really has no selection any more its tab goes, and the first item tab is shown.

**Focus and keys**: to the router the item is the detail pane (`PaneKeyMap.BackTo`, `SidePaneViewModel.KeyMap`) and the
page's selection is the side pane (`SideKeyMap.IsSelection`), with the page's own keys (`PaneFocus.PageKeys`, set by
`ListKeyboard`). A page asks `PaneFocus.IsDetailFocused` for its own detail pane as before: it is true beside too.
`IsMainFocused` is the item. While an item has the main area the window shows the one footer under all the panes
(`MainFooter`), and the page's takes no room (`PaneStage.FooterHidden`); the page's own kind keys are not in it.

**Reads**: none. The tab, its content and its view are the same objects, moved (`ItemViews` keeps the views of the tabs
shown and of those a step back shows), and a tab that stays on screen is not shown again (`SidePaneViewModel.Arrange`). It
is read, kept up and refreshed as beside: F5 reads the item, the selection and the lists.

**"Show in …"** (`MainItemViewModel.ListPageOf`, `Shell/ItemListPages`): a page that lists a kind names it in
`PageDefinition.ListsKinds` and answers `IItemListPage.Lists` from the rows it shows, with its filters, and `SelectItem`.
Nothing is read to find out, so a page not opened since the start is not offered, nor one the connection leaves out
(`FeatureRegistry.IsAvailable`). Pull requests, Sprints (not the Plan view), Pipelines (the runs) and Deployments (the
approvals) answer; a help topic has no page.

**Layout** (`PaneLayout.Place`, a plain function; `MainWindow.LayOutMain`): the widths are those of a hidden list
(`PaneLayout.Compute` with `listHidden`), so it is wide from 932 px of window. Wide: the item in the page area, and in the
side column the side pane, or its strip with the page's detail pane under it. The page is moved there, not rebuilt. Narrow:
the strip over the page area, the item's tab first, and under it the item, the selection or the shown tab, by the focus.
Crossing the threshold changes only the drawing. A divider dragged meanwhile is not saved, and goes on the way back.

What must change together: `MainItemViewModel`, `SidePaneViewModel` (`Arrange`, `UpdateStrip`, `MoveTab`, `KeyMap`),
`MainItemViewModelTests` and `MainAreaTests`; the places: `PaneLayout.Place`, `PaneLayoutTests`, `MainWindow.LayOutMain`
and `MainAreaWindowTests`; the keys: `PaneKeys.Route`, `PaneKeysTests`, `PaneFooterHints`; a page that lists a kind:
`ListsKinds` and `IItemListPage`.

**The links that open beside** (`Shared/Items/IItemOpener`, `ItemLink`, `ItemLinkList`,
`Shared/Design/Controls/LinkButton`):

- **How a pane reaches the side pane**: `IItemOpener.OpenBeside(ItemRef)`, which the window implements
  (`INavigator : IItemOpener`; `PaneFocus.Opener` hands it to the pages). Each detail view model gets it through its host
  (`IPullRequestDetailHost.Opener`, `IWorkItemDetailHost.Opener`, `IPipelineDetailHost.Opener`, a default `null`): a
  page's panel wraps its lists in `XxxDetailHostWithOpener`, an item tab is its own host with the window's navigator, the
  Sprints board and the Pipelines page's panel take it. No pane references the shell. Without an opener (a pane built
  alone, as most tests do) a link opens in the browser as before (`ItemLinks.OpenAsync`).
- **A picker in the palette**: `IItemOpener.ShowChoices(prompt, choices)` (a default `false`: no window, nothing shown)
  opens the window's palette with only those `ItemChoice`s (title, detail, what to run) and the prompt as its placeholder
  (`PaletteViewModel.Open(commands, placeholder)`). Move to sprint's targets use it (see
  [Move to sprint](work-items-sprints.md#move-to-sprint)); a choice runs its action and closes the palette like any command.
- **Gestures**: a click and Enter (on the link cursor) open beside; Ctrl+click (Cmd on macOS) and Shift+Enter open the
  browser; O stays the selection's (or the tab's) own item in the browser. A link is a `LinkButton` (a `Button` that
  tells a Ctrl+click apart: `IsBrowserGesture`, `BrowserCommand`); a mention chip is one.
- **The links**, in each pane's reading order (its link cursor): the pull request pane: the checks that link, then the
  linked work items (Overview; see [Checks as links](pull-request-checks.md#where-a-check-leads)),
  and `#123` / `!123` chips in the description and comments (also in a diff's threads; click only, see below); commits
  open in the browser (a commit has no tab; see [Commits](pull-requests.md#the-pane)). The work item pane: its parent (`ItemLinkList` in its Parent line), then its child items, then (with deploy targets and versioning) the pull requests of its Environments section. The run pane: the
  pull request a pull request run validates (a "Pull request" section above the actions), then per stage the approval it
  waits for (under the stage, `StageSnapshot.WaitingApprovalId`: the in-progress `Checkpoint.Approval` record's id,
  cached since `CurrentStageVersion` 5), then its jobs as before. The approval pane: its run, then the newer run its
  warning names (a "Runs" section). A run pane's pull request and approval links open the run's results page on the
  browser gestures: the run does not name its repository, so the pull request's address cannot be built without a read.
- **Mentions are click only**: chips in Markdown are not on the link cursor (the cursor walks rows the pane lays out; a
  chip's place in rendered Markdown is MarkView's), so j/k on Comments still walk the threads. In an open diff or job log
  j/k move the line or step cursor as before, so links there (mention chips in a diff's threads) are clicks.
- **Which tab**: a link to the item the detail pane shows (the list's selection, `IPaneSubject.Ref`) focuses the detail
  pane and opens no tab; a link to an item already open shows its tab (`SidePaneViewModel.Open`). From a side tab, the
  new tab goes right after it and takes the focus; Esc goes back where the focus came from (`PaneFocus.SideReturn`, the
  pane the first link was followed from); the ninth tab closes the one shown least recently with its notice, and in a
  narrow window the opened item shows on the stage (the side pane has the focus). An unknown kind or an id that cannot
  be read is the notice or tab error of **Items by id**.
- **Closed pull requests** (read by id: the lists hold active ones only): `PullRequestSnapshot.State` from the read's
  own `status` (no request of its own); the header's first badge says "Completed" or "Abandoned", and votes, auto-complete
  (set and cancel), publish, mark as draft, a new comment, a comment on a line, reply, resolve and reactivate are off with
  the reason ("!4760 is completed; nothing more can be sent to it.", `PullRequestRules.Closed`). Open, copy and the
  diff still work; an abandoned one also has **Reactivate** (see **Abandoned** under
  [Pull requests](pull-requests.md#the-pane)). Whether Azure DevOps refuses each of those writes on a closed pull request is not documented; the app
  refuses them all, so nothing it cannot take back is sent to a closed review.
- **A work item opened by id** shows its sprint with its phase when a running list (mine on home, the team's on the
  Sprints page) knows the sprint (by iteration path; no request), else the sprint's name; and its parent's type, id and
  title when a running list holds the parent (no request), else one more `workitemsbatch` for the parent (plus its type's
  states and type the first time); a failed parent read leaves the parent by id. `TeamWorkItemLists.Peek` was added for it.
- **A pull request tab's refresh** hands the threads its read brought to the pane (`ReloadOutdated(threads)`), so a
  refresh is 4 + the work item links, not 4 + threads + links; with F5 the pane then reads neither the details nor the
  threads again (`DetailsReadSince`).
- **A work item's linked pull requests** are links only in its Environments section, which shows only with deploy
  targets and versioning (see [Environments of a work item](work-items-sprints.md#environments-of-a-work-item)); the relations come with the pane's own details read (see
  [The pane](work-items-sprints.md#work-items) under [Work items](work-items-sprints.md#work-items)). Not done: a list of a work item's linked pull requests without those profile sections.
- `--action open-link` opens the link under the focused pane's cursor as Enter does (after `focus:detail` and
  `next-link`), so a screenshot follows a chain of links: `select-run:9113,focus:detail,next-link,open-link` opens !4821
  beside, then `next-link,next-link,open-link` its second work item, and so on.

What later steps rely on: `IItemOpener` on every host and tab; every pane's `Links` (an `IPaneLinks`) in reading order;
`ItemLink` for a plain link row and `ItemLinkList` to draw a `LinkCursor` of them; `LinkButton.IsBrowserGesture` for a
click's browser gesture; `IPaneSubject.Ref` for the selection's item.

What must change together: a new link: the pane's cursor (in reading order), its row with `link-cursor` and a
`LinkButton` (Ctrl+click), its browser fallback, `LinksBesideTests` (the ref beside, the address in the browser, the
order) and, for a new control, `LinkClickTests`; the opener's path: `IItemOpener`, the hosts' `Opener` and their
`XxxDetailHostWithOpener`, the panels' and tabs' constructors and `MainWindowViewModel.Open`; a write on a pull request:
`PullRequestRules.Closed` at the start of its `Check`.

**The palette, the footer and hiding panes** (`Shell/ShellCommands`, `FeatureRegistry.
SubjectCommandSources`, `Shared/Design/Controls/PaneFooter`, `Shared/Panes/PaneFooterHints`, `PaneFocus.IsListHidden`
and `IsSideHidden`, `PaneLayout.Compute`'s two hidden flags):

- **Two subjects in the palette**: while a pane page shows a side pane tab, the palette lists the
  commands of the list's selection and of the shown tab, the focused pane's first. With both, each is named by its
  subject ("!4821: approve", "Task 4150: move to Active"; `ShellCommands.Named`: the subject replaces the kind
  before the first ": ", the detail says "selection" or "side pane", the old title stays findable as a keyword); with one,
  the slice's titles stay ("Pull request: approve"). A command acts on the subject it names, whatever pane has the focus:
  each comes from `AddSubjectCommands` given that subject's detail view model (`IPanePage.SubjectContent`, or the tab's
  `Content`), and starts on it. Its key shows only on the subject the keys reach now (the focused pane's). Nothing of the
  side pane is listed while it has no tab, is hidden, or on a page without panes. The page's own commands (views,
  scopes, filters) come from `AddPageCommands`, only on that page; the palette's selection commands no longer read the
  `IXxxPage` interfaces.
- **The order and the groups**: see [The palette's groups](#the-palettes-groups).
- **Open beside** in the palette: each subject's links that open an item by id (the panes' cursors: a pull request's
  linked work items, a work item's parent, a run's pull request and waiting approvals, an approval's runs) as "Pull
  request: open Task 4101 beside". An item by id or a pasted link: the palette's text mode (see [Palette text mode](#palette-text-mode)).
- **Side pane commands** ("Side pane: …", while it shows): next and previous tab (with more than one tab, or in a narrow
  window, the selection's tab counting), close the shown tab (named), close other tabs, close all tabs. **View
  commands** ("View: …", on a pane page): focus the list, the detail pane or the side pane (each where it shows and the
  focus is not), hide or show the list, hide or show the side pane (while it has a tab). Each shows its key.
- **One footer** (`PaneFooter`, a `ContentControl` across the page's whole width under its panes; its content is the
  kind's keys): the chip, then the focused pane's keys as in the table, Ctrl+B and Ctrl+Alt+B (named "hide list" or
  "show list"), and Ctrl+K at the right. It lays its hints out with `PriorityRowPanel`; they give way in this order
  (`PaneFooterGiveWay`): hide side, hide list, Shift+Enter browser, O open, the kind's keys, Ctrl+W, Ctrl+Tab, `/`
  filter, Enter, Ctrl+K, then show side and show list (a hidden pane's way back stays long), J K, Esc; the chip trims to
  `Size.FooterChip.Min` and never goes. `HidePanesWindowTests` checks the six pane pages (home, Pull requests, Sprints, Releases, Pipelines, Deployments) at 900 and 1440 px in each pane:
  one footer, a chip, no hint over another or out of the footer, and no pane over the footer. It used to sit in the list
  pane and was repeated in four views; it now spans the page so it stays when the list is hidden.
- **Hiding** (Ctrl+B the list, Ctrl+Alt+B the side pane; the palette; `--action hide-list`, `show-list`, `toggle-list`,
  `hide-side`, `show-side`, `toggle-side`): only hides. Nothing is disposed, closed, reloaded or read: the page, its rows,
  the detail pane's view model and the side pane's tabs and contents are the same objects after (`SidePaneStep6Tests`,
  `HidePanesWindowTests`). The flags are the window's (`PaneFocus`), kept across pages and not saved (a restart shows
  both). The side pane shown again calls the shown tab's `OnShown()`, so an item read a minute ago or more is read again
  (as on a page change). A hidden pane has no thin edge to click: the footer names the key that brings it
  back, and the palette has the command.
- **Layout**: `PaneLayout.Compute(..., listHidden, sideHidden)`. A hidden side pane lays out as with no tab. A hidden
  list gets 0 and its divider goes (`PaneStage.ListHidden`, which `ListPaneSplitter` reads); the detail pane takes its
  width, and with a side pane the layout is wide from `PaneLimits.WideWithoutListFrom` (884 px: detail 480 + side 400 +
  a divider) with the side pane at its saved width, narrow below (the stage over the whole page: at 900 px, 852). Both
  hidden: the detail pane alone. The saved widths are not changed, so showing a pane gives back the layout before.
- **Focus** (the table above; `PaneKeys.FocusAfterHide`, `PaneFocus.Focus` and `Follow` never rest on a hidden pane):
  hiding the focused list moves the focus to the detail pane (to the side pane when nothing is selected and it shows);
  hiding the focused side pane goes back where it came from, never into a hidden list. Showing a pane moves nothing.
  F6 and h/l skip hidden panes; Esc and h from the detail pane with the list hidden stay with a notice ("Esc does
  nothing here: the list is hidden. Ctrl+B shows it.", an open diff still closes first); l with the side pane hidden says
  "The side pane is hidden (Task 4150 stays open in it): Ctrl+Alt+B shows it."; Ctrl+Tab and opening an item beside show a
  hidden side pane (on the tab it showed, or the one opened). `focus:list` and `focus:side` are refused on a hidden pane;
  `focus:detail` works while the list is hidden.

What must change together: a subject command: the slice's `SubjectCommands` (its `AddSubjectCommands` line), the page's
`IPanePage.SubjectContent`, `ShellCommands.SubjectGroups` and `Named`, `SidePaneStep6Tests` and
`MyWorkViewModelTests`. The footer: `PaneFooter`, its theme in `Controls.axaml`, `PaneFooterHints`, `PaneFooterGiveWay`
(and its order above), the pages' kind keys, `PaneFooterHintsTests` and `HidePanesWindowTests`. Hiding: `PaneFocus`
(`SetListHidden`, `SetSideHidden`, `FocusAfterHide`), `PaneKeys.Route` (`ToggleList`, `ToggleSide`, the hidden rules),
`PaneLayout.Compute` and `PaneLayoutTests`, `MainWindow.LayOut`, `ListPaneSplitter`, `PaneStage.ListHidden`, the key
table, `PaneKeysTests`, `SidePaneStep6Tests` and `HidePanesWindowTests`.

`ITextClipboard` (`AppServices.Clipboard`) writes text to the clipboard: the window's (`TopLevelClipboard`), or in
fixture mode `ConsoleClipboard`, which keeps the text and prints "Fixture mode: would copy …" to stderr, so `--action
copy-id` shows what it would copy without touching the desktop's clipboard. Tests use `RecordingClipboard`.

**Copy** (every detail pane: pull request, work item, pipeline run, deploy approval): the header's facts are
`SelectableTextBlock`s with the same text classes (id, title, branches, commit ids, run name and `#id`, stage and
resource, people's names, and the ids in a pane's rows: linked work items, commits), so they can be selected and copied
as text. Ctrl+C copies the selected text when there is any (in the focused text, or in a `MarkdownView`); otherwise it
starts **Copy id** on the selected row, and Ctrl+Shift+C **Copy link** (`Shared/Actions/CopyActions`, names `copy-id`
and `copy-link`, the same on every slice so home starts them on whichever kind is selected; `ListKeyboard.CopyFor`).
In a text box Ctrl+C keeps its usual meaning. The id is copied as people write it in text: a pull request's or work
item's number (`4821`, `4102`), a run's build id (`9117`, which the run's address and the API take; the run name
`20261214.1` is selectable in the header), and for an approval its run's build id and link (the approval itself has no
page). The link is the one Open in browser opens. A copy sends nothing, so it is an `ActionRequest.Copy` (no
confirmation, `RequiresConfirmation = false`) whose toast says "Copied 4821" (or "Copied the link to !4821"); a
clipboard that cannot be written is reported as a failure. The palette has "<Kind>: copy id" and "copy link" while a
row is selected, and every list row has a right-click menu (`Shared/Design/RowContextMenu`, attached by
`ListKeyboard.Attach`: Copy id, Copy link, Open in browser, with their keys), which selects the row first.

Settings (`Shared/Settings/`) are `settings.json` in `%APPDATA%/DevOpsDeck` or
`~/Library/Application Support/DevOpsDeck`, written through `SettingsJsonContext`; they never hold a secret. The
snapshot cache `snapshots.db` sits next to it. Groups added later are optional, so an older file still reads (with
their defaults): `autoComplete` (`AutoCompleteDefaults`, read through `AppSettings.AutoCompleteOptions`),
`sprints` (`SprintsPageSettings`, read through `AppSettings.SprintsOptions`: the Sprints page's scope, Everyone or Mine)
and `pullRequestViews` (`PullRequestViewSettings`, read through `AppSettings.PullRequestViewOptions`: the saved pull request
views, each a name, a scope and the filters, and `lastView`, the view the Pull requests page showed last), and `pipelineRuns`
(`PipelineRunSettings`, read through `AppSettings.PipelineRunOptions`: the Pipelines page's scope, `everyone` or `mine`,
`windowDays`, 7, 30 or 90, and `hidden`, the hidden pipelines' ids per project; an older file reads 7 days and none);
also `diff` (see [Diff viewer](diff-viewer.md#how-the-diff-is-drawn) and [File tree](diff-viewer.md#file-tree)), `notifications` (see [Notifications](people-notifications.md#notifications)) and `window` (see "Tray and
background").

### The palette's groups

Every command has a `PaletteGroup` (kind, heading, fallback icon), given by `ShellCommands.Build`, one
method per group, in this order: **Undo** (a direct action's, `ActionPipeline.PendingUndos`), the **subjects**
("Selected: !4821 …" for the list's selection, "Side pane: Task 4150 …" for the shown tab, the focused pane's first),
**Recent**, **This page: …** (Refresh and the slice's `AddPageCommands`), **Go to**, **Panes** (side pane and view
commands), **App** (`AddCommands` and Exit). A new group of commands is one more method there and one
`PaletteGroupKind`; `BuildCommands` runs only when the palette opens, so nothing of it is before the first frame.
`PaletteLayout.Rows` (no Avalonia types) turns the commands, the typed words and the level into rows:

- **Just opened** (no words, first level): Undo; per subject at most three **main** actions, then "All actions on !4821…"
  when it has more; Recent, at most three; Go to, at most three of the pages not shown (the last visited first, then the
  rail's order), then "All pages…"; last, "All commands…". A group with no row is left out. This page, Panes and App show
  only while typing or under "All commands…".
- **Typing**: every match, grouped under headings, no limits; a word matches the row's text, the full title, the detail or
  the keywords, and what matched in the row's text is bold. Text mode's item results stay above (next section), and the
  search row last (see [Palette search](#palette-search)).
- **Levels**: a row ending in "…" (`PaletteCommand.Opens`) shows its group, or every group, in full, with the level's name
  as the placeholder; the search level (below) is one too. Escape goes back one level (`PaletteViewModel.Back`) and clears the typed text, and closes at the first. A picker
  (`ShowChoices`, `PaletteGroupKind.Choices`) has no heading and Escape closes it.
- **Rows**: icon, text (the title without the "Pull request: " or page prefix; the full title stays searchable), a quiet
  detail or age, the key. Headings are not selectable or clickable: Up and Down skip them and wrap. A row's accessible
  name starts with its group's heading. The list scrolls inside the card, which stops short of the window's bottom.
- **Main actions**: `ActionDescriptor.Main` (1 to 3, the order) or `PaletteCommand.QuickRank`, and only when the action
  can run now (`PaletteCommand.For(descriptor, canRun)`). Pull request: Approve, New comment, Set auto-complete (abandoned: Reactivate). Work
  item: move to the next state, Assign to me, Comment. Pipeline run: rerun failed jobs (or retry), Run new, Cancel.
  Deploy approval: Approve, Reject, Open. Pipeline: Run new, Open. Deploy target: Deploy, Redeploy, Roll back. Release:
  Open, Copy id, Copy link.
- **Icons**: `PaletteCommand.IconKey` (an action's `ActionDescriptor.Icon`, the same wherever it shows; a page's rail icon;
  an item's kind or type icon), else the group's icon, so no row is without one.
- **Recent** (`Shell/PaletteRecent`): the items opened beside, newest first, without duplicates, at most 20, in memory
  only: never written to disk or logged, cleared on a connection change but for the app's own items (help topics). An
  item is listed once its tab has read it, with that title (no request for the palette); one that failed is not listed.
  An item that is a subject now is left out, and so is one the typed text's result already shows.
- **One press of Enter acts once**: while the palette is open its repeats are ignored (`KeyRepeat`), and a press that
  closed it reaches nothing else until released (`MainWindow`); a press a second after the last is new, so a key-up the
  window never saw costs nothing.

`PaletteLayoutTests`, `PaletteGroupsTests` and `PaletteViewTests` check these.

### Palette text mode

The palette's text box also takes a pasted Azure DevOps link or a typed id (`Shell/PaletteItems`, `PaletteItemResult`,
`PaletteViewModel.Results`; the address parser is `Shared/Items/ItemAddresses`, the one the work item texts' links use too,
see [Work items](work-items-sprints.md#work-items)). What it shows, above the commands that match the same text:

- **A link of the connected organisation and project** (both address forms; every form handled and refused, each
  documented or assumed, is in [Quirks found](quirks.md#quirks-found) under **Item addresses**): one result, the item
  (a work item, pull request or run), which opens beside. A pull request address with `path=` opens that file's diff once
  the tab has read it, with `_a=files` its Files tab (the kind's `PartAction`: `open-file:<path>`, `tab:files`); a run
  address with `view=logs&j=…` opens the run, not the job (the job's id is a GUID and the run pane opens jobs by name).
  A commit, a pipeline (`definitionId`) or any other page of the organisation: one result that opens the address in the
  browser and says why. A link to **another project** of the organisation: the browser, the result naming the project
  ("In project Other Project, not Sample Project"), because every kind reads by id within the connected project (pull
  requests and runs under `{project}`, a work item's type states under `{project}`). A link to **another organisation or
  any other host** (a look-alike, `http`, another port, user info): "Not this connection's organisation: Enter opens it
  in the browser", decided by `AdoOrganization.Owns` (not widened); nothing is ever requested for it.
- **An id**: `#123` a work item, `!123` a pull request, `123` both (two results, the work item first), `run 123`
  (`run #123`, `run:123`) a pipeline run by its build id. A run by its build number text (`20261214.1`) is left out: the
  app has no read of a run by build number (`builds?buildNumber=` would be a new kind of request). Ids follow the
  mentions' rule (`ItemAddresses.IdOf`: 1 to 9 digits, above 0). Any other text only filters the commands.
- **The row**: the kind's icon (a work item's type icon in its colour once read), the id as written (`#4150`, then
  `Task 4150`), the title and the state with its dot once read, a quiet note trimmed with the title ("Work item · Enter
  opens beside" until read, "Not found", "No access", "Could not load: …", or the browser's reason), and "Shift+Enter
  browser" once the item's page is known.
- **Reads**: after a pause in typing of `PaletteItems.Debounce` (300 ms on `AppServices.Time`), each item result is read
  once through its kind's `Peek`: a running list's row when one holds it (no request), else **pull request 1**
  (`GET {project}/_apis/git/pullrequests/{id}`), **work item 1** `workitemsbatch` (plus its type's states and type the
  first time in a day, 3, kept for the tab's read after it; and the signed-in user's id once per connection when the
  connection does not know it, as every work item read asks), **run 1** (`builds?buildIds={id}`). A bare number reads
  both kinds (2 to 4). A keystroke before the pause stops the wait, so typing `!4760` reads once; an item read while the
  palette is open shows its answer again with no request (until the palette closes); closing stops a wait or a read in
  progress. Nothing blocks typing or the commands below. Enter then costs the kind's normal open (see the table of **Items by id**:
  the tab reads the item again by id, or takes a list's row). `PaletteTextModeTests` checks the counts and the pause.
- **Enter** opens the item beside (`INavigator.OpenBeside`, exactly as a link in a pane: the selection's own item
  focuses the detail pane, an open item shows its tab, the ninth closes the oldest) and closes the palette; on a browser
  result it opens the address in the browser. **Shift+Enter** (and Ctrl+click, Cmd+click on macOS) opens the item in
  the browser: the pasted address as given, or for a typed id its page once read (before, nothing happens and the
  palette stays). These are the router's and the links' gestures (Enter beside, Shift+Enter and Ctrl+click the
  browser); a command runs on both. An item read as not found or no access does nothing on Enter and the palette stays.
  **One rule, always beside**, also for an item in one of the page's lists: selecting it on its page would move the
  list's selection and the detail pane away from what the user was looking at, depend on which page is shown and on
  filters and groups hiding the row, and differ from what the same link does in a pane; beside keeps the page as it was,
  and an item that is the list's selection already focuses the detail pane.
- **Safety**: the text is never logged and never sent: only an id parsed from it goes out, in the kind's normal read on
  the organisation's own host (`PaletteTextModeTests` checks the log and the requests for a marker in a pasted address;
  `ItemAddressesTests` the refusals: look-alike hosts, user info, another organisation, `http`, another port, escaped
  slashes). Paste is the text box's own Ctrl+V after Ctrl+K: there is no window-wide paste handler.
- `--action palette:<text>` opens the palette and types the text (a comma ends it), `palette-enter` presses Enter,
  `palette-enter:browser` Shift+Enter (see [Fixture mode and app arguments](running-and-screenshots.md#fixture-mode-and-app-arguments));
  `--screenshot` waits for the results' reads. Fixtures: !4760, work item 4150 and run 9132 are found by id in no list;
  !4999, !4150 and run 9999 are not found (work item 4760 too: the batch file has no such item), !4998 answers 403.

### Palette search

While the text is neither a link nor an id (and there is a connection), the last row of the first level is
**Search Azure DevOps for "invoice"** (heading "Azure DevOps", `Icon.Search`). It is selected only when nothing else
matches. **Typing never sends anything**; Enter or a click on the row opens a second level with the text kept and reads
the sources at once (`Shell/PaletteSearch`, `PaletteSearchSource`; the three requests: **Search** in
[Quirks found](quirks.md#quirks-found), the token rule in [Azure DevOps client](platform.md#azure-devops-client)).

- **Three groups**, **Work items**, **Code**, **Wiki pages**, at most ten rows each, each with its own "Searching…",
  "No results" and error line (a refusal names the scope; a 404 from code says it may need the Code Search extension), so
  one failing does not hide the others. These lines and the headings are never the current row. A group whose total is
  above the matches received ends with "All … in the browser" (the web's search page); matches without a name get no row,
  and a group with none to show but a total above zero says "Found N, but none can be shown here", never "No results".
- **The current row**: the first result is made current only once every group above it has answered, so it never moves
  under the user. A current result stays current, by identity, as other groups answer. The rows are changed in place and
  the list does not virtualize (a `StackPanel`), so a row keeps its container and a press its release.
- **Long text**: one line of at most `PaletteSearch.MaxTextLength` (300) characters is sent. For more, the search row
  says "only its first 300 characters" and the level says so above the groups; the box keeps the whole text.
- **Connection change**: the palette closes and its search stops (`ResetConnectionPages`), so no row of the old
  connection is left to open.
- **Rows**: a work item with its type's icon (in the type's colour when a list or an earlier read knows it; no request
  for it), `#id title` and its state; a file with its [kind's icon](design-system.md#file-kind-icons) and name, then
  repository and path; a wiki page with its title and wiki. Result texts are plain: the highlight tags are stripped (`Shared/Items/SearchText`), never rendered.
- **Enter** opens a work item beside (ending a full-page diff first) and a file or wiki page in the browser, at an
  address built on the organisation's own host from the result's names (never a URL from the answer).
  **Shift+Enter** (Ctrl+click) is always the browser.
- **One press of Enter** searches and opens nothing: its repeats are ignored, also when the results arrive while it is
  down.
- **Text**: changing it in the level sends nothing; the groups give way to one new search row (a link or an empty box to
  a line saying so) and come back when the text is the searched one again. **Escape** goes back one level, stops the
  reads and, unlike the other levels, **keeps the text**, with the search row selected; a second Escape closes. A new
  search stops the one before and its late answers are dropped. Results are kept only while the palette is open.
- **Sources** are registered by slices (`ShellBuilder.AddSearchSource`): work items by `Features/WorkItems/WorkItemSearch`,
  code and wiki by `Features/Search/`; their order is the groups'.
- `--action palette-search:<text>` opens the level and searches (the screenshot waits). Fixtures (`fixtures/default/search/`):
  `invoice` finds all three, `retry` has code search refused, any other text finds nothing.

`PaletteSearchTests` (the requests, the groups, what opens where, cancelling), `PaletteViewTests` (one press of Enter),
`AdoHttpSearchTests` and `LogSafetyTests` check these. What must change together: a source: its slice's registration, its
client call in `SearchClient`, its fixture and these tests; the addresses: `Features/Search/SearchAddresses` and the
**Search** quirks.

What must change together: an address form: `ItemAddresses` and `ItemAddressesTests`, the table under **Item addresses**
in [Quirks found](quirks.md#quirks-found) and `WorkItemTextLinksTests` when it changes what a text link opens; a kind
the palette opens: its `ItemKindDefinition.Address`, `Peek` (a running list's row first) and `PaletteTextModeTests`; the
gestures: `PaletteView` (keys, Ctrl+click) and `PaletteViewTests` (headless: the row drawn, Shift+Enter and Enter as a
keyboard sends them), `PaletteViewModel.RunSelected`, and the key table above when the router's
gestures change.
