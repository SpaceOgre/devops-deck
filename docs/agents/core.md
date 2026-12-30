# Core: the code without a UI

What `src/DevOpsDeck.Core` holds, what stays out of it, and how to move more into it. The root [AGENTS.md](../../AGENTS.md)
rules apply: read it first.

`DevOpsDeck.Core` is what the desktop app shares with the phone app: it reads Azure DevOps, keeps what it
read and works out what it means. It references `DevOpsDeck.AzureDevOps` and has no Avalonia reference, also not through a
package.

## What belongs in Core

- **Loaders** (`LoadPullRequests`, `LoadWorkItems`, `LoadBacklog`, `LoadFileDiff`, `LoadPipelineRuns`, `LoadApprovals`,
  `LoadJobLog`, `LoadDeployments`, `LoadVersionTags`, `LoadVersionContents`, ...) and the **models** they give.
- **Rules**: plain functions over those models (`PullRequestRules`, `WorkItemRules`, `SprintPhaseRules`, `PipelineRunRules`,
  `ApprovalRules`, `RunTestRules`, `DeploymentRules`, `DeploymentActionRules` with the [plan of a deployment](ways-to-deploy.md#the-plan-of-a-deployment), `ReleaseGroups`, `PullRequestFilterRules`, ...).
- **The words** both apps say of the same data: `DeploymentCard`, `DeploymentPresenter`, `ReleaseWords`, `EnvironmentLine`.
- **What they stand on**: sync and the snapshot store, the active connection, profiles, people, item addresses, times, the
  log's interface, the secret store's interface, the token's scopes, the diff model, a log for showing (`LogText/`), the find box's search (`TextSearch`), the code search and the
  address of a file it found (`SearchCode`, `SearchAddresses`), a [wiki](wiki.md)'s pages, text and addresses, an
  [image](images.md) checked, cleaned and found in a text.
- **Markdown's rules**: the parser's pipeline, HTML to Markdown, links, mentions, details, code colours by scope, and suggesting while a mention is typed. What draws
  it stays in the app.
- **[Diagrams](diagrams.md)** up to the shapes to draw, and how large one is shown and where (`DiagramZoom`).

## What stays in the app

- Anything with an Avalonia type, every view and every view model.
- **Every write**: `ActionRequest`, `ActionPipeline` and the action files. Core cannot see them, so it cannot build one.
  Never move `ActionRequest` to Core. The clients in `DevOpsDeck.AzureDevOps` do have write methods; what
  keeps the phone app from all but a few of them is in [Writing on the phone](android-writing.md#what-leaves-the-phone).
- The shell, the panes, settings, notifications, local checkouts and Send to Claude.
- Code for one operating system: `WindowsCredentialStore`, `MacKeychainStore` and `SecretStores` (which picks one),
  `PowerStatus`, the notifications' interop.
- The page the phone app does not have: Merge queue. Of the others, what only the desktop does: Run new, rerun, cancel,
  the pipelines' filters, the list of pipelines and the coverage tree; the field for a deployment's branch
  (`DeploySourceField`; its reads, `DeployBranches`, are in Core); the profile editor.

## Rules

- **Folders and namespaces**: a file in Core keeps the folder and the namespace it had in the app
  (`DevOpsDeck.App.Shared.Sync` in `src/DevOpsDeck.Core/Shared/Sync/`). A path in these guides that starts with `Shared/` or
  `Features/` is in one of the two projects; a type is in only one of them.
- **Visibility**: Core shows its internals to the app, the app's test projects, `DevOpsDeck.PhoneUi`, which links the
  app's Markdown, `DevOpsDeck.Android`, and `DevOpsDeck.Phone` with its tests, for the diagrams (`InternalsVisibleTo`). Do not make a type
  public only because it is in Core.
- **`ConfigureAwait`**: as in the app, not as in `DevOpsDeck.AzureDevOps` ([Feature slices](../../AGENTS.md#feature-slices)).
- **Packages**: only ones without a UI. `Markdig` is the parser MarkView uses; keep its version at the one MarkView asks for.
  `Mermaider` places [diagrams](diagrams.md#an-upgrade-of-mermaider).
- **Tests** stay in `DevOpsDeck.App.Tests`. A test that checks a rule by reading the source or the compiled types takes the
  projects from `Support/AppSources`, so it covers Core too.

## Moving a file into Core

1. Find what it uses that is in the app. Often it is one small type that shares a file with something bigger: give that type
   a file of its own and move only that (`ActionAvailability`, `EnvironmentTone`, `WorkItemGitLinks`).
2. If it calls a function in an action or view model file, move the function to a rules class in Core and let the old place
   call it (`PullRequestAddress`, `PipelineRunAddress`, `VersionAddress`, `DeploymentRules.DeploysFrom`, `PullRequestRules.IsWaitingFor`, `LoadBacklog.ChildrenWiql`).
3. `git mv` it to the same folder under `src/DevOpsDeck.Core`, in a commit without edits to the file.

Do not move a whole slice, or add an interface, to free one file.

## Left in the app on purpose

What the phone app's next steps may need, and the cut to make then. None of these cuts has been tried.

| Left in the app | Why | The cut |
|---|---|---|
| `ConnectionService` (load, check, save, disconnect) | It reads and writes `AppSettings`, which holds every page's settings, and clears the hidden pipeline runs | Give it a small store for the saved connection (read, replace, remove) instead of `SettingsStore`; move `SavedConnection` to a file of its own. Hidden runs and other clean-up become a callback the desktop gives. `TokenAccess` moves with it. Or the phone app has its own service over `ActiveConnection`, which is in Core. |
| Fixture mode (`Shell/Fixtures`) | `FixtureMode` reads the desktop's local checkouts and builds its settings | `FixtureHandler`, `FixtureManifest` and `FixtureClock` name no desktop type except `FixtureMode.ManifestName`: move that constant to `FixtureManifest`, then the three. `FixtureMode` and `FixtureCheckouts` stay. |
| `PullRequestLists`, `AllPullRequestLists`, `AbandonedPullRequestLists` | They hold `PullRequestRowViewModel`s | None: the phone app has its own (`PhoneLists`), over `LoadPullRequests`. If the two become the same, split the sources from the rows. |
| `WorkItemLists`, `TeamWorkItemLists`, `BacklogLists` | The first two implement `IWorkItemDetailHost`, which names the side pane's `IItemOpener`; `BacklogLists` stays with them | Take `IWorkItemDetailHost` off the lists and give the panel a small adapter in the app; the lists then hold only snapshots. |
| `WorkItemChildren` | It first looks in the running `WorkItemLists` and `TeamWorkItemLists` | Move it after those lists, or let the caller pass the rows it already has. |
| `PipelineRunLists`, `ProjectPipelineRunLists`, `ApprovalLists`, `ApprovalRounds` | They poll, hold rows and share reads with the deploy targets | None: a list of the phone's own over the loaders. `LoadPipelineRuns` takes the pull requests a caller already holds as `held`. |
| `DeploymentLists`, `ReleaseLists`, `ReleaseBoard` | They poll, follow what the desktop sent and answered, and the board holds rows | None: a list of the phone's own over `LoadDeployments` and `LoadVersionTags`. A target's state is `DeploymentOverlay.TargetsOf`, on both; the groups are `ReleaseGroups`, over `ReleaseDates` and `SprintVersions`. |
| `ReleaseRowViewModel`, `ReleaseDetailViewModel` | Rows and the pane: they name its links and its actions | A cell's words are `EnvironmentLine`, a row's `ReleaseWords`. The box is `ReleaseAttention`, and the lines about a version's contents are `VersionContentsWords`, both in Core. |
| `ApprovalContentsSource`, `DeploymentApprovalTargets`, `AnswerApproval` | The first two lease the two lists, and the first reads the settings; the last builds the request | None. What they decide is in Core: `ApprovalAnswerRules` (when, what it does, what is typed), `ApprovalTargetRules` over `DeployGuards` (the targets' verdict, and whether it still holds), `AnsweredApprovals`, and `LoadApprovalContents` (what is new). |
| `StageRow`, `JobRow`, `RunAttention` | Rows of the run pane: they name its item links, its box and its actions | A stage's words are `PipelineRunRules`, `ApproverRow` and `RunFailure`, in Core. If the phone needs the box, split `RunAttention`'s causes from its links (`PaneAttention` is in Core). |
| The design system: tokens, themes, icons, `MarkdownView` | Avalonia, with 13 `avares://DevOpsDeck/` addresses and tests that read its files by path. The phone app links the files it needs (`Tokens.axaml`, `Icons.axaml`, `Markdown/`, `MarkdownView`, `MarkdownDetails`, `LinkButton`, `DiagramCanvas`, `DiagramPainter`; the list is in `DevOpsDeck.PhoneUi.csproj`) and has stand-ins for `MentionChip`, `PersonMention` and `DiagramView` | A project of its own, `DevOpsDeck.Design`, with the assembly name in every one of those addresses, the tests' paths and `InternalsVisibleTo` changed with it. First cut `MentionChip` and `PersonMention` loose from the person card and the panes. `ListKeyboard`, `ListSelection` and the pane controls stay: they need the panes. |
