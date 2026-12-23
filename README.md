# DevOpsDeck

A fast desktop app for Azure DevOps: pull requests, pipelines, deployments and sprints in one window. It is a native
app (.NET and [Avalonia](https://avaloniaui.net)), dark or light, and almost everything works from the keyboard.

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
[the text of version 1.0](docs/releases/1.0.md). It is made and used on Windows. It also builds for macOS, but nobody has
tried it on a Mac yet. The source holds an Android app for reading, which you build yourself.

Most actions ask first and say what will happen. A few small ones are sent at once, with Undo.

## Install

The first release is on its way. Until then, build it yourself: see [Build it](#build-it).

A release will be a zip for Windows, with nothing else to install. [The text of version 1.0](docs/releases/1.0.md#before-you-start)
says how to start it.

## Connect

Connecting takes three steps: your organisation (paste any link from Azure DevOps), a personal access token, and your
project and team. The token is kept in Windows Credential Manager
and is sent only to Azure DevOps. The app has no server of its own and collects nothing.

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
| Wiki (Read), optional | wiki pages in the search |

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

[CONTRIBUTING.md](CONTRIBUTING.md) says how to send a change, and the [roadmap](docs/roadmap.md) what is planned.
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
