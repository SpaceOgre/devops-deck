# DevOpsDeck

DevOpsDeck is a fast, open-source Azure DevOps desktop app and client for Windows and [macOS](#on-a-mac), with an
[Android app](#on-android) to read, review and answer on the go; [Linux](#on-linux) is planned. Pull requests, pipelines,
work items, sprints and deployments are in one window. It is a native app (.NET and [Avalonia](https://avaloniaui.net)), dark or light, and
almost everything works from the keyboard.

![My work: what waits for you, on one page](docs/design/home-dark.png)

![Pull requests: the list, and the selected one with its checks and reviewers](docs/design/pullrequests-light.png)

DevOpsDeck is an unofficial client. It is not made by, affiliated with or endorsed by Microsoft. Azure DevOps is a
trademark of Microsoft.

## What works

- **My work**: approvals, pull requests, pipeline runs and work items that wait for you.
- **Pull requests**: review, comment, vote and set auto-complete, with a diff viewer.
- **Pipelines**: runs, job logs, failed tests and code coverage; start, rerun and cancel.
- **Sprints and backlog**: sprints, the backlog in order, and planning a sprint as a draft.
- **Deployments, Releases and Merge queue**: what runs where. These three need a team profile, a small file that says
  what your environments and pipelines are; [the example](profiles/example.profile.json) shows one.

Everything the app can do, and what has only been tried with invented data so far, is in
[the text of version 1.0](docs/releases/1.0.md). It is made and used every day on Windows. On macOS it builds and
starts, and has only been tried with the sample data: see [On a Mac](#on-a-mac). On Linux it cannot connect yet: see
[On Linux](#on-linux).

Most actions ask first and say what will happen. A few small ones are sent at once, with Undo.

## On Android

The Android app shows what waits for you, pull requests with their changes, pipeline runs and their logs, sprints and work
items, and the code of your repositories. When its token may, it also comments, changes a work item's status and answers deploy
approvals; [all it can do](docs/releases/1.0.md#on-the-phone). It is in use on a real phone, but much of what it can change in
Azure DevOps has [only been tried with invented data](docs/releases/1.0.md#not-tried-for-real-yet).

It needs Android 15 or later on a phone with a 64-bit ARM processor, and is not in Google's store. Download
`DevOpsDeck-<version>-android.apk` from [the latest release](../../releases/latest) on the phone, open it, and allow the browser
to install apps when Android asks. A later version is installed over it in the same way and keeps the token and the
settings. You can also [build it yourself](docs/agents/android.md#building-it); a copy with another key has to be uninstalled first.

## Install

- **Windows**: download `DevOpsDeck-<version>-win-x64.zip` from [the latest release](../../releases/latest), extract all of it
  into a folder of your own and run `DevOpsDeck.exe`. Nothing else is needed. The app is not signed, so Windows may say
  "Windows protected your PC": choose More info, then Run anyway.
- **Android**: see [On Android](#on-android).
- **macOS**: there is no download. [Build it yourself](#on-a-mac).

The app says when there is a new version. On Windows it can install it for you; on Android it opens the download in the browser.

## Connect

Connecting takes three steps: your organisation (paste any link from Azure DevOps), a personal access token, and your
project and team. The token is kept in Windows Credential Manager
or the macOS Keychain, and is sent only to Azure DevOps. The app has no server of its own and collects nothing.

| Scope of the token | What it is for |
|---|---|
| Code (Read & write) | pull requests, diffs, comments, votes, tags, releases |
| Build (Read & execute) | pipeline runs and logs, starting and cancelling runs, deploying |
| Work Items (Read & write) | work items, sprints and the backlog |
| Project and Team (Read) | the projects, teams and team members to choose from |
| Pipeline Resources (Use), optional | approving and rejecting deployments |
| Test Management (Read), optional | test results and code coverage |
| Identity (Read), optional | the names of people mentioned in comments |
| Graph (Read), optional | profile pictures |
| Wiki (Read), optional | the wiki, and its pages in the search |
| Wiki (Read & write), optional | the same, and editing the wiki's pages |
| Variable Groups (Read), optional | the variable groups of the Library |
| Variable Groups (Read, create & manage), optional | only for changing a variable group. It lets the token change every group you may change |
| Code (Read, write & manage), optional | only for a message on a new tag. It also lets the token create and manage repositories; without it a new tag has no message |

Settings › Connection shows what your token can do.

## Build it

You need the .NET 11 SDK; [global.json](global.json) names the version.

```
dotnet build DevOpsDeck.slnx -c Release
dotnet test --solution DevOpsDeck.slnx
dotnet run --project src/DevOpsDeck.App -- --fixtures fixtures/default
```

The last line starts the app with invented data: no network, no token. To make the program you download (Native AOT), you
also need the "Desktop development with C++" workload of Visual Studio:

```
dotnet publish src/DevOpsDeck.App -c Release -r win-x64 -o publish/win-x64
```

### On a Mac

You need the .NET 11 SDK and the Xcode command line tools (`xcode-select --install`). Then, in the folder with the
source, this makes `DevOpsDeck.app` with its icon:

```
tools/macos/make-app.sh
```

It builds for the processor of your Mac (say `osx-x64` or `osx-arm64` after it for the other one) and puts the app in
`artifacts/macos/<architecture>/`. Open it from there in Finder, or with `open`; you can move it to Applications. To try
it with the sample data first, on Apple silicon:

```
open artifacts/macos/osx-arm64/DevOpsDeck.app --args --fixtures "$PWD/fixtures/default"
```

The app is signed for your own Mac only (ad hoc): it is not notarised, and not made to be handed to others. The script
asks for macOS 14 or later; .NET 11 itself is supported from macOS 15.

What is known so far: it has been built from source and started on a Mac with the sample data. Not known to work:

- **Connecting** has not been tried, nor keeping the token in the Keychain. After building again, macOS may ask before the
  new build reads the token.
- **Notifications** are not built for macOS.
- **The menu bar icon and the keys** are not confirmed.
- **The script** itself has not been run on a Mac yet. Please [say how it went](../../issues).

### On Linux

Not yet, but it is planned. The app is made with .NET and Avalonia, which both run on Linux. What is missing first is a safe
place for the token: the app uses the credential store of Windows or macOS, and has none for Linux, so it cannot connect
there. It has not been built or tried on Linux so far.

[CONTRIBUTING.md](CONTRIBUTING.md) says how to send a change, and the
[milestones](https://github.com/SpaceOgre/devops-deck/milestones) what is planned, as a direction: they have no dates.
[AGENTS.md](AGENTS.md) is the guide to the code, for people and for coding agents.

**Invented data only.** Every organisation, project, person and picture in this repository is made up. Please keep it so
in issues and pull requests: no names, links or screenshots from a real organisation, and never a token.

## How it is made

DevOpsDeck is coded mostly by AI agents (Claude, by Anthropic), directed by one person,
[SpaceOgre](https://github.com/SpaceOgre): product owner, architect and first user in one. The person decides what is built
and how it should behave, approves the designs, sets the rules the agents work by ([AGENTS.md](AGENTS.md)) and uses the
app every day. The agents plan, write, test and review the code.

So most of the code has been reviewed by other agents and by thousands of automated tests, not line by line by a person.
Take that into account before you let it act on something important. It is also why the app asks before most of what it
sends, and says exactly what will happen.

## Security

Please do not open a public issue for a security problem. Report it privately with
[Report a vulnerability](../../security/advisories/new) under this repository's Security tab.

## Licence

[MIT](LICENSE). The packages the app is built with have their own licences:
[third-party notices](THIRD-PARTY-NOTICES.md).
