# Writing on the phone

What may leave the phone app, and how it sends the two things it writes: a comment on a work item, and a comment on a pull
request itself. Read [android.md](android.md) first. The desktop's way is [actions.md](actions.md): its pipeline is not on the phone, and
this step takes its place there.

## What leaves the phone

Three locks, each enough alone:

1. **The screens cannot name a request.** The Android project has `DisableTransitiveProjectReferences` and refers to
   `DevOpsDeck.Phone` and `DevOpsDeck.Core` only, so the compiler does not know the Azure DevOps client there.
   `AndroidProjectTests` reads the project, its sources and the desktop's that are linked in: no reference to the client,
   and nothing that sends by itself.
2. **Every call is in a list.** `PhoneRequests.All` names each client method, its HTTP method, its path and what it is
   for. `PhoneRequestsTests` reads which methods of the client library the compiled `DevOpsDeck.Phone` and
   `DevOpsDeck.Core` name, of every type in it, and compares: a new call without a line fails, and so does any line that is
   not a GET, or not a POST in `PhoneRequests.PostsThatRead` (WIQL, the two batch reads, the searches for work items and for code, and a version's
   commits and the work items linked to them: their question does not fit in an address). Its `_notRequests` are the methods that send nothing.
   **`PhoneWrites.All` is the list of writes**, apart: two lines, each with its method, path, whole query and what its body may
   say. The same tests fail for a third line, for a write that is called and has no line, and for a write or its permit
   named anywhere but in `SendStep`.
3. **Nothing else leaves the phone.** `RequestGuard` is the outermost part of the only `HttpClient`. A request that is
   not in the list of reads, by host, method and path, or that has a header naming another method, is refused before it is sent. On
   the search host only the listed searches of the connected project pass, with the desktop's own check (`IsSearch`).
   **A write passes only when both hold**: it is one of `PhoneWrites.All`, in the connected project, with exactly that query and
   a body that says that and nothing more (a file, a line or an answer to a comment is another property, so refused); and
   `SendStep` has just allowed exactly this method, address and body (`WritePermit`). A permit is for one try: any write that is
   tried uses it up, also a refused one; a GET is none, and takes nothing from it. A client that only checks a token has no permit at all.

**No redirect is followed** (`PhoneSession.Network`; the desktop app follows those of the
organisation's own host): what is sent goes only where lock 3 checked it. A redirect to a sign-in page is a token that is not
accepted; any other is an error in words (`Trouble`).

**A link from another app adds no request** and no address: what is read for it is a number or a name in the connected project,
through [the reads](android.md#what-a-screen-reads) ([Links](android.md#links)). None opens the screen to write on, and none brings a text.

**A new read**: call the client from `DevOpsDeck.Phone`, add its line, and add it to [the table](android.md#what-a-screen-reads). A host that is not
there yet needs a decision in review ([Safety rules](../../AGENTS.md#safety-rules)).

**A new write** is a decision in review, never a line added in passing: its line in `PhoneWrites` with a check of its body, its method in
`SendStep`, the number in `PhoneRequestsTests`, what a token needs for it, and this guide.

## The send step

`SendStep` (`DevOpsDeck.Phone/Writing`) is the one place that sends a write.

- **Only a tap sends.** `CommentPage.SendAsync` is called by the button of its screen and by nothing in `DevOpsDeck.Phone`: not by
  opening, coming back, a link, a timer or a start (`PhoneRequestsTests`).
- **One at a time**, in the whole app. A second tap does nothing.
- **Never twice by itself.** Its transport has no retries, not even the client's own after a 429, and nothing is queued.
- **What an answer means** is `AdoApiException.WriteMayHaveArrived`, the desktop's one place for it:

| Answer | Said | Then |
|---|---|---|
| A success, also one whose body cannot be read | "Commented on 4101." | The comments are read again; the new one is there because Azure DevOps says so |
| No connection to send on; 400, 404, 409, 412, 429; the read of the item's project before it failed | "Not sent", and why | The text stays |
| 403; 401 or a sign-in page while the token still reads | The sheet that names both permissions | The text stays, and so does everything else |
| 401 or a sign-in page, and the token reads nothing either | "Not sent", with "Paste a new token" | The text stays |
| The connection broke, a time-out, a 5xx, another redirect | "It may have been sent": look in the discussion, send again, or "It is there, remove my text" | The text stays, and says so also after a restart |

- **Unsure, and then a try that did not go out**: one box says both, "This try was not sent" and that the one before may have been. The words are true for
  every reason that nobody knows, so none is kept with the text.
- **Looking** (`PhoneApp.LookAsync`) goes to all comments of the item and reads them. Until that has ended, and when it failed, the field under them says what the
  list is worth (`CommentEntry.Looking`): an old list is no "it is not there".
- **401** has two meanings, so who the token belongs to is asked once more: that needs no permission.
- **Closing the screen does not stop it.** The item's page stays in memory until it has ended. The person's screen is then left as it is
  and one line says how it ended (`PhoneApp.TakeWords`), never over the lock or the cover.
- Nothing is logged: the phone has no log. No message has the text, a title, an address or a server's own words.
- **Too careful, on purpose**: a connection that is neither made nor refused within 60 seconds counts as "may have been sent", though nothing left.
- `RequestGuard` tells "no connection was made" from "the connection broke": the first four kinds of `HttpRequestError` mean that nothing was sent.

## The screen

- **The field** under the comments is a button that looks like one. It is not on a pull request that is completed or abandoned
  (`PullRequestRules.Closed`) nor on an item of another project, as on the desktop, **unless a text was begun there**: then it is, also under an item that
  cannot be read, and the screen says why nothing can be sent. It shows the beginning of a kept text, and whether that may have been sent (`CommentEntry`).
- **The box and the page** (`BoxText`): Avalonia says a little later that a text changed, so a page drawn in between never sets the box back.
- **Who is told**: a pasted `@<id>` notifies that person, so the line under the box counts them (`MarkdownMentions.FindPeople`).
- **`CommentScreen`** holds what the comment is on, never the text. The box stays where it is under a preview, so its cursor and place stay.
- **The preview** is the app's `MarkdownView` with [its rules](markdown.md#markdown) and **asks for nothing**: a picture is a place, and a person or
  item has a name only when the item's page knew it already.
- **The keyboard** is asked to learn nothing (`Ui.Prose`; Android's "no personalised learning"), as in the
  search: a comment has names and plans of work in it, which must not come back as a suggestion in another app. It may still
  suggest words and begin sentences with a capital, which the search does not: this is prose. A keyboard can ignore the request.

## Kept texts

`KeptTexts` keeps what was begun, one text for each item, until it is sent or emptied.

- One file, `comments`, in `NoBackupFilesDir`, encrypted as the token is (`EncryptedFile`) with two keys of its own (`devopsdeck-comments-a`, `-b`).
- Written 2 seconds after a change, at once when the app is left, and **before a comment is sent**, with the mark that it may have been: when Android
  stops the app in between, the next start does not take it for one that was not sent. When that cannot be written, nothing is sent.
- It belongs to the organisation, person and project. A new token or another project of the same person keeps it; another person's token
  removes it. **Disconnect**, and a start without a connection, delete it. **Remember the lists off**: in memory only.
- A file that cannot be read just now (the phone is locked) is never written over. One whose key is gone is given up.
  Android does not always tell the two apart, and until it is read no comment is sent: the box that says so has "Remove the stored texts", and only that tap gives them up.

## The permissions

**Work Items: Read & write** and **Pull Request Threads: Read & write** (`WriteScopes`), both optional: without them everything else works. Never
Code: Read & write, which would let the token push. The token step and Settings name them. The app cannot see whether a
token has them and never says so; it learns it when a write is refused, and forgets it again.

**What it rests on.** Documented (REST 7.1 and 7.2, read 2026-12-24): `vso.work_write` for a comment on a work item, `vso.threads_full` for a new
thread. **Never tried on a real Azure DevOps**, nor with a token that has only these.
