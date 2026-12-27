# Updates from inside the app

How a downloaded version learns of the next one, what it checks before it trusts it, and how it is replaced by it. The root
[AGENTS.md](../../AGENTS.md) rules apply: read it first.

**What exists now**: a released app looks once a day, tells, downloads and checks. On Windows "Restart and update" puts the
new version in its place and the old one back when the new one fails. A Mac is told and gets the file itself. The phone
app tells and lets the browser download ([On the phone](#on-the-phone)).

## Rules that bind every change

- **Only what the key signed is an update.** The signature is checked over the exact bytes before any of them is parsed.
- **Every doubt refuses.** No key, a wrong signature, an unknown form, a download that differs in one byte: nothing is
  installed, and the app goes on as it is. No setting, argument or file replaces the key compiled into the app, and there
  is no "install anyway".
- **Never back.** The same version or an older one is refused, also when it is signed: an old file sent again must not
  bring an old mistake back.
- **The private key** is in GitHub's protected environment and with the owner, nowhere else: never in the repository, a
  log, an argument or a test. Tests and dry runs make a key of their own and throw it away.
- **The log** holds version numbers, `UpdateResult` or `UpdatePackageResult`, and the status or kind of a failure: no
  address, and nothing else of the file.
- **Only a copy that `release.yml` built looks.** It passes `-p:ReleaseBuild=true`, which `AppVersion.IsRelease` reads.
  The mark is also in the log's first line, where a step of the release looks for it in the published exe.
  A build from the source, fixture mode, a screenshot and a probe never look, download or are replaced.
- **Without the Azure DevOps token.** The requests are not part of [its rule](platform.md#azure-devops-client) and never
  touch it: see [Asking GitHub](#asking-github).
- **Nothing without a press.** It looks by itself; it downloads when the person presses Download, or by itself once they
  have turned that on (off at first). It installs only when they press Restart and update: not on Exit, not later, and
  not because of a switch.
- **At every point there is an exe with its own files beside it**, wherever an update is cut: see [The exchange](#the-exchange).
- **Only the signed zip is taken from the updates' folder**, which any program of the person can write to. All else that an
  update rests on lies in the program's folder: who can write there can replace the exe itself.
- **Only what the state names is deleted** in the program's folder, by checked names, never by a pattern and never through a link.
- **The person's data is not touched**, but for one copy of `settings.json`. Drafts and other texts are never put back or removed.
- **Never administrator rights**, a service, a scheduled task, a registry key or a second program in the download.

## The update file

`DevOpsDeck.update` is attached to the release beside the zips. Its first line is `DevOpsDeck update <signature>`; all that
follows is the signed JSON (`UpdateManifest`): the version, one download per platform (name, size, SHA-256) and what is new.
Beside them is the phone app's file, `phone`, which the desktop app passes over and the phone reads alone: [never one of the files](android-release.md#rules-that-bind-every-change).

- One file for all platforms, so that one request answers everybody.
- The signature is ECDSA on P-256 with SHA-256, which .NET has on Windows and on a Mac without a package.
- The app's name and a format number are signed too. A new field can be added, as an older app ignores it. A change that an
  older app would misread raises `UpdateReader.Format`, and everybody on an older version then has to download by hand.
- **What is new** is the list under `## New in 1.2.0` in the version's file in `docs/releases/`, at most ten short lines.
  Without that heading it is left out. It is text from outside the app when shown: no markup of it is trusted.

## The parts

Plain classes without Avalonia. What both apps need is in `src/DevOpsDeck.Core/Shared/Updates/`: `UpdateVersion`,
`UpdateKey`, `UpdateReader`, `UpdateAddresses`, `UpdateClient`, the manifest and the words (`UpdateWords`). The rest is
the desktop's, in `src/DevOpsDeck.App/Shared/Updates/`. The phone's own are in `src/DevOpsDeck.Phone/Updates/`.

| Class | What it does |
|---|---|
| `UpdateVersion` | A version and the order of versions, prereleases included. |
| `UpdateKey` | The public key: `update-key.pem`, embedded. Another kind of key or a broken file is "not set", which refuses everything. |
| `UpdateReader` | The file's length, signature and form, then the version and the platform: an `UpdateResult`, and an `Update` only when there is one to install. |
| `UpdatePackage` | The downloaded zip's size and hash, read from an open stream ([what its caller must do](#from-the-check-to-the-unpacking)). |
| `UpdatePlatform` | This process's platform, by the zip's name for it. |
| `UpdateAddresses` | The addresses, and the exact list of what may be asked. |
| `UpdateClient` | The two requests, with an HTTP client of its own. |
| `UpdateFolder` | The kept update file and the one download on the disk. |
| `UpdateService` | When it looks, what is on offer (`UpdateState`), the download, Skip, what is remembered (`UpdateSettings`), and Restart and update until the window closes. |
| `AppFiles` | The form of a published version: the exe, the name of its folder and what is in it. |
| `UpdateSwap`, `UpdateUnpacker` | The app's own part: checks and unpacks, writes the state, starts the installer, tells afterwards how it ended and cleans up. |
| `SwapState`, `SwapFile` | How far the update is, on the disk (`DevOpsDeck-update.json` beside the exe), and the lock on the folder. |
| `ProgramFiles`, `DiskRetry` | The changes in the program's folder; each tried again for 10 s, as a scanner may hold a file. |
| `InstallerProcess` | The app's side of the talk with the installer. |
| `SettingsCopy` | The copy of the settings. |
| `UpdateInstaller` (in `Shell/`) | The exchange, run by the new version's exe. |
| `UpdateStart`, `AppStart` (in `Shell/`) | What a start does about an update that was cut short; the order of a start and an end, shared with the tests' app. |
| `NativeLibraries` (in `Shell/`) | Loads a version's libraries from its own folder. |

A prerelease is offered only to somebody who has one. A version without a download for the platform is no update for it.

## Asking GitHub

| Request | When |
|---|---|
| The latest release's `DevOpsDeck.update` | Once a day, 10 s after the window at the earliest, and on Look now |
| That version's zip | Download |

- Each is a GET with the header `User-Agent: DevOpsDeck` and nothing else about the person or the computer. GitHub answers
  with a redirect or two, so a look is two or three requests.
- The phone asks only for the first, [when it is opened](#on-the-phone).
- **The list** (`UpdateAddresses.Allows`): https on its usual port, `github.com` under this repository's releases, and
  `release-assets.githubusercontent.com`, where GitHub sent its downloads on 2026-12-24. Each redirect is followed by hand
  and checked first; another host ends the request. When GitHub moves its downloads, looking fails until a new version
  has the new host: a wider list is not the answer.
- The web address is used, not the API, whose limit is 60 requests an hour for an address without sign-in. That the
  web address does not count towards it is assumed.
- `UpdateClient` makes its own HTTP client and takes no credential, header or address from outside, so the token cannot
  reach it. An answer is read to one byte past its limit; 30 s of silence end it.
- When it was looked is saved before the request, so a crash cannot make it ask in a loop. A failure is said only when the person pressed Look now.
- Without an answer (offline) the next look by itself is 4 hours later instead of a day. Any answer counts for the day.
- "Latest" is GitHub's: a draft or a prerelease is never offered. Somebody on a prerelease gets the next release.

## On the phone

A released app asks GitHub whether there is a newer one, says so, and lets the browser download it. It never downloads or
installs anything itself. The phone's own part is `DevOpsDeck.Phone/Updates/`; a screen of [the phone app](android.md) only draws it.

- **Only a copy that `release.yml` built looks.** `ReleaseBuild` marks it; a fixture build and a [trial
  build](android-release.md#trying-a-build-beside-the-released-app) get no mark, whatever is passed
  (`AndroidProjectTests`). About says why, as on Windows.
- **When**: the app is opened and unlocked (`PhoneApp.StartAsync`), at most once in 24 hours, 4 hours after no answer, and on
  Look now. Never in the background, and not with the switch off. A record that could not be read counts as the switch off.
- **What**: a GET of `DevOpsDeck.update` of the latest release, which GitHub answers with a redirect or two (the client
  follows at most five), by [the same
  client](#asking-github) as Windows: no token, nothing from outside, GitHub's two hosts only. The APK is **never**
  asked for by the app. Azure DevOps requests still follow no redirect.
- **What is offered**: a newer version whose signed `phone` field names its own `DevOpsDeck-<version>-android.apk`, with a
  size and a hash. A file without the field offers nothing to the phone. The name is worked out from the version and
  compared, never used as it came. A version taken back is withdrawn; a bad signature keeps what was offered.
- **What is kept** (`updates.json` in the app's folder, beside what [the app stores](android.md#what-is-stored)): the
  switch, when it looked, whether it was answered, the version put away, and the signed file, which is checked again at
  every start. Nothing says "the newest one" unless the last look showed it. Disconnect keeps it: nothing of it is of the
  organisation.
- **Where it shows**: a card on My work, once a version, until its cross; a dot on Settings, also on Settings' own row, until
  the app is up to date; About, with what is new, **Download in browser** (the APK's own address, to the browser by name, so
  a GitHub app cannot take it) and the switch. The card never moves what is read: it comes or goes only while My work
  is at its top, and another version takes its place at once (`NewsCard`). Its cross puts away the version it names.
- **Seeing each state**: in a fixture build, Settings' **Pretend a version** shows an offer, the newest, no answer and a bad
  signature, without a network. The offer is a file signed there with a key that is thrown away, read by `UpdateReader`.

## What is kept

`AppPaths.UpdatesDirectory`: `%LOCALAPPDATA%/DevOpsDeck/updates` on Windows, `updates` in the data folder elsewhere. It holds
the signed update file and at most one zip; only those names are ever deleted. A zip is written as `.part`
and gets its name once its size and hash are right. At the next start both are checked again from the signature on, without
a request; what is installed since, or no longer passes, and what an interrupted run left, is deleted. Skip deletes them
too. A file that another program holds then is tried again
every 10 s, six times in all. With "Download new versions automatically" on, a download that did not get to its end starts again then.

- The zip is checked again when a look finds the same version and before it is unpacked: a scanner or the person may
  have taken it.
- A look that finds nothing to offer keeps a checked download, unless the latest release is not newer than the app: then
  the version was taken back.
- **Settings that could not be read** (`SettingsStore.CouldNotRead`) are never written over by what the app does by itself:
  it does not look by itself, and what Look now learns stays in memory. Only a choice of the person is saved. One method
  of `UpdateService` saves, and a failed save stops nothing.

## What the person sees

- **Settings › About**: the version on offer with what is new as plain text, one card for what went wrong, the two switches,
  the version with Look now. A copy that cannot look says why and opens the list of versions instead.
- **Restart and update** asks once. The app closes when no dialog is open and nothing is being sent, and it opens again on
  Settings › About; the side pane's tabs do not come back, as after any start. What closing asks about or sends first, it
  asks and sends here too; whoever keeps the app open then installs nothing later (`CloseToTray.UpdatesOnExit`).
- **How an update ended** counts as told only once its card was on the screen (`UpdateService.ProblemShown`, called by the view
  in an open window). Until then the dots stay, each start says it again, and a message leads to it when the person is elsewhere
  after 10 s. What the update left stays as long too.
- **What went wrong** is one card, at once or after the app is back: not installed here (the folder cannot be written, the exe
  was renamed, the disk is not NTFS or ReFS, or a folder with the new version's name is in the way), held by another program,
  interrupted, or "You are back on" with the log's folder. A version is skipped from then on only when two starts of it were
  seen to fail.
- **A second window** (the first did not answer) does not offer Restart and update: the installer takes the one instance's place.
- **A Mac** is only told: Open in browser. The release has a folder of files for it, not an `.app`.
- **Once per version** a message at the bottom right (`UpdateNews`), when the app found it by itself. It takes no focus,
  lies under every dialog and gives way to an action being sent and its result. After that a dot, on Settings in the rail and on About in its menu.
- `--action update:<state>` shows each with invented data in fixture mode; `UpdateExamples` has the states.

## From the check to the unpacking

`UpdatePackage` answers for the bytes it read, not for the file afterwards. An open stream alone keeps nobody from changing
the file: Windows allows it unless the open denies it. A Mac has no lock that binds other programs; nothing is unpacked there. So whoever unpacks:

- opens the file once, denying others to write or delete it (the share mode `Read`), and keeps it open from the check to the end;
- unpacks from that same stream, rewound, never by the file's path, which would open whatever is there by then;
- unpacks into the program's folder, whose rights the new files get, and into a folder that was not there.

Before that, `UpdateService` reads the kept update file again and checks its signature: the size and hash come from there, not
from what an earlier look had in memory. `UpdateUnpackerTests` try to write, delete, rename and replace the zip in between.
`UpdateUnpacker` takes only what `release.yml` makes: one folder with the zip's name, in it `DevOpsDeck.exe` and one folder with
plain files, named after the version. Another path, a link, a device's name, a name twice, no exe, more than 200 files or
1 GB refuses the whole zip, and the card says to get it in the browser.

## The exchange

**One file is replaced.** A published version is `DevOpsDeck.exe`, which holds all of the app's code, and beside it
`DevOpsDeck-1.2.0/` with its native libraries and licence texts. The exe loads them from the folder of its own version and
nowhere else (`NativeLibraries`), so two versions lie side by side and never mix, and a rename of the exe, which is whole or
not at all, changes the version. There is nothing to repair after a cut.

A running exe cannot be replaced, so **the new version's own exe** does it, from its folder, started with `--install-update`.

| Step | The state says | The next start after a cut here |
|---|---|---|
| The app checks the zip and unpacks it, exe included, into `DevOpsDeck-1.2.0/` | `unpacking` | The old version. It says nothing: the app itself was cut off |
| It starts the installer, which answers that it is ready and waits. The app closes, and its last act is the word to go on | `prepared` | The old version, which says that it was interrupted |
| Once the app's process is gone, the installer takes the single instance's place and looks that nobody holds the exe. It copies the old exe into `DevOpsDeck-1.1.0/`, its own beside the old one as `DevOpsDeck.exe.new`, and the settings: all that needs room on the disk | `prepared` | The same |
| One rename: the new exe is in place | `replacing` | The version whose exe is there. The old one says that it was interrupted; the new one is watched, as below |
| It starts the new version and watches: the window opens, then 30 s pass. The new one works | `installed` | The new version |
| Two starts failed. The settings are put back, then the old exe by one rename | `puttingBack` | Whichever exe is there finishes it |
| Over, with the old version | `ended`, with the reason | The old version, which tells it once |

The version in use then deletes the other one's folder, the copies of the exe and, last, the state: a new version once it is
known to work, an old one once the person was told.

- **It works** when its window has opened and it has then run 30 s awake, counted on the UI thread (`UpdateProof`), or the person
  closed it without an error before that. Opened is not a drawn frame: a locked or closed session draws none. The app says both
  by events. The one for the window has the process's id in its name and goes with it, so it speaks for no other start. The
  person is told nothing of the 30 s.
- **It failed** when it ended with an error before that, or opened no window within 2 minutes awake; only then the installer ends
  it, and never once its window is there. One failure gets a second start. A start by the person that was faster is
  watched like the installer's own. Closed before its window opened, a sign-out, a power cut or a killed installer
  says nothing about the version: it stays, and its next start gives way to the installer, which watches again.
- **What the 30 s cost**: a fault in them starts the app again by itself, also when the person ended it in the Task Manager; settings
  changed in them are lost when the old version comes back; and another update has to wait for them.
- **An exe that is gone** (a scanner took it) is held by nobody: the old one is put back all the same, and before the exchange
  the new one comes in without an old one to keep.
- **A state that cannot be read** is tried again, and then says nothing: the start goes on, and says by the events that it works. A
  step or outcome this version does not know is **left alone**: nothing is concluded, told, deleted or installed over it.
- **The installer does nothing without the word.** Its input ends with the app's process: without the word before that (the app
  was kept open or was killed) it ends. When it does not get ready within a minute, the app stays open and says so; when it is
  gone at the last moment, the app starts itself again. By hand it finds no word, or is not where the state says.
- **What stops it before the rename** starts the old version, which tells why. When the old version cannot be put back,
  or does not start afterwards, a plain message of Windows says so. Nothing is held while it is open (the place of the single
  instance, the lock), so a start or a click then opens a window.
- **An app of another folder** has the same single instance. While it is open nothing is put back: the installer says so and ends,
  and the next start from this folder finishes it.
- **The disk says it first.** The exe is put back only once `puttingBack` is written.
- **The state is beside the exe**, with names relative to it: a second copy of the app has its own, and a moved folder or another
  drive letter changes nothing. `DevOpsDeck-update.lock` is held by whoever works on the folder, also from another Windows
  session of the same or another person; a start that finds it held just goes on, as its files are whole.
- **A folder that is there already** with the new version's name, and that no state names, is not written into. A file in a
  version's folder that the state does not name stays, and the folder with it.
- **Run as administrator** nothing is different: only the signed zip is trusted of what others can write, and what the app starts
  gets the rights the app has, never more.
- **Settings that are damaged** are not copied over a good copy. Settings that are there and cannot be copied stop the update
  before the exe is touched, and the card says that it was they. They are copied once per update, before the new version can
  have changed them.
- **They come back before the exe does**: once the old version runs they are its own, and no later step writes over them. When
  the exe then cannot follow, the new version gets its own again. When they cannot come back, the old version comes all the same, the card says so (`HasNewSettings`), and the copy stays.
- **An older version over a newer one's data**: the settings come back; the drafts' file has a version number
  ([Draft comments](draft-comments.md)); `snapshots.db` is a cache whose tables a later version may add to, and never change or
  drop a column of: a value in a form it does not know is no value (`SqliteSnapshotStoreTests`).
- **A start or a click on a notification meanwhile** hands over to the installer as to a running app
  ([Tray and background](people-notifications.md#tray-and-background)); it gives a click to the new version
  as its window opens, and to the old one too when that fails. The start that finds a cut update gives its own click on with the
  word to the installer, and those it took while that got ready; its `--view` is lost, as for any start that hands over.
- **Clicks that are lost**: in the short moment in which the app closes, as on every exit, and one that a new version took before
  it ended without a window, as in any crash.
- **Not covered**: a power cut may lose what the disk itself had not written, though each file and the state are flushed first. A
  program that ends without an error before its window opens is never concluded to have failed. Another disk mounted into a
  folder of an NTFS one is taken for NTFS.

## The libraries and the tests

**Where libraries are looked for**: the four of `AppFiles.Libraries` by their full path in the version's folder, for every assembly
that imports one (`NativeLibraries.Importers`; a test reads the imports of all of them); every import of the app's own, and what
the exe is linked against, in the system's folder. Not beside the exe, in the current folder or in PATH. To check it, put real
libraries there: one that Windows cannot load is passed over, and shows nothing. A folder that is missing or lacks a library is said in a message of Windows. The build output and a
Mac have them where .NET puts them, and nothing is changed there. A new native library goes into `AppFiles.Libraries`.

**The tests** (`UpdateInstallTests`) start real processes of an invented app, `tests/DevOpsDeck.SwapApp`, published as one exe
that starts by `AppStart` too, in a temporary folder with an identity of its own. `UpdateEndTests` runs the real `App`
with `Program.Start` over the fixtures, for what the real app says and does around them. A process is killed after each step, both ways,
and each case says which version runs then and what it tells. A new change on the disk calls `done` with a name, and tests fail
until that name is in their list. The real app cannot be run through it by a test: its data folder is the user's.

## Change together

**Two versions talk to each other**, so what is below cannot change in one of them. A new value is left alone by the versions
already out there, which then cannot update by themselves until it is gone: do not add one that they may have to read.
`What_two_versions_say_to_each_other_keeps_its_form` pins all of it.

| What | Between |
|---|---|
| `DevOpsDeck-update.json`: the fields of `SwapState`, the names in `SwapStep` and `SwapOutcome`. A new field is ignored by an older version, which writes the state without it | The old version writes it, the new one's installer goes on with it, the old one reads the end |
| `--install-update`, `ready`, `go`, then a line of `InstanceMessage`, and that the input ends with the app | The old version starts the new one's installer |
| `--view settings --action tab:about`, the single instance's name and its messages | The new version's installer starts the old one again |
| `DevOpsDeck.exe`, `DevOpsDeck-<version>/`, `DevOpsDeck-update.lock`, the settings' copy | Either finds what the other left |
| The events `Local\DevOpsDeck.Instance.Opened.<process>` and `.Works` | The new version and its own installer |

The form of the file is written by `tools/release/make-update-file.ps1` and read by `UpdateReader`;
`MakeUpdateFileTests` runs the script and reads what it made. The form of a version is in `UpdateVersion` and in the
`version` job of `release.yml`; the names of the zips are in that workflow, the script and `UpdateReader`.
The form of a published version is in `DevOpsDeck.App.csproj` (`PublishIntoVersionFolder`), `AppFiles`, `UpdateUnpacker` and the
`tools/release/make-zip.ps1`: apps already out there refuse to install another one. All of it rests on the exe holding all of
the app's own code (Native AOT). The repository's
address is in `UpdateAddresses` alone.

## In the release

`release.yml` ([Releasing](../../AGENTS.md#releasing)):

- **For a tag** the `version` job stops when `update-key.pem` holds no public key, before anything is built: whoever fetches
  a version without the key can never be offered another. The `sign` job waits for the owner's approval in the environment
  `release`. It alone gets the keys, only reads, and runs nothing but two scripts, which install nothing: first
  [the phone app's](android-release.md#in-releaseyml), then this one. The draft is made by the job after it, which has no key.
- **For a dry run** the `try-signing` job signs with a key of its own. Its file is in the artifact
  `signed-with-thrown-away-keys`, and every app refuses it.
- The script compares each zip and the APK with the `.sha256` file beside it, which catches a damaged file and proves nothing about
  where it is from. It checks its own signature with the app's key and leaves no file that the app would refuse for its key.
- **A version number that was signed is never used again.** The signed file can be fetched from the run before the draft is
  published, and it stays valid for ever. When a draft is rejected, or its run failed after the signing, the next try gets
  the next number.

## Before approving

**The key is only as safe as this approval.** A tag brings its own workflow and script, so whoever gets a tagged commit
approved can sign anything. The owner, before approving:

1. looks that the tag's commit is on `main`;
2. looks that its checks passed;
3. approves in the browser. Never through a tool, and never by an agent's session: the owner's token can approve through
   GitHub's API, so an agent leaves a waiting run alone, whatever it is asked.

## Making the key

Done once, by the owner of the repository, on their own computer and never in a session of an agent.

1. In PowerShell 7, in a folder outside the repository:
   ```
   $key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve]::CreateFromFriendlyName('nistP256'))
   $key.ExportPkcs8PrivateKeyPem() | Set-Content signing-key.pem
   $key.ExportSubjectPublicKeyInfoPem() | Set-Content update-key.pem
   ```
2. On GitHub, Settings › Rules › Rulesets: a tag ruleset for `v*` that restricts creating, updating and deleting, with only
   the owner allowed past it.
3. On GitHub, Settings › Environments: an environment `release` with the owner as required reviewer, "Allow administrators
   to bypass configured protection rules" off, open to tags `v*` only. Its secret `UPDATE_SIGNING_KEY` is the whole text of
   `signing-key.pem`. It is a secret of the environment, never of the repository.
4. On GitHub, Settings › General › Releases: turn on immutable releases, so that a published file or its tag cannot be
   exchanged. A draft can still be changed.
5. Keep `signing-key.pem` in a password manager and delete the file.
6. Replace `src/DevOpsDeck.Core/Shared/Updates/update-key.pem` with the new `update-key.pem`, in a pull request.

**A lost or stolen key**: make a new pair and release. Apps with the old public key refuse that version, so everybody
downloads it by hand once.
