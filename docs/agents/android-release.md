# The phone app in a release

How the phone app gets from a tag to a phone: its number, its key, and what may touch that key. The root
[AGENTS.md](../../AGENTS.md) rules apply: read it first, then [Before approving](updates.md#before-approving), which holds for
this key too.

## Rules that bind every change

- **One key for good.** Android takes a later version over the app, with its token and settings, only when the same key signed
  it. A lost key cannot be replaced: everybody uninstalls the app and connects again.
- **The key is in one job**, `sign`, in GitHub's protected environment and after the owner's approval, and with the owner.
  Never in the repository, a log, an argument, a test or an agent's session. What builds the app has no secret and no
  environment.
- **The certificate's SHA-256 is public**: `tools/release/android-certificate.txt`. What another key signed is thrown away
  before anything is published, and a tag stops at once while the file says NOT SET.
- **In the update file the phone app is the field `phone`** (name, size, SHA-256), **never one of `files`**: the copies of
  Windows out there refuse the whole file for a name that is no zip, and would never update again
  (`MakeUpdateFileTests`, `UpdateReaderTests`).
- **No new permission in passing**: `check-apk.ps1` holds the three there are.

## The version's number

Android orders versions by a number: major × 1,000,000 + minor × 1,000 + patch, so 1.2.3 is 1002003
(`PhoneVersion.targets`, `PhoneVersionTests`). A part of 1000 or more stops the build and the tag. A prerelease has the number of its
version, so Android takes 1.0.0 over 1.0.0-rc.1, and also the other way.

## In release.yml

1. **`android`** builds the APK for `arm64-v8a` without signing it, and `check-apk.ps1` reads it with Android's own tool: the
   id, version, number, permissions, least Android, processor, and that it cannot be debugged. `check-release-mark.cs` reads
   the `ReleaseBuild` mark in the app's assembly: without it the app would [never look](updates.md#on-the-phone).
2. **`sign`** needs that job and the Windows one, whose tests include the phone's. `sign-apk.ps1` checks the file again, aligns
   and signs it, compares the certificate, and leaves `DevOpsDeck-<version>-android.apk` with its `.sha256`. Then the update
   file is signed, which names the signed APK. The key is a file in the runner's temporary folder only while it signs.
3. **`release`** puts both on the draft, with how to install it.

**A dry run** signs in `try-signing`, with a key made there and thrown away. Its APK is in the artifact `signed-with-thrown-away-keys`:
it installs on a phone without the app, and Android refuses it over a released one. No released one goes over it either.

`pull-request.yml` builds the same file and checks it, without signing. Both name the version of the Android workload: change
them together.

## Trying a build beside the released app

A local build has this computer's debug key ([Building it](android.md#building-it)), so Android refuses it over a released app, and
the other way round. `-p:PhoneTrial=true` makes a real build with the id `io.github.spaceogre.devopsdeck.trial` and the name
"DevOpsDeck trial", in `bin/trial/`. It is an app of its own: its own token, settings and lists.

**Links**: both apps ask for the same addresses, and Android gives them to one at a time. Turning "Open supported links" on
for one turns it off for the other, without a word (by Android's own list of both, on the emulator with API 36, 2026-12-26). A trial with them on takes them from the
released app: turn them on there again afterwards. A shared text offers both apps, by their names.

## Making the key

Done once, by the owner, on their own computer and never in a session of an agent.

1. In PowerShell 7, in a folder outside the repository. It asks for a password twice: a long one of letters and digits only,
   made by the password manager. It shows nothing while you type or paste.
   ```
   $keytool = "$env:ProgramFiles\Android\Android Studio\jbr\bin\keytool.exe"
   & $keytool -genkeypair -keystore devopsdeck-android.p12 -storetype PKCS12 -alias devopsdeck -keyalg RSA -keysize 4096 -sigalg SHA256withRSA -validity 18262 -dname "CN=DevOpsDeck"
   ```
   The certificate is in every APK, so its name says nothing but the app's. 18262 days are 50 years.
2. Its certificate's SHA-256, after the password again. Put what stands after `SHA256:`, under "Certificate fingerprints", in
   the place of NOT SET in `tools/release/android-certificate.txt`, in a pull request. Put nothing behind this command (no `|`,
   no `>`): Java then has no console to hide the password in, and shows it while you type.
   ```
   & $keytool -list -v -keystore devopsdeck-android.p12
   ```
3. The two secrets, of the environment `release` that [the updates' key](updates.md#making-the-key) is in, never of the repository. The first
   is the key's file as base64, which goes straight to GitHub. The second asks for the password.
   ```
   [Convert]::ToBase64String([IO.File]::ReadAllBytes("$PWD\devopsdeck-android.p12")) | gh secret set ANDROID_SIGNING_KEY --env release --repo SpaceOgre/devops-deck
   gh secret set ANDROID_SIGNING_PASSWORD --env release --repo SpaceOgre/devops-deck
   ```
   In the browser instead: Settings › Environments › release › Add environment secret, with the base64 text (5,656 characters
   for such a key) and the password.
4. Keep `devopsdeck-android.p12` and its password in the password manager, look that the file opens from there (step 2), then
   delete it from the disk. GitHub never shows a secret again: without a copy of your own the key is lost with the repository.

**A stolen key** can sign an app that phones take over this one. Make a new key and certificate, release, and say in the release that
everybody has to uninstall the old app first.
