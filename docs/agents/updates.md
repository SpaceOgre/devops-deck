# Updates from inside the app

How a downloaded version learns of the next one, what it checks before it trusts it, and how it is replaced by it. The root
[AGENTS.md](../../AGENTS.md) rules apply: read it first.

**What exists now**: a released app looks once a day, tells, downloads and checks. On Windows "Restart and update" puts the
new version in its place and the old one back when the new one does not start. A Mac is told and gets the file itself.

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
- **At every point there is a version that starts**, wherever the exchange is cut: see [The exchange](#the-exchange).
- **The person's data is not touched**, but for one copy of `settings.json`. Drafts and other texts are never put back or removed.
- **Never administrator rights**, a service, a scheduled task, a registry key or a second program in the download.

## The update file

`DevOpsDeck.update` is attached to the release beside the zips. Its first line is `DevOpsDeck update <signature>`; all that
follows is the signed JSON (`UpdateManifest`): the version, one download per platform (name, size, SHA-256) and what is new.

- One file for all platforms, so that one request answers everybody.
- The signature is ECDSA on P-256 with SHA-256, which .NET has on Windows and on a Mac without a package.
- The app's name and a format number are signed too. A new field can be added, as an older app ignores it. A change that an
  older app would misread raises `UpdateReader.Format`, and everybody on an older version then has to download by hand.
- **What is new** is the list under `## New in 1.2.0` in the version's file in `docs/releases/`, at most ten short lines.
  Without that heading it is left out. It is text from outside the app when shown: no markup of it is trusted.

## The parts

`src/DevOpsDeck.App/Shared/Updates/`, plain classes without Avalonia. The phone app has no part in it, so none is in Core.

| Class | What it does |
|---|---|
| `UpdateVersion` | A version and the order of versions, prereleases included. |
| `UpdateKey` | The public key: `update-key.pem`, embedded. A placeholder or another kind of key is "not set", which refuses everything. |
| `UpdateReader` | The file's length, signature and form, then the version and the platform: an `UpdateResult`, and an `Update` only when there is one to install. |
| `UpdatePackage` | The downloaded zip's size and hash, read from an open stream ([what its caller must do](#from-the-check-to-the-unpacking)). |
| `UpdatePlatform` | This process's platform, by the zip's name for it. |
| `UpdateAddresses` | The addresses, and the exact list of what may be asked. |
| `UpdateClient` | The two requests, with an HTTP client of its own. |
| `UpdateFolder` | The kept update file and the one download on the disk. |
| `UpdateService` | When it looks, what is on offer (`UpdateState`), the download, Skip, what is remembered (`UpdateSettings`), and Restart and update until the window closes. |
| `UpdateSwap`, `UpdateUnpacker` | The app's own part: checks and unpacks, writes the state, and tells afterwards how it ended. |
| `SwapState`, `SwapFile` | How far the exchange is, on the disk (`swap.json`). |
| `ProgramFiles`, `DiskRetry` | The changes in the program's folder, in their order; each tried again for 10 s, as a scanner may hold a file. |
| `SettingsCopy` | The copy of the settings. |
| `UpdateInstaller` (in `Shell/`) | The exchange, run by the new version's exe. |
| `UpdateStart` (in `Shell/`) | What a start does about an exchange that was cut short. |

A prerelease is offered only to somebody who has one. A version without a download for the platform is no update for it.

## Asking GitHub

| Request | When |
|---|---|
| The latest release's `DevOpsDeck.update` | Once a day, 10 s after the window at the earliest, and on Look now |
| That version's zip | Download |

- Each is a GET with the header `User-Agent: DevOpsDeck` and nothing else about the person or the computer. GitHub answers
  with a redirect or two, so a look is two or three requests.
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

## What is kept

`AppPaths.UpdatesDirectory`: `%LOCALAPPDATA%/DevOpsDeck/updates` on Windows, `updates` in the data folder elsewhere. It holds
the signed update file and at most one zip, and during an exchange its state (`swap.json`), the new version unpacked
(`next-…`) and the files it replaces (`before-…`); only those names are ever deleted. The two folders go at the next start
with nothing under way. A zip is written as `.part`
and gets its name once its size and hash are right. At the next start both are checked again from the signature on, without
a request; what is installed since, or no longer passes, and what an interrupted run left, is deleted. Skip deletes them
too. A file that another program holds then is tried again
every 10 s, six times in all. With "Download them by itself" on, a download that did not get to its end starts again then.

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
- **What went wrong** is one card after the app is back: not installed here (the folder cannot be written, or the exe was
  renamed), in use elsewhere, interrupted, or "You are back on" with the log's folder. A version that did not start is
  skipped from then on.
- **A Mac** is only told: Open in browser. The release has a folder of files for it, not an `.app`.
- **Once per version** a message at the bottom right (`UpdateNews`), when the app found it by itself. It takes no focus,
  lies under every dialog and gives way to an action being sent and its result. After that a dot, on Settings in the rail and on About in its menu.
- `--action update:<state>` shows each with invented data in fixture mode; `UpdateExamples` has the states.

## From the check to the unpacking

`UpdatePackage` answers for the bytes it read, not for the file afterwards. An open stream alone keeps nobody from changing
the file: Windows allows it unless the open denies it, and a Mac has no lock that binds other programs. So whoever unpacks:

- opens the file once, denying others to write or delete it (the share mode `Read`), and keeps it open from the check to the end;
- unpacks from that same stream, rewound, never by the file's path, which would open whatever is there by then;
- keeps the download and what is unpacked in a folder that only the person can write to. On a Mac nothing else keeps others from
  changing the file.

`UpdateUnpacker` does it, and `UpdateUnpackerTests` try to write, delete, rename and replace the file in between. It takes only
what `release.yml` makes: one folder with the zip's name and plain files in it. A path that leaves the folder, a link, a
device's name, a name twice, no `DevOpsDeck.exe` or more than 1 GB refuses the whole zip, and the card says to get it in the browser.

## The exchange

A running exe cannot be replaced, so **the new version's own exe** does it, from the folder it was unpacked into, started
with `--install-update` once the old app has closed. By hand the argument does nothing.

The exe holds all of the app's code; the other files are native libraries it loads later. So the exe decides which version
starts. It goes **last** when a version comes in and **first** when it is put back: while the others are mixed, the exe is
always the old one, and it puts them right before it loads any (`UpdateStart`, from `Program.Main`).

| Step | `swap.json` says | A start after a cut here |
|---|---|---|
| The app checks and unpacks, writes the state, closes and starts the installer | `prepared` | The old version. The update is offered again |
| The installer takes the single instance's place, looks that no process uses the files, copies them to `before-…` and brings the new ones into the folder as `….devopsdeck-new`. All room on the disk is taken now | `prepared` | The old version, which deletes what came in |
| Each file takes its place by a rename, the exe last | `replacing` | The old exe puts its files back; or the new exe, whose files are all there, goes on |
| It starts the new version, which copies the settings and notes that it was tried | `placed` | The new version. Once tried, it is put back |
| The new version draws its first frame | none: the file is deleted, and the settings copy | The new version |
| It ended before that, or 2 minutes passed: the old exe is put back, then the rest and the settings | `puttingBack` | Whichever exe is there finishes it |
| Over, with the old version | `ended`, with the reason | The old version, which tells it once |

- **A start or a click on a notification meanwhile** hands over to the installer as to a running app
  ([Tray and background](people-notifications.md#tray-and-background)); it passes a click on to the version that starts.
- **Settings that could not be read** are not copied over a good copy.
- When the old exe cannot be put back (a full disk), the new version stays and its next start counts as its first.
- A window that opens minimised draws no frame: having opened is enough then.
- A file that only the old version had stays in the program's folder: nothing knows whether it is the app's.
- **Not covered**: a power cut may lose what the disk itself had not written, though each file and the state are flushed first.

**The tests** (`UpdateInstallTests`) start real processes of an invented app, `tests/DevOpsDeck.SwapApp`, published as one exe
that uses these classes, in a temporary folder with an identity of its own. A process is killed after each step, both ways.
A new change on the disk calls `done` with a name, and two tests fail until that name is in their list. The real app cannot be run
through it by a test: its data folder is the user's.

## Change together

The form of the file is written by `tools/release/make-update-file.ps1` and read by `UpdateReader`;
`MakeUpdateFileTests` runs the script and reads what it made. The form of a version is in `UpdateVersion` and in the
`version` job of `release.yml`; the names of the zips are in that workflow, the script and `UpdateReader`.
That a zip is one folder of plain files is in that workflow and in `UpdateUnpacker`: apps already out there refuse to install
another form. So does the order in `ProgramFiles` rest on the exe holding all of the app's own code (Native AOT). The repository's
address is in `UpdateAddresses` alone.

## In the release

`release.yml` ([Releasing](../../AGENTS.md#releasing)):

- **For a tag** the `version` job stops when `update-key.pem` is the placeholder, before anything is built: whoever fetches
  a version without the key can never be offered another. The `sign` job waits for the owner's approval in the environment
  `release`. It alone gets the key, only reads, and runs nothing but the script, which installs nothing. The draft is made
  by the job after it, which has no key.
- **For a dry run** the `try-signing` job signs with a key of its own. Its file is the artifact
  `update-with-a-thrown-away-key`, and every app refuses it.
- The script compares each zip with the `.sha256` file beside it, which catches a damaged file and proves nothing about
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
6. Replace `src/DevOpsDeck.App/Shared/Updates/update-key.pem` with the new `update-key.pem`, in a pull request.

**A lost or stolen key**: make a new pair and release. Apps with the old public key refuse that version, so everybody
downloads it by hand once.
