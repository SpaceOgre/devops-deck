# The phone app

The Android companion of DevOpsDeck: it reads, [comments and changes the state of a work item](android-writing.md). What it has now: connecting, My work, the
sprints and the backlog, the pipeline runs with one run and a step's log, what runs where and the versions with a [team profile](android-team.md), the pull request lists, one pull request (Overview, Comments and Files), one work item (Overview
and Discussion), the code (repositories, folders and files on a branch), the search in work items and in code, Settings, and links from other apps. The root [AGENTS.md](../../AGENTS.md) rules apply: read it
first, then [core.md](core.md).

## The projects

| Project | What it holds | In the solution |
|---|---|---|
| `src/DevOpsDeck.Core` | Loaders, models and rules shared with the desktop app | yes |
| `src/DevOpsDeck.Phone` | The app without its screens: the connection, what each screen reads and when, storage, the back stack, errors in words, and the list of every request. No Avalonia, no Android | yes |
| `src/DevOpsDeck.Phone.Fixtures` | The invented Azure DevOps behind a fixture build and the tests, from `fixtures/default` | yes |
| `src/DevOpsDeck.Android` | Screens (Avalonia, written in C#), and what only Android has | **no**: the desktop app builds and tests without the Android workload |
| `tests/DevOpsDeck.Phone.Tests` | Tests of `DevOpsDeck.Phone`, and of the Android project's text | yes, in the fast set |

A rule, a state or a text that needs no Android goes in `DevOpsDeck.Phone`, where the normal tests reach it. Its state has no locks: it is
used from the UI thread, and each test has one thread for the same reason (`Support/OneThread.cs`). A screen draws
what a page there (`PhoneLists`, `SprintsPage`, `PullRequestPage`, `WorkItemPage`, `SearchPage`, `FilePage`,
`RepositoriesPage`, `FolderPage`, `BranchesPage`, `CodeFilePage`, `PipelinesPage`, `RunPage`, `LogPage`) says and decides nothing.

The Android project's namespace is `DevOpsDeck.PhoneUi`: in a namespace that ends in `Android`, Android's own cannot be
written. The design (tokens, icons, Markdown) is linked from the desktop app; what a library would need is in
[core.md](core.md#left-in-the-app-on-purpose).

## Building it

It needs the `android` workload, the Android SDK and a JDK. The app runs on Android 15 (API 35) and later. Set `$env:TEMP` and `$env:TMP` to a folder with room.

```
dotnet build src/DevOpsDeck.Android -c Release -p:PhoneFixtures=true -p:PhoneAbi=android-x64 "-p:AndroidSdkDirectory=<sdk>" "-p:JavaSdkDirectory=<jdk>"
```

| Property | Values |
|---|---|
| `PhoneFixtures` | `true`: a fixture build, invented data, its own id and name ("DevOpsDeck invented") beside a real one. Left out: a real build |
| `PhoneAbi` | `android-arm64` (left out: a phone) or `android-x64` (the emulator) |

- **The application id is `io.github.spaceogre.devopsdeck`**, for good, and `io.github.spaceogre.devopsdeck.fixtures` for a
  fixture build. The activity's name begins with the first in both. Android takes another id for another app, without the
  token and lists of this one (`AndroidProjectTests`).
- The APK is in `src/DevOpsDeck.Android/bin/[fixtures/]Release/net11.0-android/<abi>/<id>-Signed.apk`. It is signed with
  this machine's own debug key, which the Android SDK made here. The key is not public, but its password is: whoever gets
  the key's file can sign an update that Android accepts over the app, with access to what the app stored. For trying, not
  for a release.
- **A fixture build has no `INTERNET` permission** and says "Invented data, no network" on every screen. **A real build
  has no fixtures.** After a change to the project file or manifest, check both with
  `aapt2 dump permissions <apk>` and `aapt list <apk>`.
- Agents run fixture builds on an emulator only, always with its serial (`adb -s emulator-<port>`), never on a phone. Start
  the emulator with a data image of its own (`-data`), and take it offline, or a new image is busy with updates and
  everything seems slow.
- Settings has two rows in a fixture build only. **Pretend** gives a wrong state on every request from then on
  (`InventedAzureDevOps.Pretends`: no network, an expired token, a missing Code scope, no repositories, no pictures, a search that is refused, a token without the scope for pipelines, for tests or for the wiki, a project without a wiki, a person who may not see it, a person without access to pipelines, no runs, asked to wait, slow, an empty day, a long day with
  more pull requests than My work shows, a token that only reads, a connection that breaks while something is sent, a comment that is changed before each save, and what [a vote](android-writing.md#a-vote-on-a-pull-request) or a draft can meet).
  **What is stored of the token** shows the encrypted bytes and searches the app's private files for the plain token. The
  first start is connected already; Disconnect leads to connecting, which takes any text as a token.
- To look at the app's own files, or to take its Keystore key away, build a fixture build with `-c Debug
  -p:EmbedAssembliesIntoApk=true`: only that one lets `adb shell run-as <id>` in. Copy its files out, `pm clear` it (that
  deletes the key), and put them back: it must ask for a new token. A real build is never debuggable.
- The first start after an install is slow (code is compiled on the spot); measure the second.

## What it may send

Reads that are in a list, and fourteen writes: a comment on a work item, an image for it, a comment on a pull request itself, a change of an own comment on either, a work item's state, one long text of it, the answer to an approval of mine, and, when turned on, a vote on a pull request, its auto-complete, set or cancelled, the end of my draft, its description and an image for it. The three locks that keep it
so, the step that sends, and the kept texts: [Writing on the phone](android-writing.md). Read it before you add a request.

## What a screen reads

Measured on the fixtures. None in the background.

| Screen | Requests | When |
|---|---|---|
| Connecting: Check it | 11: who the token belongs to, the projects, the teams, the teams you are in, the repositories, the sprints, one picture, one name, one run, one test run, the wikis. | The button; also "Change" in Settings |
| Connecting: another project | 2: its teams, and the ones you are in | Chosen |
| Settings | None | |
| My work | 2 lists, 3 for each pull request in them, 1 for the sprints, 1 query and 1 or 2 batches of work items, 2 for each work item type not seen before; 1 for who is signed in while that is not known. The fixtures' 7 pull requests and 9 work items: 36. And [what waits and what failed](#what-my-work-has-of-them): 15, then 2 at each refresh | Opened or come back to when what is shown is older than 2 minutes; pulled down |
| A whole list from My work | None | As My work |
| Pipelines | 1 list (at most 200 runs of the last 7 days), and the stages not known yet. The fixtures' 24 runs: 18. Mine, Everyone, a pipeline: none. [Hidden](pipelines.md#on-the-phone): +1 daily | As My work |
| A run | 1 for itself and 1 for its stages, 1 for each stage an approval stopped, and 1 for the numbers of its tests once something of it has started, well or not. 1 more for its stages when it ended between the two answers. A finished one after that: 1, while it did not finish again. **While a stage waits**, 1 for the approvals at every return, and the run again when the approval is gone | As a pull request |
| An approval of mine | 7 or 8; **with a profile** then Deployments and what is new, up to 60. An answer: 22 before it is sent, and the page after it | As a pull request |
| A step's log | 1; 3 when it is over 2 MB, and at most 6 when its last lines are much longer than its first. None again when finished | Opened, or pulled down |
| Deployments ([with a profile](android-team.md)) | The runs lists of the targets' pipelines, the unfinished runs, and the stages not known yet; the approvals when one waits. The fixtures' 9 targets: 32, then 14 at a refresh. **While an approval waits**, 1 at every return, and all of it when that approval is gone | As My work |
| Releases (with a profile) | The sprints, the repositories, the tags with their dates, and the deployments as above. The fixtures: 38 as the first thing read, 7 after Deployments; 16 at a refresh. Another sprint, older versions: none | As My work |
| A version | What Releases reads when it is due, then its commits, their work items and those of older patches, and 2 for the team's backlog levels when no screen read them in the last hour. v2.8.0: 19 more, so 57 as the first thing read (from a link); 20 at a refresh. 2 more, once, for a link to a version that none of the tags read before has | As a pull request |
| Pull requests | The same lists without the work items: nothing after My work | As My work |
| A pull request | 4 for itself, 2 for its files, 1 or 2 for its work items, 2 for each new type, 1 for the mentioned people and 1 for each mentioned pull request, all at once: the tabs need no more. !4821: 17 | As My work |
| A file | At most 2 (before and after). None for one of the last 5 files read of an open pull request, at the same version | Opened, when it was not read yet; and what its pull request needs, as above |
| Sprints | The sprints, who is signed in, the team's areas, 1 query, the team's settings and its backlog levels, 1 or 2 batches of work items, 1 query for all that is under the stories and 1 batch when some of it is in another sprint, 2 for each new type. The fixtures, as the first thing read: 17. Another sprint after that: 5. The backlog: 9 | As My work; another sprint chosen. Everyone, Mine, the filter: none |
| A work item | 2 for itself and its texts, 1 for its parent and what is under it, 1 for its comments, 1 for each linked pull request (at most 20), 2 for each new type, and the names of who and what its texts mention. As the first thing read: 9 to 14 | As a pull request |
| A project's name | 1 (`_apis/projects/{id}`), once in a run: is it this project, renamed, or another one | A work item names another project than the one connected |
| Search | None while typing or when a tab is chosen. 1 for each time Azure DevOps is asked, 1 for Show more, and only for the tab that is shown | Enter, or the button |
| Search in one repository | As Search, only the code; and 1 for the repositories when they are not read yet, when it opens | As Search |
| Code | 1: the repositories; once 1 for [the wiki](android-wiki.md#what-is-read) | As My work |
| A folder | 1, never what its folders hold, and 1 for its README when another than the one read. 1 for the repositories when its name is unknown | As Code |
| The branches | 1 | The chooser is opened, by the same rule |
| Code from another app's link | 1: the repositories, when not read yet or due; then as a folder | Opened |
| A file on a branch | 1 (at most 1 MB is read), and the repositories as for a folder. A link to a path is asked for as a folder first, as it does not say which: 1 more | As Code |
| [Voting](android-writing.md#a-vote-on-a-pull-request); [auto-complete](android-writing.md#auto-complete); [publishing](android-writing.md#publishing-a-draft) | 2 or 3, 2, then 4; 2, 3, then 4, a cancel 0 or 1, 2, then 4; 0, 2, then 4 | The button |
| Writing a comment | What its item needs, when due. The preview and [typing](android-writing.md#suggesting-while-typing): 1 at the first `@` of a run, 1 per [picture already there](android-writing.md#images). [Sending](android-writing.md#the-send-step): the write (on a work item 1 read of its project first; both for each [image](android-writing.md#images)), then the comments: 1 for a work item and the names in its texts, 4 for a pull request | The button |
| [Changing a comment](android-writing.md#changing-an-own-comment) | 1; saving: 2, or 4 with images, and as above | Edit; Save |
| Changing a state | 1 read of its project and [the change](android-writing.md#the-state-of-a-work-item), then the item: 2 | A state, its question or Undo is tapped |
| Pictures of people | 1 for each person, once in a run; 3 at a time | When their row is drawn |
| Pictures in a text | 1 each, only from the organisation's own host; others: a placeholder | When drawn |

**When something is read again** is one rule, `Load.IsDue`, for the lists, a sprint, a pull request, a work item, the code and a file. Every tap on a tab and
every return to the app asks it (`ScreenView.Opened`), so what it lets through is sent at every tap:

- What is younger than 2 minutes is not read again, except a stored list or sprint after a restart ([why](android-my-work.md#the-page)), and what shows an item whose state was changed. The screens say "Updated 09:41", and ages move on by themselves
  (`AgeText`); nothing is read by a timer.
- A refused token is not tried again, and Azure DevOps is left alone until the time it named, or for a minute. In a pull
  request that holds for all its parts, whichever was told so (`PullRequestPage.Stops`), and in the code for all of it (`CodeStops`).
- **A 401 is a refused token only when nothing else was read with it.** Azure DevOps may answer a missing scope with 401
  as well as 403. So a 401 on the work items of a pull request that was read, or on one list while another was read in the
  same refresh, is a missing scope (`Load.TokenWorks`): the files still open, and the screen names the scope.
- A missing scope and an item that cannot be read wait 2 minutes as well. After any other failure only the part that
  failed is read again.
- Pulling down always asks.

## My work

What the page shows, in what order and when it may say that nothing needs you: [My work on the phone](android-my-work.md#the-page).

## Pipelines

Every rule and word is the desktop's, from Core ([Pipelines](pipelines.md), [Logs and tests](run-logs-and-tests.md),
[Deploy approvals](deploy-approvals.md)): how a run is grouped, what failed first, what stopped a stage, which failures are gone.

- **`PipelinesPage`** has the runs of the last 7 days, Running and Finished, yours at first or everyone's. Whose and which pipeline
  are chosen from what was read, without a request. When Azure DevOps cut the list the page says so. A pipeline can be [hidden](pipelines.md#on-the-phone).
- **`RunPage`** says on top what failed first and why, or what the run waits for. What runs is open from the start, everything
  else is closed until it is tapped; under a closed stage that failed stand its failed steps, which open their logs. A stage that has not started
  has a neutral mark (the desktop's is the clock), so that it does not look like one that waits for somebody. "With issues" keeps the desktop's
  mark, the same clock: the design system has one mark in that colour. A stage that a rejection or a time-out stopped says by whom and when. The run is found by its id in the answer,
  never as the first of it. Its tests: [Tests on the phone](android-tests.md).
- **Whose approval it is** (`RunPage.Waits`) comes only from the approvals read for this page, by `StageSnapshot.WaitingApprovalId`: at every
  return, because it may have been answered elsewhere, and a second approver may still be waited for. Mine comes first, the other
  stages that wait after it. Not read, or from an older list, the page says only that it waits. My work drops what this read no longer has.
- **`LogPage`** begins at the first error, or at the end of a log without one. It keeps the last 5,000 lines and 2 MB, a line stops at 2,000
  characters, and it says what was cut. What it shows is the log's end; only of a last line over 2 MB, or a log without a line count, it is a beginning,
  and then the note names the lines.
- **An approval of mine** opens its own page, where it is [answered](android-writing.md#an-answer-to-an-approval); one for others opens in the browser.
- **A check of a pull request** that is a run opens that run.

### What My work has of them

`MyRuns`: "Waiting for my approval" and "My runs that failed" (at most 10), shown in [Needs you](android-my-work.md#the-page) and in their whole lists. The first read costs
2 lists, and then for what is new in them: the runs, the stages and the checks of the approvals, and the stages of the failed runs. The
fixtures' 2 approvals and 5 failures: 13. What is known is kept, so a refresh is the 2 lists alone, as it is when nothing waits or failed.
Rows whose last read failed say from when they are, and a list of approvals that was cut (100 of the project) says so.

### A token without the scopes, and a person without access

- **Two scopes, both optional**: Build (Read) for runs, stages, logs and approvals, Test Management (Read) for the tests and their coverage. A token
  made before the phone had pipelines works as it did: it loses these pages only (`PipelinesTests`).
- The Pipelines page, or the "Tests" row of a run, then names the scope and has the button for a new token. My work says it in one quiet line at its end, never as a
  banner.
- **Azure DevOps answers a missing scope and a missing permission alike**, so the words name both. After two refusals in a row My work
  stops asking ([the rule](limited-access.md#when-something-is-left-out)); the phone counts a 401 as well, for a token without the scope. No other failure counts. A
  successful read of the Pipelines page, which stays in the bar so that there is a way back, begins again.
- While runs are refused, a link to one goes to the browser.
- **What it rests on.** Documented (REST 7.1, read 2026-12-24): `vso.build` for the runs, a timeline, a log, the approvals and the checks
  behind one, and `vso.test` for test runs, results and Get Build Code Coverage. That the coverage's
  short form needs the same is [assumed](platform.md#test-results-and-coverage-client). Not tried with a real token that has only these.

## Sprints, work items and search

Every rule is the desktop's, from Core ([Work items and sprints](work-items-sprints.md)): which sprints run and how long, which types are
stories, where bugs sit, the backlog's order, what counts as done. Types, states and colours are what Azure DevOps
says; a [team profile](android-team.md) is not used here, so its sprints have no phase (`SprintRhythm.None`): it says how many days a sprint has left, when it ended or when it starts, and never
names a release phase or an environment.

- **`SprintsPage`** holds one sprint or the backlog. Without a choice it is the current sprint that began last,
  else the next one, else the last one.
  The team's areas and backlog levels go with the project and team they were read for.
- **The chooser and the filter are screens on the stack** (`Screen.IsSheet`): `Shell` keeps the screen under them in sight, and
  back closes them. The filter has one state, one person and one type, from what the sprint holds.
- **What is done under a story** counts all that is under it, also in other sprints, as the item's own page does. When that
  cannot be read, no number is shown.
- **A sprint that began since the last read** is not read yet, and not empty (`SprintItems.Holds`).
- **A list that Azure DevOps cuts says so** (`SprintsPage.MayHaveMore`), and the backlog's count shows only once it was read.
- **`WorkItemPage`**: a fact that is not known is left out, not shown as empty or 0. An item of another project (`WorkItemRules.OtherProjectOf`, as on the desktop; a renamed project's own items are not) says so, shows no
  status colours and no count of this project, and opens its own project in the browser. A linked pull request of another project opens in the
  browser too, with the sign for it.
- **`SearchPage`** looks in what the lists hold while the person types (at most 20). `4120` and `!4821` go straight to the item.
  Azure DevOps is asked on Enter or a tap, for what the chosen tab names (work items or code), 10 at first and 50 after Show more. **What is typed is in
  memory only**: `SearchScreen` has no text, so none is in Android's saved state, and the keyboard is asked to learn nothing.
- **Search in one repository** is the icon in a folder's header (not an empty repository's). Its `SearchScreen` has the
  repository's id and the branch the person was on, never its name or the text. It has code alone: no tabs, nothing held
  on the phone, no straight way to a number or link (a link is searched like any text). The code search gets the
  filter `Repository` with the repository's name ([quirks](quirks.md#quirks-found)). Above the results it says which
  repository, that Azure DevOps searches the default branch (and others only where they are set up for it), and which
  other branch the person was on. "All repositories" widens it, keeps the text and sends nothing (`Everywhere` on the
  screen, which after a restart also means the code tab). Each search on the back stack has its own page and text
  (`PhoneSession.Search`; `SearchScreen.Above` numbers a repository's, so a new one is never one under it). The name and
  default branch are those of the repositories as read: a kept name is only shown until then, and one that is not among
  them is not searched.
- **A token that may not search**: the search host answers 401 for a missing scope and for an expired token alike, so the screen
  names both, offers a new token, and what is on the phone is still found. The tabs do not stop each other: an organisation without
  code search still finds work items. The rest of the app goes on: a 401 there says nothing about
  the token elsewhere.

## Code

- **`RepositoriesPage`**: "Opened recently" (at most 5, only without a filter), then all by name. A disabled repository is left
  out. One without a default branch is empty, and says so without a request.
- **`FolderPage`**: folders before files, and the folder's README under them, through `MarkdownView` with
  [its rules](markdown.md#markdown). `CodePaths` turns its relative links into the web's addresses, which `PhoneSession.ScreenFor`
  opens here when they name this project's repository and a branch. A commit, a tag, another project, a repository that is not
  known, and what leads out of the repository are never guessed. A README over 256 KB is not shown under the folder.
- **A branch chosen** (`BranchSheet`, `Navigation.Switch`) moves the folders under it on the stack as well, so back stays on it. A path
  that is not on the branch says so and keeps the button. The shown branch is second in the chooser, after the default one.
- **`CodeFilePage`** gives the same rows as a pull request's file (`FileRows`), without changes. A file that is binary, larger than 1 MB, empty or
  not on the branch says so.
- **The search icon** in a folder's header searches that repository ([Search](#sprints-work-items-and-search)); in an open
  file it finds in that file.
- **Find in file and Wrap** (`FindInFile`, `CodeTools`) are the same in both kinds of file. In a pull request's file, finding opens the lines
  that were left out.
- **A hit of the code search** opens the file on the hit's branch at its line. The line comes from what the answer says, else from
  the place it names when the word stands there, else it is the first line with the word. Its
  branch is named on its row when it is not the default one.
- Left as it is: a symlink shows its target's path as text, and a repository without a default branch in the answer is taken as empty.
- **What it rests on.** Documented (REST 7.1): Items - List (`scopePath`, `recursionLevel=oneLevel`) and Items - Get, both with a
  branch as `versionDescriptor`; `isDisabled`; the code search's `repository.id`, `includeSnippet`, and `matches` with `charOffset`
  and `length`. Assumed: a file's path as `scopePath` answers that file alone, a submodule is `commit`, what is not there is a
  404, an empty repository has no `defaultBranch`, a match has `line` and `codeSnippet`, and the offset counts characters
  (`SearchCode` manages without these three).

## Connecting

`ConnectFlow` (the steps) and `TokenCheck` (what the token gives) are in `DevOpsDeck.Phone/Connection`; `ConnectView` draws
them.

- **The address** is an organisation's address or any link of it; a project in the link is chosen from the start. The token
  page is that organisation's `_usersSettings/tokens`, in the browser. When Android stops the app meanwhile, the address
  comes back from the saved state; the token never does.
- **The check** asks who the token belongs to first. That needs no scope, so a refused token is told apart from a missing
  scope: after it, 401 and 403 both mean a scope (or access) that is missing. Code, Work Items, and Project and Team are
  needed; without Graph or Identity the app shows initials, or mentions without a name, without Wiki [no wiki](android-wiki.md#the-place), and without Build or Test Management
  [no pipelines or no test results](#a-token-without-the-scopes-and-a-person-without-access). It cannot see whether a token can
  also write, says so, and names the two [optional permissions](android-writing.md#the-permissions).
- **Nothing is chosen for the person**: with several projects and none in the link, the project is theirs to choose.
- **A new token** keeps the settings and the screens that were open. **Another project** uses the stored token. The
  connection there was stays until the last button, and the token until the new one is stored.
- Whatever fails in a step is a line on the screen, and its button works again: each step ends in a last catch.

## The token

Checking the one that is stored, from Settings: [its own guide](android-token-check.md#checking-the-stored-token).

- `TokenStore` (in `DevOpsDeck.Phone`, so the tests run it) keeps the file, `KeystoreKeys` the keys: AES-256 in GCM, made in
  Android's Keystore, which never gives them out. The file `token` in `NoBackupFilesDir` is which key, the IV's length, the
  IV and the encrypted token (`EncryptedFile`). The organisation's address is bound to it (associated data), so it cannot be read for another
  organisation. There is one token on the phone, whatever organisation it is for.
- **Replacing** makes a new key under the other of two names (`devopsdeck-token-a`, `-b`), writes `token.new`, moves it over
  `token`, and only then deletes the old key. Whatever fails before the move leaves the token there was.
- **Deleting** goes key, key, `token`, `token.new`, each whatever the one before did. It is an error in words only when
  both a key and a file are left.
- **A start whose settings were read and hold no connection** deletes the token and the lists: no screen could remove them
  otherwise. Before a first token is stored the settings are written, so a phone that stops in between ends there too.
  **After settings that could not be read nothing is deleted**: it may be a passing error. The app tries once more after
  the lock, and then says so on the first step of connecting, with Disconnect under it.
- **A key that is gone** (a phone restored from another, storage Android repaired) is not a crash: the app says that Android
  can no longer decrypt the token, asks for a new one and keeps the settings.
- **A key that may only be closed for now** (`TokenKeyException.MayPass`: the phone is locked, or a passing error) is said
  apart. The token is tried again at every return to the app, until it can be read or the person gives a new one.
- The key asks for neither StrongBox (not every phone has it) nor a fingerprint: **the fingerprint closes the screens, not
  the key**. It decrypts only while the phone is unlocked (`SetUnlockedDeviceRequired`). Someone who can run code as this app
  on an unlocked phone could use the key.
- **The app needs Android 15 (API 35)**, because of that key: it is safe to tie it to an unlocked phone from 15 on. Android's
  own reference of the setting names what is wrong with it before.
- The token is in memory while the app runs: in the check until the last button, then in the credential of `PhoneSession`.
  A string in .NET cannot be wiped.
- `TokenBox` shows dots, asks the keyboard to learn nothing, has no undo and gives a screen reader only "filled in". While
  its step is on screen the whole app is out of screenshots and recent apps (`MainActivity.FollowSettings`), and Android's
  password managers are never asked to keep what is typed.
  **Paste empties the clipboard**, from the button and from the field's own menu, and the screen says so. A keyboard's own
  suggestion of what was copied is no paste, only much text at once (`PastedToken`): the app then empties the clipboard when
  the token is still on it, and else says that it was not emptied. Android itself or a keyboard with a clipboard history may
  have kept a copy before that: the app cannot reach it, and says to delete it there.
- No log and no crash service: errors reach the screen as words of the app's own (`Trouble`). `AndroidProjectTests` looks for
  whatever writes to Android's log, for the lines that protect the token's step, and that other apps can start the screen's
  activity and the one that takes [links](#links), and nothing else.

## Whose certificates it trusts

**Only the certificate authorities that came with Android, not one the user (or a company) installed.** A work phone may
have one of the latter, for a proxy that reads what is sent: the app then connects to nothing through it, and the token does
not reach it. Tried on 2026-12-23 on the emulator (API 36) with the network of a real build (`PhoneSession.Network`), a
throwaway authority installed through Android's settings and a site of its own on the development machine:

| Build | Answer |
|---|---|
| As it is | Refused: "certificate unknown", for .NET's handler as for Android's own |
| The same with a `networkSecurityConfig` that trusts `user` certificates | 200, so the authority and the site were good |

It is Android's rule for an app without a `networkSecurityConfig` that targets API 24 or later, and .NET's TLS on Android
follows it. The app has no certificate code: keep it so, and add no `networkSecurityConfig` (`AndroidProjectTests`). A
person whose network needs such an authority sees "No network" and has to use another one.

## About and the licences

- The last row of Settings is "About DevOpsDeck" with the version, also in a debug build. Its page (`AboutView`) shows what
  the desktop's does in [Settings › About](home-connect-settings.md#the-settings-page), with the words, addresses and copied
  text of Core (`AboutWords`, `ProjectAddresses`, `VersionDetails`), and "What leaves this phone". No Android build is a
  release, so "What is new" opens the list of releases.
- **Licences**: a row for each part (`LicencesView`), and one part's packages and texts with "Copy all of it"
  (`LicenceTextView`), six pieces drawn at a time. They are read from the APK, without the network.
- **The phone's notices** are `THIRD-PARTY-NOTICES-PHONE.md`, a file of its own because the two apps ship different
  packages, embedded under the desktop's resource name. `tools/licences/make_notices.py` writes it after `dotnet restore
  src/DevOpsDeck.Android`, and skips it, saying so, when that was never done. The fast tests have no Android workload: they
  see a referenced package that is missing or at another version, not a change among the packages it brings along
  (`ThirdPartyNoticesTests`). Run the script after every upgrade that touches the phone.
- **Grammars**: the APK is trimmed with the desktop's `TextMateGrammars.Substitutions.xml`
  ([code colours](markdown.md#markdown)), so both ship the same grammars under the same licences.

## The lock and Settings

- **Ask for fingerprint** (off at first): Android's own question, a fingerprint or a face, or the phone's PIN. It is asked
  once before the switch turns on, so that nobody is shut out. A phone that has no screen lock any more offers Disconnect.
  Settings that cannot be read count as locked, and the switch is then on for a connection made after them.
- **When it asks**: at every start and whenever the app is opened anew, and when the person was away for more than a minute
  (`LockRule`). It asks at once, within the minute too, when the phone was locked meanwhile. Whatever is not known asks.
  - Away begins when something else has the focus: another app, recent apps, a sheet of Android's, the notifications. The
    app's own question is not away, and in split screen only leaving the screen is.
  - A phone may ask on a screen of its own, which the app is left for. An answer that comes before the app is back does not end
    the time away, or an app off the screen would be open for good: the time counts from the answer (`PhoneApp.IsKnownAsync`).
  - The time is Android's `elapsedRealtime`, which goes on while the phone sleeps and which no changed date moves.
  - "Locked meanwhile" is what Android tells without another permission or a receiver (`PhoneState`): the screen was off or
    the phone's lock on it when the app left or came back; someone gave the phone a finger, a strong face or the PIN since
    (`getLastAuthenticationTime`, which other apps' questions move too); or the phone slept.
    **What it does not see**: after leaving the app, a phone locked and opened again within the minute by a face that Android
    does not count as strong, or by Android's own "keep unlocked", when the phone did not sleep in between.
- **What is on the screen**: `Cover`, the logo and the name, from when the app is away until `PhoneApp.Returned` has decided
  and what is under it has been drawn (`Shell.DrawnAsync`). It is a view of Android's own, over the window: Avalonia draws on
  another thread and could show one frame of before. The token is not read while it is there or while the app is locked.
- **What is in memory**: during the minute, and while locked after it, everything that was read and the token, as before. The
  lock closes the screens. A start reads the token only after the answer.
- **Hide the content** (off at first): `FLAG_SECURE`, so no screenshots and an empty picture in recent apps. With the
  fingerprint on, recent apps shows no picture either, and screenshots still work (`PhoneApp.BlocksScreenshots`). Recent apps
  shows the app itself until Android pauses it: the cover is over it then, with either of the two.
- **The words** about all this are in `LockWords`, the same while connecting and in Settings. A change to when it asks
  changes them too.
- **Remember the lists** (on at first): off removes them, the kept comments and the changes without an answer from the phone at once.
- **Disconnect** asks once more, then removes the token and its key first, and then the settings, the lists, the kept comments and the changes without an answer. What cannot
  be removed does not keep the rest, and the screen says so. A read still under way writes nothing back: only what a read
  brought is stored, and `ListStore` takes back a write that began before. The token itself works until it is revoked in Azure DevOps, and the question says so.
- **A link from another app waits** until the lock is open, and while it is not decided whether it asks: nothing of it is shown,
  read or said before ([Links](#links)).
- `Shell` shows the first of these that is there: the lock, connecting, the back stack. The screens wait under the lock.
- Permissions: `INTERNET` (a real build only) and `USE_BIOMETRIC`.

## Links

A link in an email or a chat opens its screen: a work item, a pull request, a pipeline run, a file or a folder, [a wiki page](android-wiki.md#links-from-other-apps), and with a profile [a version](android-team.md#deployments-and-releases). A link is input from strangers,
so this is a narrow door.

- **`LinkActivity`** is the only part that takes links, a tapped one (`VIEW`, https, `dev.azure.com` and `*.visualstudio.com`, the
  paths of what the app shows) or a shared text (`SEND`). It has no screen, is in no list of recent apps, and ends at once. It
  gives the text to `PhoneLinks` and starts the app with the launcher's own intent: the address reaches neither the main
  activity, nor its saved state, nor a log. `AndroidProjectTests` holds its filters word for word.
- **`LinkScreens`** says what an address opens, for links in texts and in the search as well, with the parser there is
  (`ItemAddresses`). The organisation is compared by its whole name, so both forms of its address are the same one
  ([Item addresses](quirks.md)); look-alike hosts, http, a port or a name before the host are none. **A new kind is added there**,
  and its path to the filters of `LinkActivity`.
- **`LinkText`** finds the addresses: a tapped text is one, a shared text is searched to a limit, and the first the app can show
  counts. An address wrapped by Outlook's Safe Links is read out of the wrapped one; nobody is asked for it.
- **What the app does not show goes to the browser**, by the browser's package name (`Browser`), so Android cannot give it back.
  The same holds for every address of Azure DevOps that the app itself opens in the browser. When the browser returns an address
  at once, nothing is done (`PhoneLinks.Receive`). A shared text without an address of Azure DevOps goes nowhere: the app says so.
  **The exception**: a tapped address that Android's filter lets in and the app refuses (a port, a name before the host, a host
  with one more part or that is none, over 8,000 characters) is not given to the browser either, since it may be made to
  mislead. The app says that it was not opened.
- **It waits** in memory (`PhoneLinks.Open`): until the app is in front, behind the lock, and while a token is asked for or a project chosen, which it
  neither ends nor changes; the app says that it waits. When another project is chosen, it does not open. Without a connection
  the app says so and keeps nothing.
- **Back** goes to what was open (`Navigation.Arrive`). A link that started the app has nothing under it: back leaves to the mail,
  and My work is not made, so not read (`Shell.ShowTop`). Once the person opens the app by its icon, back goes to My work.
- **Code** is named by its repository's name and not its id: `CodeLinkView` reads the repositories first and then gives way to the
  folder. A repository that is not there is said, with a button for the browser.
- **A run's address** has its id in the query (`_build/results?buildId=`), which Android's filter does not see. One without a usable id
  goes to the browser like whatever the app does not show, once.
- **Settings, Links** says what Android says (`LinkState`, from `DomainVerificationManager`): "Open supported links" ("In the app" on Android 16), and which of
  the two addresses are ticked. The app cannot turn them on: these are Microsoft's addresses, so Android wants the person's
  choice. Its button opens Android's page.
- To try it on the emulator without that page: `adb shell pm set-app-links-user-selection --user 0 --package <id> true
  dev.azure.com "*.visualstudio.com"`, then `adb shell am start -a android.intent.action.VIEW -c
  android.intent.category.BROWSABLE -d '<address>'`.

## When something is wrong

Every failure goes through `Trouble`: what happened and what to do, in words. The banner stands above what was read before,
which stays. An expired token and a missing scope have the button "Paste a new token"; no network and a request to wait
need no button (pull down).

## What is stored

- **The token**, encrypted ([The token](#the-token)), and `settings.json`: the organisation, project and team, your id and
  name, and the switches.
- **The lists** (`ListStore`, one file per list): ids, titles, states, names and dates, so the app starts with something to
  see. Of the sprints only the current ones, without their items' descriptions and people's sign-in names
  (`SprintItems.ToStore`). A pull request's row also has what stops it, and a work item's whether it is started; a list
  stored before had neither, reads all the same, and My work says nothing of it until it is read again. In `NoBackupFilesDir`.
- **Of the runs** the same as of the lists: pipeline, number, branch, who, state and times, and which stage failed. Never a log, an error's text or a test. [Hidden pipelines](pipelines.md#on-the-phone) add their ids.
- **The team profile, the deployments and the versions**: [what of them](android-team.md#scopes-and-storage).
- **The repositories opened last** (at most 5, in the same place): id, name and the branch they were left on. No path, folder, file or README.
- **Of the wiki** whether there is one, and [which was chosen](android-wiki.md#what-is-stored).
- **An enum read back** that this build does not know counts as not stored. A new stored enum needs a converter
  (`StoredEnums`, `StoredEnumTests`).
- **Where you were** (`Navigation.Save`, in Android's saved state): the stack of screens as kinds, ids, a file's, folder's or wiki page's path
  and its branch, never search text or a diagram.
  It survives rotation, and Android stopping the app. While a token is asked for, the organisation's address too.
- **Of a link from another app** only the screen it opened, as above. A link that waits, or one to code whose repository is not
  known yet (`CodeLinkScreen`, `WikiLinkScreen`), is in memory only.
- **The comments you began and did not send**, with their images, encrypted ([Kept texts](android-writing.md#kept-texts)). Never where the lists are off.
- **A change of a state, an answer to an approval, a vote, auto-complete or a published draft without an answer** (its number or id, and what was sent), encrypted, until it is known. Never where the lists are off.
- **Nothing else**: descriptions, read comments, changes, folders, READMEs, files, logs and test results are in memory only and go when their pull request,
  work item, folder, file or run closes; search text goes with the search.
- Nothing is backed up or moved to a new phone: `allowBackup` is off and `data_extraction_rules.xml` excludes everything.

## Comments and long lines in a file

- `FileRows` places comments by the desktop's rules (`DiffThreads` in Core; [what they are and
  why](diff-viewer.md#comments-in-the-diff)): those on the file, on its old name or on a line this version does not have
  are above the first line, and one whose line may have moved says so. The phone reads comments without asking Azure DevOps
  to track them to the latest version, so it says that more often than the desktop does.
- `FilePage` shows a file with the comments read with that version of it, never newer comments on an older file.
- One line shows at most 3,000 characters, and a row under it says how many more there are: a minified file is one line.

## Screens

- `Shell` follows `Navigation`: one stack, the five places at the bottom, each as wide as its word needs, Android's back. A screen that is on the stack
  keeps its view, and so its scroll place.
- **The start**: Android's own start picture (`Resources/values/styles.xml`, `drawable/start.xml`), then `Cover` with the same
  logo in the same place and the name under it, until the first screen has been drawn. No least time. `LockView` has them in
  that place too. Android is told a theme chosen in Settings (`SetApplicationNightMode`), so its picture has it as well. The
  colours and the drawing are copies, which `AndroidProjectTests` compares with the design's.
- `ScreenView.Part` draws a part again only when what it is drawn from is another object or value. Without it every answer
  would load pictures again and fold an opened description.
- `RowsPanel` draws a file: Avalonia's own list guesses the height of rows that are not built, and with comments between
  lines the screen jumped while scrolling. A line has a fixed height here, and comments and gaps are always built.
- **A part of a text is selected** by holding a word: titles (`Ui.Title`), descriptions, comments and wiki pages, each made with
  `TextSelection.In` ([Selecting on the phone](markdown.md#selecting-on-the-phone)).
- A finger that moves scrolls, it does not select (`TextSelectionStarter`). Sideways in a file is `SideDrag`.
- Sizes: `PhoneType` sets the design's font sizes to a phone's, times Android's font size setting; when that changes the
  activity is made anew. The words of the bar at the bottom stop growing at 1.3, with a size of their own (`TextSize.InBar`):
  a size set on a text goes when the theme changes. Whatever is tapped is at least 48 dp.
- **No symbol or emoji font by name** (`Font.Emoji`, `MarkdownStyles.axaml`): Avalonia remembers it as missing, then draws → and 🎉 as boxes.
- **The five places begin at the same height** (`PlaceHeader`): a title and one line under it (`PlaceLine`), each on one line
  at every font size, with the search and Settings beside them. The title stops growing at 1.3 (`TextSize.Place`), and a long
  sprint name is cut in its middle. When the line is too long its time goes first, whole, and only then is the rest cut. What
  went wrong, and that an answer takes long, stands under the header (`ScreenView.Says`), never in the line.
- A page opened from a place has back, share and the browser in a bar that stays when it scrolls (`ItemHeader`). A work item's
  has its type's icon, name and number there (`ItemRows.TypeAndNumber`): the icon and colour of the lists, and the lists' icon
  for an unknown type until it is known, in the same place. A long type name is cut, not the
  number, and both stop growing at 1.3 (`TextSize.Type`): `User Story` is whole on a phone 360 dp wide.
- A link to a pull request, a work item or code on a branch of this project opens here, and anything else in the browser.
- A line at the bottom (`Shell.Notice`) stays 3 seconds, a long one 6.
- While a finger is down, nothing scrolls itself into view (`ScreenView.Scrolled`): a long text takes the focus when it is touched,
  and moved the link away from under the finger.
- **A work item or pull request named in a text** (`#4102`, `!4817`) is one line: icon, number, title, state (`MentionChip` in
  `Controls/Mentions.cs`). Its title is cut first, then its state (`MentionLine.Share`), so it is never wider than the text, and
  it stands on the baseline of the words around it. The marks right after it are drawn with it (`MentionLine.After`): the text
  could begin a line with them otherwise. These renderers go over the desktop's through `MarkdownView.Own`, which the
  desktop leaves empty. What is not known stays as it was written.
- On a page a linked item is a row (`ItemRows`), and a work item's row names its type there (`Epic 4080`), which the lists leave
  to its icon. A work item's parent is the first of its Overview.
- `SprintsView` draws 60 rows and more as they are scrolled to.

## Not tried

- The code search (also its `Repository` filter), folders and files on a branch, and all of Pipelines with its deployments and versions, against Azure DevOps:
  only with the invented data.
- On a real phone. TalkBack. A real fingerprint or face: the emulator was asked for its PIN. The lock in split screen. Under a sheet, what is
  dimmed can still be reached by a screen reader.
- Links from a real mail app, a real Safe Links address, and what a real browser does with the address it is given.
- A proxy of a Wi-Fi network: .NET sends the requests itself and may not follow it.
- The addresses of the web's "assigned to me" and runs pages that the whole lists of My work share and open.
- A pull request with thousands of changed files, or a file with hundreds of comments.
