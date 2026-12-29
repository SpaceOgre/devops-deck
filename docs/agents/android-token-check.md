# The phone app's token check

## Checking the stored token

`TokenCheckPage` (`DevOpsDeck.Phone/Connection`) asks the stored token what "Check it" asks a pasted one, with the same
`TokenCheck`, so there is one list of scopes and words. It sends only those reads: **no write is ever sent to find out**.

- **Requests**: those of "Check it", for the connected project and team (11 on the fixtures, [the others](android.md#what-a-screen-reads)). Only a tap on the row in Settings, or "Check again", sends them.
- A check runs at a tap, one at a time, and stops when its screen is no longer on top, also under one that a link opened.
- What it finds, and when each write last went through or was refused, is kept in `settings.json`
  (`PhoneSettings.AboutToken`): names, states and times, **never the token or anything that was sent**. A new token, another
  organisation and Disconnect forget it. What is read is kept for each [project](android-projects.md#whose-is-what), and another team forgets it; the writes are the token's.
- `SendStep` tells each write by its line in `PhoneWrites`, with the outcome the person is told. A refusal counts only when
  the write itself was refused, not what is read before it, and is said "for one item": it can be that item or the person.
- A needed part that is not in the token is a fault, an optional one is not. A part kept from an earlier check makes the
  result "not all of it is known"; a missing part still wins. The row in Settings says the same as the heading.
- A result that is not known never replaces a known one. What could not be asked at all (no network, told to wait, trouble
  at Azure DevOps) stands as a banner over the last check, with its time. A token that is not accepted is a result.
- When Azure DevOps accepted the token, the session is opened anew, as at a start, so whatever was refused is asked again
  when it is shown ([the rule](android.md#a-token-without-the-scopes-and-a-person-without-access)). While something is being
  written, asked about or can be undone, that waits until it has ended.
- **A new write** gets a name in `TokenCheckPage` (`TokenCheckPageTests` compares them with `PhoneWrites.All`).
- **No expiry date**, as none is within reach: the PAT Lifecycle Management API that tells it takes a Microsoft Entra
  sign-in and not a token (documented, read 2026-12-25), and the Token Administration API is an administrator's, with a
  scope the app does not ask for.
