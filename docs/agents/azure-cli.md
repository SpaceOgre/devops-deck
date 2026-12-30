# Signing in with the Azure CLI

A connection can sign in with the Azure CLI (`az`) of the same computer in place of an access token. The access token stays
the first choice. It is in `Shared/AzureCli/`; the transport's part is in `AdoHttp`, [the screens](#the-screens) are in
Connect, Settings › Connection and the window.

## Rules

- **The token is in memory only**: never in the settings, the secret store, the snapshots, a log, an exception, a dialog, the
  clipboard, or an argument or the environment of another process. What `az` writes, its errors too, is read for the
  outcomes below and thrown away; `AzureCliReply` is the only code that sees it.
- **It goes where an access token may go and nowhere else**: `AdoOrganization.Owns` and
  [the three exceptions](platform.md#azure-devops-client), each through its own check.
- **The app runs two commands**: `az account get-access-token`, and `az login`, the latter never by itself, only on the
  person's press of "Sign in…" ([the window](#the-window-that-signs-in)). It never installs, or changes the CLI's files or
  settings itself. The command is also shown to copy (`AzureCliLogin`), and never one that prints a token.
- **Its arguments are constants**, and a tenant id written from a `Guid` the app parsed. No name, address or text of a server gets
  into them: on Windows `az` is a script, so `cmd.exe` reads the line.
- **Never before the first frame, never on the UI thread, never in fixture mode** (which has [an invented one](#fixtures)).
- **Tests use an invented `az`** in a folder of their own (`InstalledAzureCliTests`), or `FakeAzureCli`. Never run the real one,
  not even for its version: the person at the computer is signed in there.

## Running it

- `AzureCliFinder` looks in the folders the installers use, then in those of `PATH`, before every run. Only whole local
  paths count: never the working folder, a relative one, a share (two separators first, in any mix) or a mapped network drive,
  whose kind Windows gives by its letter. On Windows a folder whose name holds what `cmd.exe` gives a meaning even in quotes
  (`%`, `^`, `!`) is left out. The search has the run's own time limit. Not seen: a mounted share or a link to one elsewhere.
- `InstalledAzureCli` runs `az.cmd` through the system's own `cmd.exe /d /s /c`, `az.exe` and the script of other systems
  directly. No window, the input closed, the system folder as working folder, 64 KB read of each stream, 30 s. When the time is up or the
  connection ends, its whole process tree is ended (tested on Windows only). A process it leaves behind with the output open is
  not waited for: `AzureCliText` takes nothing more after the end, and the streams close once their last read returns (closing
  one before that would wait for that process).
- `App.axaml.cs` calls `Allow` once the first frame is drawn (`FirstFrame`), or 5 s after the window opened when it
  draws none. Who asks before that waits.

## The window that signs in

`IAzureCli.SignInAsync` (`InstalledAzureCli`) opens a window the person sees, which runs `az login --allow-no-subscriptions`, with
`--tenant` when it is known. `AzureCliLogin` writes both that line and the one to copy.

- The app reads nothing of the window and gives it nothing. When it has closed the app checks again, however it ended.
- Cancel only stops the waiting: the window is the person's, and stays.
- Before the first press the screens say that it signs the CLI in on this computer, for the other tools that use it too
  (`AzureCliWay.WhatSignInDoes`).
- Where the app cannot see the window's end, "Check again" does the rest.
- On a Mac `open` hands a script to Terminal, which removes itself as it runs; when `open` fails the app removes it and says
  that no window opened.

## The token's life

`AzureCliCredential` belongs to one connection, and all its projects share it.

- **One question at a time**: everybody who needs a token waits for the same one. One who stops waiting does not end it;
  `Dispose` (disconnected, another way or organisation, the app's exit) does.
- **Each new token is shown to the organisation first** (`connectionData`): one request per token, about one an hour. Only one
  it accepts, of the person the connection is for, is handed out. Someone who signs in to the CLI as somebody else would otherwise write
  in that name, over the first one's lists.
- **Its end is `expires_on`**, a number. `expiresOn` is a local time without its offset and is not read; without the number the
  answer is not understood.
- **Renewed 4 minutes before its end**, while the old one is still used: until 5 minutes before, the CLI gives its kept token
  again. A renewal that fails is told only once the old token has ended.
- **A 401 (or the sign-in page)** makes the transport ask `IAdoCredential.Refused`. Azure DevOps also answers 401 for one address
  it does not allow, so the token is first shown to `connectionData` again. Accepted: it is kept, and not looked at again for a
  while. Not accepted: the CLI is asked once; the same token again, or none, ends as "expired",
  a new one that is refused as well as "no longer let in".
- **A read goes again once** with the new token, **a write never**: it waits for a good token before it is sent, and one that
  was refused is told as refused. Without a token nothing is sent (`AdoApiException.NothingWasSent`). What the three off-host
  addresses refuse never counts against the sign-in.
- **What fails is not asked again** for 30 s, then 1, 2, 5 and 10 minutes; requests in between fail at once with the same
  reason. Without a network (`NotAsked`) it is always 10 s, and a token the CLI gave is kept and only shown to the organisation again.
- **A person's press does not wait for that pause**: F5, Shift+F5, an action's button and its Send call `PersonAsks` (one in 5 s
  counts), and `TryAgainAsync` asks at once. A question that began before the press and fails is asked once more, as is one
  during which the token in use was refused: that token is checked before it is dropped.
- **Refusals are counted per token**, and from the beginning after 5 minutes without one.
- **After the end** `Redact` gives `***` for any text: the token is forgotten, and a late answer could repeat it.

Where the token is in memory: `AzureCliCredential` (the one in use, one not checked yet, and the one before, for `Redact`), the header of a
request on its way, and the buffer its answer was read into, which is cleared. Strings stay until the garbage collector
takes them.

## Outcomes

`AzureCliProblem` has every one, with its words. `Text` is one line for an error line; `Message`, `Advice` and `Login` are its parts.

| Outcome | When |
|---|---|
| `NotInstalled` | No `az` in those folders |
| `NotSignedIn` | A Microsoft Entra error (`AADSTS…`) that signing in again repairs, or it says to run `az login` without a number |
| `OtherCompany` | A number for an account or tenant that is not known there, or a token of another tenant than asked |
| `NotLetIn` | A number for a policy, the account, the app or a missing consent, or the organisation refuses a first token |
| `OtherError` | Any other number: it is named, and nothing else of the text |
| `NoOrganization` | The organisation's address is not found (404) |
| `NoLongerLetIn` | It worked before, and the organisation refuses a new token too: signing in again does not help |
| `Expired` | `NotSignedIn`, or a refused token given again, where it worked before |
| `AnotherPerson` | The token is of another person than the connection |
| `NoTenant` | The organisation belongs to no tenant |
| `TookTooLong` | No answer in 30 s |
| `NotAsked` | No network, or Azure DevOps has a problem: nothing is said against the sign-in |
| `NotUnderstood` | Anything else |

The numbers are in `AzureCliReply`, in three lists. Several in one text: another company first, then not let in, then sign in
again. A new outcome also goes into `AzureCliProblem.IsIn`, so that a page over several projects says it once
(`AzureCliReplyTests` fails until it does).

## The connection

- **Trying it** (`AzureCliSignIn.TryAsync`): the tenant, the CLI, `connectionData`. The tenant is asked of the organisation's own address by a
  HEAD without a credential that follows no redirect (`OrganizationTenant`); only a GUID that parses is taken.
- **Saved** as `SavedConnection.SignIn` (`signIn` in `settings.json`: the kind and the tenant, no secret); absent with an access
  token, so those files are as before. A version from before it finds no token and asks to connect again; it leaves the property out when it
  writes, and this one then says that no sign-in is stored and to choose one again. A kind this version does not know does the same (`SavedSignInConverter`), and costs nothing else of the file.
- **Changing the way** (`SaveAsync`): to the CLI removes the stored access token and what was seen of it, once the new
  connection is in place; to a typed token ends the CLI's. When the settings cannot be written the token that was stored is put back (`StoredTokens`). A
  token left because the app ended between the two is removed after the next start's first frame (`RemoveTokenLeftBehind`). Saving without either (another project, team or profile) keeps
  the way there is.
- **No scopes**: nothing is checked or kept in `TokenAccess`. `ConnectionErrors` speaks of the account in place of the token
  (`AdoApiException.SignIn`).

## The screens

- **`AzureCliWay`** is the part they share: what is wrong, "Sign in…", the waiting, "Check again" and the command with Copy
  (`AzureCliWayView`). "Sign in…" is the main button where signing in helps, else "Check again".
- **Connect**, step 2: two choices, the token first (`ConnectSignIn`). With the CLI step 3 says "Signed in as …
  with the Azure CLI", and no scopes are looked at.
- **Settings › Connection**: a card "Sign-in" with **Change…** to the other way, and with the CLI "What it may do: everything you may do in Azure DevOps"; the card "Token" is there with a token only.
  The dialog is the one that replaces a token (`ReplaceTokenViewModel`, `SignInChange`): the same checks, and the project,
  team, lists and drafts stay. The old token is deleted only once the new way has worked, and the dialog says so, also beside
  what is wrong. One check at a time: a later one takes over, and the window's end never answers a notice for the person.
- **The line at the top of the window** (`SignInLine`), when the sign-in of the first connection no longer works: "Sign in…",
  "Try again" and Copy, or "Change in Settings…" where signing in does not help. Once it works again the page shown is read again.
- **The keyboard** goes on where a pressed button hides or is switched off (`FocusKeeper`): to Cancel, and back after.
- **Texts**: one that names a token or a scope asks how the person signed in (`SignInWords`: `HasScopes`, `Who`, `Lacks`).
  `SignInTextsTests` reads every string of the app, and lists the ones that are right for both with why.

## Fixtures

An invented CLI (`FixtureAzureCli`) that starts no process and opens no window. `--action azure-cli:<state>` sets how it is:
`works`, `not-installed`, `not-signed-in`, `other-company`, `not-let-in`, `no-longer-let-in`, `other-error`, `no-organisation`, `no-tenant`,
`too-long`, `not-understood`, `no-answer`, `another-person` or `expired`. `azure-cli:sign-in` presses "Sign in…" (the
invented window closes after 20 s, and it works then), `azure-cli:check` "Check again". They are refused outside fixture mode, `connect:way:azure-cli` too.
`fixtures/azure-cli` is the default set connected with it. On Connect: `connect:way:azure-cli` and `connect:way:token`.

## What is known of Microsoft's side

- Documented on Microsoft Learn: what each `AADSTS` number here means (its page of error codes says they may change);
  the command and Azure DevOps's resource id; `expires_on` since CLI 2.54; that a token is valid
  for 5 to 60 minutes; `--tenant`.
- From Microsoft's open source, not documented: the tenant in the answer's `X-VSS-ResourceTenant` (all zeros: personal
  accounts) or `WWW-Authenticate` (Git Credential Manager); running `az` through `cmd.exe`, and that its errors carry `AADSTS`
  numbers and `az login` (the Azure SDK).
- Assumed, never tried against Azure DevOps: that a HEAD carries those headers; that
  pictures, identities and search take such a token. Where they do not, they fail as for an access token without the scope.
