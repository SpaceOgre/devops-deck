# Running the app: fixture mode, arguments and screenshots

Fixture mode and its manifest, every app argument (the one full `--action` list), and the screenshot policy and commands.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first.

## Fixture mode and app arguments

`--fixtures <folder>` runs the app with no network and no token: every Azure DevOps request is answered from
`<folder>/manifest.json`, which names the connection the app starts with and maps method + path (relative to the
organisation, unescaped, without the query) to a response file. An unmapped request is printed to stderr and fails
with an error naming the path, so a missing fixture is never silent.

- `"method"` is GET when left out; give `"PUT"` or `"PATCH"` to answer a write. A write is answered with its file
  and changes nothing: the next read returns the same fixture, so the page looks as it did after a refresh.
- `"query"` (`name=value&name=value`, unescaped) is for requests that share a path and differ by query, such as
  the two pull request searches or one policy evaluation list per pull request. The entry whose parameters all
  appear in the request answers; with several, the one naming the most; an entry without a query matches any.
- `"body"` (a list of texts) makes an entry answer only a request whose body holds each of them (ordinal), and counts
  toward the most specific entry like a query parameter: the Deploy dialog's dry run (`"previewRun":true`) and the real
  run share a path. Without it the body is not matched: the body is read only on a path where some entry names one, so
  every other write matches as before. A body that no entry of its path accepts is unmapped and fails loudly; an entry
  without `"body"` on such a path would accept any body, so the runs paths give every entry one (the run itself
  `"templateParameters":`).
- `"method": "POST"` answers a query (WIQL, `workitemsbatch`); the body is not matched unless an entry names `"body"`, so one file answers every
  POST to a path (the work item client keeps only the ids it asked for, so the default fixture's one batch file
  answers both the items and the parents call).
- `"connection"` may carry `"mergeQueue"`, `"pullRequests"`, `"release"`
  (`releasingDays`, `freezeFallback`, `prodDay`), `"environments"`, `"deployments"` and `"versioning"`, as an imported
  profile would (in the form `ConnectionProfile` keeps: environments without the older fields). `fixtures/default`
  carries the same sections as `profiles/example.profile.json` (`DeploymentProfileTests` checks that they agree):
  Test, Prod (production) and Demo; orders-api on Test, Prod and Demo through orders-api Deploy (51) and an invented
  orders-api Redeploy (53), tagged runs, `when` deployApi; an "orders-api docs" target sharing orders-api's
  `deploy_test` with `rollback: false` and a `when` of two alternatives; web on Test, Prod and Demo through web Deploy
  (50), branch, untagged; search-indexer on Test and Prod through its own pipeline (search-indexer Deploy, 54,
  `appDeploys`, no redeploy), branch, untagged; pipeline 53's own parameter default; Deploy modes Release, Hotfix,
  Docs (with its own parts) and Trial (a branch: main, release/* or feature/*, to Test; its branches and commits are in
  `deployments/branches/`); versioning `v{major}.{minor}.{patch}` on orders-api.
- `"connection"` may also name `"profileFile"`, a profile file in the fixture folder (`fixtures/default/team.profile.json`,
  an exact copy of `profiles/example.profile.json`: `FixtureModeTests` checks both that and that its sections are the
  manifest's), whose text is kept with the seeded connection as an import keeps it, so Settings › Team profile starts with
  the example applied and Export writes it. `--no-profile` seeds the connection with no profile at all (no sections, no
  text), for Settings › Team profile's "no profile" state; pages that need a section (Deployments, Releases) are then absent.
- Paths starting with another organisation's name answer Connect: `fabrikam-other` works, `fabrikam-locked` refuses the
  token, `fabrikam-empty` has no projects.
- `"host"` makes an entry answer on another host, the identity service `vssps.dev.azure.com` (profile pictures); its path
  is relative to `/{organisation name}/` there. A request to a host or path with no entry is unmapped and fails loudly
  like any other (stderr and `Unmapped` name the host).
- `"after"` (a count) makes an entry answer after that many requests of its path (somebody else's change).
  `"echo": true` answers with the request's own body.
- `"delay"` (milliseconds) makes an entry answer only after that long, for a screenshot of a loading state: a screenshot
  waits at most `Screenshot.ReadyTimeout` (15 s) for its data, so an entry delayed longer is still on its way when it is
  taken. Only !4874 has one (30 s: task 4138's Pull requests section shows it "Reading…"). Only the app waits for it:
  tests turn it off (`FixtureHandler.HonoursDelays`; `FixtureModeTests`).
- A response file ending in `.png`, `.jpg`/`.jpeg` or `.gif` is served as its bytes with that image type (a pull
  request attachment), one ending in `.txt` as `text/plain` (a job log), one ending in `.blob` as its bytes with
  `application/octet-stream` (a file's content for the diff viewer; `.gitattributes` marks `*.blob` binary so line
  endings and byte order marks stay as written); any other file as JSON.
- `*` ends [an upload's path](images.md#fixtures-and---action).
- `"now"` (an ISO 8601 time) fixes the clock: fixture mode gives the app a `FixtureClock` (`Shell/Fixtures/`) that
  starts there and runs on at the real pace, used by the sync engine and `AppServices.Time`, so everything clock-driven
  (pull request ages, sprint phases, days left, work item ages, "Updated" times) looks the same whatever day the
  fixtures are used. Timers stay real. `fixtures/default` starts at 2026-12-14 09:30 UTC, where Sprint 22 is
  releasing, Sprint 23 in test and Sprint 24 in development. Without `"now"` the real clock is used. Tests use their
  own `FakeTimeProvider` on the same day.
- Profile pictures (see [Avatars](people-notifications.md#avatars)): every fixture person carries an invented subject descriptor
  (`aad.` and the base64 of an invented GUID `7b1d2e00-…-0000000000NN`, deliberately not the person's id; groups
  `vssgp.…`), and the manifest maps each one on the identity service (`"host": "vssps.dev.azure.com"`, path
  `_apis/graph/Subjects/{descriptor}/avatars`). `fixtures/default/avatars/` holds the Graph API's JSON for three invented
  faces (Alex Example, Noor Sample, Ivo Sample) and one auto-generated picture (Robin Sample: initials on a coloured
  square, `isAutoGenerated: true`), all drawn and written by `tools/fixtures/make_avatars.py` (the PNGs beside them are
  what the JSON carries); every other person maps to a 404 (`avatars/not-found.json`), so their initials show, and the
  Azure Pipelines Test Service has no descriptor (it asks nothing). Every descriptor is mapped (no wildcard), so an avatar request for one the fixtures do
  not know still fails loudly like any other; a new person in the fixtures needs a descriptor and a line.
  `fixtures/stress` maps its four people the same way (`make_stress.py`).
- `FixtureHandler.Requests` and `Unmapped` record every request for tests. The token goes to an in-memory store and the
settings and cache to a fresh temporary folder, deleted on exit. `fixtures/default/` is invented data and starts
the app connected. Agents use fixture mode, never a real organisation; see `.claude/skills/run/SKILL.md`.

| Argument | Effect |
|---|---|
| `--fixtures <folder>` | Fixture mode, as above. |
| `--view home\|pullrequests\|mergequeue\|sprints\|releases\|pipelines\|deployments\|wiki\|connect\|settings\|palette` | Opens that page (any registered page key that exists for the connection: `mergequeue` needs a profile with `mergeQueue` and its switch in Settings › Pages on, a page turned off there does not open; `deployments` needs a profile with deploy targets and `releases` one with `versioning`, see [Shell](shell-and-panes.md#shell); `palette`: home with the palette open). |
| `--action <name>[,<name>...]` | Once the page has loaded, starts those actions in order on its selection, each once the page is idle again (so `select-pull-request:4821,reply` finds the threads loaded; `comment:` text takes `\n` for a line break). The names, page by page: [Action names](#action-names), under this table. |
| `--no-profile` | With `--fixtures`: starts connected with no profile (the manifest's sections and `profileFile` left out), for Settings › Team profile's "no profile" state. |
| `--no-connection` | With `--fixtures`: starts without a connection, as on the first start: Connect shows. |
| `--now <time>` | With `--fixtures` only (an error otherwise: the real clock is never moved): the fixture clock starts at this ISO 8601 time (UTC unless it names an offset) instead of the manifest's `"now"`, to show the fixtures on another day (`--now 2026-12-24T09:30:00Z`: the Releases page's slipped Sprint 23). |
| `--theme dark\|light\|system` | Overrides the saved theme for this run. |
| `--screenshot <file.png>` | Renders the window at 1440 x 900 once the page has loaded, writes the PNG, exits. |
| `--width <px>` | With `--screenshot`: the window's width instead of 1440, from 900 (the window's minimum) to 3840; below 1296 a page with an item beside is in narrow mode (see [Side pane](shell-and-panes.md#side-pane)). |
| `--full-height` | With `--screenshot`: the content's full height. |
| `--startup-probe <file>` | Appends the ms from process start to the window's first drawn frame to `<file>` and exits once the UI thread is idle (see [Start-up path](platform.md#start-up-path)). |
| `--startup-stages <file>` | With `--startup-probe`: also appends the ms at which each start-up stage was reached, as `stage<tab>ms` lines ending with `--` (see [Start-up path](platform.md#start-up-path)). |
| `--unregister` | Windows: removes the notification registration (turns "Notify me" off, clears the app's toasts, deletes its HKCU keys and icon), prints what it removed and exits without a window (a GUI exe: in PowerShell `DevOpsDeck.exe --unregister | Out-Host` waits for it; see [Windows toasts](people-notifications.md#windows-toasts)). |
| `-ToastActivated` | What COM starts the exe with when a toast is clicked and the app is not running: starts as usual and opens the click's item once the first page has loaded; with an instance running (one that did not hold the click activator), receives the click and hands it over to that instance, then exits (see [Tray and background](people-notifications.md#tray-and-background)). Not typed by hand. |
| `--toast-check <step>` | The real check's steps (`tools/notifications/check.ps1`), with the check's own identity only; not for users. |
| `--instance-check <step>` | The single instance's real check (`tools/notifications/check-instance.ps1`: `serve <seconds>`, `claim`, `send show\|open <arguments>\|raw <text>`), with its own identity only; not for users. |
| `--install-update` | A new version takes the app's place ([The exchange](updates.md#the-exchange)). Not typed by hand. |
| `--timing-probe <file>` | With `--action`: times each action from its start to the page being idle and laid out at 1440 x 900, then when its code colours were done (if any) and the longest UI pause meanwhile (`name: N ms, code coloured at M ms, longest UI pause P ms`), then, on a page that can (`IMeasuredRefresh`: Pull requests), runs 5 refreshes and records each one's time and the longest UI pause during it (`refresh 1: N ms, longest UI pause M ms`, from a heartbeat on the UI thread); appends the lines to `<file>` and exits. A `memory` step (an action name only the probe knows) collects the garbage (compacting) and records `memory: heap N MB, private M MB`. For `fixtures/stress`: `--view pullrequests --action tab:comments,select-pull-request:5101,select-pull-request:5102`; for the diff viewer see [Diff viewer](diff-viewer.md#measuring). |
| `--gallery [composite\|rows\|details]` | The design system gallery (see [Gallery and screenshots](design-system.md#gallery-and-screenshots)); `rows`: only the sections slices add (the pull request and work item rows at three list widths); `details`: only the [detail pane pieces](design-system.md#detail-pane-pieces). |

### The code of the invented repositories

`fixtures/default/code/` and the manifest's block between its two `make_code.py` lines are written by `tools/fixtures/make_code.py`, for the
phone app: five repositories (one empty, one without a README), 200 branches, deep folders, names with spaces, `#`, `%` and `å`, a
submodule, a binary file and one of 3 MB. Of the branches only `main`, `develop` and `release/2.8` have files. The code
search answers `IsValid` with three hits: one with its line, one on another branch with only a place, one with neither.

### Another team's fixtures

`fixtures/other-team` (`make_other_team.py`) is **another team**: the project Billing Engine of the same organisation, with
its own types, states and levels, one sprint at a time and no profile; some names are equal on purpose. `OtherTeamTour`
lists every page, pane and dialog it has: a new one gets a stop there. `OtherTeamTests` checks that nothing it asks for is
missing, `OtherTeamWindowTests` that no error, empty box or word of the first team shows; the app's own words that still do
are its known list.

`fixtures/five-environments` (`make_five_environments.py`) is the same team **with a profile** of five environments with long
names, and apps on five, two and one of them: `OtherTeamTour.EnvironmentStops`, visited by both tests. It is `"basedOn"`
the other team's set: a connection and answers of its own come before that set's.

`fixtures/two-projects` is the default set with that team's project as a second one ([its projects](projects.md)):
`"moreProjects"` names the folder of each (`"from"`), whose connection is the project. Of its answers only its own are
taken, before the set's: under its name or id, and batch reads of work items whose first number starts as `"workItems"` says.
Every page but Settings has the [row that chooses the project](projects.md#the-project-a-page-shows).

`fixtures/slowed-down` is the default set while Azure DevOps holds requests back: one answer (the first check's) carries
the rate limit's headers (`"headers"` of an entry), so the footer says it ([Slowed down](rate-limits.md#slowed-down)).

`fixtures/runs-on-their-way` (`make_runs_on_their_way.py`) is the default set with four unfinished runs of a build-and-deploy
pipeline that the app did not start: a CI build and a pull request's, which go nowhere, one just queued with an empty
timeline, and one that two deploy modes fit ("may go to Prod").

`fixtures/run-again` (`make_run_again.py`) is the default set where v2.7.1's stage for Prod was run again and failed, and the
attempt before it cannot be read: [what runs there is not known](ways-to-deploy.md#a-stage-that-was-run-again). v2.7.0's for Demo
was too, and there it can: Demo still runs it.

### Action names

`--action` takes these names, each where its page or pane is shown. Each page has its own item.

- **A pull request (any pane that shows one)**: `approve`, `approve-suggestions`, `wait`, `reject`, `reset`,
  `autocomplete` (asking: `merge-strategy:squash|noFastForward|rebase|rebaseMerge`), `cancel-autocomplete`, `select-draft,publish`, `mark-draft`, `tab:overview|comments|files|commits` (or
  `tab:1` to `tab:4`), `new-comment`, `reply`, `edit-comment[:<thread>:<comment>]`, `edit-description`, `resolve-thread`, `reactivate-thread`, `expand-thread`, `reactivate` (an abandoned one),
  `tags[:<text>]` (the tag picker, text typed), `add-tag:<tag>`, `remove-tag:<tag>`, `create-tag:<tag>`
  (its dialog).
- **A work item**: `select-work-item,next-state`, `state:<name>`, `assign-to-me`, `tab:overview|discussion` (or `tab:1`,
  `tab:2`), `new-comment` (the comment dialog), `edit-comment:<id>` and `move-to-sprint` (the picker) or
  `move-to-sprint:<sprint name|backlog>` (that move: at once with no open child, else its dialog); the four tag names
  of a pull request, the same; `edit` ([its names](edit-work-item.md#fixtures-and---action)).
- **Sprints**: `view:sprints|backlog|plan` (the page's view, saved; the Plan view's names are listed under
  [Plan view](work-items-sprints.md#plan-view), and `plan-review` opens its review) and, in the Backlog view, `level:<name>`, `levels`, `show-finished` ([Levels](backlog-levels.md#choosing-a-level)), `backlog-group:<sprint
  name|backlog>` opens or closes that group, `move-up|move-down|move-top|move-bottom` moves the selected story in its
  group (sent; fixture mode only), `drop-line:<id>` shows the drop line above it (sends nothing), and
  `new-story` opens the new item form. There: `title:<text>`,
  `where:<backlog|sprint name>`, `place:top|bottom`, `parent:<id>`, `assignee:<name>`, `description:<text>`,
  `acceptance:<text>` (`\n` for a line break; no comma in a text), `review`, `back`, `check`; nothing creates it. A title
  with "Refused" shows the fixture's refused check. `expand-all` and `collapse-all` bulk fold the current Sprints or Backlog
  list, including Backlog groups. Selecting a hidden task by id opens its story.
- **A pipeline run**: `rerun-stage-failed:<stage>` and `rerun-stage:<stage>` (dialogs), `stage-menu:<stage>`,
  `stage-box-menu:<stage>`, `rerun-failed`, `cancel-run`, `open` and `run-new` (Run new's dialog; then `branch:<name>`,
  `variable:<name>=<value>` and `check` act on it).
- **Pipelines**: `run-pipeline:<id or name>` (Run new's dialog for that pipeline at its default branch; a deploy
  pipeline is refused).
- **Any page**: `go:<page>`; with several projects [`only-project:<all|1–4|id>`](projects.md#the-project-a-page-shows).
- **Home**: `select-other`, `select-pull-request:4809`, `select-failed-run,rerun-failed`,
  `select-running-run,cancel-run`, `select-rejected-run`, `select-failed-run,hide-run`, `show-hidden-runs`, `bring-back-run`, `select-superseded-approval,approve-deployment,comment:Checked
  the notes`, `select-approval,reject-deployment`.
- **Settings**: `disconnect`, `clear-cache`, `switch-organisation`, `tab:general`, `tab:pages`, `tab:notifications`, `tab:connection`, `tab:profile`, `tab:claude`, `tab:about`, `tab:localfolders` (then `local-find-clones`, `local-tick:<n>`,
  `local-editor:vscode|program`; see [Local folders](local-checkouts.md#--action-and-fixtures)), `claude-route:desktop|terminal|vscode`,
  `claude-template:pull-request|comment|failed-job|story|selection` (on the Claude page), `tab:token` (Connection), `sign-in:change`, `token:scopes`, `token:replace`, `project:change`, `project:add`, `token:check` (see [Settings › Connection](home-connect-settings.md#what-the-token-can-do)), `page:<key>:on|off|up|down|anyway|leave-out` and
  `block:<key>:on|off|up|down|anyway|leave-out` (Settings › Pages; a block of home), `check-access`, `start:<key>`, `reset-pages`, `close:exit|tray` (what
  the close button does), `notifications:on|off`, `technical-details:on|off`, `merge-queue-page:on|off` (only with a merge queue in the profile), `update:<state>` ([invented](updates.md#what-the-person-sees)), `test-notification` and
  `remove-notification-registration` (its dialog), and Settings › Team profile's `profile:edit:<section>` (`environments`,
  `versioning`, `merge-queue`, `pull-requests`, `deployments`; another section, such as `repositories`, opens the JSON
  view on its line), `profile:deployments:targets|deploy|redeploy`, `profile:deployments:app:<name>` and
  `profile:deployments:mode:<name>` (the Deployments form at that tab, app or deploy mode), `profile:pick:repository|field|pipeline|stage|deploy-pipeline|redeploy-pipeline|check` (opens that
  pick list on its form), `profile:json`, `profile:back`, `profile:start-empty`, `profile:apply`, `profile:discard`, `import-profile` (its file dialog),
  `profile:export` (in fixture mode to `exports/` in the temporary data folder), `profile:leave`,
  `profile:set:<path>=<text>` and `profile:remove:<path>` (change the draft literally:
  `profile:set:environments[0].name=`), `profile:rename-environment:<from>=<to>` (as typed in the Environments form: the
  targets, deploy modes and app deploys follow; see [Settings › Team profile](home-connect-settings.md#settings--team-profile)).
- **Connect**: `connect` (Next or Check it, never the last button), `connect:address:<text>`, `connect:step:1|2|3` (fixture
  mode: with the address typed, or `fabrikam-other`), `another-organisation`, `connect:way:azure-cli|token`, [`azure-cli:<state>`](azure-cli.md#fixtures) and `import-profile`.
- **Any page, dialog and pane**: `preview` in an open reply or comment dialog (Write/Preview, as Ctrl+Shift+P),
  [`add-image:<path>`](images.md#fixtures-and---action),
  `save-draft`, `publish-drafts`, `show-drafts` ([drafts](draft-comments.md#publishing)),
  `mention-suggest` (the list for the mark at the end of the text,
  so `reply,comment:Hi @ro,mention-suggest`), `mention-pick[:<name>]` (the selected row, or the one named, also `:#4101`)
  and `mention-search` (its search; `#retry` finds some),
  `open-details` (opens every Markdown `<details>` section shown), `person-card[:<name>]` (opens a
  person's card as a click would: the first person mention shown, or the mention of that name, else the avatar of that
  name outside a list row; `person-card:avatar:<name>` an avatar only, `person-card:unknown` an unknown user's mention;
  see [Person card](people-notifications.md#person-card)), `copy-id` and `copy-link` on any selected row (fixture mode
  prints what it would copy), `focus:detail`, `focus:list` and `focus:side` (the focused pane, as Enter, Esc and
  l), `hide-list`, `show-list`, `toggle-list`, `hide-side`, `show-side` and `toggle-side` (as Ctrl+B and
  Ctrl+Alt+B, see [Side pane](shell-and-panes.md#side-pane)), `open-in-main`,
  `back-from-main` and `show-in-list` (see [An item in the main area](main-area.md#an-item-in-the-main-area)),
  `open-palette` (the palette as it is then, for a
  screenshot), `palette:<text>` (opens the palette and types the text, as a paste does: a link or an id; a comma ends it;
  the screenshot waits for its results' reads), `palette-enter` and `palette-enter:browser` (Enter and Shift+Enter in the
  open palette; see [Palette text mode](shell-and-panes.md#palette-text-mode)), `palette-search:<text>` (opens the palette
  and searches Azure DevOps for the text, the second level; see [Palette search](shell-and-panes.md#palette-search)),
  `palette-level:actions`, `palette-level:pages`
  and `palette-level:all` (opens the palette at a second level: every action on the first subject, every page or every
  command; see [The palette's groups](shell-and-panes.md#the-palettes-groups)), `next-link` (the focused pane's link
  cursor, as j there), `open-link` (the link under it, beside, as Enter there), `open-beside:<kind>:<id>` (opens an item
  in the side pane, see [Side pane](shell-and-panes.md#side-pane); `open-beside:help:<topic>` a help topic or `open-beside:licences:licences`, each with or
  without a connection, on Settings beside the page: `--view settings --action tab:profile,open-beside:help:deploy-targets`,
  see [Help topics](help.md#help-topics)).
- **A selected pipeline run's job log** (home, the Pipelines page, a run's side pane tab while it has the focus):
  `open-job[:<job name>]` (its first failed job, else that one), `open-failed-job` (its first failed job, and nothing when
  none failed), `open-step:<step name or number>`, `close-log`, `refresh-log` (the job again: its timeline, then the shown
  step's log), `find[:<text>]`, `log-times:on|off` and
  `focus-log-steps` (F: between steps and log) (see [Job logs](run-logs-and-tests.md#job-logs)), and
  `show-tests` (closes the log and shows the Tests tab at its failed tests; see [Tests and coverage](run-logs-and-tests.md#tests)),
  and `tab:stages|tests|coverage` (or `tab:1` to `tab:3`: the run pane's tabs; see [Run pane tabs](pipelines.md#the-run-pane)),
  `choose-stage:<stage>` (clicks its [box](pipelines.md#which-stage-waits-for-which)), `coverage-open:<folder>` (opens that folder in the coverage tree) and `coverage-filter:<text>` (its filter
  box), each showing the Coverage tab (see [Tests and coverage](run-logs-and-tests.md#tests)).
- **The Pull requests page**: `view:<name>` (`view:all`, `view:Mine` or a saved view), `filter:<field>=<value>`
  (`repository`, `author`, `reviewer`, `target`, `tag`, `text`, `draft=only|no|any`, `flagged=yes|no`, `abandoned=yes|no` (the
  Abandoned group, see [Pull requests](pull-requests.md#abandoned-pull-requests)); an empty value
  removes it),
  `clear-filters`, `show-filters`, `save-view[:name]`, `rename-view`, `delete-view` and `confirm-view-dialog`.
- **The Merge queue page**: `select-pull-request:<id>`, `make-priority` and `remove-priority` (their dialogs),
  `open-queue-run` (the last queue run, in the browser; see [Merge queue](merge-queue.md#merge-queue)),
  `queue:<repository> -> <branch>` (or `→`; that queue alone, saved as the choice) and `queue:all`,
  `forget-queue:<repository> -> <branch>` (an empty queue's Forget), `filter:<text>` (or `filter:text=<text>`) and
  `clear-filters`, and the pull request pane's own actions.
- **The Sprints page**: `scope:everyone|mine`, `filter:<field>=<value>` (`sprint`, `assignee` (`Unassigned` for none),
  `type`, `state`, `text`; an empty value removes it), `clear-filters`, `show-filters` and `select-work-item[:id]`.
- **The Releases page** ([new tag](tags.md#fixtures)): `select-version[:<name>]` (the first row, or that version:
  `select-version:v2.8.0`), `show-earlier-sprint` and `show-later-sprint` (one sprint more;
  false when there is none), then `open`, `copy-id` and `copy-link`.
- **The Pipelines page**: `select-run:<id>`, `select-failed-run`, `scope:mine` or `scope:everyone`, `window:7|30|90`,
  `hide-pipeline:<name or id>`, `show-pipeline:<name or id>`, `hide-selected-pipeline`, `show-all-pipelines`,
  `pick-pipelines`, `show-more`, `filter:<field>=<value>` (`pipeline` (only that one, in
  memory), `branch`, `requested-by`, `result=succeeded|failed|cancelled|partially-succeeded|running|waiting`,
  `reason=manual|ci|pull-request|schedule`, `text`), `clear-filters` and `show-filters`.
  `view:pipelines` and `view:runs` switch; in Pipelines: `select-pipeline:<id>`,
  `filter:text=<text>`, `clear-filters`, `run-pipeline:<id>` (selects it and opens Run new), `pipeline-run-new`, `open` and
  `copy-id`/`copy-link`. In `view:library`: `select-group:<id>`, `select-variable:<name>`, `filter:text=<text>`,
  `copy-value`, `copy-lines`, `edit` ([its names](library.md#fixtures-and-tests)).
- **The Deployments page**: `select-target[:<app>/<environment>]` (the first target, or that one), `select-approval`,
  `show-new-items`, `select-superseded-approval`, `show-other-approvals`, `hide-other-approvals`, `select-other-approval[:<n>]` (opens
  "Waiting for others" and selects its first or nth row; then `approve-deployment` or `reject-deployment`),
  `filter:<text>` (or `filter:text=<text>`; empty removes it), `clear-filters`, then the
  target's `open`, `copy-id` and `copy-link`, and `deploy`, `redeploy` and `roll-back` (their dialogs), then in the open
  dialog `mode:<name>`, `version:<tag>`, `branch:<name>`, `find-branch:<text>` (the branch list open), `source:<run id>`, `run:<run id>`, `part:<parameter>=on|off`, `check` (the dry
  run) and `type-name:<text>` (see [Deploy, Redeploy and Roll
  back](deployments-releases.md#deploy-redeploy-and-roll-back)).
- **The Wiki page**: [Wiki](wiki.md#fixtures-and---action).
- **Opening in an editor** (any pull request pane; nothing is started in fixture mode): `open-in-editor`,
  `open-folder-in-editor`, `link-folder`, and with the "Link a folder" dialog open `link-folder:<path>`,
  `link-find-clones`, `link-tick:<n>` (see [Local folders](local-checkouts.md#--action-and-fixtures); the invented clones
  are in `checkouts.json`).
- **Send to Claude** (they only open the dialog): `send-to-claude` (a pull request, a run with a failed job, a work
  item), `send-thread-to-claude`, `send-selection-to-claude` (with a diff open), then `claude-everything` (the file of a cut
  prompt); see
  [Send to Claude](send-to-claude.md#--action-and-fixtures).
- **Any pull request pane: files, the diff, threads and commits** (see [Diff viewer](diff-viewer.md#the-parts)):
  `all-changes`, `changes-since-review` and `changes-choices` (the Files tab's change set, and its drop-down opened; see
  [Since my last review](diff-viewer.md#since-my-last-review)), `open-file:<path or 1-based index>`, `close-diff`, `next-change`, `previous-change`, `next-file`, `previous-file`,
  `diff-mode:unified|side-by-side`, `toggle-diff-mode`, `full-page-diff` (enters or leaves; needs an open diff), `toggle-whole-file`, `expand-all`, `copy-path` and
  `open-file-in-browser`, the find box's `find-in-file`, `find:<text>`, `find-case:on|off`, `find-next` and
  `find-previous`, the matching word's `word:<identifier>` (empty: none), `next-word` and `previous-word`, the file tree's
  `toggle-file-tree`, `focus-file-tree`, `expand-all-files`, `collapse-all-files`, `files-filter:<text>` (empty: clears
  it), `toggle-viewed`, `hide-viewed:on|off` and `next-unviewed-file` (see [File tree](diff-viewer.md#file-tree)), and
  for its threads `line:<n>` / `line:left:<n>` (the line cursor), `comment-on-line`, `toggle-resolved`, `next-thread` /
  `previous-thread`, `next-unresolved-file` and `show-in-diff` (see [Comments in the
  diff](diff-viewer.md#comments-in-the-diff)), a commit's changes `open-commit:<4 or more hex digits of its id, or its
  1-based place>` (shows the Commits tab and waits for its commits), `show-commit` (the one under the cursor),
  `close-commit` and `open-commit-in-browser`, then the diff's names above on its files (see [One commit's
  changes](diff-viewer.md#one-commits-changes)).
- **Any pull request pane: its checks** (see [Re-queue](pull-request-checks.md#re-queue)):
  `requeue-check` (the check under the Overview's cursor) and `requeue-check:<n>` (the check at that 1-based place among
  the checks), each opening the confirm.
- **Any pull request pane: the Comments tab's order** (see **Order of the threads** under [Pull
  requests](pull-request-threads.md#which-threads-show)): `comments-newest-first` and `comments-oldest-first`, saved in the settings
  like the drop-down.
- **Reactions**: `reactions:<comment>`, `add-reaction:<comment>:<kind>`, `remove-reaction:…` ([Reactions](reactions.md#reactions-on-a-comment)).
- **Any pull request pane: likes** (see [Likes](pull-request-threads.md#likes)):
  `like-comment:<thread>:<comment>` and `remove-like:<thread>:<comment>`, on the selected pull request; sent at once
  ([direct](actions.md#direct-actions); `palette-enter` is refused with them, as it can run any row, and so are
  the actions that start a program). They run only in fixture mode, where the answer is the manifest's
  `pullrequests/like.json`; any other run refuses them with a line on stderr (`AppArguments.RefusedAction`), since an
  `--action` never sends a write without Confirm to a real organisation. The same holds for the other direct actions'
  names: `resolve-thread`, `reactivate-thread`, `next-state`, `state:<name>`, `assign-to-me`, `move-to-sprint:<target>`, `move-up`,
  `move-down`, `move-top`, `move-bottom`, `make-priority`, `remove-priority`, `add-tag:<tag>`, `remove-tag:<tag>`, `flag` and `remove-flag` (see [Direct actions](actions.md#direct-actions); `flag` is refused as a
  whole, also where it would ask first, as it adds you as a reviewer).

**Screenshots.** Only eighteen are committed, in `docs/design/`: `{gallery,home,pullrequests,mergequeue,sprints,releases,pipelines,deployments,settings}-{dark,light}.png`,
the approved look of the design system and of each page. Every other screenshot is made on demand into
`artifacts/screenshots/` (ignored by git) and never committed: a session makes the ones its change touches, looks at
them, and shows the relevant ones in its pull request's description by attaching them there, not by adding them to the
repository; the reviewer makes their own from the review build. Regenerate one of the eighteen only when its page or the
gallery really changed, and say so in the pull request. Why: 80 committed images grew the repository by megabytes per
change and collided between parallel branches whenever something shared (the rail) changed. The commands, all
made with the published app in fixture mode (each also with `--theme light`, written as `-light.png`):

```
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --no-connection --action connect:step:3 --theme dark --screenshot artifacts/screenshots/connect-project-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-other --theme dark --screenshot artifacts/screenshots/pullrequests-other-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4809 --theme dark --full-height --screenshot artifacts/screenshots/pullrequest-markdown-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4826 --theme dark --screenshot artifacts/screenshots/pullrequest-long-branch-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,tab:comments --theme dark --full-height --screenshot artifacts/screenshots/pullrequest-threads-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,tab:comments,open-details --theme dark --full-height --screenshot artifacts/screenshots/pullrequest-details-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821 --theme dark --full-height --screenshot artifacts/screenshots/pullrequest-mentions-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4833,tab:comments --theme dark --screenshot artifacts/screenshots/pullrequest-comments-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,tab:files --theme dark --screenshot artifacts/screenshots/pullrequest-files-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:unified --theme dark --screenshot artifacts/screenshots/diff-unified-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:side-by-side --theme dark --screenshot artifacts/screenshots/diff-side-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/Options/ExportRetryOptions.cs --theme dark --screenshot artifacts/screenshots/diff-rename-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/ExportWorker.cs --theme dark --screenshot artifacts/screenshots/diff-eol-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/docs/images/retry-budget-states.png --theme dark --screenshot artifacts/screenshots/diff-binary-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/stress --view pullrequests --action select-pull-request:5103,open-file:3,next-change --theme dark --screenshot artifacts/screenshots/diff-large-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action open-beside:pullrequest:4821,open-file:/src/Export/RetryBudget.cs --theme dark --screenshot artifacts/screenshots/diff-side-pane-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:side-by-side --width 900 --theme dark --screenshot artifacts/screenshots/diff-narrow-900-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:unified --theme dark --screenshot artifacts/screenshots/diff-threads-unified-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-commit:86f7e437 --theme dark --screenshot artifacts/screenshots/commit-files-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-commit:86f7e437,open-file:/src/Export/RetryBudget.cs --theme dark --screenshot artifacts/screenshots/commit-diff-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-commit:86f7e437,open-file:/src/Export/RetryBudget.cs --width 900 --theme light --screenshot artifacts/screenshots/commit-diff-900-light.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action open-beside:pullrequest:4821,open-commit:86f7e437,open-file:/src/Export/RetryBudget.cs --theme dark --screenshot artifacts/screenshots/commit-diff-side-pane-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-commit:e9d71f5e,open-file:1 --theme dark --screenshot artifacts/screenshots/commit-merge-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:side-by-side,line:28 --theme dark --screenshot artifacts/screenshots/diff-threads-side-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:unified,previous-thread,previous-thread,previous-thread,previous-thread,previous-thread,expand-thread --theme dark --screenshot artifacts/screenshots/diff-resolved-open-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action "select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,line:28,comment-on-line,comment:Worth a comment on why GetOrAdd is enough here?" --theme dark --screenshot artifacts/screenshots/diff-line-comment-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action open-beside:pullrequest:4821,open-file:/src/Export/RetryBudget.cs --theme dark --screenshot artifacts/screenshots/diff-threads-side-pane-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:side-by-side --width 900 --theme dark --screenshot artifacts/screenshots/diff-threads-narrow-900-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,tab:comments --theme dark --screenshot artifacts/screenshots/comments-show-in-diff-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,tab:files --theme dark --screenshot artifacts/screenshots/files-tree-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/stress --view pullrequests --action select-pull-request:5102,tab:files --theme dark --screenshot artifacts/screenshots/files-tree-1000-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,toggle-viewed,next-unviewed-file,toggle-viewed,close-diff,files-filter:export --theme dark --screenshot artifacts/screenshots/files-viewed-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:unified --theme dark --screenshot artifacts/screenshots/tree-unified-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:unified,focus-file-tree,next-link --theme dark --screenshot artifacts/screenshots/tree-focused-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:side-by-side --theme dark --screenshot artifacts/screenshots/tree-side-gave-way-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:side-by-side,toggle-file-tree --theme dark --screenshot artifacts/screenshots/tree-side-pinned-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:side-by-side --width 1920 --theme dark --screenshot artifacts/screenshots/tree-side-1920-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/ExportWorker.cs,diff-mode:unified --theme dark --screenshot artifacts/screenshots/diff-whole-file-off-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/ExportWorker.cs,diff-mode:unified,toggle-whole-file --theme dark --screenshot artifacts/screenshots/diff-whole-file-on-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:side-by-side,word:tenantId --theme dark --screenshot artifacts/screenshots/diff-word-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:side-by-side,word:tenantId --theme light --screenshot artifacts/screenshots/diff-word-light.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:unified,find:tenant,find-next --theme dark --screenshot artifacts/screenshots/diff-find-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:unified,find:tenant,find-next --theme light --screenshot artifacts/screenshots/diff-find-light.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:unified,toggle-file-tree --theme dark --screenshot artifacts/screenshots/tree-hidden-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-file:/src/Export/RetryBudget.cs,diff-mode:unified --width 900 --theme dark --screenshot artifacts/screenshots/tree-900-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action open-beside:pullrequest:4821,open-file:/src/Export/RetryBudget.cs --theme dark --screenshot artifacts/screenshots/tree-side-pane-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action 'select-pull-request:4821,reply,comment:Added a test with two tenants in RetryBudgetTests.\n\nThe budget is now keyed by tenant id; `TenantBudget` holds one per tenant.' --theme dark --screenshot artifacts/screenshots/reply-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action 'select-pull-request:4821,reply,comment:Added a test with **two tenants** in RetryBudgetTests.\n\n- keyed by tenant id\n- `TenantBudget` holds one per tenant\n\nResolves #4102,preview' --theme dark --screenshot artifacts/screenshots/reply-preview-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action "palette:https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/docs-site/pullrequest/4760?_a=files" --theme dark --screenshot artifacts/screenshots/palette-link-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action palette:4150 --theme dark --screenshot artifacts/screenshots/palette-number-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action palette:https://dev.azure.com/other-org/Sample%20Project/_workitems/edit/4150 --theme dark --screenshot artifacts/screenshots/palette-other-org-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action "palette:https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/docs-site/pullrequest/4760?_a=files,palette-enter" --theme dark --screenshot artifacts/screenshots/palette-beside-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --theme dark --screenshot docs/design/home-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --theme dark --screenshot docs/design/pullrequests-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action focus:detail --theme dark --screenshot artifacts/screenshots/home-detail-focus-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,focus:detail,next-link,next-link --theme dark --screenshot artifacts/screenshots/pullrequest-detail-focus-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action view:all,select-pull-request:4846 --theme dark --screenshot artifacts/screenshots/pullrequests-all-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action open-beside:workitem:4150,focus:list --theme dark --screenshot artifacts/screenshots/home-side-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action open-beside:workitem:4150,focus:list --theme dark --screenshot artifacts/screenshots/pullrequests-side-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action open-beside:workitem:4150,open-beside:pullrequest:4760,open-beside:pipelinerun:9132,open-beside:approval:5a3c1e00-0000-4000-8000-00000000a132 --theme dark --screenshot artifacts/screenshots/home-side-kinds-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action open-beside:workitem:4150,open-beside:pullrequest:4760,open-beside:pipelinerun:9132,open-beside:approval:5a3c1e00-0000-4000-8000-00000000a132,open-beside:pullrequest:4821,open-beside:workitem:4101,open-beside:pipelinerun:9117,open-beside:workitem:4112,open-beside:pullrequest:4809 --theme dark --screenshot artifacts/screenshots/home-side-cap-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-beside:pullrequest:4760 --theme dark --screenshot artifacts/screenshots/pullrequests-side-pr-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action open-beside:pullrequest:4760 --theme dark --screenshot artifacts/screenshots/sprints-side-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-beside:workitem:4150,focus:detail --width 1100 --theme dark --screenshot artifacts/screenshots/narrow-selection-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-beside:workitem:4150 --width 1100 --theme dark --screenshot artifacts/screenshots/narrow-item-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action open-beside:pullrequest:4760 --width 900 --theme dark --screenshot artifacts/screenshots/narrow-900-item-pr-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-beside:workitem:4150,focus:detail --width 900 --theme dark --screenshot artifacts/screenshots/narrow-900-selection-pr-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-beside:workitem:4150 --width 1300 --theme dark --screenshot artifacts/screenshots/wide-1300-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,hide-list --theme dark --screenshot artifacts/screenshots/list-hidden-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-beside:workitem:4150,hide-list --theme dark --screenshot artifacts/screenshots/list-hidden-side-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-beside:workitem:4150,hide-side --theme dark --screenshot artifacts/screenshots/side-hidden-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-beside:workitem:4150,hide-list,hide-side --theme dark --screenshot artifacts/screenshots/both-hidden-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-beside:workitem:4150,hide-list --width 900 --theme dark --screenshot artifacts/screenshots/list-hidden-900-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,open-beside:workitem:4150,open-palette --theme dark --screenshot artifacts/screenshots/palette-two-subjects-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action "view:all,filter:repository=billing-web,filter:draft=no,show-filters" --theme dark --screenshot artifacts/screenshots/pullrequests-filtered-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action "view:all,filter:repository=billing-web,save-view:Billing" --theme dark --screenshot artifacts/screenshots/save-view-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view mergequeue --theme dark --screenshot docs/design/mergequeue-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view mergequeue --width 900 --theme light --screenshot artifacts/screenshots/mergequeue-900-light.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view mergequeue --action select-pull-request:4842,make-priority --theme dark --screenshot artifacts/screenshots/make-priority-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action merge-queue-page:off --theme dark --screenshot artifacts/screenshots/mergequeue-switched-off-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --theme dark --screenshot docs/design/sprints-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action "filter:assignee=Unassigned,show-filters" --theme dark --screenshot artifacts/screenshots/sprints-filtered-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action scope:mine --theme dark --screenshot artifacts/screenshots/sprints-mine-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --width 900 --theme dark --screenshot artifacts/screenshots/workitem-env-sprints-900-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4131 --theme dark --full-height --screenshot artifacts/screenshots/workitem-env-pane-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4132 --theme dark --full-height --screenshot artifacts/screenshots/wi-env-4132-hotfix-port-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4139 --theme dark --full-height --screenshot artifacts/screenshots/wi-env-4139-open-follow-up-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4134 --theme dark --full-height --screenshot artifacts/screenshots/wi-env-4134-feature-branch-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4130 --theme dark --full-height --screenshot artifacts/screenshots/wi-env-4130-not-tagged-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4136 --theme dark --full-height --screenshot artifacts/screenshots/wi-env-4136-waiting-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4137 --theme dark --full-height --screenshot artifacts/screenshots/wi-prs-4137-wide-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action open-beside:workitem:4137 --theme light --full-height --screenshot artifacts/screenshots/wi-prs-4137-side-light.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4138 --theme dark --screenshot artifacts/screenshots/wi-prs-4138-failed-reading-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4132 --theme light --width 900 --full-height --screenshot artifacts/screenshots/wi-env-4132-hotfix-port-900-light.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --theme dark --screenshot docs/design/settings-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view palette --theme dark --screenshot artifacts/screenshots/palette-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-work-item --theme dark --screenshot artifacts/screenshots/home-workitem-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-work-item,next-state --theme dark --screenshot artifacts/screenshots/state-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-failed-run --theme dark --screenshot artifacts/screenshots/home-run-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-failed-run,rerun-failed --theme dark --screenshot artifacts/screenshots/rerun-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-running-run,cancel-run --theme dark --screenshot artifacts/screenshots/cancel-run-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-rejected-run --theme dark --screenshot artifacts/screenshots/home-run-rejected-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-superseded-approval --theme dark --screenshot artifacts/screenshots/home-approval-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action "select-superseded-approval,approve-deployment,comment:Approving the older run first: 9132 waits for the receipts fix." --theme dark --screenshot artifacts/screenshots/approve-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-approval,reject-deployment --theme dark --screenshot artifacts/screenshots/reject-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action approve --theme dark --screenshot artifacts/screenshots/vote-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-draft,publish --theme dark --screenshot artifacts/screenshots/publish-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action disconnect --theme dark --screenshot artifacts/screenshots/disconnect-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action clear-cache --theme dark --screenshot artifacts/screenshots/clear-cache-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action tab:connection,token:check,token:scopes --theme dark --full-height --screenshot artifacts/screenshots/connection-scopes-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:deployments:targets" --theme dark --width 900 --screenshot artifacts/screenshots/settings-menu-folded-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action tab:profile --theme dark --screenshot artifacts/screenshots/profile-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --no-profile --view settings --action tab:profile --theme dark --screenshot artifacts/screenshots/profile-none-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:edit:environments,profile:set:environments[1].name=" --theme dark --screenshot artifacts/screenshots/profile-form-error-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:set:versioning.tag=v{major},profile:json" --theme dark --screenshot artifacts/screenshots/profile-json-error-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:deployments:app:orders-api" --theme dark --screenshot artifacts/screenshots/profile-deployments-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:deployments:deploy" --theme dark --screenshot artifacts/screenshots/profile-deploy-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:pick:pipeline" --theme dark --screenshot artifacts/screenshots/profile-pick-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:rename-environment:Test=Staging" --theme dark --screenshot artifacts/screenshots/profile-rename-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action tab:profile,profile:remove:versioning --theme light --width 900 --screenshot artifacts/screenshots/profile-unsaved-900-light.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action autocomplete --theme dark --screenshot artifacts/screenshots/autocomplete-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action view:all,select-pull-request:4821,tab:comments --theme dark --screenshot artifacts/screenshots/avatars-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view releases --theme dark --screenshot docs/design/releases-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view releases --action select-version:v2.8.0 --theme dark --screenshot artifacts/screenshots/releases-version-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view releases --action select-version:v2.8.0 --width 900 --theme dark --screenshot artifacts/screenshots/releases-900-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view releases --action show-earlier-sprint,select-version:v2.6.8 --theme dark --full-height --screenshot artifacts/screenshots/releases-earlier-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --now 2026-12-24T09:30:00Z --view releases --theme dark --screenshot artifacts/screenshots/releases-slipped-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --theme dark --screenshot docs/design/pipelines-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action "filter:result=failed,show-filters" --theme dark --screenshot artifacts/screenshots/pipelines-filtered-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action select-run:9142 --theme dark --screenshot artifacts/screenshots/pipelines-failed-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action "view:pipelines,select-pipeline:41" --theme dark --screenshot artifacts/screenshots/pipelines-view-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action "view:pipelines,select-pipeline:50" --theme light --screenshot artifacts/screenshots/pipelines-view-deploy-light.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action "view:library,select-group:18" --theme dark --screenshot artifacts/screenshots/library-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action window:30,pick-pipelines --theme dark --screenshot artifacts/screenshots/pipelines-picker-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action "window:30,hide-pipeline:orders-api Merge queue" --theme dark --screenshot artifacts/screenshots/pipelines-hidden-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action window:30 --theme dark --full-height --screenshot artifacts/screenshots/pipelines-show-more-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action open-beside:pullrequest:4760 --theme dark --screenshot artifacts/screenshots/pipelines-side-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action "select-run:9120,run-new,variable:runIntegrationTests=true,check" --theme dark --screenshot artifacts/screenshots/run-new-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action "select-run:9120,run-new,branch:does-not-exist,check" --theme dark --screenshot artifacts/screenshots/run-new-refused-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pipelines --action select-run:9131 --theme dark --screenshot artifacts/screenshots/run-new-deploy-refused-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --theme dark --screenshot docs/design/deployments-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action select-target:web/Prod --theme dark --screenshot artifacts/screenshots/deployments-target-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action select-target:web/Prod --width 900 --theme dark --screenshot artifacts/screenshots/deployments-900-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action "select-target:orders-api/Test,focus:detail,next-link,next-link,open-link" --theme dark --screenshot artifacts/screenshots/deployments-side-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action select-target:orders-api/Test,deploy,check --theme dark --screenshot artifacts/screenshots/deploy-dialog-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action select-target:orders-api/Prod,deploy,mode:Hotfix,part:includeDocs=on,check --theme dark --screenshot artifacts/screenshots/deploy-refused-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action select-target:orders-api/Test,deploy,mode:Trial,branch:feature/export-retry,check --theme dark --screenshot artifacts/screenshots/branch-dialog-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action select-target:orders-api/Test,deploy,mode:Trial,find-branch:feature/exp --theme dark --screenshot artifacts/screenshots/branch-list-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:deployments:mode:Trial" --theme dark --screenshot artifacts/screenshots/branch-settings-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action select-target:orders-api/Prod,redeploy,check --theme dark --screenshot artifacts/screenshots/redeploy-dialog-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action select-target:orders-api/Prod,roll-back,run:9109,type-name:Prod --theme dark --screenshot artifacts/screenshots/rollback-dialog-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action select-target:search-indexer/Test,deploy,check --theme dark --screenshot artifacts/screenshots/deploy-own-pipeline-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view deployments --action "select-target:orders-api docs/Test,deploy,mode:Docs" --theme dark --screenshot artifacts/screenshots/deploy-mode-parts-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:deployments:app:orders-api docs" --theme dark --full-height --screenshot artifacts/screenshots/profile-or-target-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:deployments:targets" --theme dark --full-height --screenshot artifacts/screenshots/profile-pipeline-defaults-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action "tab:profile,profile:deployments:deploy" --theme dark --full-height --screenshot artifacts/screenshots/profile-mode-parts-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4101,tab:discussion --theme dark --screenshot artifacts/screenshots/workitem-discussion-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view sprints --action select-work-item:4110 --theme dark --full-height --screenshot artifacts/screenshots/workitem-html-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-work-item,new-comment --theme dark --screenshot artifacts/screenshots/workitem-comment-confirm-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821,person-card --theme dark --screenshot artifacts/screenshots/person-card-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action "select-pull-request:4821,tab:comments,person-card:avatar:Ivo Sample" --theme dark --screenshot artifacts/screenshots/person-card-avatar-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action select-pull-request:4821 --width 2560 --theme dark --screenshot artifacts/screenshots/readable-width-2560-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action tab:profile,open-beside:help:deploy-targets --theme dark --screenshot artifacts/screenshots/help-beside-settings-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action tab:profile,open-beside:help:deploy-targets --width 900 --theme light --screenshot artifacts/screenshots/help-beside-settings-900-light.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action tab:profile,open-beside:help:deploy-targets --theme dark --full-height --screenshot artifacts/screenshots/help-topic-full-dark.png
```

**Help pictures** (the one exception to "only the eighteen in `docs/design/` are committed"): the pictures a help topic
shows are committed in `src/DevOpsDeck.App/Features/Help/Pictures/` and embedded in the app (see
[Help topics](help.md#help-topics)). They are crops of `--screenshot` on `fixtures/default` (invented data only), made by
one script, never by hand, and kept few and small (each a 256-colour PNG under 60 KB, checked by `HelpTopicsTests`; two
today, 53 KB together). Regenerate them only when what they show changed, and say so in the pull request:

```
python tools/help/make_pictures.py publish/win-x64/DevOpsDeck.exe
```
