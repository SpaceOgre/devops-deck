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
- **Every change is on disk before the call returns**: a temporary file, flushed, then renamed over the old one. When the
  disk refuses, the dialog stays open with the text and says why (`DraftsNotSavedException`).
- A file that cannot be read is renamed (`…unreadable-<time>.json`) and said, never written over. One with a higher
  `DraftsFile.CurrentVersion` is left alone, and nothing is saved then. Raise the number for a change that an older version
  would read wrong.
- The log has no text, file name or title of a draft.

## Writing one

`ActionRequest.WithDraft` gives a message dialog "Save as draft" (Ctrl+S, `ActionPipeline.Drafting`): New comment, Reply
and Comment on line. Saving is local: no request, no confirm. **A comment sent directly that fails becomes a draft by
itself**: refused, with the reason; without a clear answer, as one that may have arrived.

`DraftRow` is one draft as a card (`DraftCard`), the same object in every place: under its line in the diff, in its thread
(`ThreadRow.Drafts`), else above the threads on the Comments tab with `DraftsBanner`. The tab says "3 drafts" after its
count (a pencil and the number in a narrow pane) and the list's row has a pencil with the number (`DraftMarks`).
`PullRequestDrafts` (`PullRequestComments.Drafts`) owns them for the pull request shown. Drafts are not threads: no count
of unresolved comments, notification or order of threads knows them.

- Edit opens the dialog, which then can only save. Discard is done at once with Undo; Discard all asks.
- A vote and Set auto-complete name the drafts in their dialog (`PullRequestDrafts.Naming`) and never publish them.
- A completed or abandoned pull request keeps its drafts, to copy or discard.

## Where a line is now

A draft on lines keeps the iteration and the lines' text (`DraftLines`). `DraftRules.Place` says where they are, from what
the diff has already read:

| What is known | It says | Published |
|---|---|---|
| The latest iteration is the one it was written on | line 42 | there |
| A newer one is read and has the text exactly once | its line there | there, with the newer iteration |
| A newer one is read without the text | "This line changed in a newer push" | only on the file ("Publish on the file instead") |
| Not read, or the text is there several times | line 42 as of iteration 3 | on the iteration it was written on |

The number alone is never taken for the same line. A reply whose thread is gone can become a new comment.

## Publishing

`PublishDrafts` (`publish-drafts`) always asks, with every text whole and where it goes, and a tick for each when there are
several. It sends the same three requests as writing directly; there is no new kind. `PublishDraftsForm` sends one
after another, in the order shown:

1. The draft must still be as the dialog showed it. `ConnectionDrafts.BeginSending` marks it as being sent, **on disk,
   before the request goes out**; when that fails, nothing is sent.
2. Taken: the draft is deleted. Refused: a draft again, with the reason. The others go on only when the refusal is about
   that comment alone (`PublishDrafts.IsItsOwn`), not on 401, 403, 429 or without a network.
3. **No clear answer**: `CommentDraftState.Unknown`, and the rest is not sent. A mark found on disk at the start (the app
   closed in between) reads as the same.

For an unknown one the threads are read once and compared (`DraftRules.Arrived`: my comment, the same text and place, not
older than the sending). The card says what was found. **The app never sends it again**: the user removes it, or says
"Keep as draft", which only makes it publishable again. The client does not repeat these POSTs after a 503 either
([errors](platform.md#errors)); after a 429, which was not processed, it does.

Requests: none for saving, showing or discarding; one per comment published; one read of the threads while a draft is
unknown and not yet compared.

`--action`: `save-draft` in an open comment dialog, `publish-drafts` and `show-drafts` on a pull request with drafts.

## Not verified

The REST API documents no draft of a comment, and the web keeps its own in the browser, so these drafts are the app's alone.
Assumed, and not checked on a real organisation: a thread with `threadContext.filePath` and no positions is a comment on
the file; one created on an earlier iteration is tracked to the latest; a text comes back as it was sent but for line ends,
which is how one without a clear answer is found again.

## What must change together

- **What is stored**: `CommentDraft`, `DraftsFile`, `CommentDraftStoreTests`, the help topic `what-is-stored.md`.
- **How a sending ends**: `PublishDraftsForm`, `ConnectionDrafts`, `ActionRequest.WithDraft`, `PullRequestDraftsTests`.
- **The cards**: `DraftRow`, `DraftCard`, `DraftsBanner`, `PublishDraftsView`, `DraftsWindowTests`.
