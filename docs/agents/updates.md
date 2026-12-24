# Updates from inside the app

How a downloaded version learns of the next one, and what it checks before it trusts it. The root
[AGENTS.md](../../AGENTS.md) rules apply: read it first.

**What exists now**: the release makes a signed update file, and the app can read and check one. Nothing asks for it yet:
no request is made, nothing is shown, nothing is installed.

## Rules that bind every change

- **Only what the key signed is an update.** The signature is checked over the exact bytes before any of them is parsed.
- **Every doubt refuses.** No key, a wrong signature, an unknown form, a download that differs in one byte: nothing is
  installed, and the app goes on as it is. No setting, argument or file replaces the key compiled into the app, and there
  is no "install anyway".
- **Never back.** The same version or an older one is refused, also when it is signed: an old file sent again must not
  bring an old mistake back.
- **The private key** is in GitHub's protected environment and with the owner, nowhere else: never in the repository, a
  log, an argument or a test. Tests and dry runs make a key of their own and throw it away.
- **The log** holds version numbers and `UpdateResult` or `UpdatePackageResult`, nothing else of the file.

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

A prerelease is offered only to somebody who has one. A version without a download for the platform is no update for it.

## From the check to the unpacking

`UpdatePackage` answers for the bytes it read, not for the file afterwards. An open stream alone keeps nobody from changing
the file: Windows allows it unless the open denies it, and a Mac has no lock that binds other programs. So whoever unpacks:

- opens the file once, denying others to write or delete it (the share mode `Read`), and keeps it open from the check to the end;
- unpacks from that same stream, rewound, never by the file's path, which would open whatever is there by then;
- keeps the download and what is unpacked in a folder that only the person can write to. On a Mac nothing else keeps others from
  changing the file.

Nothing unpacks yet. The change that does holds to this and tests it.

## Change together

The form of the file is written by `tools/release/make-update-file.ps1` and read by `UpdateReader`;
`MakeUpdateFileTests` runs the script and reads what it made. The form of a version is in `UpdateVersion` and in the
`version` job of `release.yml`; the names of the zips are in that workflow, the script and `UpdateReader`.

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
