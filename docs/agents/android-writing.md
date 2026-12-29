# Writing on the phone

What may leave the phone app, and how it sends the fourteen things it writes ([the list](android.md#what-it-may-send)). Read [android.md](android.md) first. The desktop's pipeline ([actions.md](actions.md)) is not on the phone:
this step takes its place.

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
   commits and the work items linked to them: their question does not fit in an address).
   **`PhoneWrites.All` is the list of writes**, apart: fourteen lines, each with its method, path, whole query, form and what its body may
   say. The same tests fail for a fifteenth line, for a write that is called and has no line, and for a write or its permit
   named anywhere but in `SendStep`.
3. **Nothing else leaves the phone.** `RequestGuard` is the outermost part of the only `HttpClient`. A request that is
   not in the list of reads, by host, method and path, or that has a header naming another method, is refused before it is sent. On
   the search host only the listed searches of the connected project pass, with the desktop's own check (`IsSearch`).
   **A write passes only when both hold**: it is one of `PhoneWrites.All`, in the connected project, with exactly that query and
   a body that says that and nothing more (a file, a line or an answer to a comment is another property, so refused; a change of an item is the test of `/rev`
   and `/fields/System.State`, those two and in that order, so no other field and none without the test; a change of a long text is that test, one of the four fields with words, and `Markdown` for the same field, those three; an answer is an array with one approval, `approved` or `rejected`, and a comment or none, so never two approvals, another state or `reassignTo`; a vote is `vote` alone, one of the five numbers; [auto-complete](#auto-complete) is one of two bodies, and at the same address go `description` alone, not blank and at most 4,000 characters, and [`isDraft` alone, `false`](#publishing-a-draft): each body goes through one line, two together through none; a change of a comment is its text alone, by the id of the comment; an image is [the one body that is not JSON](#images)); and
   `SendStep` has just allowed exactly this method, address and body (`WritePermit`). A permit is for one try: any write that is
   tried uses it up, also a refused one; a GET is none, and takes nothing from it. A client that only checks a token has no permit at all.
   The address of a change of an item has no project, as Azure DevOps wants it: the client reads which one the item is in first (`WorkItemsClient.UpdateAsync`), and sends nothing to another's. A state and a long text have the same address: the query tells them apart, and each body takes its own fields only.

**No redirect is followed** (`PhoneSession.Network`; the desktop app follows those of the
organisation's own host): what is sent goes only where lock 3 checked it. A redirect to a sign-in page is a token that is not
accepted; any other is an error in words (`Trouble`).

**A link from another app adds no request** and no address: what is read for it is a number or a name in the connected project,
through [the reads](android.md#what-a-screen-reads) ([Links](android.md#links)). None opens the screen to write on or the choice of a state, and none brings a text.

**A new read**: call the client from `DevOpsDeck.Phone`, add its line, and add it to [the table](android.md#what-a-screen-reads). A host that is not
there yet needs a decision in review ([Safety rules](../../AGENTS.md#safety-rules)).

**A new write** is a decision in review, never a line added in passing: its line in `PhoneWrites` with a check of its body, its method in
`SendStep`, the number in `PhoneRequestsTests`, its name in `TokenCheckPage`, its part of the words about the lock (`LockWords.Explained`, `LockTests`), what a token needs for it, and this guide.

## The send step

`SendStep` (`DevOpsDeck.Phone/Writing`) is the one place that sends a write.

- **Only a tap sends.** `CommentPage.SendAsync`, `StateChanges.TapAsync`, `StateChanges.ConfirmAsync`, `ApprovalAnswers.ConfirmAsync`, `PullRequestVotes.TapAsync`, `PullRequestAutoComplete.TapAsync`, `PullRequestPublish.Tap` and the `ConfirmAsync` of the three are called by the screens and by nothing in `DevOpsDeck.Phone`
  (`AndroidProjectTests` names the lines that do): not by opening, coming back, a link, a timer or a start (`PhoneRequestsTests`).
- **One at a time**, in the whole app. A second tap does nothing.
- **Never twice by itself.** Its transport has no retries, not even the client's own after a 429, and nothing is queued.
- **What an answer means** is `AdoApiException.WriteMayHaveArrived`, the desktop's one place for it. For a comment ([for a state](#the-state-of-a-work-item), [for an answer](#an-answer-to-an-approval), [for a vote](#a-vote-on-a-pull-request), [for auto-complete](#auto-complete)):

| Answer | Said | Then |
|---|---|---|
| A success, also one whose body cannot be read | "Commented on 4101." | The comments are read again; the new one is there because Azure DevOps says so |
| No connection to send on; 400, 404, 409, 412, 429; the read of the item's project before it failed | "Not sent", and why | The text stays |
| 403; 401 or a sign-in page while the token still reads | The sheet that names the permissions | The text stays, and so does everything else |
| 401 or a sign-in page, and the token reads nothing either | "Not sent", with "Paste a new token" | The text stays |
| The connection broke, a time-out, a 5xx, another redirect | "It may have been sent": look in the discussion, send again, or "It is there, remove my text" | The text stays, and says so also after a restart |

- **Unsure, and then a try that did not go out**: one box says both, "This try was not sent" and that the one before may have been. The words are true for
  every reason, so none is kept.
- **Looking** (`PhoneApp.LookAsync`) goes to all comments of the item and reads them. Until that has ended, and when it failed, the field under them says what the
  list is worth (`CommentEntry.Looking`): an old list is no "it is not there".
- **401** has two meanings, so who the token belongs to is asked once more: that needs no permission.
- **Closing the screen does not stop it.** The item's page stays in memory until it has ended. The person's screen is then left as it is
  and one line says how it ended (`PhoneApp.TakeWords`), never over the lock or the cover.
- Nothing is logged: the phone has no log. No message has the text, a title or an address, and only a refused state has a server's own words.
- **Too careful, on purpose**: a connection that is neither made nor refused within 60 seconds counts as "may have been sent", though nothing left.
- `RequestGuard` tells "no connection was made" from "the connection broke": the first four kinds of `HttpRequestError` mean that nothing was sent.

## The state of a work item

`StateChanges` (one for each connection) has what can be chosen, what is on its way and what became of it; `StateChanges.TapAsync` is every way in, Undo too.

- **What can be chosen** are the states of the item's own type, in Azure DevOps' order and colours, never a list of the app's. Nothing on an item of another
  project, one that is not read, and one that may have been changed until it is read again. While a change is on its way there is no choice on any item,
  and the sheet says which one goes (`StateChanges.WhyNone`).
- **Which ask first** is the desktop's rule, shared (`WorkItemStateRules`): a completed or removed state, one whose category is not known, and any move from
  a state that the type does not list. The others go at the tap, with **Undo** for 10 seconds: the same change back, from the revision that Azure DevOps answered with.
  It asks when the state it goes back to does. There is none without a new revision, and none once anything else is changed or said, or the app is locked: its line lies over the lock too.
  Whatever takes Undo away raises `StateChanges.Changed`, and the line goes with it: an Undo that is seen works.
- **What is asked is what is shown**: the question's screen holds its `StateMove`, only that one can be confirmed, and closing it, however, withdraws it. There is one sheet
  at a time: a question from Undo takes the place of an open choice.
- **It is of what was shown**: a `StateMove` holds the revision the person saw, and Azure DevOps takes the change only when that is still the one.
- **Stored before it is sent** (`UnsureChanges`): the item and the state, in the file `changes`, encrypted, with the same life as [the kept texts](#kept-texts). When
  that cannot be written, nothing is sent. The answer takes it away, or else the next read of the item. The next start says what may have been changed, once: that it was said
  is stored too. The item's own page says it until it is read, or until Azure DevOps answers that it is gone or may not be seen. Nothing is sent again.

| Answer | Said | Then |
|---|---|---|
| A success | "4101 is now Active.", with the state it answered | The item is read again |
| 409, 412 | It is not as it was shown, so it was not changed this time. Never that somebody else did it: it can be a change of ours that came late | The item is read again |
| 400 | "Azure DevOps did not change it", and its own words: a rule of the process | The item is read again |
| 403; 401 or a sign-in page while the token still reads | The sheet that names the permissions | |
| 404, 429, no connection, the read of its project failed, a refused token | Why, on the item | |
| The connection broke, a time-out, a 5xx, another redirect | It may have been changed, until the item is read again; then, when it is in another state, that the change may yet arrive: that read can be too early | The item is read again |

- Every end is said in the line over the screen, on the item's own page too: its top, which says why, can be out of sight. Only a refusal there has its sheet instead.
- **No page shows an old state as new.** `PhoneSession` tells every page that has the item (`Load.Outdate`): each puts the new state in what it read, and reads
  again when it is shown, however new that is. The answer to a read that was on its way is changed too and counts as old. A search is
  not asked again, as Azure DevOps' index follows only later. What is stored is read after a restart in any case (`Load.IsDueOrStored`).
- The choice and the question are sheets (`StateSheet`, `StateAskSheet`) that are never saved: after a restart nobody has just tapped anything.

## An answer to an approval

An approval that waits for me is approved or rejected on its own page (`ApprovalPage`, `ApprovalView`). A wrong or a doubled answer is worse
than none: in doubt there is no button. The rules are the desktop's, from Core, and [Deploy approvals](deploy-approvals.md) explains them. Never a
second version of one here. One for others stays in the browser, as does everything else about an approval (reassign, bypass).

- **Two buttons, or none** (`ApprovalPage.HasButtons`): only when it is mine, pending and not answered. They are on only when all of it is from a successful
  read of this visit (`ApprovalPage.WhyNotRead`): the approval, its run, stage and resource, the later run, and with a profile what each target runs. The approval is
  read first and the targets after it. Stricter than the desktop: a list of deployments with a part missing (`DeploymentList.IsPartial`), or a run whose stages
  were not read and that may have deployed there (`TargetsNow.StateOf`), turns both off. The reason is said, with "Open in browser". Read means begun after the approval's read was (`Load.Begun`), not ended after it.
- **What runs there is told only from such a read** (`ApprovalWords.KnowsTargets`): until then, and after a failure, no card, no warning about a target and nothing of what is new. One that has ended needs a read of now as well, and "Ran before" is said only when my own answer completed it (`ApprovalPage.Completed`): nobody here saw what another's answer replaced.
- **Opening it again asks nothing that is not due** (`ApprovalPage.IsDue`): the deployments are many requests, so a refusal or a wait holds there as anywhere. Pulling down asks.
- **How it ended is said before what I answered** (`ApprovalWords.State`). A later run is said to everyone, also who cannot answer. A warning's title says its own kind: older, not compared (on any environment), not allowed by the profile, or not known.
- **Refused work items** leave the commits of what is new, and it says that the items are left out.
- **The question** (`AnswerQuestion`, `ApprovalAskSheet`) says what the answer does, what runs there and what comes, and every warning of the page, a later run first (left out only when it is deployed and the warning about the older version is about the same target and version). A rejection names the app or the pipeline and says that a later run is there. The name to type is
  `ApprovalAnswerRules`': the environment's for an older or not comparable version on production, the stage's when no target covers it. One question at a time.
- **Who it is** (`Fingerprint`): Android's own prompt with a strong fingerprint or face, or the screen lock, right before each answer, whatever the app's own lock is set to. It
  names the stage and the version. Its yes makes one permission (`AnswerPermission`) for this approval and this answer, used once, gone after 60 seconds, and gone when
  the app is left or locked, which also closes the prompt. A yes that comes late, twice or for another question finds none. Cancelled or failed: nothing is sent and the sheet
  stays. A phone without a screen lock cannot answer in the app, and says so.
- **Read once more after the yes** (`ApprovalPage.ReadNowAsync`), then compared with what was confirmed (`AnswerQuestion.SaysTheSame`, `ApprovalTargetRules.WhyNotSame`). Another
  approver, run, version, text or warning, or anything not read: nothing is sent, and why is said on the page.
- **Stored before it is sent**, as a change of state is (`UnsureChanges`). The comment is kept as [a text](#kept-texts) until the approval is answered, and is in the next question with the same answer: what was written for a rejection never goes with an approval.
- **Everything that showed it knows**: once answered it is gone from My work and is nobody's button on its run, its version and the cards (`AnsweredApprovals`). A read that began
  before the answer does not bring it back. There is no Undo: Azure DevOps has no way back.
- **Sent means that the answer has it** (`SendStep.AnswerApprovalAsync`): this approval, with my step and what I answered. A success with anything else in it, or that cannot be read, may have been sent.
- **Disconnecting waits** while an answer is on its way (`PhoneApp.Disconnect.cs`), since what is noted of it goes too. One that has not gone out goes no more. After 90 seconds it counts as not heard: only the
  start of an answer is under the limit of a request. The screen that connects says what became of it. The settings keep `LeftUnheard`: a start that finds it with a connection removes everything first, and one without says it
  until the phone is connected again. A new token, chosen while it waits, calls the removing off.
- The sheets and the prompt are never saved. After a restart the page is there without them. A link never opens an approval.

| Answer | Said | Then |
|---|---|---|
| A success with my answer in it | "Approved Deploy to Prod of …" | The approval and the targets are read again |
| 400, 404, 409, 429, no connection to send on, a refused token | "Nothing was sent" or that Azure DevOps did not take it, and why | It is read again; a new answer is a new question and a new prompt |
| 403; 401 or a sign-in page while the token still reads | A sheet of its own (`ApprovalRefusedSheet`): the token may lack the one permission for it, or the person may not, and the browser for this approval | The page says it too, with "Open in browser", until it is read again |
| The connection broke, a time-out, a 5xx, another redirect, a success without my answer | It may have been sent | It is read. The buttons come back only when a read that began after it shows that it still waits for me |

## A vote on a pull request

Only while **Change pull requests** is on in Settings (`PhoneSettings.ChangePullRequests`): for each [project](android-projects.md), off at first, and again after Disconnect and for another organisation or
person; another team or token keeps it. Off, there is no button and no other request, and **the send step gives no permit** (`SendStep.MayChangePullRequests`, asked right before each vote, publishing, change of auto-complete or of a [description](#the-description-of-a-pull-request) and [image](#images) on a pull request, and
true only for the session of now), whatever the screens show. A switch, as the permission lets whoever has the token push code.

**While it is off** an open pull request, a draft too, has one line under its Overview (`SwitchLine`, `PhoneApp.ShowsSwitchLine`), where the buttons would be. A tap opens Settings at the switch
(`SettingsScreen(AtSwitch: true)`); its cross hides it for good, in every project (`PhoneSettings.SwitchLineHidden`). It asks for nothing and turns nothing on. A closed or unread pull request has none.

When a vote can be given, what it does and whether it counts are the desktop's rules in Core (`VoteRules`, `ApprovalCount`; [Votes and policies](pull-requests.md#whether-my-approval-counts)). What is the phone's own (`PullRequestVotes`):

- **Each vote has one icon and colour** (`VoteSign`), in the sheet and on the button: approving with suggestions differs from approving by shape, not only by the words. A screen reader gets the words alone.
- **Every vote is asked about first** (`VoteQuestion`, `VoteAskSheet`), and only what is asked can be confirmed. Closing the sheet withdraws it. Before the question of an approval the pull request
  and its policies are read, and who pushed when a policy asks that: 2 or 3 requests. Another vote is asked about at once. After the yes: the pull request, the vote, then the 4 reads of the page.
- **What was shown is what is voted on.** The pull request is read again after the yes. Another commit, a draft, closed, another vote of mine, another target branch, or auto-complete that the question did not
  tell of: nothing is sent, and `StoppedWriteSheet` says what is new. The commit is that of the files where they are shown (`PullRequestPage.ShownCommit`), by their own
  iteration, as the rest can be read again without them. One whose commit Azure DevOps does not say gets no vote.
  **What stays open**: Azure DevOps takes no version with a vote, so a push between that read and the vote is not seen, and the vote then stands on code that nobody was shown.
- **Who it is**: an approval while auto-complete is on can merge the pull request, whoever set it. Then Android's own question comes first, as for [an answer](#an-answer-to-an-approval): without a screen lock there is no such
  approval in the app. "Yours is the last approval it waits for" is said only when that is certain (`ApprovalCountRules.IsLastApproval`): no conflict, and no other policy that auto-complete waits for is
  open. When it is certain that mine counts for nothing that it waits for
  (`ApprovalCountRules.CountsNowhere`), it says only that auto-complete is on. Else it says that it can merge it, as it does for taking back a vote of mine that may hold it (`VoteQuestion.CanMerge`). Other votes do not ask who it is.
- **The permission** (`VotePermission`) is for this vote, on this pull request, at this commit: used once, gone after 60 seconds and when the app is left or locked.
- **Sent means that the answer has it**: my id, and the vote that was sent.
- **Stored before it is sent** (`UnsureChanges`): the pull request and the vote, as [a state](#the-state-of-a-work-item) is. So one without an answer is still known as that with a new token, in the next session and after a
  restart, until the pull request is read. A new token ends the wait for an answer that is out.
- One vote at a time, and none beside [auto-complete](#auto-complete). A page that is left while its vote is out is kept until it has ended. One that was confirmed and does not go any more (another token, Disconnect) is said to be not sent; Disconnect
  says of one that is out that nobody heard of it.
- **How it ended cannot be changed by who hears of it**: what listens to `SendStep.Ended` writes to the phone, which can be full, and may fail.

| Answer | Said | Then |
|---|---|---|
| A success with my vote in it | "Approved !4830." | The pull request is read again, and the lists are due |
| 400, 404, 409, 412 | Azure DevOps did not take it: it may have been closed or changed meanwhile | It is read again |
| 403; 401 or a sign-in page while the token still reads | The sheet that names Code: Read & write (`WriteRefusedSheet`) | Why, on the page |
| 429, no connection to send on, a refused token | Why, on the page | |
| The connection broke, a time-out, a 5xx, another redirect, a success without my vote | It may have been sent | It is read. Until a read that began after it has ended there is no button; when that does not show the vote, it says that it may yet arrive |

## Auto-complete

Under the same switch, with the same rules as [a vote](#a-vote-on-a-pull-request): what both do is written once (`PullRequestWrite`, `PullRequestTurn`, `PullRequestSheets`). When it can be set, what it
merges with and the words are the desktop's, in Core (`AutoCompleteRules`; [Drafts, auto-complete and the merge](pull-requests.md#drafts-auto-complete-and-the-merge)). What is the phone's own (`PullRequestAutoComplete`):

- **Set on anybody's**, as me: `autoCompleteSetBy` is always the token's person, never the author. The question and Android's own prompt say "Opened by …" when it is not mine. Never on one whose options tell Azure DevOps to pass over its policies (the desktop leaves that out of what it sends; the phone says so and sends nothing). **Cancelled wherever the desktop allows it.**
- **The body is one of two, and nothing else** (`PhoneWrites`): `autoCompleteSetBy` with a person and `completionOptions` that name a merge strategy, or `autoCompleteSetBy` with the empty GUID, alone. The options are the ones the desktop
  sends (`mergeStrategy`, `deleteSourceBranch`, `transitionWorkItems`, `mergeCommitMessage`, `squashMerge`, `autoCompleteIgnoreConfigIds`). Any other field is refused, beside them and inside the options: `status`, which would
  complete it, `targetRefName`, `title`, `description`, `isDraft`, `bypassPolicy`, `bypassReason`.
- **Setting asks who it is, always**: it merges the pull request sooner or later. Without a screen lock it is not set in the app. Cancelling merges nothing: it asks, and not who it is.
- **The question** (`AutoCompleteQuestion`) says how it is merged, what becomes of the branch and the linked work items, and what it waits for. That it merges **at once** is said only when that is certain
  (`AutoCompleteWait.AtOnce`): it merges cleanly, no vote or required reviewer holds it, and every policy in force has passed, optional ones too unless its options leave them out. When that is not known (`AutoCompleteDoubt`), as when only a required reviewer whom no policy asks for has not voted, it says that it can, and why.
- **The merge strategy** is the desktop's choice (`AutoCompleteRules.Strategy`): the pull request's own, the only one that the branch allows, or the team profile's. Else it is asked (`AutoCompleteWay`), only those that are allowed, and until then nothing can be sent. The branch and the work items go as the pull request has them, else the work items as `AutoCompleteDefaults` says; the question says which.
- **The source branch** is the person's choice only where the pull request has no completion options (`AsksBranch`): a switch, which starts at the app's usual choice, deleted, and is not remembered. Options without `deleteSourceBranch` do say it: Azure DevOps leaves out what is false, so the branch is kept and nothing is asked. No other line speaks of the branch beside the switch. Options that are there only since the question stop it.
- **What was shown is what is sent.** Both are read again after the yes. Another commit, target branch, draft, closed, set meanwhile, other options, another set of allowed strategies, or a merge that is nearer than the question said (it waited and now it can, or it could and now it is certain):
  nothing is sent. A cancel stops when it is closed, not set any more or set by somebody else, and not for new code, which must not hold up whoever stops a merge.
- **Sent means that the answer has it**: set by me with that strategy, or completed, and then the app says that it is merged; for a cancel, set by nobody.
- **One at a time, votes, auto-complete and publishing together** (`PullRequestTurn`), as a vote can merge what has auto-complete. While it is not known whether one arrived, the others are off too on that pull request. Each is stored as its own kind (`ChangeFor`).
- **A merge queue** is named only when the team profile says that auto-complete joins it, with the desktop's words (`MergeQueueNote`).

**Requests.** Setting: 2 before the question (the pull request, its policies), the same 2 after the yes, the write. Cancelling: none before it, or 1 with such a queue (its place), then 1 and the write. Then the 4 reads of the page. The answers are those of the vote's table.

## Publishing a draft

Under the same switch and the same rules (`PullRequestPublish`). When it can be done and the words are the desktop's, in Core (`PublishRules`): an open draft of my own. **There is no "Mark as draft"**: it takes every vote away, and its body is refused.

- **It asks from what is shown** (`PublishQuestion`): no read before the question, 1 after the yes, the write, then the 4 of the page.
- **With auto-complete set** it can merge: the question says so and who set it, and Android asks who it is, as for [a vote](#a-vote-on-a-pull-request). Without it, not. One that would merge past its policies is not published.
- **Read again**, it stops when it is no draft, closed, at another commit, into another branch, or has auto-complete that the question did not tell of: none then, another person's by id, or other options.
  **What stays open**: auto-complete set between that read and the write is not seen, as Azure DevOps takes no version.
- **Sent means that the answer has `isDraft` false**; one without it is not known.

**The foot of the page** is `PullRequestFoot`. My draft: Publish. Another's: no button, and who publishes it. Else at most one is filled: Set auto-complete on my own while it is not set, and Approve, the first, on another's until I have voted. Auto-complete that is set can be cancelled on all.

## The screen

- **The field** under the comments is a button that looks like one. It is not on a pull request that is completed or abandoned
  (`PullRequestRules.Closed`) nor on an item of another project, as on the desktop, **unless a text was begun there**: then it is, also under an item that
  cannot be read, and the screen says why nothing can be sent. It shows the beginning of a kept text, and whether that may have been sent (`CommentEntry`).
- **The box and the page** (`BoxText`): Avalonia says a little later that a text changed, so a page drawn in between never sets the box back.
- **Who is told**: the line under the box names everybody whom the text that is sent mentions (`MarkdownMentions.FindPeople`), pasted ones too; one whose
  name is not known is "a person the app does not know". It stands before "Send again" too.
- **`CommentScreen`** holds what the comment is on, never the text. The box stays where it is under a preview, so its cursor and place stay.
- **The preview** is the app's `MarkdownView` with [its rules](markdown.md#markdown) and **asks for nothing** but the pictures a changed comment had: any other is [from the phone](#images) or a place, and a person or
  item has a name only when the item's page knew it already.
- **The keyboard** is asked to learn nothing (`Ui.Prose`; Android's "no personalised learning"), as in the
  search: a comment has names and plans of work in it, which must not come back as a suggestion in another app. It may still
  suggest words and begin sentences with a capital, which the search does not: this is prose. A keyboard can ignore the request.

## Changing an own comment

**Edit** on an own comment opens the same screen with its text. Everything above holds, and the rules of
[the desktop's edit](pull-request-threads.md) are shared, not copied: `EditRules`, `PullRequestTexts` and `WorkItemCommentText` in Core. What is the phone's own:

- **Which** (`OwnComments`): the signed-in person's, by id and never by a name, on a work item of this project, or on an open pull request itself. One at a line of a file is not
  changed here, as none is written here. One that is not Markdown says so, with "Open in the browser". Deleting is not part of it.
- **Read by itself before there is a text to change** (`OwnCommentText`), as a list may cut it, and only once it is known who is signed in: a screen that a start brings back is the first to ask.
- **Saving** (`CommentEdit.SaveAsync`) is one tap: the text is stored, then the item's project (or that the pull request is still open) is read, then the comment, last, then the one request. With images the
  two reads come before the first upload too. When the comment says something else than the text the person saw, **nothing is sent**. The moment between that read and the request stays ([quirks.md](quirks.md)).
- **Somebody was faster** (`EditOvertaken`): both texts are there. "Use theirs" puts the other in the box and keeps the person's own beneath, to bring back until it is saved; "Replace theirs with mine" keeps
  the own one in the box. Neither sends: Save is a tap of its own and reads again. A choice counts only while its screen is open. Android's back goes from the other text to the box.
- **White space at the very end** is no change (`EditRules.SaysTheSame`): it alone cannot be saved, and the own text without it is there, not somebody else's.
- **No clear answer**: the comment is read once. It says what was sent: saved. It says the old text: that is said, and only a tap sends again. A yes without the text, or with another than was sent, is not known to be saved: it is read as well, and what was typed stays until then.
  After such a try nothing says that "nothing was saved": the earlier one may have arrived.
- **To give up what was typed**: "Remove my text" is the last on the screen whenever a text is kept (`CommentEdit.HasOwn`), also when nothing can be saved, and asks first. It sends nothing.
- **An image waits for the comment** (`CommentEdit.WhyNoImageAsync`): it can be ready before the comment was read, as after a start under the picker. It comes into the text that was read, or is refused with
  the reason when that cannot be read or changed, or is asked about. A screen that is closed before the read drops it.
- **The kept text** is one of its own for each comment (`KeptFor.Edit`), with the text it was written from (`KeptEdit.From`), so another text there is asked about after a restart too. A begun change says "Go on editing";
  one whose comment is not in the list, or whose item is closed, has a line over the comment field (`OwnComments.NotInSight`).
- **Who is told**: only people who are new in the text, and "may be". Not known is whether Azure DevOps tells anybody.
- The states are the union `EditStage`; the screen's part is `CommentView.Edit.cs`. Pretend `CommentOvertaken` changes the comment, the long text or the description right before the first save of each.

## Changing a long text of a work item

**Edit** beside a text's heading on Overview opens the same screen: description, acceptance criteria, repro steps, system info. All of [the section above](#changing-an-own-comment) holds (`CommentEdit` over
`IEditedText`; `LongText` is this one), but for what a comment does not have:

- **It has a version.** The PATCH has three operations: `test /rev` with the revision of the read right before it, the one field, and `Markdown` as its format. So nothing is overwritten, not even in the
  moment between that read and the request. A change of another field in between is no question: the newest revision is tested, and only this text is compared.
- **Only a text that Azure DevOps marks as Markdown** and that has words (`WorkItemLongText`, whose `KindOf` the desktop's form uses too). HTML, or text without a mark, says "edit it on the computer or in the
  browser": saving is for good. The format is named because it is not documented what an update without it does; it is the one the text has. An empty text has no format to keep, so it has no Edit.
- **After a no** (409, 412, or a 400 with words) the item is read once more, as it is not documented how a failed test is answered (`CommentEdit.LookAfterNoAsync`): another text there is `EditOvertaken`, the same
  text shows the server's words, or that something else of the item changed, but only when its revision is newer (`IsNewerThanSent`); else that Azure DevOps refused it.
- **Who changed it** is named only when one revision lies between two reads here and it was somebody else's. Else "It was changed meanwhile".
- **Kept** by field (`KeptFor.Field`), apart from the comments. One whose text is not shown any more has a line at the bottom of Overview (`OwnComments.TextsNotInSight`).
- After a save the item is read again, with nothing around it. Its page is outdated after that, after no clear answer and when somebody was faster, so it never keeps the old text.

## The description of a pull request

**Edit** beside "Description" on Overview, only while [Change pull requests](#a-vote-on-a-pull-request) is on. It is `CommentEdit` too (`PullRequestDescription`), and saved, kept and compared as [an own comment](#changing-an-own-comment):
it has no version, so the moment between the read and the request stays. What differs:

- **Which**: any open pull request's, whoever made it, also an empty one, as on [the desktop](pull-request-threads.md#editing-a-text).
- **Never a cut text**: it is read by the pull request's own id (`PullRequestTexts.DescriptionAsync`), as a list gives only its beginning. That read also says that it is still open.
- **At most 4,000 characters** (`EditRules.MaxDescription`), counted as they are sent: a person as an id, and an image not yet uploaded with the length its address will have (`ImageAddress`). A longer text is said and not sent.
- **Turned off** with a change begun: it is hidden, stays on the phone, and shows again when it is on.

## Suggesting while typing

`@` suggests people, `#` work items and `!` pull requests, by the rules and classes of the desktop (`Shared/Mentions/` in Core,
[Actions](actions.md#actions)); `MentionLookup.Items` is what turns `#` and `!` on.

- **Where it opens**: at the start or after white space or an opening bracket, outside code, and for `#` and `!` only with a letter or a digit next: never `# `,
  `##`, `![` or the end of a sentence. Typing on closes it when nothing matches.
- **Who**: the item's own people (`PullRequestMentionSources`; on a work item who has it, then who commented, `WorkItemMentionSources`), then the team,
  read at the first `@` and once in a run. Not the whole organisation. What could not be read is asked for again at the next `@`, never at a letter, nor before
  the time is over that Azure DevOps asks to wait (`TeamMembers`).
- **What** (`HeldItems`): only what the app holds, so typing asks for nothing: the items around this one, My work, the sprints that were read, the open pages. Never the item
  itself, another project's, or a pull request that is known to be closed. **Search all work items** is a row, and only its tap asks, with [the search](android.md#what-a-screen-reads)'s
  request, in a `SearchPage` of the comment's own. One that failed keeps the row. A number that is not held stays as it is typed.
- **A chosen person is that person or nobody.** The box has `@Name`, Azure DevOps gets `@<GUID>` (`CommentPage.Sent`, which the preview shows too). Kept with the text, in
  one record, are where the name begins, the id and the name (`KeptPerson`); when it is read, a place that has not exactly that name is plain text. A keyboard replaces whole words
  without saying what it did, so a change is placed by the caret after it (`MentionDraft.Update`), when the text around it agrees and no two people chosen have one name;
  else a name that may have been touched is text. An undo is known by its key alone.
- **The list** (`SuggestionList`) stands between the box and the keyboard and takes the place of the line and the button, so a finger that misses a row sends nothing. It
  never takes the focus. A row is read whole by a screen reader, and how many there are is said (`CommentPage.Offered`). What arrives
  later than the letter goes under the rows that are there, and a row that says the same stays the same control: a finger may be on it. A picture is asked for once while it is open (`PicturesOnce`).
  On a screen lower than `Sizes.Short` (on its side over a keyboard) all above the box is hidden while the list is open. Back closes the keyboard (Android's own), then the list, then the screen.
- A half-typed word of the keyboard is in the box already, so it is matched, and replaced whole.

## Images

A comment on a **work item**, and a long text of it, can have images. A comment on a **pull request**, new or changed, and its description can while [Change pull requests](#a-vote-on-a-pull-request) is on, because its file needs Code: Read & write; turned off, one that was added and not sent waits, and its cross still removes it. One that is in Azure DevOps already goes on: its comment is then only a text, so it is sent with the switch off too. The rules are those of
[Images in texts](images.md#what-must-stay-true), by the same classes of Core. What is the phone's own:

- **Choosing** is Android's picker (`MainActivity.ChooseImage`): the app gets that one image, sees no other and needs no permission. There is no camera. The picker is another
  app, so the answer waits for the lock (`PhoneApp.ChooseImage`), and goes nowhere when the comment was closed meanwhile.
- **Reading it** (`ImageRead`) can take long, as a photo may be only in the cloud. "Making the image ready" is there from the picker's OK, and until it is done the comment cannot be sent. Cancel leaves the text as it
  was; after 60 seconds it ends with words. Another one that is chosen meanwhile comes after it.
- **Making it ready** (`PreparePhoto`): first what is in the file about itself goes, the place and the camera ([what goes](images.md#what-is-taken-out-of-a-file)). Then one whose **shorter** side is over 1,920 px is made smaller
  (a photo becomes 2,560 x 1,920, a long screenshot stays readable), and one that is stored lying is turned (Android does not turn a PNG, so the app does), by Android's decoder, which makes it smaller while it reads (`PhotoScaler`: a photo of 50 megapixels is never whole
  in memory). What that gives is checked and cleaned again. The row says "made smaller" when it has fewer pixels.
- **HEIC and AVIF**, which a text cannot hold, are decoded by the phone and saved as a JPEG: nothing of the file itself goes on.
- **Its size**: a file of up to 60 MB is read, and what is sent is at most 20 MB. A larger one is saved anew, as a JPEG when nothing in it can be seen through. One that moves, is still too large or cannot be read is refused in words.
- **Stored before it is in the text** (`KeptTexts.StoreImage`), so a full phone is said when it is added, and leaving the app has no image to write.
- **It leaves the list** by its own cross or with the comment, never because the text is empty: a text without words keeps its images, and each says that it is not in the text.
- **The text** gets `![name](name.png)` on a line of its own at the cursor. The picker gives a photo's number for its name, so it is called `image-1`. Its row says its size and what becomes of it, and its cross takes both out. An undo of a keyboard brings back
  the line only, and then the screen says that no picture shows there.
- **The preview** shows it from the phone (`CommentPictures`); any other picture is a place, and nothing is asked for. The one exception are the pictures
  that a comment had when it was read to be changed: they are read as in the discussion, from the organisation's own host only. An address that was typed or pasted stays a place.
- **Sending** (`CommentPage.UploadImagesAsync`): one tap sends the images that the text shows, one after the other, and then the text. Each is a write of its own with its own permit. The guard asks of
  the bytes themselves: one of the four formats, at most 20 MB, already without anything about itself (`ImageMetadata.Remove` changes nothing), and a name that ends as what it is.
- **On a pull request the name is the address**: each try gets twelve random characters of its own (`ImageAddress.NewFileName`, the desktop's), so it cannot take another file's place. The guard refuses a name without them.
- **Never twice.** One counts as there only with the organisation's own address for exactly this file (`AttachmentAddress`). That is stored at once, so neither the next try nor the next start sends it again, also when the comment
  itself did not go. "It may have been sent" is said of the comment alone, and an upload never makes it so.
- **The first that does not go through ends it**: nothing more is sent, and text and images stay. Before an upload it is stored that the answer is not known, so an app that is stopped in between says that.

- **A send that was begun goes on after a lock** or while the app is left, as long as Android lets it run: the person tapped Comment before that. It ends as any other, and the lock covers how.

| Answer to an upload | Its row says | Then |
|---|---|---|
| An address of this file | "in Azure DevOps already" | The next image, or the text |
| A success without one | "Uploaded, but it cannot be shown in the text" | It has to be removed first |
| Refused, or no connection | "Not uploaded", and why under "Not sent" | The next try sends it |
| No clear answer | "No clear answer, so it may not be uploaded" | The next try sends it, and can leave a copy that no text shows |

They are kept as [the text](#kept-texts) is, each in an encrypted file of its own in `comments-images` (`KeptImageFiles`), since the text is written again at every change. They go when they are sent or removed. All of them together
take at most 50 MB.

## Kept texts

`KeptTexts` keeps what was begun, one text for each item (an approval has one for each answer, a change of a [comment](#changing-an-own-comment) or a [long text](#changing-a-long-text-of-a-work-item) one of its own) with [the people chosen in it](#suggesting-while-typing), until it is sent, or emptied and without images.

- One file, `comments`, in `NoBackupFilesDir`, encrypted as the token is (`EncryptedFile`) with two keys of its own (`devopsdeck-comments-a`, `-b`).
- Written 2 seconds after a change, at once when the app is left, and **before a comment is sent**, with the mark that it may have been: when Android
  stops the app in between, the next start does not take it for one that was not sent. When that cannot be written, nothing is sent.
- It belongs to the organisation, person and project. A new token or [project](android-projects.md) keeps it; another person's token
  removes it. **Disconnect**, and a start without a connection, delete it. **Remember the lists off**: in memory only.
- A file that cannot be read just now (the phone is locked) is never written over. One whose key is gone is given up.
  Android does not always tell the two apart, and until it is read no comment is sent: the box that says so has "Remove the stored texts", and only that tap gives them up.

## The permissions

**Work Items: Read & write** (for a comment, its images and its change, for a state and for a long text), **Pull Request Threads: Read & write** and **Pipeline Resources: Use** (for an answer to an approval) (`WriteScopes`), all optional: without them everything else works.
**Code: Read & write**, which lets the token push, is named only while [Change pull requests](#a-vote-on-a-pull-request) is on, with a warning, and is used for the vote, auto-complete, the description and images on a pull request alone. Never Build: Read & execute, which would let it start any pipeline. The token step and Settings name them. The app cannot see whether a
token has them and never says so; it learns it when a write is refused, and forgets it again.

**What it rests on.** Documented (REST 7.1 and 7.2, read 2026-12-24): `vso.work_write` for a comment on a work item, an image for it, its state and its fields, `vso.threads_full` for a new
thread, `vso.code_write` for a vote, auto-complete, a description and an image on a pull request. For an approval two scopes are named, and not whether one is enough ([quirks.md](quirks.md)). **Never tried on a real Azure DevOps**, nor with a token that has only these. That includes what Azure DevOps answers when the test of `/rev` fails ([quirks.md](quirks.md)).
