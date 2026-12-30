# DevOpsDeck

A native desktop app for Azure DevOps: pull requests, pipelines, deployments and sprints in one fast window.
Built with .NET 11 and Avalonia 12 (Fluent theme, no Electron or web views), Windows first, macOS second.

## How to read these guides

This file is the root guide: read it fully. Before writing code, read the guides named below for your
change (two: both).

| Guide | What it covers | Read it when you touch… |
|---|---|---|
| [shell-and-panes.md](docs/agents/shell-and-panes.md) | The window: rail, page registration (`ShellBuilder`), palette, `FeatureContext`, pane focus and keys, the side pane and its layout, the footer, Copy, the settings file | `src/DevOpsDeck.App/Shell/`, `Shared/Panes/`, `Shared/Items/`, `Shared/Settings/`; a new page, palette command or key; anything opened beside; a pane page's layout or footer; `tests/…/Shell/`, `PaneKeysTests`, `NarrowLayoutTests` |
| [main-area.md](docs/agents/main-area.md) | A side tab's item in the main area and back: the ways in, the steps back, the selection's tab, its keys, "Show in …", the layout | `Shared/Items/MainItemViewModel`, `Shell/SidePane/MainItemView`, `PaneLayout.Place`, `IItemListPage`; the side pane's tabs or the window's layout |
| [platform.md](docs/agents/platform.md) | Sync, secrets, the connection and profiles, logging, the start-up path and its budget, the Azure DevOps client (adding an endpoint, errors, the token rule and its exceptions) | `Shared/Sync/`, `Shared/Secrets/`, `Shared/Connection/`, `Shared/Profiles/` (and how one edited in Settings is applied and exported), `Shared/Logging/`, `src/DevOpsDeck.AzureDevOps/`; a new endpoint or DTO; a new list or `SyncSource`; what a cached value holds; a profile field; a new log line; `Program.cs`, `App.axaml.cs` or anything that runs before the first frame; `tools/startup/` |
| [azure-cli.md](docs/agents/azure-cli.md) | Azure CLI sign-in | `AzureCli*`; **starting `az`** |
| [rate-limits.md](docs/agents/rate-limits.md) | Being slowed down | `Slowdown` |
| [projects.md](docs/agents/projects.md) | A session, its projects, their items, writes, load, stored keys | `Shared/Connection/`; `ProjectPace`; **anything stored under a key**; **an `ItemRef`** |
| [core.md](docs/agents/core.md) | Core, the code shared with the phone app: its contents, moving files | `src/DevOpsDeck.Core/`; a new loader, model or rule; moving code between the projects; a package reference of Core |
| [android.md](docs/agents/android.md) | The phone app: projects, building, requests, connecting, token, lock, links, Settings, storage | `src/DevOpsDeck.Android/`, `src/DevOpsDeck.PhoneUi/`, `src/DevOpsDeck.Phone/`, `src/DevOpsDeck.Phone.Fixtures/`, `tests/DevOpsDeck.Phone.Tests/`; a Core loader's request |
| [android-release.md](docs/agents/android-release.md) | Release, key | `*apk.ps1`, `PhoneVersion.targets`; **its signing key** |
| [android-writing.md](docs/agents/android-writing.md) | Writing | **anything the phone sends** |
| [android-my-work.md](docs/agents/android-my-work.md) | My work | `MyWork`, `My*View` |
| [android-tests.md](docs/agents/android-tests.md) | Tests | `TestsPage`, `TestWords`, `TestViews` |
| [android-team.md](docs/agents/android-team.md) | Profile, versions | `src/DevOpsDeck.Phone/Team/` |
| [android-deploying.md](docs/agents/android-deploying.md), [android-tagging.md](docs/agents/android-tagging.md) | Deploying, tagging | `DeployPage`, `DeploymentStarts`, `TagPage` |
| [android-code.md](docs/agents/android-code.md) | Code | `FileView`, `CodeBar` |
| [android-wiki.md](docs/agents/android-wiki.md) | Wiki | `src/DevOpsDeck.Phone/Wiki/`, `WikiViews` |
| [android-projects.md](docs/agents/android-projects.md) | Projects | **anything the phone stores** |
| [android-token-check.md](docs/agents/android-token-check.md) | Token check | `TokenCheck*` |
| [iphone.md](docs/agents/iphone.md) | The iPhone app | `src/DevOpsDeck.iOS/`, `iphone.yml` |
| [actions.md](docs/agents/actions.md) | The confirm-then-send pipeline: `ActionRequest`, message and comment fields, preview, `BoundActions`, two-phase forms | `Shared/Actions/`; **any new write to Azure DevOps**; a new action button or palette action on a selection |
| [quirks.md](docs/agents/quirks.md) | What the client and slices rest on that is documented, assumed or confirmed, by area | a rule that depends on Azure DevOps behaviour; before trusting a field, a paging rule or an address form |
| [running-and-screenshots.md](docs/agents/running-and-screenshots.md) | Fixture mode (the manifest's entries), every app argument (`--view`, `--action`, `--screenshot`, …), the screenshot commands and policy | `fixtures/`, `Shell/Fixtures/`; **a fixture**; a new `--action` name or argument; **a screenshot**; running the app |
| [home-connect-settings.md](docs/agents/home-connect-settings.md) | The Connect page (change and first-time modes, profile import), home (My work), the Settings page, Settings › Team profile (the profile editor) | `Features/Connect/`, `Features/MyWork/`, `Features/Settings/` (and `ProfileEditor/`) |
| [pull-requests.md](docs/agents/pull-requests.md) | The Pull requests page and pane: groups, views, filters, abandoned ones, the row, the tabs, what is read and when, review state and flag, drafts, auto-complete and merge strategy, tags, the fixtures | `Features/PullRequests/`, `Shared/Tags/`, `fixtures/default/pullrequests/`, `fixtures/stress/` |
| [pull-request-checks.md](docs/agents/pull-request-checks.md) | A pull request's checks: which count, where one leads, why it failed, its tests, a newer run, Re-queue, Make optional | `PullRequestChecks`, `PullRequestRules.Checks`, `CheckLinks`, `CheckTests`, `RunFailure`, `NewerRuns`, `RequeueCheck`, `MakeCheckOptional` |
| [pull-request-threads.md](docs/agents/pull-request-threads.md) | The Comments tab: which threads show, their order, steady reloads, thread actions, likes, mentions, suggesting people while typing | `PullRequestComments`, `ThreadRow`, `PullRequestMentions`, `PullRequestMentionSources`, `Shared/Mentions/`; anything that sends or shows a comment |
| [draft-comments.md](docs/agents/draft-comments.md) | Comments written and not published: the file on disk, "Save as draft", the cards, where a line is now, publishing without ever sending twice | `Shared/Drafts/`, `PullRequestDrafts`, `PublishDrafts`, `DraftRules`, `ActionRequest.WithDraft`; **a change to how a comment is sent** |
| [diff-viewer.md](docs/agents/diff-viewer.md) | The Files tab, the file tree and viewed marks, a file's diff, find and the matching word, comments in the diff, the changes since my last review, one commit's changes, measuring them | `DiffFiles`, `FileDiffViewModel`, `DiffThreads`, `FileTree`, `ReviewSince`, `CommitDiffViewModel`, `DiffView`, `Shared/Design/Diff/`, `tools/fixtures/make_diff_4821.py`, `make_commits_4821.py`, `make_stress.py` |
| [limited-access.md](docs/agents/limited-access.md) | A person who may not see everything: when a page, block, notification or item is left out, what is asked again | `Shared/Access/`, `LeftOutLine`, `ItemRefusals`, `fixtures/work-items-only/`; **a new list, page, home block, notification kind or item kind** |
| [merge-queue.md](docs/agents/merge-queue.md) | The Merge queue page: when it exists, groups, the row, the read, its priority actions, notifications, its form | `Features/MergeQueue/`, `MergeQueueForm`, `Shared/Settings/MergeQueuePageSettings.cs`, `LoadPullRequests.MergeQueueAsync`, the label calls in `GitClient`, `fixtures/default/pullrequests/statuses-48*.json` and `label-*.json` |
| [work-items-sprints.md](docs/agents/work-items-sprints.md) | Sprint phase rules, the Sprints page (team items, scope, filters), work items (rows, the pane, its tabs, comments, actions, states and colours), environments of a work item | `Features/Sprints/`, `Features/WorkItems/`, `fixtures/default/workitems/`, `iterations.json`, `tools/fixtures/make_workitem_*.py` |
| [reactions.md](docs/agents/reactions.md) | Reactions | `*Reaction*` |
| [images.md](docs/agents/images.md) | Images | `Shared/Images/`; **anything that uploads a file** |
| [wiki.md](docs/agents/wiki.md) | The Wiki page, editing | `Features/Wiki/`, `WikiClient`, `WikiLink`, `make_wiki.py`; **an Avalonia upgrade** |
| [edit-work-item.md](docs/agents/edit-work-item.md) | Edit: what it reads, sends, keeps | `EditWorkItem*`, `WorkItemEdit*` |
| [backlog-levels.md](docs/agents/backlog-levels.md) | The Backlog view's levels above the requirement level: requests, creating, rearranging | `BacklogLevels`, `TeamBacklog.Levels`, `LoadBacklog.RunLevelAsync`, `OrderQueue`; anything that decides by a work item type's name |
| [pipelines.md](docs/agents/pipelines.md) | My runs on home, hiding a run, the run pane, stages, rerun and cancel, the Pipelines page, Run new | `Features/Pipelines/`, `fixtures/default/pipelines/`, `tools/fixtures/make_pipeline_windows.py`, `make_pipeline_list.py`, `make_run_new.py` |
| [library.md](docs/agents/library.md) | Variable groups, nothing stored | `Pipelines/Library/`, `VariableGroupsClient`, `make_library.py` |
| [run-logs-and-tests.md](docs/agents/run-logs-and-tests.md) | A run's job logs (steps, reading, following a running job) and its Tests and Coverage tabs | `JobLogViewModel`, `JobLogLayout`, `RunTestsViewModel`, `RunTestRules`, `CoverageTreeRules`, `PipelineRunItemTab`, `Shared/Design/LogText/`, `tools/fixtures/make_logs.py`, `make_tests_coverage.py` |
| [deploy-approvals.md](docs/agents/deploy-approvals.md) | Deploy approvals: mine and others', never answered blind, the newer-run warning, answering once | `ApprovalRules`, `ApprovalLists`, `AnswerApproval`, `ApproveDeployment`, `RejectDeployment`; **anything that answers an approval** |
| [deployments-releases.md](docs/agents/deployments-releases.md) | The profile's deploy targets and versioning in use: the Deployments core and page, Deploy / Redeploy / Roll back, the Releases page and its rules | `Features/Deployments/`, `Features/Releases/`, `Shared/Profiles/Version*`, `fixtures/default/deployments/`, `fixtures/default/releases/` |
| [tags.md](docs/agents/tags.md) | Creating a tag: a version's dialog and any other tag's, its ways in, choosing a commit and its build, the message and its scope, never moving or deleting one | `Features/GitTags/`, `VersionTagForm`, `VersionTagChoices`, `TagVersion`, `GitClient.Tags`, `tools/fixtures/make_tags.py`; **anything that writes a ref** |
| [deployment-cards.md](docs/agents/deployment-cards.md) | The Deployments page's cards: columns, words, keys | `DeploymentCard*`, `EnvironmentColumnsPanel` |
| [ways-to-deploy.md](docs/agents/ways-to-deploy.md) | A deployment's plan, branches, what runs now, the guards every way to production shares | `DeploymentPlan`, `DeployLastLook`, `DeployToTarget`, `DeploySourceField`, `DeployGuards`; **a new write that can start or approve a run** |
| [people-notifications.md](docs/agents/people-notifications.md) | Avatars, the person card, notifications, Windows toasts, the tray, polling while hidden, the single instance | `Shared/People/`, `Shared/Notifications/`, `Shell/NotificationService`, the tray and single instance in `Shell/`, `tools/notifications/`, `tools/fixtures/make_avatars.py`; anything that shows a person |
| [markdown.md](docs/agents/markdown.md) | `MarkdownView`: what renders, the HTML rule, work item HTML, details, inline tags, mentions, emoji, images and links (the host rule), code colours | `Shared/Design/Markdown/`, `MarkdownView`, `MentionChip`, `PersonMention`; a description, comment or work item text; a MarkView or TextMate upgrade |
| [diagrams.md](docs/agents/diagrams.md) | Mermaid diagrams | `Shared/Design/Diagrams/`, `DiagramBlocks`, `LargeDiagram*`, `tools/fixtures/diagrams.py`; **an upgrade of Mermaider** |
| [local-checkouts.md](docs/agents/local-checkouts.md) | Linking a repository to a local clone and opening a pull request's files in an editor: safe paths, what is never read, logged or sent | `Shared/Checkouts/`, `Features/Settings/LocalFolders*`, `PullRequestDetailViewModel.Checkouts.cs`, `fixtures/default/checkouts.json`; anything that reads a local folder or starts a program |
| [send-to-claude.md](docs/agents/send-to-claude.md) | "Send to Claude": the rules (nothing submitted, everything from others is data, what never goes into the text), the prompt texts, the links, the handoff files | `Shared/Claude/`, the `*.Claude.cs` parts of the panes; a prompt text; anything that hands text to another program |
| [help.md](docs/agents/help.md) | The in-app help: topics, the `help` item kind, its commands | `Features/Help/`, `tools/help/`; a help topic or picture; a "?" beside a setting |
| [updates.md](docs/agents/updates.md) | In-app updates: the signed file, installing, putting back, the key | `Shared/Updates/`, `UpdateInstaller`, `UpdateStart`, `tools/release/`, `release.yml` |
| [code-health.md](docs/agents/code-health.md) | Eleven rules, each with its check | **every change to code or to a guide** |
| [design-system.md](docs/agents/design-system.md) | Tokens, themes, icons, the rules for views, readable width, the log view, contrast, adding a token or control, the gallery, the app icon | `Shared/Design/` (tokens, `Controls/`, `Gallery/`), any `.axaml` view; **a new token or control**; **a row's layout**; colours, sizes, fonts; `tools/app-icon/`; `docs/design/` |

The rules of this file apply to every guide; nothing in a guide relaxes them.

## Layout

```
DevOpsDeck.slnx                 the solution (all projects but DevOpsDeck.Android and DevOpsDeck.iOS)
global.json                     pins the .NET 11 SDK and the Microsoft.Testing.Platform test runner
Directory.Build.props           net11.0, nullable, warnings as errors, code style enforced in build
Directory.Packages.props        central package versions (never put Version= on a PackageReference)
src/
  DevOpsDeck.AzureDevOps/       UI-free Azure DevOps REST client (AOT compatible, no Avalonia references)
  DevOpsDeck.Core/              loaders, models and rules without a UI, shared with the phone app (AOT compatible, no Avalonia
                                references); the same Features/ and Shared/ folders and namespaces as the app, so a folder
                                named below may be in both projects (see docs/agents/core.md)
  DevOpsDeck.App/               the Avalonia desktop app
    Features/                   one folder per feature slice (MergeQueue/: the merge queue page and its priority toggle;
                                Deployments/: the deploy targets' data, rules and page;
                                Releases/: the release rules and the Releases page; see "Deployments and Releases";
                                GitTags/: the dialog that creates a tag, for the slices that offer it, and "New tag…";
                                Help/: the in-app help topics, their pictures and the help item kind;
                                Search/: the palette's code and wiki search and the addresses their results open;
                                Wiki/: the Wiki page and a wiki page as an item)
    Shared/                     code used by two or more slices:
      Design/                   the design system (see "Design system"): tokens and themes, Controls/, Diagrams/, Diff/, Markdown/,
                                LogText/, TextFind/ (the find box's search and the matching word, shared by the job log
                                and the diff), Gallery/, ListKeyboard (the key router's view side), ListPaneSplitter, PaneStage
      Lists/                    RowSelection<TRow> (one list's selection, chained across lists), RowCache (rows kept by key),
                                TimeText (ages, "Updated"), SelectionLoad (data loaded on demand for the selected row), WordText ("a, b and c", a count with
                                its noun, a capital first letter: never written again in a slice)
      Panes/                    PaneFocus (which pane has the focus, which are hidden), PaneKeys (the key router),
                                KeyRepeat and HeldKey (a held action key acts once),
                                IPanePage, IPaneSubject (a pane page's row), LinkCursor, ISidePane, PaneLayout (the page
                                area's columns), ProjectPanels (a page over all projects), PaneFooterHints (what the one footer shows), FooterKey (a side pane
                                tab's own keys in it)
      Items/                    ItemRef, IItemTab, ItemTab<TData>: an item opened by id; SidePaneViewModel: the side pane's
                                tabs; IItemOpener, ItemLinkList: links that open beside (see "Side pane"); ItemAddresses:
                                the one parser of the organisation's item links (text links, the palette), ItemPeek: an
                                item's palette row, KindIcons: each kind's one icon (its rail page's)
      Settings/                 app settings JSON, the data folder (AppPaths), ListPaneWidth, SidePaneWidth,
                                MergeQueuePageSettings (the Merge queue page's switch and chosen queue)
      Notifications/            NotificationKind, NotificationEvent and NotificationContext (what a slice's rule gives and
                                gets), NotificationFeed (a kind's lease and rule), INotifier and LogNotifier,
                                WindowsToastNotifier, ToastContent (a toast's XML, tag and group), NotificationActivation
                                (a click's arguments), NotificationRegistration (the registry keys), Windows/ (the interop:
                                WinRT toasts, the COM activator, HKCU) (see "Notifications"; the service itself is
                                Shell/NotificationService)
      Connection/               the active Azure DevOps connection (ConnectionService, ActiveConnection), DescriptionImages
                                (images in Markdown)
      AzureCli/                 signing in with the Azure CLI in place of a token: finding and running it, its token in memory (see azure-cli.md)
      Claude/                   "Send to Claude": the prompt builder, the three links, the dialog, the handoff files
                                (see "Send to Claude")
      Drafts/                   comments written and not published: one file per organisation (see "Draft comments guide")
      Checkouts/                local clones linked to repositories, reading .git, safe paths, opening files in an editor
                                (see "Local folders")
      Logging/                  IAppLog, FileAppLog, LogText (the log file; see "Logging")
      Sync/                     snapshot cache, polling sync sources, ConnectionShared<T> leases (IPollingLease), ConnectionList<T>
                                (the base of every polled list), DailyList (read once a day), SharedRead (one answer for several
                                lists), keyed list differ,
                                AppVisibility and PowerStatus (window seen, battery saver),
                                RequestGate (a refresh's request limit), INotificationMemory (what was notified),
                                ReadMarks (which read an applied value came from)
      Secrets/                  ISecretStore: Windows Credential Manager, macOS Keychain, in-memory
      People/                   PersonKey (who an avatar shows), IAvatarSource and AvatarSource, PersonDescriptors
                                (descriptors learned per connection), IdentityNames (people read by id for mentions),
                                MentionedPeople, PersonSignInNames, PersonFacts and IPersonCardActions (the person card)
                                (see "Avatars")
      Profiles/                 *.profile.json model and reader (with ProfileValidation and ProfileLines: errors name the
                                line), ProfileDocument (a profile's text as a JSON tree: read, written, rebuilt from what a connection keeps),
                                ConnectionProfile (what the connection keeps), DeploymentSettings (environments,
                                deploy targets, Deploy and Redeploy, versioning), VersionPattern, VersionNumber and
                                VersionNames (a version tag read with versioning.tag: the one parser both slices use)
      Mentions/                 suggesting while @, # or ! is typed in a comment or a long text: the text model and the list's state (Core), what a pane showed lately
      Tags/                     the tag editor and picker of a pull request and a work item, the tags' names and colours
      Access/                   what the signed-in person may not see: the areas and the rule (Core), what is kept, asking again
      Updates/                  the signed update file: its key, reading and checking it, looking once a day, the download, the exchange of the app's exe (see updates.md)
      Images/                   images added to a text: checked and cleaned (Core), their list, preview and upload (see images.md)
      Actions/                  the confirm-then-send pipeline for every write to Azure DevOps (see "Actions")
    Shell/                      main window, rail, navigation, command palette, arguments, Fixtures/ (fixture mode),
                                SidePane/ (its view), the notification service, tray and single instance, the probes
    Assets/                     AppIcon.ico (generated, see "App icon")
  DevOpsDeck.Phone/             the phone app without its screens: what it reads, stores and may send (see docs/agents/android.md)
  DevOpsDeck.Phone.Fixtures/    the invented Azure DevOps of the phone app's fixture build and tests
  DevOpsDeck.PhoneUi/           the phone apps' screens (Avalonia), shared by Android and iOS; no platform code
  DevOpsDeck.Android/           the Android app around them; not in the solution, needs the Android workload
  DevOpsDeck.iOS/               a trial of an iPhone app, not in the solution (see docs/agents/iphone.md)
fixtures/default/               invented Azure DevOps responses for fixture mode (see "Fixture mode")
fixtures/work-items-only/       the default set for a person who may only see work items (it refuses the rest)
fixtures/azure-cli/             the default set, signed in with an invented Azure CLI
fixtures/other-team/            a second project whose team works in another way: its own process, no profile (generated)
fixtures/five-environments/     that team with a profile of five environments with long names (generated)
fixtures/two-projects/          the default set with that team's project as a second one of the organisation
fixtures/runs-on-their-way/     the default set with unfinished runs that the app did not start (generated)
fixtures/run-again/             the default set where a deploy stage was run again (generated)
fixtures/slowed-down/           the default set while Azure DevOps holds requests back (the rate limit's headers)
fixtures/stress/                three invented pull requests with many threads and files, for --timing-probe (generated)
profiles/                       example.profile.json (invented)
docs/design/                    the eighteen committed pictures and app-icon-sizes.png (see "Screenshots")
docs/releases/                  one file per version, <major.minor>.md: what it can do, for its users (see "Releasing")
CONTRIBUTING.md                 how to build, test and send a change, for people outside
.github/workflows/              pull-request.yml (a public repository's checks), ci.yml (by hand) and release.yml (by hand or a
                                tag); see "CI" and "Releasing"
.claude/                        settings.json (agent permission allowlist), skills/run (start, open a view, screenshot)
tests/
  DevOpsDeck.AzureDevOps.Tests/ TUnit tests for the client
  DevOpsDeck.App.Tests/         TUnit tests without a visual tree (the fast set), mirrors the app's folders; Support/
                                holds the test helpers, compiled into DevOpsDeck.App.UiTests too (linked files)
  DevOpsDeck.App.UiTests/       TUnit tests on Avalonia's headless platform (windows, layout sweeps, keys, rendering),
                                mirrors the app's folders; the only project with Avalonia.Headless; Support/HeadlessApp
                                (the one headless session) and LayoutWidths (the widths a sweep checks)
  DevOpsDeck.Phone.Tests/       TUnit tests for DevOpsDeck.Phone and the text of the phone apps and their screens (in the fast set)
  DevOpsDeck.SwapApp/           an invented app of one exe, which UpdateInstallTests start and kill (see updates.md)
tools/
  app-icon/                     the app icon: AppIcon.svg (reference), make_icon.py (draws it), AppIcon.png (1024)
  fixtures/                     make_attachment.py: draws the invented attachment and the image to upload in fixtures/default;
                                make_avatars.py: draws the invented profile pictures (abstract faces, fixed seed);
                                make_stress.py: writes fixtures/stress (fixed seed, so it is the same every run);
                                make_other_team.py: writes fixtures/other-team;
                                make_five_environments.py: writes fixtures/five-environments;
                                make_runs_on_their_way.py: writes fixtures/runs-on-their-way;
                                make_run_again.py: writes fixtures/run-again;
                                make_workitem_details.py: the work item pane's texts, relations and comments;
                                make_workitem_environments.py: the work items' environment fields and links;
                                make_diff_4821.py: !4821's file contents for the diff viewer;
                                make_commits_4821.py: its commits' changes; make_backlog.py: the backlog;
                                make_pipeline_list.py: the pipelines and their folders;
                                make_run_new.py: the Run new dialog's answers;
                                make_tests_coverage.py: test results and coverage;
                                make_code.py: the repositories' folders, files and branches, and a code search;
                                make_wiki.py: the wikis, their pages and what a save meets;
                                make_library.py: the variable groups;
                                make_tags.py: what creating a tag reads and is answered;
                                make_logs.py: the job logs; make_pipeline_windows.py: the Pipelines page's pipelines
                                and its 30- and 90-day answers
  help/                         make_pictures.py: the help topics' pictures, cropped from --screenshot in fixture mode
  notifications/                check.ps1 and check-instance.ps1 (the real toast and single-instance checks, with their
                                own identities) and README.md (the manual checklist)
  macos/                        make-app.sh (DevOpsDeck.app, on a Mac) and its Info.plist
  licences/                     make_notices.py: writes THIRD-PARTY-NOTICES.md from the packages that ship; texts/: the
                                licence texts the packages do not carry themselves
  publish/                      check_words.py: that what is about to be pushed holds no word of a private list
  release/                      make-zip.ps1: zips a published Windows version; make-update-file.ps1: writes and signs its update file;
                                check-apk.ps1 and sign-apk.ps1: the phone app's file; read-certificate.ps1: android-certificate.txt
  startup/                      measure.ps1: --startup-probe and --startup-stages, 20 runs, interleaved across builds
  tests/                        run-tests.ps1: the full suite, its window tests as several processes side by side
```

## Feature slices

Each folder under `Features/` holds everything for that feature: its view (`.axaml`), view model, domain
models, the queries that load its data, its rules, and one file per action (`VotePullRequest.cs`).
A slice registers itself through one `XxxFeature.cs`, so adding or removing a feature touches one folder
and one line in the shell.

- A slice may use `Shared/` and `DevOpsDeck.AzureDevOps`, and another slice's public types only in the directions
  `CodeHealthTests` lists ([rule 8](docs/agents/code-health.md)), never its `internal` members. When two slices need the
  same thing, the owning slice exposes a small public contract (a row view model and its query) and the other composes it.
- Nothing moves to `Shared/` until a second slice needs it.
- View models and rules hold no Avalonia types, so tests exercise them as plain classes.
- `DevOpsDeck.AzureDevOps` stays a separate, UI-free project.
- A slice's loaders, models and rules that the phone app shares are in `DevOpsDeck.Core`, in the same folder and namespace;
  its view models, views and actions are in the app ([Core](docs/agents/core.md)).
- Bindings are compiled: every view sets `x:DataType`. No reflection bindings.
- `ConfigureAwait`: the app project and `DevOpsDeck.Core` await without it, because view models, sync sources and pages rely on coming
  back to the UI thread. The one exception is code whose continuation releases something a UI-thread caller may wait
  on synchronously (`SqliteSnapshotStore`'s gate, which `Dispose` waits for); it uses `ConfigureAwait(false)` with a
  comment. `DevOpsDeck.AzureDevOps` is a library and uses `ConfigureAwait(false)` on every await.
- DTO enums: `PullRequestMergeStrategy` (from `DevOpsDeck.AzureDevOps.Dtos`) is used as is by the pull request
  slice's models and the profile's `pullRequests.defaultMergeStrategy`, on purpose: it is the merge strategy itself,
  with no Azure DevOps quirk to hide, and a copy would only need mapping both ways. Other DTOs stay out of slice models.

### Adding a list slice

A slice that shows a list with a detail pane (as Pull requests and Work items do) is built from these shared pieces;
copy the shape of `Features/WorkItems/`:

- **Data per connection**: a `XxxLists` class deriving from `ConnectionList<T>` (its one `SyncSource`, the page's refresh
  state and "Updated" text; it writes `LoadAsync` and `Apply`), shared through a `static ConnectionShared<XxxLists>`;
  each panel holds a `Lease` (`Acquire(connection, services.Sync)`) and sets its `IsPageVisible`. The first lease starts
  the source, the last one stops it.
- **Rows**: a row view model updated in place (`Update(snapshot, now)`) and applied with `KeyedListDiffer.ApplyRows` (a
  panel that filters keeps its rows in a `RowCache`), so a refresh keeps the selection; ages and the toolbar's "Updated 09:41" come from `TimeText`.
- **Row layout**: a one-line row (32 px: pipeline runs, approvals, deploy targets, versions) is a `TitleFirstRowPanel`
  with each part's `TitleFirstRowPanel.Role` (leading, title, id, metadata, badges, compact badges, age; rules in
  `RowFit`); leave out what the row does not have. A row that needs two lines (48 px, `Size.Row.Double`: the pull request
  row and the work item row) lays each line out with `PriorityRowPanel` (each part's `GiveWay` order, `Minimum`, `Drops`,
  `DockRight`), with `FitSwitch` for a full or compact form and `TagChips` for tags; line 1 is the title, id and age,
  line 2 starts under the title (`Inset.UnderTitle`), and the groups of a list of them sit `Inset.ListGroupGap` (8 px)
  apart.
- **Selection**: the detail view model owns a `RowSelection<TRow>` over the panel's visible rows and a row key
  (`AutoSelect`, `Move`, `Keep`); a page with several lists chains their `IRowSelection`s with `RowSelection.Move`.
  Every list shows it through `design:ListSelection.Rows="{Binding Detail.Selection}"`, never
  `SelectedItem="{Binding ..., Mode=TwoWay}"`. Why: in Avalonia a `ListBox` that holds a selection writes null back
  when it is given a row it does not hold (another list's), or when its selected row is moved or replaced (as
  `KeyedListDiffer` does on a refresh), and a selection set while a list is still handling a collection change makes
  it highlight another row than the one selected. The result was a row highlighted with an empty detail pane, and
  a click on it that did nothing. Rules that prevent it: the view model's selection is the only truth; `ListSelection`
  highlights it in the list that holds the row and nothing elsewhere, sets the highlight again once a change is done
  (posted to the dispatcher), never writes null, and selects a row on every click, also one already highlighted
  (`IRowSelection.SelectRow`, which also makes an automatic choice the user's own: `RowPicked`). `Keep` runs once a
  whole refresh is applied (`PullRequestLists.RowsChanged`, `WorkItemPanel.RowsChanged`), never in a
  `CollectionChanged` handler, and re-selects a row re-created with the same key in another group. **What the user reads
  stays until they choose something else**: a row they picked or acted on that a refresh took out of every group is kept in
  its place, muted, with a reason and uncounted (`RowSelection.Kept`; at most one). A page that can lose a row so fills its
  groups (`RowGroup`, whose `Listed` its headings show) with `Arrange` (every key the lists now have; `refreshed` false
  after a filter or view the user changed, which may replace the selection), `Fill` or `WithKept` per group, then `Keep`; it
  calls `ReadKeptWith` (the row by its id, once per read of its list; not while the window is hidden, and no more once it is
  final: completed, answered, finished) and sets `IsShown` with the page. Rows with a `RowCache` keep the kept row's key in it. A kept row's actions check as before; one that
  depended on the list (an approval, a queue's priority) is disabled with its reason.
  `SelectionThroughRefreshTests` covers a new row at the top, a row moving between groups, lists arriving one after
  the other, and switching between pull requests and work items; `KeptRowSelectionTests`, `KeptRowTests` and
  `KeptRowWindowTests` the kept row.
- **Keys**: the page view model implements `IPanePage` (its `Panes` from `FeatureContext.Panes`, `SubjectName`,
  `MoveSelection`, the detail pane's `Links`, `StartAction`); the view wraps the list and the detail pane each in a
  `PaneFrame` (`IsActive="{Binding Panes.IsListFocused}"` / `IsDetailFocused`) and calls
  `ListKeyboard.Attach(root, page, map, listFrame, detailFrame)` in its code-behind. The slice keeps only
  `XxxKeyboard.ActionFor(key, modifiers)` and its `XxxKeyboard.Kind`, and never maps a key the router keeps (j/k, the
  arrows, Enter, Shift+Enter, Esc, h, l, F6, Ctrl+B, Ctrl+Alt+B, Ctrl+C; see [Pane focus and keys](docs/agents/shell-and-panes.md#pane-focus-and-keys) under [Shell](docs/agents/shell-and-panes.md#shell)). The
  page's grid has a second row with the one footer, `<c:PaneFooter Grid.Row="1" Grid.ColumnSpan="3" Panes="{Binding
  Panes}" Subject="{Binding SubjectName}" HasFilter="True">` (`HasFilter` when the page has a filter box), whose content is
  only the kind's keys (`T next state`); the chip, the pane keys, the side pane's keys, the hide keys and Ctrl+K are the
  footer's own (see [Side pane](docs/agents/shell-and-panes.md#side-pane)). The list/detail divider is `ListPaneSplitter` with `ListPaneWidth`. A page that
  implements `IPanePage` gets the side pane beside its detail pane, its footer keys and Ctrl+B with nothing more (the
  window draws it, see [Side pane](docs/agents/shell-and-panes.md#side-pane)).
- **Actions**: one `ActionDescriptor` list per slice (`XxxActions`: name, palette title, button label, shortcut);
  one file per action whose `Create` uses `ActionRequest.ForWrite` (or `ActionRequest.OpenInBrowser`). The detail
  view model binds them to its selection with one `BoundActions<XxxSnapshot>` (`Add(descriptor, Xxx.Check,
  s => Xxx.Create(...))`, one line each, kept as a `BoundAction` property), and the view shows each with
  `<c:ActionButton For="{Binding XxxAction}" />`; actions that need the signed-in user ask
  `ActionPipeline.UserIdAsync` or `SignedInUserAsync` in their `create`, which report a failure themselves.
- **On-demand data for the selected row**: one `SelectionLoad` per kind of data (`Start(load, apply, failure)`,
  `IsLoading`, `Error`, `Loaded` for tests): a new selection stops the load before it, the result is applied by the
  caller (kept on the row until the list's next refresh) and a failure becomes the pane's error line ("Could not load
  the comments: …"). The pull request pane has five (details, description, threads, commits, work items), the run pane
  one (timeline). F5 reads them again through the pane's `IPaneRefresh` (what was read or failed and is shown, each once
  per F5: [Shell](docs/agents/shell-and-panes.md#shell)); a new pane with a `SelectionLoad` implements it.
- **Page parts**: `PageToolbar` (title, status, Refresh), `ErrorBanner` above the list, `DescriptionBlock` (plain
  text) or `MarkdownView` (Markdown, see [Markdown](docs/agents/markdown.md#markdown)) in the
  detail pane, `AllRowsPanel` as a group's items panel. The detail pane's header and each scrolled body (inside its
  `ScrollViewer`, so the scroll bar stays at the pane's edge) go in a `ReadableWidth`, so they stop at
  `Size.PaneContent.Max` on a wide window (see [Readable width](docs/agents/design-system.md#readable-width) under [Design system](docs/agents/design-system.md#design-system)).
- **Palette**: the slice's commands on one subject come from `shell.AddSubjectCommands((ctx, content) => ...)`, given
  the selection's detail view model (`IPanePage.SubjectContent`) and the side pane tab's (`IItemTab.Content`); it yields
  commands only for its own detail view model type and starts them on it (`detail.StartAction`), never on a page. The
  window names them by subject when both are listed (see [Side pane](docs/agents/shell-and-panes.md#side-pane)). The page's own commands (views, scope,
  filters) come from `shell.AddPageCommands(PageKey, ctx => ...)`, listed only while that page is shown. An `IXxxPage`
  interface (`IPullRequestPage`, `IWorkItemPage`) stays for `--action` and home's composition.

## Commands

Run from the repository root.

```
dotnet build DevOpsDeck.slnx -c Release
dotnet test --solution DevOpsDeck.slnx
dotnet run --project src/DevOpsDeck.App
dotnet format DevOpsDeck.slnx --verify-no-changes
```

Use `dotnet format DevOpsDeck.slnx` (without `--verify-no-changes`) to fix style. The build must stay at
zero warnings (warnings are errors).

### Which tests to run, and when

Four test projects. The **fast set** is `DevOpsDeck.AzureDevOps.Tests`, `DevOpsDeck.App.Tests` and
`DevOpsDeck.Phone.Tests`: every test without a visual tree (rules, clients, view models, pages on the fixtures), in under
a minute when built beforehand. `DevOpsDeck.App.UiTests` holds the tests that need Avalonia's headless session. In one
process they share its one UI thread and run one after another, about 4 minutes with little else running; the script below
runs them as three processes. **A laptop whose screen goes off enters Modern Standby**, and everything then takes 4 to 10
times as long (Kernel-Power events 506 and 507 in the System log say when): look there first when a run is slow. "Still running after 1m" is a
test waiting for its turn, not one that hangs. Only that project references `Avalonia.Headless`, so a test that needs the
session cannot land in the fast set: it would not compile. Debug is fine for tests (Release takes as long to test and
longer to build).

- **While working**: the fast set, as often as wanted (each command from the repository root):
  ```
  dotnet test --project tests/DevOpsDeck.App.Tests
  dotnet test --project tests/DevOpsDeck.AzureDevOps.Tests
  dotnet test --project tests/DevOpsDeck.Phone.Tests
  ```
  A UI test class on its own, while working on it: `dotnet test --project tests/DevOpsDeck.App.UiTests -- --treenode-filter "/*/*/NarrowLayoutTests/*"`.
- **Before a pull request**: the full suite **once**, and the reviewer runs it once more: `tools/tests/run-tests.ps1`
  (PowerShell 7). It builds, runs the fast set, then the window tests as three processes side by side, each with a UI
  thread of its own (`-Part 2` for one of them, `-WindowOnly`, `-FastOnly`, `-NoBuild`), and fails when fewer tests ran
  than there are. `dotnet test --solution DevOpsDeck.slnx` runs the same tests with the window tests in one process.
- **A new window test class** goes into the shortest part of `tools/tests/window-test-parts.json`, whose parts are about
  equally long by measured time; `WindowTestPartsTests` in the fast set fails while a class is in no part or in two. A
  fourth part also needs its number in `pull-request.yml`'s matrix, which the same test checks.
- **A test the change adds or touches**: its classes **ten times** in a row, with a class filter (TUnit's tree filter;
  several classes with `|`), in PowerShell:
  ```
  foreach ($i in 1..10) { dotnet test --project tests/DevOpsDeck.App.Tests -- --treenode-filter "/*/*/(PaletteCommandsTests|SidePaneStep6Tests)/*"; if ($LASTEXITCODE -ne 0) { break } }
  ```
  Use the project that holds the class (`DevOpsDeck.App.UiTests` for a headless one). Never split or select tests with a
  TUnit property filter (`[Category]`, `[Property]`): measured at 2.4 times the time of a class filter.
- A new test that needs a window, `HeadlessApp` or a real visual tree goes in `DevOpsDeck.App.UiTests`, in the folder that
  mirrors the app's; everything else in `DevOpsDeck.App.Tests`. A helper both use goes in `DevOpsDeck.App.Tests/Support/`
  (the UI project compiles that folder too); a helper only the UI tests use goes in `DevOpsDeck.App.UiTests/Support/`.
- **A window test is for focus, keys, layout or drawing**; what is read, sent or decided is tested on the view model (the
  shell's own too: `RefreshReadsTests`). It uses `ShellWindow` (the app's window over the fixtures), `Layouts` (letting it
  settle), `Boxes` (where a control is) and `Keys`, never a copy of them. A window takes 1 to 3 s to open, so the cases of
  one rule take turns in one window, each naming itself in what it reports and counted at the end, so none is skipped; a
  window of its own is for a rule about starting.
- **A wait fails when it is not met**: wait for a signal (`SyncEngine.WhenSettledAsync`, `WhenLoadedAsync`,
  `WhenIdleAsync`), and where there is none use `Wait.UntilAsync` (`Layouts.UntilAsync` in a window), which says what it
  waited for. Never a loop of its own: one that gives up silently hides the failure, one without a limit hangs the run.
- **No test asserts elapsed time**: a limit on the clock fails whenever other builds run beside the tests. Compare the work
  with a part of it in the same run (`Support/Growth`: a quarter, or a sixteenth where only the time would show it; it reads the thread's processor time; a test whose small part takes under a millisecond is `[NotInParallel]`), or count it (rows made, changes
  raised, requests). To show that something is not waited for, make the wait an hour and check that the answer comes. A
  test of what a grammar colours gives `CodeTokenizer` a generous limit per line, not the app's 5 s.
- **A test over 5 s in the fast set needs its reason beside it** (on a quiet machine; a busy one doubles every time): TUnit's report (`TestResults/*.tunit-report.json`, also
  as HTML) has every test's time. `DefaultFixtures` reads the manifest once per process; what a test changes goes in its
  own handler (`Capture`), never in the manifest's records.
- **Layout sweeps** (a row, a pane or the window laid out from wide to narrow) take their widths from
  `LayoutWidths.Sweep(from, to)`: every 10 px, and every width a layout rule names with the widths 1 px either side of
  it (`LayoutWidths.Named`: `Size.ListPane.Min` and `Size.ListPane`, `Size.SidePane.Min` and `Size.SidePane`,
  `Size.DetailPane.Min`, `FileDiffViewModel.SideBySideMinWidth`, the pull request pane that holds the file tree beside a
  diff (`FileTreeLimits.PaneMin`, and side by side plus the tree's minimum), the run pane that holds a job's steps beside
  its log (`LogStepsLimits.PaneMin`), `Size.Window.MinWidth`, `Screenshot.Width`, and
  `PaneLimits.WideFrom` and `WideWithoutListFrom` as page area and as window with `Size.Rail`, and
  `Size.PaneContent.Max` alone and with the pane's insets), read from the tokens and
  constants, never retyped. A sweep that lays out the whole window at each width (`NarrowLayoutTests`) checks the named
  widths only (`LayoutWidths.NamedOnly`) and 1 px either side of the threshold it asserts. A new breakpoint goes into
  `LayoutWidths.Named`. A sweep over content that stops at `Size.PaneContent.Max` passes `LayoutWidths.PaneContentFull()`
  as its third argument: above it only the widest and the named widths are checked, as the content was the same to the
  pixel at every other one. A pane that keeps growing (a diff, a job's log) is swept whole: its header still changes at
  1060 px and above.

## Publishing

The app ships as **Native AOT**: one native executable plus native libraries (Skia, HarfBuzz, ANGLE, SQLite), no .NET
runtime to install. On win-x64 that is `DevOpsDeck.exe` and beside it `DevOpsDeck-<version>/` with the four libraries and the
licence texts, about 110 MB (the exe 89 MB), measured on 2026-12-26. The exe takes its libraries from that folder only
(`Shell/NativeLibraries`), so an update replaces one file ([The exchange](docs/agents/updates.md#the-exchange)). The first frame
is drawn about 0.35 s after process start in fixture mode and about 0.5 s plain (`--startup-probe`, median of 20 runs on
a laptop on mains power with other apps open; with those apps busy, 0.1 to 0.15 s more, and
single runs from 0.3 to 1 s). An empty window takes about 0.2 s, a self-contained ReadyToRun build about 1 s and 127 MB. Where the time goes, what must not
be added before the first frame, and how to measure: [Start-up path](docs/agents/platform.md#start-up-path).

```
dotnet publish src/DevOpsDeck.App -c Release -r win-x64 -o publish/win-x64
dotnet publish src/DevOpsDeck.App -c Release -r osx-arm64    # on a Mac only
```

- AOT compiles only for the OS it runs on: publish win-x64 on Windows and osx-arm64/osx-x64 on a Mac.
  On Windows it needs the Visual Studio "Desktop development with C++" workload (the native linker);
  on macOS the Xcode command line tools.
- The app project sets `IsAotCompatible`, so the trim and AOT analyzers run on every build and their
  warnings (IL2xxx, IL3xxx) fail it. Fix the code; do not suppress them. A package that produces such
  a warning needs a decision in review before it is added.
- No reflection-based serialization: every type sent to or read from JSON goes in a
  `JsonSerializerContext` (source generation), and every call passes its `JsonTypeInfo`.
- No reflection bindings: compiled bindings only, every view sets `x:DataType`; no `ReflectionBinding`.
- No `Activator.CreateInstance`, `Type.GetType(string)`, runtime code generation or reflection-based
  DI/ORM (Dapper, EF Core without precompiled queries); prefer source generators.
- Native interop uses `[LibraryImport]` (source-generated), not `[DllImport]` with runtime marshalling.
- `tools/macos/make-app.sh [osx-arm64|osx-x64]` (on a Mac) publishes and makes `artifacts/macos/<rid>/DevOpsDeck.app`:
  the published files in `Contents/MacOS`, `tools/macos/Info.plist` with the build's version, `Assets/AppIcon.icns`, the
  licence and the notices, signed ad hoc. No certificate, no notarisation, and it switches no protection off.
- `--startup-probe <file>` makes the app append its milliseconds from process start to the main window's first drawn
  frame to `<file>` and exit; `--startup-stages <file>` beside it appends each start-up stage's time. CI uses the probe as
  a smoke test of the published app; `tools/startup/measure.ps1` runs both 20 times. Locally always with `--fixtures` (see
  [Start-up path](docs/agents/platform.md#start-up-path)).

**Licences.** `THIRD-PARTY-NOTICES.md` lists every package that ships, with its version and licence texts, and goes into
the download with `LICENSE`; `-PHONE.md` is [the phone's](docs/agents/home-connect-settings.md#about-and-the-licences-on-the-phone). After a package is added, removed or upgraded, run `dotnet restore DevOpsDeck.slnx`, then
`python tools/licences/make_notices.py`, and read what changed; `ThirdPartyNoticesTests` fails until it is done. A new
package's licence must allow the app to stay under MIT.

## Works for any project

The app is for any Azure DevOps project, not for one team's way of working. This binds every change:

- A name, order, colour, field or step that a team can change in Azure DevOps is **read from Azure DevOps** (its process,
  states, types, backlog and board configuration), never written in the code.
- What Azure DevOps does not know (environments, deploy targets, release rhythm, merge queue) comes from the **profile**.
- One team's choice is never a default in the code. Without a profile, or with another process, a page shows **less, never
  something wrong**: a fact that is not known is left out, not shown as empty or 0.
- `fixtures/other-team` is such a team: look at a changed page with it too, and give a new page or dialog a stop in
  `OtherTeamTour` ([its fixtures](docs/agents/running-and-screenshots.md#another-teams-fixtures)).

## Safety rules

These bind every change, whatever it touches. Each is stated here in short; the guide it links to has the whole text.

- **The token** goes only to the organisation's own host and base path (`AdoOrganization.Owns`), with three exceptions,
  each its own address builder, check and method. Two on Microsoft's identity service `vssps.dev.azure.com`: profile
  pictures (`GetGraphAvatarAsync`, `IsGraphAvatar`) and the names of people mentioned by id (`GetIdentitiesAsync`,
  `IsIdentitiesRead`). One on Microsoft's search host `almsearch.dev.azure.com`: the Search API's work item, code and
  wiki search of a connected project (`PostSearchAsync`, `IsSearch`). The app's updates ask GitHub with a
  client of their own that never has the token ([Asking GitHub](docs/agents/updates.md#asking-github)). Never widen `Owns`, `IsGraphAvatar`,
  `IsIdentitiesRead` or `IsSearch` in passing; a further exception needs a decision in review. See [Azure DevOps client](docs/agents/platform.md#azure-devops-client) and
  [Avatars](docs/agents/people-notifications.md#avatars).
- **The PAT** lives only in the secret store: never in settings, a profile, a log or an exception message
  ([Secrets, connection and profiles](docs/agents/platform.md#secrets-connection-and-profiles)). The Azure CLI's token
  is only ever in memory ([its rules](docs/agents/azure-cli.md#rules)).
- **Never in the log**: the token, an `Authorization` header or its value, a request or response body, a server's error
  message, a query string, comment or message text, an action's details ([Logging](docs/agents/platform.md#logging);
  `LogSafetyTests` checks it).
- **Every write to Azure DevOps** goes through the action pipeline, always. It asks first, and every confirm dialog
  says in plain words everything that will happen (what, where, and every choice that is not a default) and shows the
  exact request while Settings' Show technical details is on; a new action's review checks the plain words with the
  setting off ([Plain words and technical details](docs/agents/actions.md#plain-words-and-technical-details)).
  The one exception to asking is a **direct** action: a write the same person undoes in one step (no run started or cancelled, no
  merge, no vote, nothing whose way back the app cannot send), sent at once with Undo in the toast. A direct action names
  its undo and is one of the compiled list `DirectActions.Names`, which the pipeline enforces ([the table of all of them](docs/agents/actions.md#direct-actions)); an
  `--action` runs one only in fixture mode
  ([Actions](docs/agents/actions.md#actions)). The phone app has no pipeline: its twenty-two writes (two comments, their changes, two images, an approval's answer, a vote, auto-complete on or off, a draft published, two long texts, a
  work item's state, a like, a reaction, their end, a deployment, its check, a roll back, a version's tag) go through one send step, on a tap ([Writing on the phone](docs/agents/android-writing.md)).
- **Markdown never renders HTML** (of attributes only a span's plain colour shows), loads an image with the token only from the organisation's own host, and opens a
  link only on a click ([Markdown](docs/agents/markdown.md#markdown)). Only the help topic view turns on bundled pictures
  (`MarkdownView.Bundled`): an image named by a plain file name read from the app's own embedded help pictures, never a
  path or an address; every view of Azure DevOps text leaves it off.
- **Invented data only**: fixtures, profiles, gallery content and examples use no real organisation, project or person;
  agents run the app in fixture mode, never against a real organisation
  ([Fixture mode and app arguments](docs/agents/running-and-screenshots.md#fixture-mode-and-app-arguments)).
- **Screenshots**: only the eighteen pictures in `docs/design/` are committed, and the help topics' pictures in
  `Features/Help/Pictures/` (crops made by `tools/help/make_pictures.py` from fixture mode, each under 60 KB); every other
  screenshot goes to `artifacts/screenshots/` (ignored by git) and is attached to the pull request's description
  ([the screenshots policy](docs/agents/running-and-screenshots.md#fixture-mode-and-app-arguments)).
- **Views use tokens and shared controls**, never literal colours, sizes or margins, and every text pair reaches WCAG AA
  (`TokenContrastTests`) ([Design system](docs/agents/design-system.md#rules)).

## CI

**`.github/workflows/pull-request.yml`** checks every pull request:
build and fast tests, the window tests as one job per part (`tools/tests/window-test-parts.json`), format and links, the Native AOT build with both startup smoke tests, the
phone app's build and the words check, as jobs side by side. It runs the code of a pull request, so it is `pull_request` and never
`pull_request_target`, only reads, and holds no secret. In a private
copy, where minutes cost money, every job is skipped.

**`.github/workflows/ci.yml`** is started by hand only, for a branch without a pull request and for macOS.

**Before each push**, `python tools/publish/check_words.py <list>`: every text, name, commit message and author that would be
pushed, against a list of words kept outside the repository. In a public repository a pushed word cannot be taken back.

To run the same checks on your own machine before a pull request: Release build with zero warnings, the full test suite once (`dotnet test
--solution DevOpsDeck.slnx`; see "Which tests to run, and when"), `dotnet format --verify-no-changes`, the win-x64 Native AOT publish, and `--startup-probe` of the published exe
with `--fixtures fixtures/default`. Never run the probe plain (without `--fixtures`) on a machine with a saved connection:
it sends home's first requests to that organisation. Only the CI and release jobs do, on a runner without one. A change to the start-up path (what runs before the first frame, listed in
[Start-up path](docs/agents/platform.md#start-up-path)) also measures it against `main` with `tools/startup/measure.ps1` and
puts the two stage tables in the description; the reviewer checks them against that section's budget.
- **Windows** job: `gh workflow run ci.yml --ref <branch>`. Build, test, format check, Native AOT
  publish and two startup smoke tests of the published app: plain, and in fixture mode.
- **macOS** job: only with `gh workflow run ci.yml --ref <branch> -f macos=true`,
  since it is seldom needed. It builds, tests and
  publishes osx-arm64 with Native AOT. Run it before a release and after a change that could behave
  differently on a Mac (native interop, secrets, fonts, file paths).

## Releasing

`.github/workflows/release.yml` turns a version tag into a downloadable build. To cut a release from `main`:

```
git -C <repo> tag v0.2.0 origin/main
git -C <repo> push origin v0.2.0
```

- The tag's version (`0.2.0`; a suffix such as `0.2.0-rc.1` makes a prerelease) is passed as `-p:Version`, so it is
  the assembly, file and informational version and what the title bar and Settings show. Builds without it keep
  `Directory.Build.props`'s version. The publish also passes `-p:ReleaseBuild=true`: only such a copy looks for updates.
- The Windows job restores, builds, tests, publishes win-x64 with Native AOT, runs both `--startup-probe` smoke tests,
  checks the exe's version and zips what was published, as it is, as `DevOpsDeck-<version>-win-x64.zip` with a
  `.sha256` file. The Android job builds the phone app. Then, after the owner's approval in GitHub, that is signed
  ([The phone app in a release](docs/agents/android-release.md)) and the files are for the app's own updates
  ([In the release](docs/agents/updates.md#in-the-release)). A last job creates a **draft** release for the tag with those files attached. Its
  text is the version's file in `docs/releases/`, when there is one, then how to install, then GitHub's generated list.
  Find it under the repository's Releases, read it, and publish it yourself. A version number that was signed
  is never used again: a rejected one gets the next number ([why](docs/agents/updates.md#in-the-release)).
- Dry run, no release and no signing key: `gh workflow run release.yml --ref <branch> -f version=0.0.0-test`; the files are the run's
  artifacts (GitHub dispatches only workflows that are on `main`). Add `-f macos=true` for an osx-arm64 zip. On a tag push macOS runs only when the
  repository variable `RELEASE_MACOS` is `true`; its zip is unsigned and the release notes say how Gatekeeper reacts.
- What a version can do, for the person who uses it, is in `docs/releases/<major.minor>.md` (now [1.0](docs/releases/1.0.md)).
- What is planned is in GitHub's issues, one per feature, in the milestones 1.0, Phone app and After 1.0, with no dates and no
  private remarks. A pull request that finishes one says "Closes #N" on the first line of its description.
- A change a user notices adds **one line** to the file of the coming version, in the same pull request.
- Not covered: code signing (Windows SmartScreen warns; macOS needs a paid Apple Developer ID and notarisation), a
  download of the macOS `.app` (`tools/macos/make-app.sh` makes one on the Mac it runs on, see "Publishing"), and installing
  an update on a Mac.

## Conventions

- Never add `Co-Authored-By` trailers to commit messages.
- Use `git -C <path> ...`, never `cd <path> && git ...`.
- Use the Glob/Grep tools, not `find`/`grep` in the shell.
- Tests are TUnit: the fast set (`DevOpsDeck.App.Tests`, `DevOpsDeck.AzureDevOps.Tests`, `DevOpsDeck.Phone.Tests`) while working, the full suite
  (`tools/tests/run-tests.ps1`) once before a pull request, a new or changed test's classes ten times (see
  "Which tests to run, and when").
- Everything in a public repository is read by anyone at once: no workplace, private talk, machine path or real name in a
  commit, pull request, comment or guide ([CONTRIBUTING.md](CONTRIBUTING.md)).
- Never commit real Azure DevOps data, profiles or tokens (PATs). Fixtures are synthetic.

## Keeping these guides current

- A change updates the guide of the area it touches in the same pull request (its rules, requests, fixtures, "what must
  change together", `--action` names), and the arguments table in
  [running-and-screenshots.md](docs/agents/running-and-screenshots.md) when it adds an argument or action name.
- A new area gets its own file under `docs/agents/` and a row in the index at the top of this file.
- Nothing is duplicated between files: a guide links to another guide's heading instead of repeating it. The only
  restatements are the short rules in this file, each with a link to its full text.
- Links between guides are relative and point at a heading; `GuideTests` checks every link and
  the names the guides use, `python tools/docs/check_agents_links.py` the links alone.
