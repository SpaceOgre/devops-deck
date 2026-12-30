# The iPhone trial

`src/DevOpsDeck.iOS` is a trial of an iPhone app: it asks whether Avalonia, `DevOpsDeck.Core` and `DevOpsDeck.Phone`
run on iOS, compiled ahead, and how large that is. It is not an app to use: invented data only, no token field and no
network. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first, then [android.md](android.md) for what the
phone app is.

## What it is

- The phone app's screens, `DevOpsDeck.PhoneUi`, the same as Android's; only `IosPhone` is its own.
- The app of `DevOpsDeck.Phone` on `DevOpsDeck.Phone.Fixtures`, with `fixtures/default` as files in the app. Its token is
  the fixtures' fixed word, kept in memory.
- **No shared text names a system.** Each app says what its system is called (`PhoneOs`) and why it cannot ask who you
  are (`CannotAsk`: no screen lock is set, or this version has no way to ask yet). `SharedWordsTests` names the three
  files that only an Android phone ever reads.
- **Its licences** are `THIRD-PARTY-NOTICES-IPHONE.md`, which `tools/licences/make_notices.py --iphone` writes on the
  workflow's Mac; a warning says when the committed file differs from the run's artifact `iphone-notices`.
- `WithInterFont` stays: without it Avalonia drew spaces and digits far too wide in the simulator.
- The shell goes in a border, which Avalonia pads clear of the status bar and the home bar.
- **What is not built yet says so** ("Copying is not on this phone yet.") or is left out: the lock and hiding in recent
  apps, links from other apps, the browser, the clipboard, sharing, choosing an image or a team profile. Nothing says that
  something was done which was not. A new member of `Device.cs` needs its answer in `IosPhone`.
- Id `io.github.spaceogre.devopsdeck.fixtures`, name "DevOpsDeck invented". SideStore signs it again with another id and
  team, so it may depend on no entitlement, app group or fixed Keychain group.
- It is not in `DevOpsDeck.slnx`: nothing else needs the iOS workload.

## Building it

Only on a Mac, so only GitHub's: `.github/workflows/iphone.yml`, on a pull request that changes this project,
`DevOpsDeck.Phone`, `DevOpsDeck.PhoneUi` or the workflow, or by hand. It builds for the simulator, starts eleven screens light and dark and
My work on its side, keeps the
pictures, then builds for a phone without signing and packs `Payload/DevOpsDeck.iOS.app` as `DevOpsDeck-invented.ipa`.
The pictures and the `.ipa` are the run's artifacts; its summary has the size.

- **A version of the workload goes with one Xcode**, and Xcode 27 is on GitHub's `xcode-27` runner, not on `macos-26`.
  Change `IOS_WORKLOAD` and `XCODE` together.
- Native AOT is what `dotnet publish` does; the workflow gets it in a build with `_IsPublishing=true`, for the simulator
  too.
- The app takes `--screen <name>` (`sprints`, `pullrequests`, `pipelines`, `code`, `item:<number>`, `pr:<number>`,
  `run:<number>`, `settings`, `about`, `token`; else My work) and `--landscape`, and writes `ready.txt` in its
  documents when the screen is there, with what it found out (the system, the runtime, SQLite), or `FAILED` and why.

## Installing it

With [SideStore](https://docs.sidestore.io/docs/installation/prerequisites), which signs the `.ipa` with the person's own
Apple Account; it needs iOS 15 or later, and the app 16. An app signed that way runs for 7 days and is signed again by
SideStore ([its README](https://github.com/SideStore/SideStore)).

## Not tried

A real iPhone, SideStore itself, an iPad, VoiceOver. The text size set in iOS is not followed.
