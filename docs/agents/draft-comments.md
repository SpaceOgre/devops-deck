# Draft comments guide

Comments on a pull request that are written now and published later. The root [AGENTS.md](../../AGENTS.md) rules apply:
read it first. The threads beside them: [pull-request-threads.md](pull-request-threads.md); in a diff:
[diff-viewer.md](diff-viewer.md#comments-in-the-diff); the dialog and the sending: [actions.md](actions.md#actions).

Two things must never happen: **a text is lost**, or **a comment is sent twice or without the user's confirmation**. Every
rule here follows from them.

## The store

`Shared/Drafts/`: `CommentDraftStore` (`AppServices.CommentDrafts`) gives one `ConnectionDrafts` per organisation, which is
one file in `drafts` in the data folder (`AppPaths.DraftsDirectory`), beside `snapshots.db` and never in it: **Clear
stored lists keeps it, Disconnect deletes it** and says before how many drafts go. Changing project keeps them.

- A `CommentDraft` belongs to a repository id and a pull request id; the project's name is only information, as a project
  can be renamed. It keeps its kind (`CommentDraftKind`), text, chosen mentions, thread or lines, and when it was saved.
- A draft has the id of who wrote it (`AuthorId`), and **only that person sees it**: shown, counted, marked and published
  (`IsFor`). With another person's token theirs stay in the file and come back with them; Disconnect counts and deletes
  everyone's. One kept while it was not known who is signed in shows, and is published only after it is saved again.
- **Every change is on disk before the call returns**: a temporary file, flushed, then renamed over the old one. When the
  disk refuses, the dialog stays open with the text and says why (`DraftsNotSavedException`).
- A file that cannot be read is renamed (`…unreadable-<time>.json`) and said, never written over. One with a higher
  `DraftsFile.CurrentVersion` is left alone, and nothing is saved then. Raise the number for a change that an older version
  would read wrong.
- The log has no text, file name or title of a draft.

## Writing one

`ActionRequest.WithDraft` gives a message dialog "Save as draft" (Ctrl+S, `ActionPipeline.Drafting`): New comment, Reply
and Comment on line. Saving is local: no request, no confirm. **A comment sent directly that fails becomes a draft by
itself**: refused, with the reason; without a clear answer, as one that may have arrived. A draft holds no images yet: Save as
draft says so, and a refused comment with images [comes back in its dialog](images.md#sending) instead.

`DraftRow` is one draft as a card (`DraftCard`), the same object in every place: under its line in the diff, in its thread
(`ThreadRow.Drafts`), else above the threads on the Comments tab with `DraftsBanner`. The tab says "3 drafts" after its
count (a pencil and the number in a narrow pane) and the list's row has a pencil with the number (`DraftMarks`), on Pull requests, My work and
Merge queue.
`PullRequestDrafts` (`PullRequestComments.Drafts`) owns them for the pull request shown. Drafts are not threads: no count
of unresolved comments, notification or order of threads knows them.

- Edit opens the dialog, which then can only save. Discard is done at once with Undo, the draft's only copy. So that Undo stays
  (`ActionPipeline.Kept`): after the pane is closed, beside other results and other discards (each named by its first words),
  after a failed try and a change of project or profile, until the draft is back, the notice is dismissed or Disconnect
  deleted the drafts. Discard all asks, and has none. Both are off while drafts on that pull request are published (`ConnectionDrafts.IsPublishing`), as
  the result would take the place of Undo.
- A vote and Set auto-complete name the drafts in their dialog (`PullRequestDrafts.Naming`) and never publish them.
- A completed or abandoned pull request keeps its drafts, to copy or discard.

## Where a line is now

A draft on lines keeps the iteration and the lines' text (`DraftLines`). `DraftRules.Place` says where they are, from what
the diff has already read:

| What is known | It says | Published |
|---|---|---|
| The latest iteration is the one it was written on | line 42 | there |
| A newer one is read, and both it and the one written on have the text exactly once (`DraftLines.IsUnique`) | its line there | there, with the newer iteration |
| A newer one is read without the text | "This line changed in a newer push" | only on the file ("Publish on the file instead") |
| Not read, or the text is or was there several times | line 42 as of iteration 3 | on the iteration it was written on |

The number alone is never taken for the same line, and of two lines alike the one left may be the other. A reply whose
thread is gone can become a new comment; one to a resolved thread says that it leaves it resolved.

## Publishing

`PublishDrafts` (`publish-drafts`) always asks, with every text whole and where it goes, and a tick for each when there are
several. It sends the same three requests as writing directly; there is no new kind. `PublishDraftsForm` sends one
after another, in the order shown:

0. The threads are read once, before the first: what is there already can then never be taken for what is sent now. When
   they cannot be read, nothing is sent (so without a network a draft stays a draft).
1. The draft must still be as the dialog showed it; one discarded or changed meanwhile is skipped alone. `ConnectionDrafts.BeginSending` marks it as being sent, **on disk,
   before the request goes out**; when that fails, nothing is sent.
2. Taken: the draft is deleted. Refused: a draft again, with the reason. The others go on only when the refusal is about
   that comment alone (`PublishDrafts.IsItsOwn`), not on 401, 403, 429 or without a network.
3. **No clear answer**: `CommentDraftState.Unknown`, and the rest is not sent. A mark found on disk at the start (the app
   closed in between) reads as the same.

The banner names the unknown one before any refused one.

An unknown one is looked for in the threads at once, and again in **every later read of them** (`DraftChecks.Settle`): a
comment can arrive after its answer was given up. `DraftRules.Judge` compares my comments with the same text at the same
place (thread; or file, side and line), leaving out those known to be others (`DraftSend.NotThis`: there before the
sending, or what another draft became):

| Found | The card |
|---|---|
| One, that can be nothing else: written within `ClockSlack` of the sending, all others known (`KnowsOthers`), no other draft sent without a clear answer like it | It arrived; "Remove the draft" |
| Some, but it may be another, or the text was changed since | says so, with when it was written; the user decides |
| None | not among the comments read at that time; the user decides |

A comment sent directly was not preceded by a read, so it is never said to have arrived, only that one like it is there.
**The app never sends it again**: "Keep as draft" reads the threads first, and changes nothing when the comment is there now
or they cannot be read. Every sending that may have arrived
stays with the draft (`CommentDraft.Sends`) with the text it had, through edits, later refusals and later unclear answers,
until the comment is found or the draft is discarded: publishing looks for all of them before it sends. The client does not
repeat these POSTs after a 503 either ([errors](platform.md#errors)); after a 429, which was not processed, it does.

Requests: none for saving, showing or discarding; one read of the threads per Publish and one request per comment; one read
of the threads for an unknown draft not yet compared, and one for Keep as draft.

`--action`: `save-draft` in an open comment dialog, `publish-drafts` and `show-drafts` on a pull request with drafts.

## Not verified

The REST API documents no draft of a comment, and the web keeps its own in the browser, so these drafts are the app's alone.
Assumed, and not checked on a real organisation: a thread with `threadContext.filePath` and no positions is a comment on
the file; one created on an earlier iteration is tracked to the latest; a text comes back as it was sent but for line ends,
which is how one without a clear answer is found again.

## What must change together

- **What is stored**: `CommentDraft`, `DraftsFile`, `CommentDraftStoreTests`, the help topic `what-is-stored.md`.
- **How a sending ends**: `PublishDraftsForm`, `DraftRules.Judge`, `DraftChecks`, `ConnectionDrafts`, `ActionRequest.WithDraft`, `PullRequestDraftsTests`.
- **The cards**: `DraftRow`, `DraftCard`, `DraftsBanner`, `PublishDraftsView`, `DraftsWindowTests`.
