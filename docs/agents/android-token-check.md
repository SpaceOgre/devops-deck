# The phone app's token check

## Checking the stored token

`TokenCheckPage` (`DevOpsDeck.Phone/Connection`) asks the stored token what "Check it" asks a pasted one, with the same
`TokenCheck`, so there is one list of scopes and words. It sends only those reads: **no write is ever sent to find out**.

- **Requests**: those of "Check it", for the connected project and team (11 on the fixtures, [the others](android.md#what-a-screen-reads)). Only a tap on the row in Settings, or "Check again", sends them.
- A check runs at a tap, one at a time, and stops when its screen is left.
- What it finds, and when each write last went through or was refused (`SendStep` tells it), is kept in `settings.json`
  (`PhoneSettings.AboutToken`): names, states and times, **never the token or anything that was sent**. A new token, another
  organisation and Disconnect forget it. Another project or team forgets what is read, and keeps the writes.
- A result that is not known never replaces a known one. What could not be asked at all (no network, told to wait, trouble
  at Azure DevOps) stands as a banner over the last check, with its time. A token that is not accepted is a result.
- When Azure DevOps accepted the token, the session is opened anew, as at a start, so whatever was refused is asked again
  when it is shown ([the rule](android.md#a-token-without-the-scopes-and-a-person-without-access)); not while something is being written.
- **A new write** gets a name in `TokenCheckPage` (`TokenCheckPageTests` compares them with `PhoneWrites.All`).
- **No expiry date**, as none is within reach: the PAT Lifecycle Management API that tells it takes a Microsoft Entra
  sign-in and not a token (documented, read 2026-12-25), and the Token Administration API is an administrator's, with a
  scope the app does not ask for.
