# Platform: sync, connection, logging and the Azure DevOps client

What every slice stands on: the snapshot cache and polling, secrets, the connection and profiles, the log file, and the UI-free REST client.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first.

## Sync

`Shared/Sync/` (in [Core](core.md), but for `PowerStatus` and `KeyedListDiffer`) keeps a page's data fresh without blocking it:

- `ISnapshotStore` (`SqliteSnapshotStore`): one SQLite table keyed by (connection, source key) holding the JSON
  payload and its fetch time. `DeleteConnectionAsync(connection)` removes every row of one connection (the
  organisation's base URL, `ActiveConnection.CacheKey`) and leaves other connections alone.
  The same file holds the notification memory (`INotificationMemory`, tables `notification_baselines` and
  `notification_seen`, see [Notifications](people-notifications.md#notifications)) and the viewed marks (`IViewedFileStore`, table `viewed_files`, see "File
  tree"), which `DeleteConnectionAsync` deletes with the rest.
  `SqliteSnapshotStore.InMemory()` for tests. `Dispose` waits for the call in progress (on another thread) before it
  closes the database; later calls throw `ObjectDisposedException`.
- `SyncEngine.Create<T>(options, connection, jsonTypeInfo, fetch)` gives a `SyncSource<T>`: `Value`,
  `LastUpdated`, `IsRefreshing`, `LastError` (a safe message; the old value stays), `RefreshNow()`, and `Refreshed`
  (raised with each value a fetch brought, never for the cached value shown first nor for a failed refresh: what
  notifications evaluate). A poll reads the lists only; what a pane read on demand for the selected item
  (`SelectionLoad`) is read again by F5, not by a poll ([Shell](shell-and-panes.md#shell)). It shows the
  cached snapshot at once, then fetches (stale-while-revalidate), polls on `VisibleInterval` while its page is
  shown and on `BackgroundInterval` otherwise, and backs off on `Retry-After` or a low `X-RateLimit-Remaining` from
  `AdoHttp.LastRateLimit`. The rules are in `SyncSchedule`. A held-back request (`X-RateLimit-Delay`) changes none of
  them; it is said, see [Slowed down](#slowed-down).
- **While the window cannot be seen** (hidden to the tray or minimised: `AppVisibility.IsWindowVisible` false) a source
  pauses, except one a notification kind leases (`SyncSource.PollsWhileHidden`: a `ConnectionShared<T>` lease with
  `IPollingLease.PollSourceWhileHidden`, which `NotificationFeed.FromSource` calls for the source that kind needs).
  Such a source polls every `SyncSchedule.HiddenInterval` (5 minutes), doubled (`BatterySaverFactor`) while Windows'
  battery saver is on (`AppVisibility.BatterySaver`, `PowerStatus.IsBatterySaverOn`: `GetSystemPowerStatus`, read when the
  next wait is worked out). The rate-limit slow-down and `Retry-After` apply as when visible. With notifications off,
  or every kind off, no feed leases anything, so nothing polls while hidden. See [Tray and background](people-notifications.md#tray-and-background) under
  "Notifications" for the requests.
- A source can provide a lighter `fetchWhileHidden` that raises `Refreshed` for notification evaluation. That read
  leaves the page value, saved snapshot, timestamp and error as they were when the window was hidden. Returning to a
  visible page after a notification-only read triggers a full refresh. If a full refresh succeeded in the last five
  seconds, the page resumes its regular interval instead. Manual refresh always asks for the full fetch.
- The engine tracks its running sources. `SyncEngine.StopConnectionAsync(connection)` stops a connection's
  sources and waits until none can write again (`SyncSource.StopAsync`; a fetch that finishes after the stop
  stores nothing). Always stop before deleting a connection's snapshots, or a refresh in flight writes one back.
- `KeyedListDiffer` updates an `ObservableCollection` in place by key, so a refresh keeps selection and scroll position:
  `ApplyRows` for row view models (make, then update, new or not), `Apply` for immutable items.
- What is remembered of a project only while the app runs (runs sent, approvals answered) lives in
  `ActiveConnection.Memory`, which `ConnectionService` hands to the connection that replaces one for the same project and
  person (an applied profile, Clear stored lists, connecting again).
- `ConnectionShared<T>` shares one `T` (an `ISharedSources`: its `ISyncSource`s) per connection between every page
  that shows it: `Acquire(connection, create)` gives a `Lease` (`Value`, `IsPageVisible`); the first lease starts
  the sources, the last one disposed stops them (and disposes the `T` when it is `IDisposable`), and a source polls on
  its visible interval while any lease's page is shown.
  Several projects shown at once: [their load](projects.md#the-load-of-several-projects).
- `ConnectionList<T>` is the base of a list a page polls: one source, `IsRefreshing`, `Error`, `Status` ("Updated 09:41"),
  `RefreshNow`. A list writes how it is read (`LoadAsync`, and `LoadWhileHiddenAsync` for one a notification kind reads
  while hidden) and what a value becomes (`Apply`). `PullRequestLists` alone has two sources, and so no such base.
- `DailyList<TStored, TKnown, TKey>` is for what hardly changes and is asked for, not polled (the project's pipelines, the
  repositories' default branches): stored and used for a day (`DailyList.MaxAge`), read again for something it lacks at
  most once an hour (`MissingRetry`), one read at a time; a failed read keeps what was known.
- **One answer for several lists** (`SharedRead<T>`): one read at a time, which everyone who asks meanwhile waits for; a
  failure reaches them all and is not kept; its age counts from its start. One instance per `ActiveConnection`
  object, so a change of connection, project or team starts empty; in memory only.
  - `TeamReads`: the team's iterations (at most 10 minutes old), areas and backlog settings (`TeamBacklog.MaxAge`, an hour).
  - `ProjectRepositories`: the project's repositories, at most 10 minutes old.
  - `ApprovalRounds`: what the approvals and the deploy targets both read of pending approvals
    ([Deploy approvals](deploy-approvals.md#what-is-read-and-when)).

  **F5 reads them again**: a page's `Refresh` calls `RefreshAll` (which drops what its list keeps, `OutdateKept`), any
  other refresh `RefreshNow`. **Move to sprint, New user story and the plan read the team's settings anew**; rearranging
  the backlog uses the list shown. Days are worked out from the clock at every refresh. "Updated" is the time of the
  oldest part only for the approvals and deploy targets (`IReadEarlier`); elsewhere it is when the list was read, and its
  sprints, areas or settings may be as much older as above. The phone
  reads the team's settings itself.
- `SyncSource.Hurry(interval, until)` shortens a shown page's interval until a time (the deployment list while a run sent
  from the app is unfinished); hidden windows and the rate limit are as always.
- Every cache JSON context uses `UseStringEnumConverter`, so a renumbered enum never misreads a snapshot (numbers
  written before still read). A cached payload that no longer reads is dropped (`GetAsync` returns null) and the
  source fetches again.
- A payload that still reads but means less than the code expects is the other trap: a loader that keeps parts of the
  previous value (a completed run's stages) would keep an older version's shape for ever. Such a value carries a
  version that the loader compares for equality (`PipelineRunList.HasCurrentStages`: `StageVersion` against
  `CurrentStageVersion`; `WorkItemTypeStates.IsCurrent`: `Version` against `CurrentVersion`). It is absent in older
  payloads, so it reads as 0 and counts as stale, and one written by a later version counts as stale too. Bump the
  constant whenever what an entry holds or means changes, and say in its comment what the new number means. The runs
  page shows a stale list without the kept parts until the refresh (`WithCurrentStagesOnly`); a stale states entry is
  read again at once. Values that are only shown until the next refresh, or kept for a bounded time, need none:
  approvals keep only an approval's resource and timeout (facts that do not change while it is pending, and the
  approval leaves the list once answered) and work its stages out again on every refresh; a pull request's on-demand
  details live in memory only, until the next refresh.
- A refresh's detail calls (threads, timelines, checks) go through one `RequestGate` per refresh, at most
  `RequestGate.PerRefresh` (6) at a time.
- Time comes from `TimeProvider`; tests drive it with `FakeTimeProvider`. Tests never sleep or poll a source:
  `SyncSource.ParkedAsync(after)` completes when the loop waits again (`SyncPark`: a number, and the timer's wait or
  null when paused), and once it has, the timer exists, so `FakeTimeProvider.Advance` past it fires it. Stop every
  source (`StopAsync`) before disposing the store it writes to. Nor do they poll the action pipeline:
  `ActionPipeline.WhenConfirmingAsync()` completes with the action whose dialog is shown, and `LastRun` when an
  action started without awaiting it (a key, the palette, `--action`) has ended.
- In the app, sources start on the UI thread and their values arrive there one at a time. A test of a page with
  more than one source (Pull requests, home), or of a pane whose loads run side by side (a pull request's or a work
  item's pane, an item tab: its details and its discussion apply as they answer), runs with
  `[TestExecutor<DedicatedThreadExecutor>]` to get the same. Without it the loads' results apply on two pool threads at
  once, which the app never does (`RequestCountTests`' work item tab test failed that way on a busy machine).

## Secrets, connection and profiles

- `ISecretStore` (`Shared/Secrets/`, in [Core](core.md); the two OS stores are in the app): `WindowsCredentialStore` (advapi32 `Cred*W`, target `DevOpsDeck:{key}`),
  `MacKeychainStore` (Security.framework generic passwords, service `DevOpsDeck`), both through
  `[LibraryImport]`, and `InMemorySecretStore`. The PAT lives only there, under `pat/{organisation}`: never in
  settings, a profile, a log or an exception message.
- `ConnectionService` (`Shared/Connection/`) loads the saved connection on start, verifies it in the background
  (`connectionData`), exposes `Primary` (an `ActiveConnection`: [projects](projects.md)) and its state, and
  saves or disconnects. `DisconnectAsync` deletes the PAT from the secret store first, then stops the
  connection's sync sources and deletes its snapshots and the saved connection in settings. `SaveAsync` to a different
  organisation does the same for the old one (delete its token, stop its sources, delete its snapshots), but only once the
  new one is saved and in use: a save that fails leaves the old connection as it was, and what of the old one could not be
  removed is returned and said. Saving the same organisation keeps its cache. `ConnectionErrors.Describe` gives one sentence
  per `AdoErrorKind`.
- `ActiveConnection.UserId` is the signed-in user's id (`connectionData`'s `authenticatedUser.id`), saved in
  settings after the check (`SavedConnection.UserId`). `GetSignedInUserAsync` reads `connectionData` once per
  connection (one request shared by every caller; a failure is not kept) and gives a `SignedInUser` (id and the
  unique sign-in name "Assign to me" sends); `GetUserIdAsync` is the saved id, else that one's. `UserName` is the
  signed-in user's display name (`SavedConnection.SignedInAs`, then the check's), so a person mention of them shows
  their name when the pull request carries them nowhere else.
- `ActiveConnection.Profile` is a `ConnectionProfile`: the imported profile's merge queue, pull request, release,
  environments, deployments and versioning sections (`releasingDays` for the sprint phases), saved with the connection.
  Since Settings › Team profile, the profile's text is kept beside them too (`SavedConnection.ProfileDocument`, `profileDocument`
  in `settings.json`, comments and unknown sections as written; absent in older files, when the editor writes the text
  from the sections with `ProfileDocument.FromConnection`). In `settings.json` they stay flat properties of the saved connection
  (`mergeQueue`, `pullRequests`, `release`, `environments`, `deployments`, `versioning`; the last three absent in older
  files, which read with none); `SavedConnection.Profile` and `SavedConnection.Create` map them. `ConnectionProfileText`
  (in `Shared/Profiles/`) puts them in words for Settings and for the notice after an import: the merge queue's status
  context or "none", the default merge strategy or "not set", the releasing days, "not set (3 days)"
  (`ConnectionProfile.DefaultReleasingDays`) or "not set", the deployments ("7 targets on 3 environments": distinct environments of
  the targets) or "not set", the versioning ("v{major}.{minor}.{patch} on orders-api") or "not set". Its accessors only
  look up, with no rules: `HasDeployments` (at least one target: the Deployments page), `HasVersioning` (the Releases
  page), `Targets`, `Target(key)` (`DeployTarget.Key`, `{app}/{environment}`, ignoring case), `EnvironmentList`,
  `Environment(name)` and `IsProduction(name)`.
- `ActiveConnection.ProjectUrl` is the project's own web address, ending in a slash; every page of the project the app
  opens in the browser is built from it (`ProjectAddressTests`).
- A profile (`*.profile.json`, `Shared/Profiles/`) describes an organisation, project, team, repositories,
  pipelines, environments, release, merge queue, pull request, deployments and versioning settings
  (`pullRequests.defaultMergeStrategy`: `squash`, `noFastForward`, `rebase` or `rebaseMerge`, the merge strategy
  auto-complete falls back to). `ProfileReader` reads it through `ProfileJsonContext`, ignores
  unknown properties and returns one readable sentence for a bad file: JSON errors with System.Text.Json's line, and
  the checks of `ProfileValidation` with the line and path of the entry at fault (`ProfileLines` reads the text once
  more for them: "p.json, line 14: "deployments.targets[2]" (web · Demo) names the environment "Demo", which
  "environments" does not list (it lists Test, Prod)."). `profiles/example.profile.json` shows every field, with values
  that match `fixtures/default`. Profiles never hold a token. The sections and who reads them:
  - `environments[]`, in promotion order: `name` (required, once each), `colour` (`#RRGGBB`), `workItemField` (the
    field a deploy step writes, `Custom.OnTest`: the work item rows' environment badges) and
    `production` (the deploy dialogs' stricter confirmation). **The older form still reads**: an entry with
    `pipelineId`, `stageIdentifier` and `runTag` becomes, when the profile has no `deployments` section, one deploy
    target each (`app`: the profile's `name`, else its project; source tag), and is only an environment beside one; a
    stage without a pipeline, or a pipeline without a stage, is an error. `release.productionEnvironment` marks that
    environment production when no environment says either way. `workItemFields` and `deployParameters` are no longer
    read (unknown properties); `release.sprintWeeks` and `testWeeks` are read and unused.
  - `release`: that sprints have [phases](work-items-sprints.md#sprints), `releasingDays`, `freezeFallback` (`{weekday}-of-last-week`) and `prodDay` (a weekday)
    for the Releases page's freeze and expected-Prod dates.
  - `deployments` (the Deployments page exists only with at least one target): `targets[]`, each `app`,
    `environment` (one of `environments`), `pipelines` (ids, at least one), `stage` (the YAML stage identifier),
    optional `runTag`, `source` (`tag`, the default, or `branch`), `when` (parameters a run must have had, string
    values: one map, every parameter of it, or a list of maps, the alternatives, any one of them whole; read by
    `WhenGroupsConverter`, kept as a list of groups, written back as a map when there is one group, so a profile or a
    saved connection from before reads and writes as it was; an empty list, a parameter without a name, or an empty
    group among several is an error), `runs` (above 0) and `rollback` (left out: refused when another target shares the
    stage; `false` never; `true` even then); one target per app and environment. `parameterDefaults` (for
    `when` and the parts), `pipelineParameterDefaults[]` (each `pipeline` above 0, once, and `parameters`: that
    pipeline's runs read a parameter they left out from here first, then from `parameterDefaults`), `deploy`
    (`pipeline`, `modes[]` each `name`, `ref` (`tag`, `branch`, `any` or a full `refs/…`), `branches` (the names or `*`
    patterns allowed; required for `branch` and `any`), `defaultBranch` (one of those), `parameters`, `environments`, `parts` (the
    mode's own checkboxes; left out: `deploy.parts`; `[]`: none); `parts[]` each `parameter`, `label`, `default`),
    `redeploy` (`pipeline`, `environmentParameter`, `sourceRunParameter`, `parts`) and `appDeploys[]` (each `app`, which
    a target must have, `pipeline` above 0, `environments` (left out: every environment the app has a target on; two
    entries of one app never share one) and `redeploy` (as the root's, for that app's targets only): Deploy queues that
    pipeline with no ref and no parameters for those targets). No field of them holds a host or an address
    (`ProfileAddressRuleTests` lists every text).
  - `versioning` (the Releases page exists only with it; steps 6 to 8): `repository` and `tag` (required; the pattern
    has `{major}`, `{minor}` and `{patch}` once each, with something between them: `VersionPattern`), `mainBranch`
    (`main`), `releaseBranch` (`{major}` and `{minor}`), `perSprint` (false) and `freezeWindowDays` (`[before, after]`,
    `[-3, 7]`).

### Profile editor: draft, apply and export

Settings › Team profile (the page: [Settings › Team profile](home-connect-settings.md#settings--team-profile)) changes a connection's
profile in the app. A profile is local configuration: nothing of it is sent to Azure DevOps when it is applied, so it
does not go through the action pipeline (see [Actions](actions.md#actions)); only reading data with it does, as before.

- **The draft** (`ProfileDraft`): the profile's text and its tree (`System.Text.Json.Nodes`, so keys the app does not
  know stay). Every change, from a form or the JSON view, is checked at once as an import checks a file
  (`ProfileReader.Check`: the JSON with its line, then every problem of `ProfileValidation.Problems`, at most one per
  entry, each with its property path and line) plus what only the editor checks: `organizationUrl` must be this
  connection's organisation (either URL form), `project` and `team` the connection's (switched in Settings › Connection,
  not here), and the text must not hold the saved token (`ConnectionService.ContainsSavedToken`; the message never
  repeats it). A form finds its fields' problems by path (`ErrorFor`). `IsDirty` compares content, so spacing and
  comments alone are no change.
- **Round trip**: the JSON view keeps the text as typed (comments, spacing, key order). A form change parses the text,
  changes the tree and writes it again (`ProfileDocument.Write`: two-space indent, `\n`, a final newline, no escaping of
  `<`, `'` or non-ASCII): keys keep their order, a new key goes last in its object, unknown keys and sections are kept,
  and comments are dropped (said under the JSON view, `ProfileEditorViewModel.CommentsNote`). Turning a section off and on
  again in its form brings back what it had.
- **Apply** (`ProfileEditorViewModel.Apply`, only while `CanApply`): 1. the draft is checked once more as a whole; 2.
  `ConnectionService.ApplyProfile(profile.ConnectionProfile, text)` saves the sections and the text with the saved
  connection, where an import saves them (organisation, project, team, signed-in user and token untouched; no request);
  3. it puts the connection in place again as a new `ActiveConnection` with the same `AdoHttp` and raises `Changed`, so
  the rail adds or drops Deployments and Releases (`PageDefinition.IsAvailable`), a page that is gone goes home, and the
  pages tied to the connection are recreated and load again, with no restart; 4. the draft becomes the applied text;
  5. a toast says what changed (`ProfileChanges.Describe`), and the log gets one line with the number of changes only.
  The Settings page is not tied to the connection, so it and its draft stay.
- **Export** (`ExportAsync`): the applied text as kept, ending with a newline, UTF-8 without a BOM, to a path from
  `IFileDialogs.SaveFileAsync` (`StorageFileDialogs` in the app; in fixture mode `FixtureFileDialogs` prints what it
  would ask and writes to `exports/` in the temporary data folder; `NullFileDialogs` in tests). A profile holds nothing
  per user: the signed-in user, the user id and descriptor and the settings (`autoComplete`, theme, window) live
  elsewhere in `settings.json`, and the token in the secret store; Export refuses a text that holds the saved token
  anyway. `ProfileEditorViewModelTests` checks the file's content.
- **The address rule** (AGENTS.md's token rule): no profile field can set a host or an address the app sends to.
  `organizationUrl` is the one address and must be the connection's organisation (the editor refuses another, and Apply
  keeps the connection's `AdoHttp`); every other text is a name that goes, escaped, into a path segment
  (`AdoPath.Segment`), a query value or a request body on the organisation's host, and `AdoHttp.BuildUri` refuses a
  path with `://` or `?`. `ProfileAddressRuleTests` lists every text a profile can hold, read from the source-generated
  metadata, with where it goes, and fails when one is added or is a `Uri`: check where a new one is sent before adding
  it to the list, and stop for a decision in review if it would be an address. It also checks that a name that looks
  like an address stays a path segment on the organisation's host.
- **Pick lists** (reads only): the forms' pipelines, repositories, work item fields and stages come from Azure DevOps
  through the client on the organisation's host (`AdoProfileLookupSource`: `PipelineDefinitions` of the Pipelines slice,
  `GitClient.ListRepositoriesAsync`, `WorkItemsClient.ListFieldsAsync`, and the Deployments core's stored runs through
  `DeploymentStagesSeen`, no request). Settings composes those two slices only through these public contracts. Read when
  a form that needs them opens, kept per connection for the session; never before the first frame, so the start-up path
  gains no read. A picked or typed name stays text in the profile (the address rule below holds for it). The lists,
  their requests and counts: [Settings › Team profile](home-connect-settings.md#settings--team-profile).
- **Logging**: "profile: Applied a profile in Settings: N change(s).", "Exported the profile to a file." and "Export
  failed: <exception type>." Never the profile's text, a name, a path or a value (`LogSafetyTests`). A pick list that
  cannot be read logs only what the client's failure hook logs for any request; its message is shown under the field.

## Logging

`Shared/Logging/`: `IAppLog` (`Write(level, area, message)`, `Info`/`Warning`/`Error`), in `AppServices.Log`, implemented
by `FileAppLog`: lines of UTC time, level, area and message (`2026-12-14T08:30:05.120Z WARN  ado: …`) appended to
`logs/devopsdeck.log` in the data folder (`AppPaths.LogDirectory`; fixture mode's temporary folder in fixture mode),
written by one background task from a bounded queue (a full queue drops new lines), rolled at about 1 MB
(`devopsdeck.log` → `.1.log` → `.2.log`, three files kept), flushed and closed on exit, and never throwing into the app
(a folder that cannot be written loses its lines). `LogText.Clean` keeps every message to one line of at most 500
characters and takes out anything that looks like a `Basic`/`Bearer` credential or an address's query string, as a
second line of defence.

What is logged: start-up (version, fixture mode, OS) and exit; requests held back or refused for their rate
([Slowed down](#slowed-down)); each connection check's result (host, and the failure's
facts); every failed Azure DevOps request, through one hook in the UI-free client (`AdoHttpOptions.OnFailure`, called
from an exception filter in `AdoHttp`, so the exception is thrown on unchanged) as `LogText.Failure`: method, path
without query (the identity service's without the descriptor), HTTP status, `AdoErrorKind` and Azure DevOps's type key;
every failed sync refresh (source key and the same facts, or the exception's type); every refused or unusable profile picture
(the identity's kind by descriptor prefix, the error's kind and status, once per combination per run); every failed read of
mentioned people's names (area `mentions`: the error's kind and status, once per combination per run, never an id:
`IdentityNames.Failed`); every notification handed to the log-only notifier (macOS, Linux, older Windows) by kind and count only (area
`notifications`: "Would notify (review-requested), 1 event; nothing native is shown yet.", never a title, id or text;
`WindowsToastNotifier` logs its failures by kind and HRESULT only), each baseline set
(the kind and how many keys) and a failed check (the kind and the exception's type); every action sent or failed by name (`ActionRequest.Name`, which `BoundActions` sets from the descriptor;
the title for the few built elsewhere) with the failure's facts; unhandled exceptions (AppDomain, unobserved tasks, the
UI thread) by type and message.

**Never in the log**: the token, an `Authorization` header or its value, a request or response body, a server's error
message (it can quote what was sent), a query string, comment or message text, an action's details. `LogSafetyTests`
drives a failing request and a failing reply with a known fake token, comment and query, and a server message echoing
them, and checks none of them is in the file (and that a search logs neither its text, the project, a result's title nor
the server's words); `FileAppLogTests` checks the format, rolling, appending and never
throwing.

Settings, About: the log folder (selectable; "logs in the temporary folder" in fixture mode) and **Open log folder**
(`IFolderLauncher`, `AppServices.Folders`: the window's launcher, or in fixture mode `ConsoleFolderLauncher`, which
prints "Fixture mode: would open the folder …" to stderr).

What must change together: a new kind of line needs its call and, if it carries anything from a request or the user,
a check in `LogSafetyTests`; the format or rolling: `FileAppLog` and `FileAppLogTests`.

## Start-up path

What runs from process start to the window's first frame, as `--startup-stages` names the stages (`Shell/StartupStages`),
with the median ms from process start of 20 runs of the published win-x64 app on a laptop
(fixture mode / plain, the plain one with a saved connection and a filled cache). The laptop had other apps open, so the
absolute numbers move by 50 to 150 ms between sessions; compare builds only side by side (below).

| Stage | Fixture | Plain | What runs before it |
|---|---|---|---|
| `main` | 27 | 20 | The runtime starts; `Program.Main`: the notification verbs, the single instance (mutex and pipe) and whether an update was cut short, neither in fixture mode or a probe; [where the libraries are](updates.md#the-exchange). |
| `platform` | 134 | 121 | Avalonia's `UsePlatformDetect`: Win32, ANGLE on Direct3D 11 and Skia, about 95 ms. ANGLE is about 70 ms of it (software rendering measured 70 ms less, and is not an option: it would move drawing to the CPU). |
| `resources` | 137 | 123 | `App.axaml`: tokens, icons, control themes, Fluent (compiled XAML, 2 ms). |
| `services` | 175 | 146 | Avalonia's framework set-up (about 14 ms), the features, the fixture folder (fixture mode only, about 10 ms), the log, settings, the secret store, the snapshot store's object (no file yet), HTTP clients, sync, the connection service, the notification platform's objects. |
| `window` | 203 | 173 | `MainWindowViewModel` (rail, notification service, side pane; under 1 ms) and `MainWindow`: the native window (about 8 ms) and its XAML (about 15 ms). |
| `first-page` | 208 | 179 | The saved connection (settings and one credential read), its check started (async), the first page's view model (home's lists start and read their cached snapshots on the thread pool), notifications started (Windows registration, about 2 ms, while they are on), the tray. |
| `shown` | 208 | 179 | The start-up code is done; Avalonia shows the window. |
| `opened` | 289 | 248 | Avalonia builds the first page's view and lays out the window: about 50 ms for home, 20 for Settings, 60 for Pull requests. |
| `first-frame` | 351 | 488 | The render thread draws the first frame (about 60 ms: the GPU's first frame). Plain, home's cached snapshots usually arrive before it and their rows are laid out in it, about 100 ms or more. This is what `--startup-probe` writes. |
| `idle` | 410 | 456 | The UI thread first idle after `opened`: what the probe wrote up to 2026-12-17. In fixture mode it lands either just after the first frame or after home's lists have arrived and been laid out, 150 to 250 ms later, which is why the old figure was spread so wide (single runs 240 to 680 ms) and grew with every list home gained. |

Over the project, the first frame's fastest run (interleaved, fixture mode) went from about 160 ms (an empty window)
to about 230 ms (the shell, Connect and sync), 275 ms (home with work items and pull requests), 300 ms (avatars and the
log file) and 320 to 335 ms (notifications), and has stayed there since; no single change stands out.

**Before the first frame** (everything above `shown`, on the UI thread), add nothing that:

- waits on the network, on another process or on a lock another thread may hold (the connection check, the lists'
  requests and the avatar source are all started there and complete after it);
- reads more than a small file (settings, the fixture manifest), or opens the snapshot database: `SqliteSnapshotStore`
  loads SQLite and creates its tables on the first read, on the thread pool (`Opening_touches_no_file_until_the_first_read`);
- creates a page's view model other than the first (pages are created on first navigation), or builds what the first
  frame does not show (the palette's commands, dialogs, other pages' views);
- writes more than the notification registration and the log's first line.

Work the first page needs starts there and lands after the frame through its `SyncSource`s; anything else waits for
`Window.Opened` or later.

**Measuring.** Publish (`dotnet publish src/DevOpsDeck.App -c Release -r win-x64 -o publish/win-x64`), then:

```
pwsh tools/startup/measure.ps1 -Exe publish/win-x64/DevOpsDeck.exe -Fixtures fixtures/default
```

It runs `--startup-probe` with `--startup-stages` 20 times after a dropped warm-up run and prints each stage's median and
the first frame's median, fastest, slowest and middle half. To compare two builds, give both exes: their runs are
interleaved, so the machine's load falls on both alike. Agents always measure in fixture mode; plain is the user's own to run, and the script refuses it without the
switch `-WithMySavedConnection`, since it uses the
machine's real saved connection: it reads the cache, starts the connection check and home's first requests to that
organisation, and with notifications on writes the toast registration for the exe it ran (the app's next ordinary start
writes it back).

**Budget** (this laptop, fixture mode, 20 interleaved runs): the first frame's median no more than 10 % above `main`'s
measured beside it, and below 400 ms on a quiet machine. A change to the start-up path (`Program`, `App.axaml.cs`,
`Shell/` before `shown`, the first page's view model or view, a new list on home, a resource dictionary or font) puts
both stage tables in its pull request's description, and the reviewer checks them. Not a test: the time depends on the
machine and its load, so a threshold in the suite would fail at random.

## Azure DevOps client

`src/DevOpsDeck.AzureDevOps` is our own thin REST client (`HttpClient` + `System.Text.Json` source
generation), not `Microsoft.TeamFoundationServer.Client`.

```
AdoOrganization.cs      parses https://dev.azure.com/{org} and https://{org}.visualstudio.com (project segment dropped)
Auth/IAdoCredential.cs  PatCredential (Basic, empty user name), BearerCredential (Entra later)
AdoHttp.cs              the transport: verbs, api-version, JSON Patch, paging, rate limits, errors, organisation files,
                        a bounded text read (GetTextTailAsync: job logs)
TextTail.cs             TextTailLimits, TextTail and TextTailReader: a text answer read line by line, keeping its tail
AdoApiException.cs      the one exception type, with AdoErrorKind
Json/AdoJsonContext.cs  JsonSerializerContext registering every DTO; tolerant enum and date converters
Dtos/                   one record per Azure DevOps shape
Clients/                one small client per area: CoreClient, WorkClient, GitClient (GitClient.Versions.cs: tags,
                        commit ranges, diffs), WorkItemsClient, BuildClient, PipelinesClient (queue a run),
                        ApprovalsClient, TestClient (test results and coverage), and the three off-host ones: AvatarClient,
                        IdentitiesClient and SearchClient
AdoPath.cs, AdoQuery.cs a path segment escaped, query parameters; AdoApiVersion, AdoHttpOptions, AdoRateLimitStatus
IdentitiesSeen.cs       the people an answer carries (descriptors and sign-in names learned while reading)
ArtifactUris.cs         vstfs:///Git/Commit/… and …/PullRequestId/… artifact URIs, built and read
GitRefs.cs              refs/heads/ and refs/tags/, and a ref's short name: the one place a prefix is cut
```

- The credential goes only to the organisation's own host and base path (`AdoOrganization.Owns`), with **three
  exceptions**, each its own code path and never a loosened check: on Microsoft's identity service
  `vssps.dev.azure.com`, profile pictures through `AdoHttp.GetGraphAvatarAsync`, to exactly the address `AdoOrganization.IsGraphAvatar`
  accepts (see [Avatars](people-notifications.md#avatars)), and the names of people mentioned by id through `AdoHttp.GetIdentitiesAsync`, to exactly the
  address `AdoOrganization.IsIdentitiesRead` accepts (below); and on Microsoft's search host `almsearch.dev.azure.com`,
  the search of a connected project through `AdoHttp.PostSearchAsync`, to exactly the three addresses
  `AdoOrganization.IsSearch` accepts (below). A further exception needs a decision in review; never widen
  `Owns`, `IsGraphAvatar`, `IsIdentitiesRead` or `IsSearch` in passing.
- **The second exception: names of mentioned people** (so that a person mentioned in a
  pull request and carried nowhere shows by name; see [Person mentions](pull-request-threads.md#mentions)). Microsoft Learn's
  Identities - Read Identities (7.1): `GET https://vssps.dev.azure.com/{organization}/_apis/identities?identityIds=
  {ids}&queryMembership=None&api-version=7.1`, scope `vso.identity` (Identity (Read)); its "By Ids" sample writes the
  ids as 32 hex digits without dashes, comma-separated.
  - `AdoOrganization.IdentitiesUri(ids)` builds it from the organisation's **name** and `Guid`s the app parsed itself,
    written by the app (`"N"`: 32 lower-case hex digits), 1 to `MaxIdentityIds` (50; the page states no limit),
    different, none empty, always in that order with those three parameters. Nothing from a payload goes into it.
  - `AdoOrganization.IsIdentitiesRead(uri)` accepts exactly that shape: https, the exact host on `IdnHost`, the default
    port and none written, no user info, no fragment, the path `/{this organisation's name}/_apis/identities` and nothing
    more or less, the query `?identityIds=` + 1 to 50 different ids of exactly 32 lower-case hex digits (not all zero)
    separated by commas + `&queryMembership=None&api-version=7.1` and nothing else (no other parameter, no other order,
    no escaped comma), no dot segments, and `OriginalString` equal to `AbsoluteUri`.
  - `AdoHttp.GetIdentitiesAsync` is the only method that sends the credential to that address: it refuses anything
    `IsIdentitiesRead` does not accept before anything is sent, checks the request's own address again right before the
    credential goes on, sends GET only, fails on a redirect (handed back or followed), is not retried, records the rate
    limit headers in `LastRateLimit`, and keeps `GET vssps.dev.azure.com/_apis/identities?identityIds=…` (no ids) as the
    path for errors and the log. It shares the sending code with `GetGraphAvatarAsync` (`GetOffHostJsonAsync`), whose
    check each public method picks itself; no caller can pass one in.
  - `IdentitiesClient.ReadAsync` reads `Dtos/IdentityRead` (`id`, `providerDisplayName`, `customDisplayName`,
    `subjectDescriptor`, `isContainer`; `descriptor`, `properties` and memberships are left out), at most 1 MB, keeps
    only ids asked for, and names each by its custom display name when set, else the provider's.
  - `Owns`, `GetFileAsync` and `IsGraphAvatar` keep their meaning and refuse that address, so a Markdown image or
    attachment there is never sent the token (`AdoHttpIdentitiesTests` checks every refusal: another host, a look-alike
    or longer host, http, another or a written port, user info, another organisation, another path, extra segments, dot
    segments escaped or not, a parameter missing, added, changed or reordered, an id that is not 32 lower-case hex
    digits, an empty or repeated id, more than 50, a fragment, a redirect).
- **The third exception: search** (the palette's row, see
  [Palette search](shell-and-panes.md#palette-search)). The Search API 7.1 is served only by the search host:
  `POST https://almsearch.dev.azure.com/{organization}/{project}/_apis/search/{resource}?api-version=7.1`, the resource
  `workitemsearchresults` (scope `vso.work`), `codesearchresults` (`vso.code`) or `wikisearchresults` (`vso.wiki`).
  What Microsoft Learn says and what is assumed: **Search** in [Quirks found](quirks.md#quirks-found).
  - `AdoOrganization.SearchUri(project, kind)` builds it from the organisation's **name** (both connection forms), the
    connected project's name as one escaped segment (a dot segment is refused) and an `AdoSearchKind`. Nothing from a
    payload and nothing typed goes into it: the text is in the body.
  - `AdoOrganization.IsSearch(uri, project)` accepts exactly that shape: https, the exact host on `IdnHost`, the default
    port and none written, no user info, no fragment, the path `/{this organisation}/{this project}/_apis/search/` and
    one of the three resources and nothing more or less, the query `?api-version=7.1` and nothing else, no dot segments,
    and `OriginalString` equal to `AbsoluteUri`.
  - It is a POST that reads, so it does not go through the action pipeline and does not loosen it: the only method is
    `AdoHttp.PostSearchAsync`, whose body is the typed `SearchRequest` (`searchText`, `$skip`, `$top`, `filters`). It
    refuses anything `IsSearch` does not accept before the token is read, checks the request's own address again right
    before the credential goes on, fails on a redirect, is not retried, and keeps
    `POST almsearch.dev.azure.com/_apis/search/{resource}` (no organisation, project or text) as the path for errors and
    the log.
  - **No redirect is followed** for any of the three: each off-host request is marked, and `AdoHttp.CreateHandler` (under
    `CreateHttpClient`) sends a marked request through a `SocketsHttpHandler` with `AllowAutoRedirect = false`, so a 307
    or 308 never sends a search's body again. The organisation's own requests follow as before. `AdoHttpRedirectTests`
    runs the app's handler against a server on this machine and counts the requests.
  - `SearchClient` searches the connected project (the path, and the filter `System.TeamProject` for work items,
    `Project` for code and wiki), at most 4 MB an answer. `Owns`, `GetFileAsync`, `IsGraphAvatar` and `IsIdentitiesRead`
    refuse the address (`AdoHttpSearchTests` checks every refusal).
- **Text answers** (`AdoHttp.GetTextTailAsync`, the one read that is not JSON; used for Builds - Get Build Log): on the
  organisation's own host and path only, like every other read; `Accept: text/plain`; the answer is read as a stream
  line by line (`TextTailReader`: UTF-8 unless a byte order mark says otherwise, `\r\n`, `\n` and `\r` end a line)
  and only its tail is kept (`TextTailLimits`: lines, kept bytes, a line's characters, and the bytes downloaded, past
  which it stops reading, also inside a line, and says so, `TextTail.ReachedDownloadCap`), with the total line count, so line numbers stay
  true. A 203, an HTML content type or a body whose first character is `<` is `SignInRequired` (the page's text is
  never kept); other failures are the same `AdoApiException`s as JSON reads (an error body is read up to 64 KB). The
  text never reaches a log line or an exception message. `BuildLogTests`.
- One `HttpClient` for the app, from `AdoHttp.CreateHttpClient()` (HTTP/2, 60 s timeout). The credential is
  added to each request by `AdoHttp`; never put it in `DefaultRequestHeaders`.
- Paths are relative to the organisation (`_apis/projects`, `{project}/{team}/_apis/...`). Escape every name a
  user can type with `AdoPath.Segment` (team `Åland Team` → `%C3%85land%20Team`). Query parameters go in an
  `AdoQuery`, never in the path; `AdoHttp` adds `api-version` (default `AdoApiVersion.Default`, or pass
  `apiVersion:` for a preview API).

### Checking the token

`TokenAccess.CheckAsync`, from **Check** and, by itself, once after a new token (`StartCheck`) and once in Connect's last step, for a connection that is not saved yet ([Settings › Connection](home-connect-settings.md#what-the-token-can-do)).
First `connectionData` (no scope): if it fails, nothing else is sent. Then one request per scope, each a call the app
already makes, through the existing clients and their token rule. All are GETs.
"Proves" is from each endpoint's Microsoft Learn page (read 2026-12-22); see
[quirks](quirks.md#quirks-found) for what that rests on.

| Scope | Request | A success proves it |
|---|---|---|
| Code | `GET {project}/_apis/git/repositories` | yes: `vso.code` only |
| Build | `GET {project}/_apis/build/builds` (`$top=1`, the last day) | yes: `vso.build` only |
| Work Items | `GET {project}/{team}/_apis/work/teamsettings` | yes: `vso.work` only |
| Project and Team | `GET _apis/projects/{id}/teams/{id}/members` (`$top=1`) | no: `vso.profile` or `vso.project`, which Code, Build, Work Items and Test include. "Not certain" |
| Pipeline Resources | none | "Not checked": only answering an approval needs it |
| Identity | `GET vssps …/_apis/identities?identityIds={the signed-in user}` | yes: `vso.identity` |
| Graph | `GET vssps …/_apis/graph/Subjects/{the signed-in user}/avatars` | yes: `vso.graph` ("Not checked" when `connectionData` has no descriptor) |
| Test Management | `GET {project}/_apis/test/runs` (`buildUri` of build 1, `$top=1`) | yes: `vso.test` |
| Wiki | `GET {project}/_apis/wiki/wikis` | yes: `vso.wiki` |
| Wiki for editing | none | "Not checked": only a save needs it, `vso.wiki_write` |
| Variable Groups | `GET {project}/_apis/distributedtask/variablegroups` (`$top=1`) | yes: `vso.variablegroups_read`. [Editing](library.md#editing-a-group): "Not checked" |

The reads go one after the other over `AdoHttp.WithoutRetries()`, so a
throttled one is not sent again. After a 429 (or a 503 with `Retry-After`) or no answer the rest is "Could not check"
without being sent. Before each read the check stops when the connection or its generation changed, or when Settings was
left (`TokenTabViewModel.StopChecking`, only for a check the button started); then it has no result. A check asked for while
one runs is that one.

What goes with the token or the stored lists is forgotten around the deletion, before and after it
(`TokenAccess.ForgetAsync` says why; `KeptTokenCheckTests`).

The result is kept with the connection's local data (`TokenAccess.CheckKey`, `token-check`): the scopes, each one's result,
the project it was made in and the time; never the token. Settings reads it when the page opens, so nothing is sent after a
restart. Another project or team keeps it; a new token, Clear stored lists and Disconnect delete it (`KeptTokenCheckTests`).

### What is kept of a write

`WriteScopes` (`Shared/Connection/WriteScopes.cs`) is the one table of each action's scope and the words for it.
`ActionPipeline.TrackWrite` calls `TokenAccess.Track(name)` when a write starts, and reports how it ended:

- kept: the project's id, the scope, those words, whether it was refused and when, in the snapshot store under the
  connection (`token-writes`). Nothing else: no subject, address, text or token. Per project and scope there are at most
  two: the last success that proves it, and the last refusal since anything worked.
- any success ends a kept refusal of its scope, also one that proves nothing (below).
- a success is kept unless the entry has `ProvesOnSuccess: false` (comments, likes and thread status, which another
  scope also allows; answering an approval, for which the documentation names two scopes).
- only a 403 on the write itself is kept as refused; not a 403 on a read before it, not a 401 (about the token; but for a
  tag's message, `Reads401AsRefused`), and not when part of the write was accepted (`ActionFailedException.PartWay`).
- dropped when the token or connection changed while the write ran; deleted on Disconnect, a changed token and Clear
  cached data.

Keeping it is best effort: a store that fails (a full disk, a locked database) loses only what was seen, and
`TokenAccess.Saved` never faults, so Disconnect, Clear stored lists and a new token do not depend on it. Disconnect
deletes the token before anything else that can fail, and disconnects even when the cached data cannot be deleted (the
notice then says so).

A new write adds its action name to `WriteScopes`, or, when a pull request and a work item share the name (the tag
actions), a key of its own given as `ActionRequest.ScopeKey` (`ConfirmDialogPlainWordsTests` and `WriteScopesTests` check it).

### Adding an endpoint

A call under a token scope the app does not list yet adds it to `TokenScopes` (see [Connect](home-connect-settings.md#connect-and-my-work)).

The PR update endpoint also accepts a completion-options-only PATCH. For the conditions under which the app sends one,
see [Make optional](pull-request-checks.md#make-optional).

1. Write the DTO as a `sealed record` in `Dtos/`, with only the fields we read, nullable where Azure DevOps may
   leave them out. Enums get `[JsonConverter(typeof(TolerantEnumConverter<TEnum>))]`, a member named `Unknown`,
   and the other members numbered as Azure DevOps numbers them.
2. Register it in `AdoJsonContext` with `[JsonSerializable]`, and its list as `AdoList<TDto>` if it comes in the
   `{ "count", "value" }` envelope.
3. Add a method to the area's client: `GetAsync` for one object, `GetPagedAsync` for lists that page with the
   `x-ms-continuationtoken` header (`GetPagedListAsync` when only the first so many are wanted), `GetPagedBySkipAsync` for `$top`/`$skip` lists, `PatchJsonPatchAsync` for
   work item updates, `PatchOnceWithoutBodyAsync` for a PATCH whose definition has no body and whose answer is not read (Re-queue a check: only
   the status decides). Every method takes a `CancellationToken`.
4. Add an invented fixture under `tests/DevOpsDeck.AzureDevOps.Tests/Fixtures/` and a test that checks the URL
   (with escaping) and the mapping, using `TestAdo` / `FakeHandler`.

DTOs are the wire format only. A feature slice maps them to its own models in its query; view models never
hold a DTO, so an Azure DevOps quirk never reaches a view.

### Deployments and Releases client

What the Deployments and Releases pages call. Every one is on the
organisation's own host (no new exception to the token rule), api-version 7.1 (each Learn page says 7.1, not preview),
and its request path in errors and the log has no query or body. What each is for:

| Method | Call | Used by |
|---|---|---|
| `BuildClient.ListDefinitionRunsAsync` (`DefinitionQuery`) | Builds - List: `definitions`, `tagFilters` (one tag; a comma refused), `statusFilter`, `resultFilter`, `queryOrder=queueTimeDescending`, `$top`, one page | a target's runs (by its run tag, or untagged) |
| `Build.Tags`, `LastChangedDate`, `TemplateParameters` (`GetTemplateParameter`), `Parameters` | fields of every builds list answer, as init properties (existing callers unchanged) | run tags, "run unchanged?", the `when` condition and a redeploy's source |
| `GitClient.ListTagsAsync` (`TagsQuery`) | Refs - List: `filter=tags/{prefix}&peelTags=true&$top=1000`, continuation token, at most `MaxTags` (2000) | version tags; `GitRef.CommitId` is the peeled id, else the ref's |
| `GitClient.ListBranchesAsync` (`BranchesQuery`) | Refs - List: `filter=heads/{prefix}&$top=1000`, one page (a full one: there may be more) | Deploy from a branch: the branches a mode allows |
| `GitClient.GetBranchAsync` | the same with the whole name, answered only by the exact name; a full page without it is an error, not "gone" | Deploy from a branch: before the dry run and before the send |
| `GitClient.GetAnnotatedTagAsync` | Annotated Tags - Get | an annotated tag's own date |
| `GitClient.GetCommitsAsync` (`CommitIdsBody`) | Commits - Get Commits Batch by `ids`, 100 per call | a lightweight tag's commit date |
| `GitClient.GetCommitRangeAsync` (`CommitRangeBody`, `GitVersionDescriptor`) | Commits - Get Commits Batch, `itemVersion` = the older end, `compareVersion` = the newer, `$top` = cap + 1 (`MaxRangeCommits`, 1000) | what is in a version (`GitCommitRange.MayHaveMore`) |
| `GitClient.GetCommonCommitAsync` (`CommonCommitQuery`) | Diffs - Get `diffs/commits`, two commits, `$top=1`; reads `commonCommit` only | "does A contain B" is `commonCommit == B` (the rule lives in the slice) |
| `WorkItemsClient.QueryArtifactUrisAsync` | Artifact Uri Query - Query, 500 URIs per call | the work items of a version's commits |
| `ArtifactUris.Commit`, `PullRequest`, `TryParse` (`GitArtifact`) | the URIs both ways (`%2F` written, `%2F` or `/` read, ids as GUIDs) | the pull requests and commits a work item or version names |
| `WorkItem.Relations` (read with `WorkItemsClient.GetDetailsAsync`), `WorkItemRelation` (`IsArtifactLink`, `Name`) | Work Items - Get Work Items Batch with `$expand: all` and no fields | a work item's pull requests and commits |
| `PipelinesClient.RunAsync`, `PreviewRunAsync`, `RunBody`, `PreviewBody` | Runs - Run Pipeline: `resources.repositories.self.refName` (and `version`, the commit, for a chosen branch), `templateParameters` (text, in order), `previewRun: true` for the dry run | Deploy and Redeploy, the dry run first |
| `BuildClient.RetryStageAsync(…, allJobs)`, `RetryStage(allJobs)` | Stages - Update: `forceRetryAllJobs: true, retryDependencies: false`; `RetryStageBody` (failed jobs) is unchanged | Roll back |

Settings › Team profile added one read, for its work item field pick list: `WorkItemsClient.ListFieldsAsync`
(`WorkItemFieldInfo`: Fields - List, `GET {project}/_apis/wit/fields`, one answer; `WorkItemFieldsClientTests`).

Not added: `stagesToSkip` and the Environments resources (not used), Pull Request by id (it
exists: `GitClient.GetPullRequestAsync`). Tests: `DeploymentsClientTests`; fixtures `deploy-builds.json`,
`tag-refs.json`, `annotated-tag.json`, `commits-batch.json`, `diffs-commits.json`, `artifact-uri-query.json`,
`workitems-relations.json`, `pipeline-run.json`, `pipeline-preview.json`, `error-preview-run.json`.

### Test results and coverage client

`TestClient` (`ActiveConnection.Tests`) reads a build's test results and code coverage for the run pane's Tests and
Coverage sections and a pull request's build checks (see [Tests and coverage](run-logs-and-tests.md#tests)). Every
read is on the organisation's own host, its path built from the project (`AdoPath.Segment`) and the app's own ints, with
`AdoQuery` parameters, so no address comes from an answer; each answer is read with `AdoHttp.GetBoundedAsync` (JSON, at
most `MaxResultBytes` / `MaxCoverageBytes`, 4 MB each, whether the size is declared or only found while reading; an error
body at most 64 KB). Scope: `vso.test` (Test Management (Read)). From Microsoft Learn (read 2026-12-18):

| Method | Call | Host and version | Documented |
|---|---|---|---|
| `ListRunsForBuildAsync` (`RunsQuery`) | Runs - List: `GET {project}/_apis/test/runs?buildUri=vstfs:///Build/Build/{id}&includeRunDetails=true&$top=100` | own, 7.1 | yes |
| `ListFailedResultsAsync` (`FailedResultsQuery`) | Results - List: `GET {project}/_apis/test/Runs/{runId}/results?outcomes=Failed,Error,Timeout,Aborted&$top=` (1 to 1000), one page | own, 7.1 | yes |
| `ListResultsAsync` (`ResultsQuery`) | Results - List: `GET {project}/_apis/test/Runs/{runId}/results?[$skip=&]$top=` (1 to 1000; `$skip` only above 0), any outcome: the run pane reads the first (`$top=1`) and the last (`$skip={total-1}&$top=1`) result to name a test run by its assembly | own, 7.1 | yes |
| `GetCoverageModulesAsync` (`CoverageModulesQuery`) | Code Coverage - Get Build Code Coverage: `GET {project}/_apis/test/codecoverage?buildId={id}&flags=1` (modules, no functions or blocks) | own, 7.1 | yes |
| `GetCoverageSummaryAsync` (`CoverageSummaryQuery`) | the same path without `flags`, api-version `7.1-preview.1` (`CoverageSummaryApiVersion`) | own, 7.1-preview.1 | **assumed**: only the .NET and JS client libraries document it on this host (see [Quirks found](quirks.md#quirks-found)) |

Not built, because Learn serves them only from `vstmr.dev.azure.com` (the test results service, 7.2-preview), which the
token rule does not allow: Result Summary By Build, Result Details By Build, Results By Build, the test results
`codecoverage` summary, per-file coverage (`codecoverage/sourceview`, `filecoverage`: a POST with `vso.test_write`), and a
test run's coverage. `TestClientTests` checks that such an address is refused by `Owns`, `GetFileAsync` and `BuildUri`.
Run Statistics (`_apis/test/runs/{id}/Statistics`) is documented on the own host but not needed: Runs - List with
`includeRunDetails` already carries `runStatistics`. DTOs in `Dtos/TestResults.cs`: every field nullable, outcomes and
states as strings; a test run's `pipelineReference` (stage, phase, job and their attempts: `TestPipelineReference`) and
a coverage entry's `configuration` (`CoverageConfiguration`) are read when sent. Each type is registered once in
`AdoJsonContext`.

### Errors

Every failure is an `AdoApiException` whose `Message` is safe to show (the token is redacted from anything the
server echoes, and HTML bodies are never included). `Kind`:

| Kind | When |
|---|---|
| `SignInRequired` | HTTP 203, or an HTML body where JSON was expected: an expired or missing token |
| `Unauthorized` | 401: wrong, expired or revoked token |
| `Forbidden` | 403: the token lacks a scope, or the user a permission |
| `NotFound` | 404 |
| `RateLimited` | 429 (or 503 with `Retry-After`) after the retries ran out, or a `Retry-After` above the cap |
| `Server` | 5xx |
| `Network` | no answer: offline, DNS, timeout |
| `Unexpected` | anything else, or JSON that does not fit the DTO |

`ServerMessage` and `TypeKey` come from Azure DevOps's JSON error body (`message`, `typeKey`) when there is one.
Throttled requests are retried up to 3 times, waiting `Retry-After` (or 2 s, doubling), but never longer than
30 s; no other failure is retried. What must not happen twice is sent once: after a 503 the real run, a stage's retry, an
approval, a comment, a re-queued check (`PostOnceAsync`, `PatchOnceAsync`, `PatchOnceWithoutBodyAsync`) and a created work item (`PostJsonPatchOnceAsync`) are not resent:
they may be done; after a 429 they are, but not an edited text (`PatchOverReadAsync`, see [Editing a text](pull-request-threads.md#editing-a-text)). `AdoHttp.LastRateLimit` holds the latest `X-RateLimit-*` / `Retry-After`
headers for the sync engine.

### Slowed down

Azure DevOps holds a user's requests back before it refuses any, and says how long in `X-RateLimit-Delay` (seconds, with
decimals). `AdoRateLimitStatus.Delay` has it. `AdoHttpOptions.OnRateLimit` is called with every answer that has a
rate-limit header or is a 429, retried ones too. An answer with only the delay does **not** replace `LastRateLimit`: it
says nothing about what is left or how long to wait, and would end a `Retry-After` that `AvatarSource` still keeps. The
phone app sets no `OnRateLimit`.

The desktop app's `Shared/Connection/Slowdown` (`AppServices.Slowdown`) gets them. It sends nothing and changes no wait.

- **Log** (area `ratelimit`): a line when requests begin to be held back (this one's delay, limit, remaining); while it
  goes on at most one a minute, with how many since the line before, the longest and the total; one with the totals when
  none has been for five minutes (`Slowdown.Quiet`). One line for each 429, or 503 with `Retry-After`, with the wait asked
  for. Never `X-RateLimit-Resource`: it is free text of the service.
- **The window**: `IsSlowed` while a request was held back one second or more (`Noticeable`) or refused in the last five
  minutes, or for as long as a longer `Retry-After`. The footer says it ([Shell](shell-and-panes.md#side-pane)).
  A change of connection leaves it until it runs out.

`fixtures/slowed-down` answers with the headers ([running](running-and-screenshots.md#another-teams-fixtures)). What must
change together: a header read: `AdoHttp.RecordRateLimit`, `AdoRateLimitStatus`, `RateLimitTests`; a rule or a line:
`Slowdown`, `SlowdownTests`, `LogSafetyTests`; the line's place: `PaneFooter`'s theme, `SlowdownWindowTests`,
`SettingsViewModel.ShowsFooter`.

What the client and the slices rest on that is not checked against Azure DevOps, by area, is in
[quirks.md](quirks.md#quirks-found).
