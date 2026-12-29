# Pull request threads guide

The Comments tab: which threads show and in which order, their actions, likes, mentions, and what is suggested
while typing. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. The page and the rest of the pane:
[pull-requests.md](pull-requests.md). The same threads between a diff's lines:
[diff-viewer.md](diff-viewer.md#comments-in-the-diff).

`PullRequestComments` (`PullRequestDetailViewModel.Comments`) holds the rows, the selected thread and its actions;
`ThreadRow` is one thread. There is **one list and one selected thread per pull request**, shared by the Comments tab,
the Files tab's counts and the diff.

## Which threads show

- `PullRequestRules.IsShown`: a thread that is not deleted, not written by Azure DevOps itself (a
  `CodeReviewThreadType` property, or a first comment of type system), with a comment left. The row's count, the pane
  and the diff use this one rule.
- Unresolved is active or pending. The resolved ones (fixed, won't fix, closed, by design, no status) are a folded
  group.
- **Order** (`ThreadOrder`): by each thread's **latest activity** (`PullRequestThread.LastActivity`), so a thread that
  just got a reply counts as new; newest first unless the user chose otherwise. The choice is one for every pull
  request (`settings.json`, `comments.order`), and every open pane follows it. An unknown value in the file reads
  newest first and the rest of the file is kept. The selected thread stays selected through a switch.
- Within a thread the comments read oldest first. The order does not touch the diff (by line), threads on an earlier
  version and notifications (by id).
- A long thread shows its first comment, how many are folded, and its last two (`ThreadRow.CollapseAbove`,
  `ThreadRow.LastShown`).

## Steady on reload

- Rows are kept by thread id and comments by comment id (`ThreadRow.Update`, `KeyedListDiffer`), so a refresh or a
  write builds only what changed: an unchanged comment keeps its `MarkdownView`. Building 150 of them pauses the
  window for up to a second.
- When threads move, the thread under the cursor, else the first in view, **stays where it is on screen**
  (`PullRequestComments.ThreadsReordering`, `PullRequestComments.ThreadsReordered`). It is held for that one layout
  pass and then let go, so an image loading or the reader's own scrolling is never pulled back.
- An open reply dialog and its draft are never touched. "Loading the comments…" shows only while no thread is shown
  yet.
- The first answer is untracked; once the files are read the threads are read again tracked to the latest iteration,
  and an untracked answer never replaces a tracked one ([Comments in the diff](diff-viewer.md#comments-in-the-diff)).

## Thread actions

Their subject is the selected thread (`ThreadSubject`, a `BoundActions<ThreadSubject>` of its own): the first
unresolved one when they load.

- **New comment**, **Reply** and **Comment on line** ask with a message field ([Actions](actions.md#actions)). A reply
  to a resolved thread leaves it resolved, and the dialog says so. Each can be kept as a [draft](draft-comments.md).
- **Resolve** and **Reactivate** are [direct](actions.md#direct-actions) (one builder for both and their Undo,
  `ThreadStatusChange`). Undo sets the exact status the thread had; one with no known status asks first.
- **What is sent at once acts only on a thread in view.** From a tab that does not show the selected thread, the key
  only shows the Comments tab, and the next press acts. In an open diff it acts only on a thread that diff shows. The
  palette's entry names the thread, so it acts from any tab (`PullRequestComments.StartNamedThreadAction`).
- Won't fix, Closed and By design are not offered: they count as resolved too, and the browser has them.

## Editing a text

Your own comments (threads, replies, comments on lines, a work item's discussion) and a pull request's description are
changed in the message dialog (`PullRequestEditing`, `WorkItemCommentEditing`; the dialog's part is `ActionPipeline.Editing`,
a `DialogEdit`, over the request's `MessageEdit`). Nobody's text is overwritten or cut:

- **Whose**: a comment by the signed-in person's id (`PullRequestTexts.IsMine`), never by a name; none while that id
  is not known, and only `commentType` `text`, not deleted. The description of any active pull request. A closed one offers
  neither, and before a comment is sent the pull request is read too: closed meanwhile, nothing is sent (our choice;
  whether Azure DevOps would take it is not documented). A work item's comment that is not marked as Markdown has a pencil
  that looks off; it still takes the focus, and its name and a press say why. The pencil waits for the pointer or the focus,
  as an unliked comment's thumb does.
- **A dialog never opens over something else**: the read before it ends when the selection, the page, the tab beside or the
  connection changed. With the text still shown, but something typed in the window, another tab of the pane, the palette or a
  dialog begun, a notice offers "Open". One text at a time is read; another pencil says so.
- **The whole text is read by its own request before the dialog opens**, never taken from a list (which cuts a
  description at 400 characters), and **read again right before the send**. `EditRules.Compare` sends only over the text the
  edit began with; line endings alone are no difference, and those there are written. Another text: nothing is sent, no image
  is uploaded, and the dialog comes back with both. "Use theirs" puts it in the box as typing would, so Ctrl+Z brings yours
  back. "Replace theirs with mine" merges nothing: theirs goes away, which the technical details show. Save is its own press
  and compares again. People only their text mentions are read by one identities request, for their names.
- **Sent once** (`AdoHttp.PatchOverReadAsync`), also after a 429: once its wait is over, what was read is old. Without a clear
  answer the text is read: it is there (saved), it is as before, somebody else's is there, or it is not known. The app never
  sends it again by itself. An answer with another text than was sent (but for white space at the ends) is said. White space at the very end is no change (`EditRules.SaysTheSame`).
- **What was typed is never lost**: every failure opens the same dialog with it. A changed text whose dialog is closed, by
  Esc too, is kept in memory with its own images until the app closes; the notice has Discard, and the next Edit begins with
  it. An emptied box keeps the text from before. One without an Edit any more has Copy, again when the pane next reads it.
- **A kept text has the text there that it was written from** (`DialogEdit.Kept.From`). A decision about somebody else's text
  counts only while its dialog is open: after it the same conflict is asked again. "Use theirs" keeps what was typed before
  it, also under what is typed on theirs.
- **An image's line without its image is not sent**: a file name that is not in the list and was in no text read there turns
  Save off. An image not uploaded yet counts with the length its address will have (`ImageTarget.AddressLength`).
- A list read again while the box is open changes nothing in it. When it shows another text (or none), the text's own read
  says what is so (`DialogEdit.Listed`).
- **After a description is saved** every row of the pull request hears of it (`SavedDescriptions`), until a read that began
  later brings another one. Every read, by id too, has a number taken before it began (`ReadMarks`); an older one never
  brings an old text back.
- **Untouched parts go back to the character**: a mention shown as `@Name` as its `@<id>`, line endings by
  `TextChanges.WithEndingsOf`. An unchanged or empty text is not sent, nor a description over 4,000 characters.
- The dialog names only people new in the text, who "may be notified".

| Text | Read | Write |
|---|---|---|
| A comment | `GET …/pullRequests/{id}/threads/{thread}/comments/{comment}` (7.1), and before the send the description's read first | `PATCH` the same, `{"content": …}` |
| The description | `GET {project}/_apis/git/pullrequests/{id}` (7.1) | `PATCH …/repositories/{repository}/pullRequests/{id}`, `{"description": …}` |
| A work item's comment | `GET {project}/_apis/wit/workItems/{id}/comments/{comment}` (7.2-preview.4) | `PATCH` the same with `format=markdown`, `{"text": …}`; the project is checked before the last read |

**Not verified on a real organisation.** Documented are the requests, their scopes and the limit of 4,000. Not documented:
who may change whose text (the app offers only your own comments; a refusal is shown, and the text stays), whether an edit
notifies the people it mentions, and any version to send along. So a change made in the moment between the last read and the
write is overwritten, and nothing the app can do tells. Assumed: a pull request without a description leaves it out of the answer (read as
empty), and the `PATCH` changes nothing else of it, auto-complete included.

## Likes

When a like can be given and what a refusal says are `CommentLikeRules` in Core, shared with [the phone](#likes-on-the-phone).

`usersLiked` comes with the threads. `CommentBlock` shows the thumb and count, on the Comments tab and in the diff
alike.

- A comment without likes shows the thumb only under the pointer or the focus. **While hidden it takes no pointer**,
  so a tap there does not like it.
- Like and Remove like are direct. The comment changes as soon as Azure DevOps accepts
  (`PullRequestComments.ApplyLike`), then the threads are read again. No key: the cursor is on threads, not comments.
- **Not offered while the signed-in user's id is unknown**: the app could not tell whose like it is, and Undo could
  remove someone's.
- 409 (already liked, or not liked) says so and offers no Undo. Every other refusal is in the app's words
  (`CommentLikeRules.Words`), never the server's. No answer, or one that does not refuse, is "not known whether it was sent"; a
  success that cannot be read counts as sent.
- The likers are named by display name; a blank one is "someone", never a sign-in name or id.

### Likes on the phone

A thumb on every comment of a pull request, on the Comments tab and where a file shows it (`ThreadCard`, `CommentLikes`). One tap likes, the next takes it back: **no question, no prompt, no toast for a success**, and not behind [Change pull requests](android-writing.md#a-vote-on-a-pull-request), as it needs what a comment needs. When it can be done and the words are the ones above, in Core (`CommentLikeRules`). What is the phone's own:

- **A count and no thumb** on a completed or abandoned pull request and while it is not known who is signed in. A deleted or system comment has neither. A refusal does not take the thumbs away, as it does not take an own comment's Edit away.
- **What is shown changes when Azure DevOps has accepted it**, then the threads are read again, in one request. A second tap on the same comment does nothing meanwhile; another comment's like waits its turn.
- **A read that began before an accepted like does not undo it**, also on a page that was left and opened again (`CommentLikes` keeps what was taken).
- **Only the thumb is drawn again** (`LikeSlot`). A card stays while its thread says the same but for the likes (`PullRequestPage.CardOf`), on every read, so an opened part, a selected text and a screen reader's place stay.
- **409 is "already so"**: the thumb becomes what was asked for, with no error.
- **Without a clear answer** nothing is shown as done, and the next tap after a read that failed only reads, one read at a time, and says that it is still not known. Nothing is sent twice by itself. This is kept in memory only, as a restart reads the pull request anew.
- It goes from the page's connection and project, also when another was chosen meanwhile, and switching project waits for it as for any write.

| Answer | Said | Then |
|---|---|---|
| A success, or 409 | Nothing | The threads are read again |
| 404 | The desktop's words | The threads are read again |
| 403; 401 or a sign-in page while the token still reads | The sheet that names Pull Request Threads | |
| 429, no connection to send on, a refused token | Why | |
| The connection broke, a time-out, a 5xx, another redirect | It is not known whether it was sent | The threads are read again |

**Requests**: 2 for a like or its end (the write, the threads). It goes through [the send step](android-writing.md#the-send-step); neither write has a body.

## Mentions

`#4102` (work item), `!4817` (pull request) and `@<guid>` (person) in the description and comments show as chips once
known; the syntax rule is [Markdown](markdown.md#markdown)'s. `PullRequestMentions` is the pane's `IMarkdownMentions`.
Before that, and when it cannot be read, the text stays as written.

- A mentioned work item is read in the linked ones' batch. A pull request costs nothing when a list holds it, else one
  read each, at most `PullRequestMentions.MaxPullRequestReads` per selection.
- **People** are first matched, by id, to those the pull request already carries: author, reviewers, commenters, each
  thread's `identities`, the signed-in user, then those read earlier on this connection. The rest are read in **one**
  call on the identity service, [one of the token's exceptions](platform.md#azure-devops-client), once per id for the
  connection's life (`ActiveConnection.IdentityNames`). An id not returned, or whose read failed, is `@unknown user`,
  never the raw id in the line; a failed read is logged, not shown.
- The preview of a comment knows the same people and reads nothing while typing.

## Suggesting while typing

In a comment on a pull request (new, reply, on a line, a draft) or a work item, and in a work item's [long texts](edit-work-item.md#mentions), `@` suggests people, `#` work items and `!`
pull requests, in one list (the field's part: [Actions](actions.md#actions)).

**People.** `PullRequestMentionSources.For` and `WorkItemMentionSources` give the groups, each an `IMentionSource`:

1. **The item's own people**, from what is loaded: author, reviewers, then the threads' authors and
   `identities`; on a work item who has it, then who commented.
2. **The connection's team**: one page of 500, read the first time `@` is typed and once per connection
   (`ActiveConnection.TeamMembers`), never at start. A refusal is not asked again until the connection changes;
   another failure is asked again at the next `@`, never at a letter. Either leaves group 1 working and shows one muted line.

- The whole organisation is not a group, on purpose: it would widen what the token is used for on the identity
  service, a decision for the review.
- Each person is listed once, in the first group that has them, the signed-in user last. Only an id that is a GUID is
  offered. Groups and service accounts are offered only as reviewers.
- Rows with the same name show the sign-in name instead of why the person is offered (`ActiveConnection.SignInNames`).

**Work items and pull requests** (`SuggestedItems`, an `IMentionItems`; on [the phone](android-writing.md#suggesting-while-typing)
`HeldItems`):

- **Typing asks Azure DevOps for nothing.** Offered is what the app holds now, by number or words: first what is near the item
  (a pull request's work items; a work item's parent, children, mentioned items and linked open pull requests), then the lists that are
  running (My work, the sprints, the backlog; Mine and All active), then the latest 20 of each kind that a pane showed on this
  connection (`ShownItems`, in memory only). At most `MentionSuggestions.MostHeld` rows.
- **Never offered**: the item itself, another project's item, a pull request known to be closed, or that a list had and has no more
  (`LetGoPullRequests`: the pane that showed it may still say active).
- **"Search all work items for …"** is the last row, and only choosing it asks: one search with the palette's request
  (`SearchWorkItems`). It is never selected by itself, so Enter in a text that matches nothing is a new line. What it finds goes
  under the rows that are there; one that failed says so and keeps the row.
- **A number that is only begun links nothing unseen**: after a mark alone, or a number no held item has exactly, no row is selected. Enter is a
  new line then, Down selects the first row, Tab takes it.
- Chosen, it is `#4101` or `!4821` with a space after it, plain text that Azure DevOps reads as a mention. A number that is not held stays as typed.

## What must change together

- **A thread**: `PullRequestRules.IsShown` and `Threads`, `PullRequestThread`, `ThreadComment`, `ThreadRow`, the
  view's `ThreadTemplate`, `PullRequestConversationTests`; its actions `ThreadActionsTests`; its order
  `ThreadOrderTests` and `ThreadOrderViewTests`.
- **Mentions**: `MarkdownMentions` and `MentionsExtension` (the syntax), `PullRequestMentions`, the pane's loads
  `WorkItems`, `MentionedPullRequests` and `MentionedPeople`, `CommentRendering`, `MentionChip`,
  `MentionsAndTagsTests`. People by id also: `IdentitiesClient`, the address and its check in `AdoOrganization`,
  `AdoHttpIdentitiesTests`, `IdentityNamesTests`.
- **Suggesting**: `PullRequestMentionSources`, `WorkItemMentionSources`, `SuggestedItems`, `SuggestedPullRequests`, `ShownItems`, `MentionSources`, `Shared/Mentions/` (Core), `MentionInput` and `MentionList` in
  `Shared/Actions/`, the four message actions (`WithMentions`), `CoreClient.ListTeamMembersAsync`,
  `PullRequestMentionsTests`, `CommentSuggestionsTests` and the `Mention*Tests`.
- **Editing**: `PullRequestTexts`, `WorkItemCommentText` and `Shared/Edits/` (Core), `MessageEdit`, `DialogEdit`, `EditConflictView`,
  the three `Edit…` actions, `PullRequestEditingTests`, `WorkItemCommentEditingTests`, `EditTextWindowTests`; an own comment
  of !4821 or 4101 in the fixtures also has a file of its own, which says the same.
- Fixtures: !4821's `threads-4821.json` has a thread of every status, a deleted and a system one, likes, every kind of
  mention and a build service's coverage comment; !4833 the long thread.
