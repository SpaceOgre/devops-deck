# The action pipeline

How every write to Azure DevOps is confirmed, sent and reported, and how a detail pane binds its actions to its selection.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. Every `--action` name it mentions is also in the [arguments table](running-and-screenshots.md#fixture-mode-and-app-arguments).

## Plain words and technical details

**Every confirm dialog says in plain
words everything that will happen** (what, where, and every choice that is not a default), and **shows the exact request
while Show technical details is on** (Settings › General › Advanced, off by default; the palette's "Show technical
details" / "Hide technical details"; `AppSettings.ShowTechnicalDetails`, for the app, not per connection). A new action's
review checks the plain words with the setting off.

- **Under the title**, whatever the setting: `ActionRequest.Subject` (a form's `ActionForm.ShownSubject`, null when its
  title already says it), and `SubjectCode` in monospace above it (a line comment's line). Then the warning, the
  consequence, a form's facts and choices, and the message box. While the app works with several projects, a line under the
  subject [names the action's](projects.md#items-links-and-writes).
- **The technical block** is the requests only (method, address, content type, body; a local action's names of what it
  deletes, such as the token's key name). `ConfirmDialog` builds it only while it shows (`Details` is
  `ActionPipeline.PendingRequestText`, null otherwise, drawn through `DetailsTemplate`), so with the setting off nothing
  of it is in the visual tree. A dialog open while the setting changes follows it (`ActionPipeline.ShowTechnicalDetails`,
  which `AppServices.Settings` keeps in step).
- **The setting changes what is shown, never what is sent or whether the app asks.** `PendingDetails` is the request
  whatever the setting, and the dry run gate compares it. The log never holds it.
- **So a fact a user needs to decide may not be only in the request.** Put it in the title, the subject, the consequence,
  a warning or a form's facts, and write no words that only make sense beside the request ("the request below", "the
  address names it", "without previewRun").
- `ConfirmDialogPlainWordsTests` builds every action's dialog with the setting off and fails for an action that is not in
  it.

## Actions

Every desktop write to Azure DevOps goes through `Shared/Actions/ActionPipeline` (`AppServices.Actions`), one at a time
([phone](android-writing.md#the-send-step)):

- A slice builds an `ActionRequest`: a title (a question), what it is about (`Subject`), one sentence on the
  consequence, the exact details that will be sent (method, URL and body), the confirm button's text, `IsDestructive` (a
  danger button) and the `Send` delegate. `Refresh` is a callback run after success;
  whether it asks first (`RequiresConfirmation`) follows its kind alone (see **Kind** below). Build it with
  `ActionRequest.ForWrite(title, consequence, request, subject, confirm, send)`, whose details are `{METHOD} {uri}`, the
  content type when not JSON and the body. The request comes from `WriteRequest.Json(http, method, path, body, type)`
  (with the query, version and content type the client uses when they are not the usual ones), or
  `WriteRequest.WithoutBody`; a work item's JSON Patch from `WorkItemPatch.Request`, an order from
  `ReorderBacklogStory.Request`, a run from `RunPipelineRules.Request`. What it is about is the snapshot's `About`;
  `ActionRequest.ForWrites(...)` with a list of `WriteRequest`s for an action that sends several (each shown in
  order; Rerun failed jobs sends one per stage);
  or `ActionRequest.OpenInBrowser(what, page, url, launcher.OpenAsync)`. Bodies come from the client's own builders
  (`GitClient.VoteBody`, `AutoCompleteBody`, `WorkItemsClient.StatePatch`, `BuildClient.CancelBody`,
  `RetryStageBody`), so the technical block shows what is sent. A `Send` that fails part-way throws `ActionFailedException`
  with a message naming what was sent and what was not, and `PartWay = true`: only then does the log say "failed
  part-way:" (earlier requests of the action were already sent); without it
  the log says "failed:" (`LogSafetyTests`).
  A dialog for something done on this computer alone (Disconnect, Clear stored lists, discarding a plan) is
  `ActionRequest.ForLocalChoice(...)`. `Offer` (`ActionOffer`) adds a button that neither confirms nor cancels. What removes the token or a team profile sets `StartsOnCancel` (the keyboard's place).
  `ActionRequest.Copy(what, text, successMessage, copy)` is Copy id / Copy link: no confirmation, "Copying…", then the
  toast.
- **Facts** (`ActionRequest.Facts`): a small table under the consequence. A warning stays a warning.
- **Plain words and technical details**: see [the section above](#plain-words-and-technical-details).
- **Kind**: every request is `ActionKind.Confirmed` (the default: the dialog, nothing sent before Confirm),
  `ActionKind.Local` (sends nothing to Azure DevOps: `ActionRequest.Copy` and `OpenInBrowser`, run at once) or
  `ActionKind.Direct` (a write sent at once; see [Direct actions](#direct-actions)). The kind is set only by those
  builders (`Kind` has a private init, so no `with` changes it), and `RequiresConfirmation` is `Kind == Confirmed`: there
  is no other switch that skips the dialog. The pipeline is the one place that checks a request against the rules
  (`RunAsync` throws `ArgumentException`); an `ActionDescriptor` states the kind too, and `BoundActions` also refuses a
  request whose kind differs from its descriptor's.
- **A question** (`ActionRequest.ForQuestion`, `IsQuestion`): a dialog whose Confirm is only an answer the caller goes on from ("… is in
  your plan. Which counts?"). Nothing is sent, so there is no notice, no write is recorded, and the log says "answered".
- **Message field**: `ActionRequest.ForWriteWithMessage(...)` takes the same arguments as `ForWriteWithComment` but
  the text is the message itself (a reply, a new comment): required (`ActionComment.IsRequired`: Confirm is disabled
  while it is blank, `ActionPipeline.CanConfirm`) and multi-line (`IsMultiline`: the dialog is `Size.Dialog.Wide`, the
  box grows between `Size.MessageBox.Min` and `Max` and then scrolls, Enter is a new line, Ctrl+Enter confirms).
- **Preview**: a message dialog has Write and Preview tabs (a `TabBar` beside the label). Preview shows the typed
  message through `MarkdownView` in the box's place, within the box's size limits, and scrolls past them; with nothing
  typed it says "Nothing to preview." (muted). Ctrl+Shift+P switches (free everywhere: no page, the palette or a text
  box uses it, and it is the Markdown preview key of common editors); Ctrl+Enter sends and Esc cancels in both; the
  keyboard stays in the dialog (the Preview tab takes the focus, the box takes it back in Write). The preview shows
  [added images](images.md) from this computer, no other
  (a placeholder: typing an address must not fetch it from any host)
  and opens no link; `#123` and `!123` stay text, and a person mention (`@<GUID>`) shows the person when the page already
  knows them (`ActionComment.PreviewMentions`, `ActionPipeline.PreviewMentions`; never read while typing), else
  `@unknown user`. The state is the pipeline's, with no Avalonia type: `ActionPipeline.CanPreview`
  (a message), `IsPreviewing` (Write whenever a dialog opens), `TogglePreview()`, `IsPreviewEmpty` and
  `PreviewMarkdown` (the text only while previewing, so typing in Write renders nothing unseen); `ConfirmDialog`
  shows it (`CanPreview`, `IsPreviewing`, `Preview`, pseudo-class `:previewing`). `--action preview` switches it.
- **Mentions while typing @, # or !**: a message takes them when its request has a `MentionLookup`
  (`ActionRequest.WithMentions`: who is signed in, the groups of people, and the `Items` for `#` and `!`).
  What is offered: [Suggesting](pull-request-threads.md#suggesting-while-typing). The model is in
  `Shared/Mentions/` of Core: `MentionSyntax` (where the list opens: at the start of the text or after
  white space or `([{<`, never inside a word, only where the preview's parser would show a mention, so never in
  code), `MentionSuggestions` (rows, selection, search),
  `MentionFilter` (order) and `MentionDraft`, which keeps the chosen people as ranges of the typed text. The box shows
  `@Name`, and a line under it names who is mentioned ("Mentions Robin Sample", `PendingMentionsText`);
  `ActionPipeline.SentComment` is what the technical block shows and what is sent: each mention as `@<GUID>` (the request's
  JSON writes the angle brackets as `\u003C` and `\u003E`), everything else as typed, so a name typed by hand stays
  text.
- **A wrong mention is public, so in doubt a name is sent as text** (`MentionDraft`). A mention edited inside, glued
  after a word, followed straight by a letter or a digit, or placed where `MarkdownMentions.FindPeople` (the parser the
  preview renders with) does not show it (code, also inside a quote or a list, a link's text, a comment) is sent as the
  name and loses its tint. Undo, redo, cut, copy and paste keep mentions, except that undo and redo restore none for a
  text that has had different mentions (the same name picked for two people, or once typed by hand). `Expect` tells the
  model where the next change happens and `Settle` forgets that after a key that changed nothing; a change with no key
  to go by (the box's context menu) keeps only the mentions it cannot have touched however it is read, and none where
  that text has had others. A new way to edit the box must tell the model.
- **Keys of the list**: Up and Down move (they stop at the ends), Enter (on a selected row) and Tab insert, Esc closes the list only and
  it stays closed for that `@`, Ctrl+Enter still sends, Backspace (or Ctrl+Backspace) right after a mention removes it
  whole. With the caret inside the word all of it is replaced. The list closes when the focus or a click
  leaves the box. `Shared/Actions/MentionInput` takes these in the tunnel phase, above the box and the dialog. Esc is the
  exception: a window's key binding runs before the key reaches any control, so it binds
  `ActionPipeline.EscapeCommand` (closes the list, else cancels), not `CancelCommand`. While an input method composes
  (`PreeditText`), the list is left alone and Esc cancels nothing (`ActionPipeline.ViewTakesEscape`, also for an open list).
- **Drawing**: `MentionList` sits on a `Canvas` over the dialog in `ActionOverlay` (in the window, so screenshots show
  it), under the `@` or above it (`MentionPlacement`), at most `Size.MentionList.Rows` high, then it scrolls (eight
  rows). `TextHighlights` tints the chosen mentions over the box from its text layout; the box itself is a plain
  `TextBox`. `--action`: `mention-suggest`, `mention-pick`, `mention-search`. A form's boxes join with
  `MentionBox.Mentions` and `ActionForm.Typing`.
- **Comment field**: `ActionRequest.ForWriteWithComment(title, consequence, comment => WriteRequest, subject, confirm,
  label, placeholder, send)` adds an optional text box to the dialog (`ActionRequest.Comment`: label, placeholder, the
  details for a comment, and a `Send` that receives it). The pipeline keeps the typed text (`ActionPipeline.Comment`,
  emptied when a dialog opens) and the request follows it as typed (`PendingDetails`, shown as `PendingRequestText`). In the box Enter does not
  confirm and Esc cancels. `ActionRequest.Warning` shows a warning box under the title (the newer-run warning).
  `ReportSuccess` and `ReportFailure` show a result toast for something done without a dialog (a profile applied at
  once, an import left unsaved).
- **Height**: a dialog is never taller than the window less `Inset.Dialog` (96 px above, 24 below), at any window size.
  Its title (with a warning) stays at the top and its buttons (with a typed name and the ready line) at the bottom; the
  middle, from the consequence text through the choices, the check and the message to the requests, scrolls
  (`ConfirmDialog.BodyPart`) and opens at its first line; the technical block, while it shows, scrolls on its own past
  `Size.DialogDetails.Max`, in every dialog. The title, what it is about and a warning stay at the top. `TallDialogTests` checks the title, the first line and the buttons inside
  the window for the Backlog move, Deploy to production and twelve requests, at 900 px and at `Size.Window.MinHeight`.
- `RunAsync` shows it in the window's `ConfirmDialog` (`ActionOverlay`, focus on the confirm button, an edit's in its box, unless `StartsOnCancel`, Esc cancels),
  sends on Confirm, reports success or the `AdoApiException`'s safe message in a toast, and refreshes. Any other
  exception is reported by its type only. It never throws.
- The contract holds no Avalonia types: tests call `RunAsync`, then `Confirm()` or `Cancel()`; for an action started
  elsewhere, `WhenConfirmingAsync()` and `LastRun`.
- An action that needs who is signed in asks `UserIdAsync(connection)` or `SignedInUserAsync(connection)`: null when
  Azure DevOps cannot say, already reported ("Could not read who you are signed in as, so nothing was sent.").
- A slice lists its actions once as `ActionDescriptor`s (`PullRequestActions`, `WorkItemActions`, `PipelineActions`,
  `ApprovalActions`): the `--action` and `StartAction` name, the palette title, the button label and the shortcut;
  `ActionButton` shows one with its key hint and tooltip.
- **On the selection** (`Shared/Actions/BoundActions`): a detail view model owns one
  `BoundActions<TSubject>(pipeline, () => Selected?.Snapshot, connection: () => _lists.Connection)`
  ([why](projects.md#items-links-and-writes)), each action added once:
  `Add(descriptor, check, create)`, where `check` is the action's typed `Check` (null: always applies, as Open in
  browser) and `create` builds its `ActionRequest` for the subject, or, async, gives null after reporting why (the
  signed-in user could not be read): nothing is sent then. Extra arguments go in the lambdas (`pr =>
  VotePullRequest.Check(pr, vote)`, one entry per vote; the settings, the launcher); a `create` that takes more from
  the selection than the subject (the row, for its refresh) takes it before its first await. `Add` gives a
  `BoundAction`: `Action` (the descriptor), `Command` (cannot execute while the action does not apply, checks again
  when it runs), `CanRun`, `UnavailableReason` (null when it applies or nothing is selected) and `Availability`, all
  worked out from the selection when read. The view model keeps it as a property (`ApproveAction`) and the view
  binds `<c:ActionButton For="{Binding ApproveAction}" />` (descriptor and command in one compiled binding) and
  `{Binding ApproveAction.UnavailableReason}` for a reason line; a pane's combined reason (the pull request pane's
  auto-complete line, the run pane's Cancel-or-Rerun line) is a view model property over the entries.
  `StartAction(name)` is `BoundActions.Start` (false when unknown or not applicable) and the view model calls
  `BoundActions.Refresh()` when the selection or its data changes. A button whose wording follows the subject
  (Rerun failed jobs or Retry stage, `RerunFailedJobs.Describe`) binds `Command` and `Action` apart. The static action
  classes keep their typed `Check` and `Create` (no interface or base class: their arguments differ). Disconnect on
  Settings has no selection and stays a plain command.
- An action that does not apply is disabled with its reason (`ActionAvailability`), never hidden or refused
  after the click. One file per action (`VotePullRequest.cs`), with a `Check` and a `Create`.
- **Two-phase actions** (`ActionForm`, `ActionRequest.ForForm(title, consequence, form, confirm)`; Deploy and Redeploy,
  Run new ([Run new](pipelines.md#run-new)), Set auto-complete when it asks, and Roll back without the dry run): choices, an optional check (`DryRunAsync`, the dialog's
  button `CheckCommand`), then the send. The slice's form derives from `ActionForm` and its view is
  registered with `AddView`; `ConfirmDialog` draws the rest (`Form`, the check
  row, `NoCheckNote`, the typed name, `ReadyText`). The rules live in `ActionForm`, so every form has them: the request
  shown (`Details`) is the one the current choices send; with a dry run, `IsReady` only after it accepted exactly that
  request (`DryRunState`: not checked, checking, passed, refused, changed); a choice changed after it (`ChoicesChanged`)
  disables Confirm again, and so does a send whose outcome is unknown (the form calls `RequireDryRunAgain`); a refused or
  failed dry run sends nothing else. `ActionNotSentException` stops a check or send. `SendAsync` throws `ActionFailedException`
  ("Nothing was sent: …") when not ready, whoever calls it. A form may make the dialog a danger one (`IsDestructive`), add
  a warning, ask for a name typed exactly (`RequiredName`; the pipeline's `TypedName`, `IsTypedName`: ordinal, ends
  trimmed, reset when a dialog opens), and turn off Enter on the confirm button (`ConfirmsOnEnter`, the dialog's
  `PrimaryTakesEnter`: Space and a click still confirm). A request without a form has the same two guards
  (`ActionRequest.ConfirmsOnEnter`, `RequiredName` with `RequiredNameOf`: what the name is of), for a rerun or an approval
  that deploys; the keyboard then starts in the name box, and only a confirmed request may have them. The pipeline's `CanConfirm` adds `IsReady` and the name; its
  `Pending…` properties follow the form; the toast takes the form's `SuccessMessage` and `FollowUp` (a button on the toast,
  `RunFollowUp`). `--action check` and `type-name:<text>` act on an open form, any other name goes to the form's `Fill`.

- **A review step** (a form with `ReviewText`; New user story): the dialog has two steps. The first shows only the
  fields, with `ReviewText` as the confirm button (`Review()` runs the dry run; `ChoicesTitle` names another step;
  `ITableForm` is wider); the second shows `ReviewTitle`,
  `ReviewConsequence`, what the form draws while `IsReviewing`, the check, the requests, **Back** (`Back()`, nothing
  typed is lost; it has the focus, so Enter never sends) and `ConfirmWord`. In the first step Enter in a one-line field
  and Ctrl+Enter review; in the second Ctrl+Enter does nothing unless the confirm button has the focus. Esc and Cancel close it in both (the slice keeps what was typed), unless a list is open or `TakesEscape`.

- **An unsent draft** (`Shared/Actions/IUnsentDraft`, listed in `AppServices.Drafts`): changes a view collects and sends
  later with one confirmed action (the Sprints page's [Plan view](work-items-sprints.md#plan-view),
  [Edit](edit-work-item.md)). It is never sent by a
  close; closing the app, Disconnect and a project switch ask first, and an action on an item it holds asks which counts.
  A request may name its cancel button (`ActionRequest.CancelText`, `ActionForm.CancelText`).

Every write also names its token scope in `WriteScopes`, which Settings › Connection reads
([What is kept of a write](platform.md#what-is-kept-of-a-write)).

## Drafts and offers

- **Save as draft** (`ActionRequest.WithDraft`): a pull request comment's dialog can keep the message on this computer
  (Ctrl+S), and a send that fails keeps it by itself ([Draft comments](draft-comments.md#writing-one)).
- **An offer with a heading** (`ActionOffer.Heading`, `Line`): the offer's button stands in a box that says what to know first.

## A form that asks again

A send that did not go through and that the person can put right in the same dialog sets `ActionForm.AsksAgain` before it
fails: the dialog opens again as it was left, and the form says why in its `Warning`. It never sends by itself, and the
button means what it says (a new tag whose branch moved, or whose message was refused: [Creating a tag](tags.md)). A form
whose scope follows the choices names it in `ActionForm.ScopeKey`.

## Direct actions

The confirm is for what matters (destructive, or not easily undone), not for every
write. A write may be **direct** (`ActionKind.Direct`) only when the same person undoes it in one step: no run started or
cancelled, no merge, no vote, nothing whose way back the app cannot send. What a write sets off by itself on Azure DevOps'
side (a notification it sent, a history entry, a field its rules set) stays after Undo; the table below says what each
Undo cannot restore. Everything else stays confirmed (deploys, approvals, runs, Re-queue, votes, auto-complete, draft,
reply and new comment), and every write still goes through the pipeline: the request built by the client's builder, logged
by its fixed name only, a failure reported in words.

- **The list**: `DirectActions.Names`, compiled in (the table below). `restore-assignee` and `move-to-state` have no
  descriptor: they name Undo of Assign to me, and a move to a state the palette or `state:<name>` names. `ForDirectWrite` throws for a name not in it, and the pipeline refuses a
  direct request whose `Name` is not in it (also one renamed with `with`), so a new direct action is a change to that one
  list, made in review. `DirectActionsTests` checks the list, every direct `ActionDescriptor` (by reflection) and every
  `ForDirectWrite` call in `src/` (a scan of the source) against one expected set.
- **Build**: `ActionRequest.ForDirectWrite(name, what, request, subject, send, undo)`: `name` is required
  and is all the log says of it (never `what`, which names a person); `what` is the toast ("Liked Ivo Sample's comment
  (!4821)."); the details are the request as `ForWrite` shows it (no dialog shows them, but they are what is sent); `undo`
  builds the opposite action, itself direct, from the data as it is when Undo is pressed. The pipeline refuses a direct
  request without an undo, with a message field or a form, and any other request with an undo.
- **Result**: on success the toast says `what` with an **Undo** button (`ActionFollowUp.IsUndo`), which runs the undo
  through the pipeline (its own toast then has Undo again). The palette lists it first, as "Undo: <the toast's text>"
  (`ActionPipeline.PendingUndo`), so it is reached by keyboard. A failure shows as for any action, without Undo.
  **Already done** (the send throws `ActionAlreadyDoneException`: Like on a comment already liked) says so in its own
  words, refreshes, and offers no Undo, since there is nothing of this action to undo.
- **How long Undo lasts** (a [discarded draft's](draft-comments.md#writing-one) stays longer): until the toast is dismissed, the next action's result replaces it, or the connection or
  profile changes (`ActionPipeline.ForgetUndo`, from the window's connection change). An Undo still held after that (a
  palette entry built before) is refused with "Undo is no longer possible: the connection or profile changed since."
  A request may also say why its Undo may no longer be sent (`ActionRequest.UndoBlocked`, asked when Undo is pressed;
  the undo's own request keeps it): a reason refuses it with "Undo is not sent: " and that reason, and nothing is sent.
  A pull request's direct writes set it to the pull request as last read then, so one completed or abandoned since
  refuses ([Pull requests](pull-requests.md#abandoned-pull-requests)).
- **A change on this computer only** (hiding a run on My work) sends nothing and is no action: it applies at once and
  reports through `ActionPipeline.ReportLocal(message, undo)`, which gives the same toast and palette "Undo: …" and is
  forgotten with the others (`ForgetUndo`).
- **One at a time**: no action is started while another is open or being sent, and it is said in one place: the
  pipeline's `ReportBusy` ("Finish the open action first: nothing was sent."), from `RunAsync` when it refuses, from
  `BoundActions.Start` when the action's own command is still running or another action is, and from `RunUndo`. The
  notice keeps the earlier notice's Undo (nothing ran, so its way back is still offered; the palette lists it again).
  The dialog and what is typed in it stay. A like says it in its own words before asking the pipeline.
- **Undo, by button or palette**: `ActionPipeline.RunUndo(undo)` (the toast's `RunFollowUp`, and the palette's "Undo:
  …", which holds the Undo it listed and names it by `ActionFollowUp.Done`, the notice's text when it was done).
- **Not sent**: what is sent is only ever what the dialog showed. A send that reads something just before and finds the
  request shown is no longer the one to send throws `ActionNotSentException` before sending anything: the notice says
  why and what to do instead, the log says "not sent", the outcome is `ActionOutcome.NotSent` and the data is read again.
  Never a different request in its place. Used by Flag's add when I have become a reviewer since the list was read
  ("You are a reviewer of !4851 now, so nothing was sent: press Flag again to flag it."; the next Flag is direct).
- **Did it arrive?** `AdoApiException.WriteMayHaveArrived` is the one answer to "may this failed write still have been
  carried out": no for a 4xx (429 included) and for a sign-in page (203, or HTML), yes for everything else (a 408 timeout too). An action asks it before it
  says "nothing was sent", never a status code of its own. `WriteWasAccepted` is the narrower "it was carried out, only
  its answer could not be read" (a 2xx that is no sign-in page). `ActionFailedException.ReadAgain` makes the pipeline run the
  action's refresh after such a failure.
- **Sent, but no way back**: a send that throws `ActionDoneWithoutUndoException` was sent and accepted, but its answer
  does not let the app offer Undo; the notice says why in its words, the data is read again, no Undo. Used when a work
  item update's answer has no revision (missing reads as 0: Undo would always fail as "changed since";
  `WorkItemUndo.NewRevision`), when a thread status change's answer says another status than the one sent, and when a
  flag's answer does not carry the flag sent (`FlagPullRequest`).
- **Thread status Undo** cannot test what the server holds (a thread has no revision to test), so it is narrowed where
  the app can tell: no Undo when the answer contradicts the status sent; Undo refused before anything is sent when the
  threads read since show a third status (neither what the action left nor what Undo sets: someone changed it); a read
  showing the earlier status again is no reason to refuse (Undo then sets what is there; the fixtures, which never
  change, read so). A change someone made after the last read is not seen, and Undo sets the earlier status over it;
  the help topic says so.
- **Make priority reads first**: the label add answers the same whether the label was new or already there, so
  `MakePriority` reads the pull request's labels (one GET) just before the add; a label already there (someone added it
  since the list was read) is left alone, said as already done, with no Undo (which would remove their label).
- **A batch** (several tags ticked in one list): `ActionPipeline.RunEachAsync` runs each request as its own action, one
  after another and shows one notice with each message on its own line and an Undo per
  action that offers one (`ActionResult.FollowUp` with the label "Undo <tag>", the rest in `MoreUndos`). What is not sent
  is named ("Not sent: …"): a cancelled create, and all that are left when another action is open, the connection or
  profile changed, or a send failed on the connection itself (`ActionResult.ConnectionFailed`: no answer, the sign-in).
  After a change of connection or profile no Undo is offered. Running one keeps the others offered, the first always as
  `FollowUp`, and a way back keeps the tag's name; and the palette lists each (`ActionPipeline.PendingUndos`).
- **The direct actions** (keys kept as they were: each acts on the selected item only, shows the toast with Undo, and is
  undone in one step; T stops at a completed or removed state, which asks first; Make and Remove priority have no key):

  | Name | Key | Sends | Undo sends | Undo cannot restore |
  |---|---|---|---|---|
  | `like-comment`, `remove-like` | the thumb | `POST` / `DELETE …/comments/{id}/likes` | the other one | the like's notification to the author, if their settings send one |
  | `add-reaction`, `remove-reaction` (`add-reaction:<comment>:<kind>`, `remove-reaction:<comment>:<kind>`) | a chip under a work item's comment, the face's box | `PUT` / `DELETE {project}/_apis/wit/workItems/{id}/comments/{commentId}/reactions/{type}`, no body (see [Reactions](reactions.md#reactions-on-a-comment)) | the other one | a notification, if Azure DevOps sends one on a reaction (not documented; unverified) |
  | `resolve-thread`, `reactivate-thread` | E, Shift+E | `PATCH …/threads/{id}` `{"status":2}` / `{"status":1}` | the same `PATCH` with the status it had (active or pending; resolved, won't fix, closed or by design) | the system comment Azure DevOps adds on a status change, the thread's last-updated time, a policy evaluation (comment resolution) already run |
  | `assign-to-me` (Undo: `restore-assignee`) | M | `PATCH _apis/wit/workitems/{id}`: `test /rev`, `add /fields/System.AssignedTo` my sign-in name | `test /rev` (the revision the answer gave), `add` the earlier assignee's sign-in name, or `remove` when nobody had it | the revisions in the item's history, the notifications Azure DevOps sent (to the earlier assignee, followers), a board column or field a rule set on assignment |
  | `next-state`, `move-to-state` (`state:<name>`) | T | `PATCH _apis/wit/workitems/{id}`: `test /rev`, `add /fields/System.State` | `test /rev` (the answer's), `add` the earlier state | the reason (`System.Reason`), the dates and people the process rules set or clear (Activated, Resolved, State Change Date), the board column, history and notifications; the process may refuse the move back (the toast then says so) |
  | `add-tag`, `remove-tag` (`add-tag:<tag>`, `remove-tag:<tag>`) | the picker (Shift+T), a chip's × | a pull request: `POST …/pullRequests/{id}/labels` `{"name":…}` / `DELETE …/labels/{id or name}` after reading its labels; a work item: the item's `System.Tags` and revision read, then `PATCH` `test /rev`, `add` (or `remove`) `/fields/System.Tags`, read and tried once more if the revision moved | the other one, for that tag only (the other tags stay as they are then) | history entries, notifications, what the merge queue or a rule did in between; a removed tag comes back last in the list |
  | `move-to-sprint` (`move-to-sprint:<sprint name or backlog>`) | S, the pane's "Move to sprint…" (a picker) | `PATCH _apis/wit/workitems/{id}`: `test /rev`, `add /fields/System.IterationPath`, only for a requirement-level item with no open child (with open children it asks first: one PATCH per item, the story last, no Undo; see [Move to sprint](work-items-sprints.md#move-to-sprint)) | `test /rev` (the answer's), `add` the earlier iteration path | the story's order and board column in the sprint it reached, history and notifications |
  | `move-up`, `move-down`, `move-top`, `move-bottom` (Undo: `restore-order`) | Alt+Up / Down / Home / End, or a drag | `PATCH {team}/_apis/work/workitemsorder` (a sprint: `…/work/iterations/{id}/workitemsorder`): the item between its new neighbours (see [Rearranging the backlog](work-items-sprints.md#rearranging-the-backlog); [on every level](backlog-levels.md#rearrange)). The first place of an item that has none is confirmed instead | the same `PATCH` with the neighbours it had | the order field's old number (only the place), history entries |
  | `make-priority`, `remove-priority` | none | `POST …/labels` `{"name":…}` / `DELETE …/labels/{id or name}` | the other one (the `DELETE` by the id the add answered with) | what the queue did with the label in between (a run it started or reordered), the label's history on the pull request |
  | `flag`, `remove-flag` | G, Shift+G | `PATCH …/pullRequests/{id}/reviewers/{me}` `{"isFlagged":true}` / `{"isFlagged":false}` (only the flag: never the vote, `isRequired` or `hasDeclined`) | the other one | a notification, if Azure DevOps sends one on a flag (not documented; unverified) |

- **Help**: the topic `Features/Help/Topics/sent-at-once.md` lists the direct actions, their Undo and what it cannot take
  back, for the person using the app; a change to `DirectActions.Names` changes it in the same pull request.
- **Asked first after all**: a descriptor of kind Direct may still build a confirmed request when no way back is known
  (`BoundActions` refuses only a direct request from a confirmed descriptor). That is a move to a completed or removed
  state (`ChangeWorkItemState.AsksFirst`) or to a state whose category the app does not know (only
  proposed, in-progress and resolved are direct), a move from a state the type's states do not name, Assign
  to me on an item that has an assignee whose sign-in name was not read (a cached item from before it was kept, or an
  identity without one; "nobody" is decided on the identity's presence, `WorkItemSnapshot.IsAssigned`, never on its
  display name), a thread whose status Azure DevOps did not say, and Flag on a pull request I do not review (it adds me
  as an optional reviewer with the flag set, `PUT …/reviewers/{me}`
  `{"vote":0,"isFlagged":true}`, after reading the reviewers once: when I have become a reviewer since, nothing is sent,
  see **Not sent**; Remove flag afterwards clears only the flag). Undo back to a completed or
  removed state asks too.
- **When Azure DevOps refuses the way back** (a work item's rules refuse the move back, someone changed the item since,
  the label or thread is gone), Undo fails like any action: the toast says so in words and offers no further Undo.
- **`--action`**: outside fixture mode an `--action` naming a direct action (also `state:<name>`) is refused with a line on stderr
  (`AppArguments.RefusedAction`), so an `--action` never sends a write without Confirm to a real organisation. A second
  start hands nothing of `--action` to a running instance (the single-instance message is only `show` or a toast click).

`create-tag` is **not** direct: a tag that does not exist yet asks first (`TagNames.CreateTitle` and
`CreateConsequence`), because it appears for everyone in the project and Undo could not delete it at once.

## A new action

The one list for every slice; a slice's guide says only what is its own.

1. Its file, one per action (`VotePullRequest.cs`), with a `Check` (why it does not apply, in words) and a `Create`
   (`ActionRequest.ForWrite`, or another builder above). The dialog's words say everything that will happen with the technical
   details off.
2. Its `ActionDescriptor` in the slice's list (`PullRequestActions`, `WorkItemActions`, `PipelineActions`, `ApprovalActions`): the palette and
   `--action` read it there.
3. Its `BoundAction` in the detail view model or the part that owns it: one `Add` line and a property.
4. Its key in the slice's keyboard class and in the [key table](shell-and-panes.md#pane-focus-and-keys); never one the
   router keeps, nor one its own kind already has.
5. An `ActionButton For` in the detail view. One that does not apply is disabled with its reason, not hidden.
6. Its token scope in `WriteScopes`; and when it can start or approve a run, its row and guards in [Every way to
   production](ways-to-deploy.md#every-way-to-production).
7. A fixture answer for its write, and a test of its text and its request. A failure that is put in words says whether the
   write may have arrived (`AdoApiException.WriteMayHaveArrived`).
8. Direct, only when it meets [the rule](#direct-actions) and is in `DirectActions.Names`.
