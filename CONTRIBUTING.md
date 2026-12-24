# Contributing

Thank you for wanting to help. For anything larger than a small fix, open an issue first, so that we agree on what to
build before you build it. The [milestones](https://github.com/SpaceOgre/devops-deck/milestones) say what is
planned.

## Everything here is public, at once

Every issue, comment, commit message, branch and picture can be read by anyone from the moment you send it, and deleting it
later does not take it back.

- **Invented data only.** No name, link, screenshot, log or setting from a real organisation, and never a token. Fixture mode
  shows every page with made-up data: use it for screenshots and to show a bug.
- Commits show the name and e-mail address you set in Git. GitHub can give you
  [an address that hides yours](https://docs.github.com/en/account-and-profile/reference/email-addresses-reference).
- A security problem is reported privately: see [Security](README.md#security).

If you work with real names you must not publish, keep a list of them outside the repository and check before each push:

```
python tools/publish/check_words.py <your list>
```

## Build and test

You need Windows and the .NET 11 SDK ([global.json](global.json) names the version), and Python 3 for the scripts in
`tools/`.

```
dotnet build DevOpsDeck.slnx -c Release
dotnet run --project src/DevOpsDeck.App -- --fixtures fixtures/default
```

While you work, run the tests that need no window. They take less than a minute:

```
dotnet test --project tests/DevOpsDeck.App.Tests
dotnet test --project tests/DevOpsDeck.AzureDevOps.Tests
dotnet test --project tests/DevOpsDeck.Phone.Tests
```

Before you send a change, run everything once, and let the formatter correct the style:

```
dotnet test --solution DevOpsDeck.slnx
dotnet format DevOpsDeck.slnx
```

## Send a change

1. Read [AGENTS.md](AGENTS.md). It is the guide to the code, for people and for coding agents, and says which other guide to
   read for the part you change. Its safety rules hold for every change.
2. Make a branch, and keep it to one thing. A new behaviour has a test, and the guide of its area says how it works now.
3. A change that a user notices adds one line to the coming version's file in [docs/releases](docs/releases/1.0.md).
4. Open a pull request against `main`. Say what changes for the person who uses the app, how you tried it, and what you did
   not try. A visible change has a picture, dark and light, made in fixture mode.

The checks start by themselves, or after a maintainer has allowed them if it is your first change. All of them must pass.

**The app works for any project.** Names of states, environments, labels and pipelines are read from Azure DevOps or from the
team profile, never written into the code.

By sending a change you agree that it is published under the [MIT licence](LICENSE).
