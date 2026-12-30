# The iPhone trial

`src/DevOpsDeck.iOS` is a trial of an iPhone app: it asks whether Avalonia, `DevOpsDeck.Core` and `DevOpsDeck.Phone`
run on iOS, compiled ahead, and how large that is. It is not an app to use: invented data only, no token field and no
network. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first, then [android.md](android.md) for what the
phone app is.

## What it is

- The phone app's screens, `DevOpsDeck.PhoneUi`, the same as Android's; what a phone does is its own, in `IosPhone` and
  the `Ios*.cs` files beside it.
- The app of `DevOpsDeck.Phone` on `DevOpsDeck.Phone.Fixtures`, with `fixtures/default` as files in the app. Its token is
  the fixtures' fixed word, kept in memory.
- **No shared text names a system.** Each app says what its system is called, what proves who you are ("fingerprint",
  "Face ID") and whether it tells that the phone was locked (`PhoneOs`), why it cannot ask (`CannotAsk`), and what keeps
  content out of the recent apps (`IPhoneWindow.Hiding`). `SharedWordsTests` names the three files that only an Android
  phone ever reads.
- **Its licences** are `THIRD-PARTY-NOTICES-IPHONE.md`, which `tools/licences/make_notices.py --iphone` writes on the
  workflow's Mac; a warning says when the committed file differs from the run's artifact `iphone-notices`.
- `WithInterFont` stays: without it Avalonia drew spaces and digits far too wide in the simulator.
- The shell goes in a border, which Avalonia pads clear of the status bar and the home bar.
- **Nothing says that something was done which was not.** A new member of `Device.cs` needs its answer in `IosPhone`.
- Id `io.github.spaceogre.devopsdeck.fixtures`, name "DevOpsDeck invented". SideStore signs it again with another id and
  team, so it may depend on no entitlement, app group or fixed Keychain group.
- It is not in `DevOpsDeck.slnx`: nothing else needs the iOS workload.

## What a phone does

- **Who you are** is iOS's own question for the phone's owner: Face ID, Touch ID or the passcode (`IosLock`). Only a success
  without an error is yes. Without a passcode nothing that asks is done.
- **The app asks every time it is left and comes back.** iOS does not say whether the phone was locked meanwhile, so
  Android's minute of grace is not given: `PhoneEnvironment.Moment` stays unset, which `LockRule` answers by asking.
- **The cover** (`IosWindow.FollowCover`) is over the app when it locks, and in the app switcher while the lock or hiding
  is on. It is not put there for the lock's own question, which is over the app too. iOS lets no app stop screenshots, and
  the switch says so.
- **Back** is a swipe from the left edge. It ends a text selection first, as on Android.
- **The text size** set in iOS is followed, to twice the normal size: the screens are drawn anew (`DeckApp.Redraw`).
- **Pictures** are chosen in iOS's photo list and a team profile in its file list, neither of which needs a permission;
  `IosPhotos` makes a photo smaller as Android's `PhotoScaler` does.
- **No file is saved by the app**: a download goes to the browser, as on Android.

## Links from other apps

Not built. Opening `https://dev.azure.com/...` links in the app needs Apple's associated domains: an entitlement, which a
copy signed by SideStore does not have, and a file on Microsoft's host. An address scheme of the app's own
(`CFBundleURLTypes`) needs no entitlement, but no link that Azure DevOps makes uses it; something would have to hand a
link over to it, such as a share extension, which is a second thing to sign. Neither was tried.

## Building it

Only on a Mac, so only GitHub's: `.github/workflows/iphone.yml`, on a pull request that changes this project,
`DevOpsDeck.Phone`, `DevOpsDeck.PhoneUi` or the workflow, or by hand. It builds for the simulator, starts eleven screens light and dark,
My work on its side and three screens with the largest text size, keeps the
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

A real iPhone, SideStore itself, an iPad, VoiceOver. What only a phone shows, in the order to try it:

1. Install with SideStore and open the app. It shows "Invented data, no network".
2. Settings, turn on "Ask for Face ID" (or Touch ID): the phone asks. Leave for the home screen and come back: it asks
   again. Cancel once: the app stays locked, and "Unlock" asks again.
3. With the lock on, open the app switcher: only the app's name shows. Turn "Hide the content in the app switcher" on and
   off with the lock off.
4. Swipe from the left edge on an opened item: it goes back. Stop halfway: it stays.
5. Press and hold a description until it ticks, mark words, copy them and paste them in another app.
6. Share an item, and open it in the browser.
7. In a comment, add a photo, also a large one taken lying on its side: it stands upright in the preview.
8. Save `profiles/example.profile.json` to Files. In Settings open the project and choose it as its team profile: the
   app reads it, or says why it does not fit.
9. Change the text size in iOS's Settings while the app is open, and come back.
10. Switch the phone between light and dark, and choose each theme in the app's Settings.
