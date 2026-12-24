---
name: run
description: Start DevOpsDeck in fixture mode (no network, no token), open a given page and capture screenshots in dark and light. Use to see a UI change working in the real app, or to regenerate the approved images in docs/design/.
---

# Run DevOpsDeck

Fixture mode answers every Azure DevOps request from `fixtures/default/` (invented data), keeps the token in
memory and uses a fresh temporary data folder, so it never needs a PAT and never touches the user's settings,
credential store or cache. Never run the app against a real organisation from an agent session.

## Start it

From the repository root:

```
dotnet run --project src/DevOpsDeck.App -- --fixtures fixtures/default
dotnet run --project src/DevOpsDeck.App -- --fixtures fixtures/default --view settings --theme light
```

| Argument | Effect |
|---|---|
| `--fixtures <folder>` | Answers from `<folder>/manifest.json`; starts connected to its connection. |
| `--view <page>` | Opens `home`, `pullrequests`, `sprints`, `releases`, `pipelines`, `deployments`, `wiki`, `connect`, `settings`, or `palette` (home with the command palette open). `releases` and `deployments` exist only with the profile sections `fixtures/default` has. |
| `--action <name>[,<name>...]` | Once the page has loaded, starts those actions in order on the selected row (`approve`, `reject`, `autocomplete`, `select-work-item`, `next-state`, `assign-to-me`, `select-pull-request:4809` for the Markdown description, `tab:comments` or `tab:files` for a pull request tab, `reply,comment:Text,preview` for a reply's preview, `open-details` to open the Markdown `<details>` sections shown, `open-beside:workitem:4150` for the side pane, `select-target:orders-api/Test,deploy,check` for the Deploy dialog after its dry run, `person-card` for a person's card, …; the arguments table in `docs/agents/running-and-screenshots.md` lists them all), so a confirm dialog can be screenshot. |
| `--theme dark\|light\|system` | Overrides the saved theme for this run. |
| `--screenshot <file.png>` | Renders the window at 1440 x 900 once the page has loaded its data, writes the PNG, exits. |
| `--width <px>` | With `--screenshot`: the window's width (900 to 3840); below 1296 a page with an item beside is in narrow mode. |
| `--full-height` | With `--screenshot`: keeps the width, uses the content's full height. |
| `--timing-probe <file>` | With `--action`: appends each action's time to idle and laid out, then (Pull requests page) 5 refreshes with their longest UI pause, and exits. Use `--fixtures fixtures/stress`. |
| `--startup-probe <file>` | Appends the milliseconds to the first laid-out window to `<file>` and exits. |
| `--gallery [composite\|rows]` | The design system gallery instead of the app. |

A request that `manifest.json` does not map is printed to stderr and shown as an error on the page: add the
response file and a line to the manifest (path relative to the organisation, unescaped, no query string; add
`"query"` when two requests share a path, `"method"` for a PUT, PATCH or POST). The manifest's `"now"` fixes the
clock, so ages and sprint phases look the same whatever day it is.

## Screenshots

Quick check while working (debug build, any page, both themes):

```
dotnet run --project src/DevOpsDeck.App -- --fixtures fixtures/default --view home --theme dark --screenshot artifacts/home-dark.png
dotnet run --project src/DevOpsDeck.App -- --fixtures fixtures/default --view home --theme light --screenshot artifacts/home-light.png
```

Open the PNG (the Read tool shows images) and look at it before saying a UI change works.

Screenshots for checking a change go to `artifacts/screenshots/` (ignored by git), never into the repository. Only eighteen images are committed in `docs/design/` (`gallery`, `home`, `pullrequests`, `mergequeue`, `sprints`, `releases`, `pipelines`, `deployments`, `settings`, each dark and light; see `docs/agents/running-and-screenshots.md`, whose "Screenshots" list has every command). They come from the published Native AOT app:

```
dotnet publish src/DevOpsDeck.App -c Release -r win-x64 -o publish/win-x64
```

then, for each committed page and each theme (other views, such as `connect` and `palette`, go to `artifacts/screenshots/`):

```
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --theme dark --screenshot docs/design/home-dark.png
```

and the vote dialog (the first selected row needs my review, so approve applies):

```
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view pullrequests --action approve --theme dark --screenshot artifacts/screenshots/vote-confirm-dark.png
```

and the work item ones (selected on home, and the change state dialog):

```
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-work-item --theme dark --screenshot artifacts/screenshots/home-workitem-dark.png
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view home --action select-work-item,next-state --theme dark --screenshot artifacts/screenshots/state-confirm-dark.png
```

and the Disconnect dialog on Settings:

```
publish/win-x64/DevOpsDeck.exe --fixtures fixtures/default --view settings --action disconnect --theme dark --screenshot artifacts/screenshots/disconnect-confirm-dark.png
```

Rendering is off-screen, so the screen size does not matter. `artifacts/` and `publish/` are ignored by git.
