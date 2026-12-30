# The phone app's projects

One organisation, one token, one person, and up to four projects of it (`ProjectLimit.Most`), each with its team and its
[team profile](android-team.md#the-team-profile). Read [android.md](android.md) first. **The risk is that something of one
project is shown or sent in another**: `SwitchTests`, `WriteSwitchTests`, `ProjectSettingsTests` and `ProjectFaultTests` run on two projects whose
items have the same ids (`Support/TwoProjects.cs`). A new page or write gets its case there.

## Whose is what

| Each project's own (`PhoneProject`) | The phone's |
|---|---|
| Team, profile, lists, viewed marks, Change pull requests, hidden pipelines, what the token check read, begun texts, changes without an answer | Organisation, person, token, when each write last went through, lock, theme, Remember the lists, whether the line about Change pull requests was hidden |

- Every kept thing has the project's **id** with it: a folder for its lists and a file for its profile (`ProjectLists`, `TeamProfiles`), a
  field in the encrypted files. Never its name, which can change. **Anything new that is stored** is put on one side of the table.
- A `PhoneSession` is for one project from its first to its last request. A late answer goes to the session that asked, so to
  its own lists and never on the screen of another.
- **Settings of an older version** are read as one project (`PhoneSettings`), and its lists, profile and texts moved to it.
  Each step can be repeated, so an app that stops half way goes on at the next start. Nothing is asked or lost: a profile
  that cannot be moved is used from where it is, and one for a project the phone does not have is shown in Settings with Remove.
- **All or nothing**: the settings are written before anything in memory or on the screen changes (`PhoneApp.SetQuietly`). When the
  phone is full the person stays where they are and is told. A choice of a project and the note of a write that is left are one write.
- **Files of projects the settings do not name** are deleted at the start (`PhoneApp.FollowProjects`), never the encrypted texts.

## Switching

`PhoneProjects.SwitchAsync`, from the sheet behind the two letters (`ProjectLetters`) over the five places. The button is there
only with two or more projects, and never makes the header higher: beside it a title is drawn smaller before it is cut (`FitTitle`).

- No question and no request of its own. The place stays, and what was open above it closes.
- **What it reads**: what a start reads, after the kept lists are shown. Nothing when they were read less than a minute ago
  (`PhoneProjects.JustRead`) and nothing was sent there since; pulling down always reads. A project that is not shown is never read.
- **While something is being sent** it says so and stays. After 90 seconds without an answer to that one write (`OnItsWay.Write`, not its words) it goes, and that write is told as one that
  may have been sent, with its project's name, also after a later start.
- Begun texts stay with their project and are there when it is shown again.
- **A link** to another of the phone's projects goes there, after the lock and by the same rule, and then opens. A link
  to a project that is not on the phone, and one inside a text to any other project, opens in the browser.

## Adding, changing and removing

- **Add a project** is connecting with the token there is, and offers only what is not on the phone. The new one comes beside
  and is shown. Another **organisation** still replaces everything.
- **The team** of any of them changes on its page in Settings (`ProjectScreen`); one that is not shown is not shown by it.
- **A new token** is for all of them, and forgets what was read of the old one in each.
- **Removing** one takes its lists, images, profile and what was still to be said of its writes at once. Its unsent comments stay, encrypted: the question says
  how many, that adding it again brings them back, and what deletes them. The last one is not removed: that is Disconnect.
- **A profile that names another of the phone's projects** asks "Use it for …?" (`ProfileForSheet`). Until the yes nothing is replaced.
  Which project a file is chosen for is in Android's saved state (`TeamProfiles.ChoosingFor`). Not known, with several projects, it is refused, never guessed.

## Trying it

A fixture build has [two projects](running-and-screenshots.md#another-teams-fixtures) and starts with one: add Billing Engine in Settings.
