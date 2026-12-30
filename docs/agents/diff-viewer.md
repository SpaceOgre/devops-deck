# Diff viewer guide

The Files tab, its tree, a file's diff with the comments in it, the changes since my last review, and one commit's
changes. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. The page and the rest of the pane:
[pull-requests.md](pull-requests.md). A thread's own rules: [pull-request-threads.md](pull-request-threads.md).

## The parts

| Part | Where |
|---|---|
| A diff and its files, with every action both the Files tab and a commit have | `DiffFiles`; `FilesTabFiles` and `OpenCommitFiles` say only what differs |
| One file's diff: rows, cursor, find, word, marks | `FileDiffViewModel`, `DiffFind`, `FileDiffView` |
| The model without a UI: text, Myers, hunks, layout | `Shared/Design/Diff/` in Core (`DiffText`, `MyersDiff`, `FileDiff`, `DiffLayout`) |
| The control that draws it | `DiffView`, `DiffMarkStrip` |
| Reading both sides | `LoadFileDiff`, `GitClient.GetBlobAsync`, `GitClient.GetItemContentAsync`, `AdoHttp.GetBytesAsync` |
| Threads between the lines | `DiffThreads` (Core), `DiffThreadLayout`, `DiffThreadAnchor`, `AddPullRequestLineComment` |
| The tree | `FileTree`, `FileTreeViewModel`, `FileTreeLayout`, `FileTreeView`, `FileViewedMarks` |

**A new action of a file or a diff goes in `DiffFiles`**, not in the pane. `DiffActionTableTests` holds what every one
answers and changes in each of the five places a diff or its files can be.

The diff and the control are ours, on purpose. A trial of DiffPlex with AvaloniaEdit cost 6 to 14 MB of exe, kept
memory after a long file, and its colour themes failed AA on diff backgrounds.

## Opening and closing

- A diff opens **inside the Files tab**, under a compact header with the tabs still above it. It is the same view
  on home, in a side tab and in a narrow window.
- **Esc**, the back button or another tab closes it. The Files key and tab do nothing while it is open. A side effect
  to keep: opening a diff makes an automatic selection the user's own, so a refresh that moves the row does not give
  way to the first one.
- **A refresh never closes it**: the pull request is compared by id, also when the row is made again in another group.
  Until the new row has read its files, a file is read at, and a comment placed on, the versions of the files shown.
- **Full-page diff** (Z; a pull request file's only) gives the open diff the window. The same tree and diff stay
  attached, so nothing of their state is lost. **The other panes are then not there to reach**: the palette lists no
  command for them, and whatever opens or needs one ends the full page first (`PaneFocus.IsExpanded`,
  `PaneFocus.EndExpansion`). A refresh that moves the pull request to another group keeps it; it ends when nothing is
  selected any more.

## Reading a file

- **Compared**: the latest iteration's file against its base, as the web's "All changes". Each side is read by blob
  id, else by path at a commit (a rename's old side at its old path). An added file has no old side, a deleted one no
  new side. Nothing is read for a file not opened.
- `AdoHttp.GetBytesAsync` goes through the same `SendAsync` as every read, so to the organisation's own host only.
  Unlike a text read, a body that starts with `<` is not a sign-in page, since a file may be HTML. An object id must
  be 40 hex digits, or it is refused before a request.
- **Limits, each with a line that says why nothing is shown**: 1 MB a side (`LoadFileDiff.MaxBytes`, by the declared
  length or while streaming), `LoadFileDiff.MaxLines`, a binary file (a NUL in the first 8,000 bytes). Colours stop
  earlier (`LoadFileDiff.MaxColouredLines`).
- **Text** (`DiffText.Read`): a byte order mark decides, else valid UTF-8, else Latin-1 with a note. Lines are
  compared without their endings: a file whose only change is its line endings says that and shows no line as changed.
  A change of encoding is said too.
- Decoding, diff and colours run off the UI thread. The last `FileDiffViewModel.MaxKept` files are kept; another pull
  request or a refresh of the files forgets them.

## How the diff is drawn

- **Only the rows in view are laid out and drawn**, so 20,000 lines cost what the visible ones cost. Anything that
  walks every row on scroll, key or pointer breaks that. The matching word, the find places and the marks are worked
  out once per word or query and mode, never per frame.
- Words that differ are marked inside a changed pair, unless less than a third of the line is shared
  (`FileDiff.MinSharedForWords`).
- **Lines do not wrap**: wrapped code makes side by side rows uneven and moves the threads' anchors. A bar scrolls the
  code and keeps the numbers in place.
- **Side by side** needs `FileDiffViewModel.SideBySideMinWidth`; a narrower pane shows unified, says so, and keeps the
  saved choice.
- **Whole file** shows every line in both modes and reads nothing. The mode and Whole file are saved at once
  (`DiffSettings`) and apply to a commit's diff too.
- **Copy** takes the lines as written, one side, without numbers and marks. With nothing selected Ctrl+C copies the
  selection's id, as everywhere.
- A place's fill goes under the selection's shading and its outline over it; `TokenContrastTests` checks each on every
  row background.

## Moving, finding and the matching word

- j/k move the **line cursor** (the pane's link cursor while a diff is open, so no new router key); a folded region is
  a stop and Enter opens it. F7 changes, F8 files; from the Files tab F8 opens the first. O opens the file in the
  browser.
- **The matching word** (`WordMatch`, `DiffMatches.OfWord`): a click in an identifier marks its other places in both
  sides, the folded lines too: whole words, case counted, at least two characters. A click on a line number picks no
  word. The job log has none: its lines are another control, and sharing would mean a second copy of the hit testing.
- **Find** (`DiffFind`, the job log's `FindBox`): the whole file, both sides, in the order drawn. **No key in the find
  row reaches a single-key action** but Ctrl+B. A region that typing lands in closes again on the next letter, unless
  the user settles there. On the page Ctrl+F finds in the diff only while the keys are in the pane and a diff is
  shown; else it filters the list. Another file keeps the box and searches again.
- Both count from the caret's line and column, so a second place on the clicked line comes next. Past
  `TextSearch.MaxMatches` the count says so.
- **Marks beside the scroll bar** (`DiffMarks.Of`): changes, threads, the word and the places, a folded one at its
  gap's row. A click goes to the nearest within a few pixels and opens its region.

## Comments in the diff

- **Threads are drawn by the control in a band under their row, not as rows.** Rows keep one height, so a row's top is
  arithmetic (`DiffView.Annotations`). The body is the Comments tab's `ThreadBody` template. A control is kept by its
  content's reference, so a reload that keeps the `ThreadRow`s keeps their Markdown. All of a file's threads are
  built: 40 pause the window for 0.3 s, and building only those in view would need heights that are not known yet.
- **Which answer**: once the files are read, the threads are read again with `$iteration` = the latest, once per
  iteration (`PullRequestComments.TrackThreads`), and that answer is used everywhere. Reading the iterations at
  selection instead would cost a request for every row passed with j/k. `$baseIteration` is not sent: no iteration
  number names the common commit.
- **Where a thread goes** (`DiffThreads.Classify`, in Core since the phone app follows the same rules; `DiffThreadLayout.Place`
  puts them in the rows), in this order:
  1. no line: on the file, at the top; another path (a rename's old name): "On an earlier version of this file", at
     the top;
  2. **tracked** (`trackingCriteria` with an iteration): the line `threadContext` names, whatever iterations the
     criteria name;
  3. untracked, on the left side of another base than ours: earlier version;
  4. untracked, on the right side: its line, with a note when it was written on another iteration;
  5. a line past the end of this version: earlier version.
- **Why rule 2 reads `threadContext`**: the tracked position is in `threadContext`; the criteria say where the
  thread was written. With the criteria alone a thread showed at the top as "Line 94 in iteration 9" where the web had it
  on line 93. Inferred from those two numbers, not from seeing the JSON.
- A thread in an unchanged region keeps its lines and three around them shown (`DiffLayout.Build`'s `pinned`).
  Resolved ones are one line until opened, and can be hidden.
- **R, E, Shift+E and V act on the selected thread only while it shows in this diff.** Opening a file selects its
  first unresolved thread, unless the selected one is on it. Only the selected thread's characters are shaded: shading
  all would read as selected text.
- **Comment on line** (N in a diff): on the cursor's line or the selected text of one side; any shown line, not one
  inside a closed gap. `DiffThreadAnchor.ForRow` and `DiffThreadAnchor.ForRange` give the file, side (added and
  unchanged lines right, removed left), 1-based line and offsets, the change's `changeTrackingId` and iterations 1 to
  the latest.
- A [draft](draft-comments.md#where-a-line-is-now) stands under its line as a card, after the threads there; one whose line
  is not known in this version is above the rows. It counts as no thread.
- Per file, the Files tab's count, the Comments tab and the diff agree (`DiffThreadsTests`). "Show in diff" on the
  Comments tab opens the file at the thread.

## File tree

- **Folders first, then files, by name**; a folder with one folder and no file is merged with it. A rename sits at its
  new path and the filter finds the old one. **The tree's order is the order of F8, "3 of 9" and
  `open-file:<index>`.**
- Everything is open up to `FileTree.ExpandedUpTo` files; beyond, only the folders of the open or first file. The
  folders the user folded are kept with the pane's memory, by path, never in settings.
- **A name too long is cut at its start**, so a file keeps its extension and the end that tells it from its
  neighbours. Narrower than `Size.FileTree` a row drops its browser button for the same reason.
- **Beside the diff** (`FileTreeLayout.Compute`): only in a pane of at least `FileTreeLimits.PaneMin`, so not in a
  side tab. Side by side wins: the tree narrows, then gives way, and its button says why. B shows it anyway (`Pinned`)
  or hides it. The choice is saved.
- **The keys are in the tree or in the diff** (F moves them, a click too): `PullRequestDetailViewModel.PaneLinks` is
  the tree while it has them. Left and Right fold there (`IPaneLinks.Fold`) and scroll sideways in the diff. Ctrl+F
  and `/` reach the tree's filter only from inside it.
- **Viewed marks are the app's own, on this machine**: no REST API for the web's is documented. They hold the file's
  blob id, so a file pushed again says "Changed" and counts as not viewed. They live in `snapshots.db`
  (`IViewedFileStore`), go with the connection's data, and old ones are dropped (`IViewedFileStore.KeepFor`). Marking
  sends nothing, so it is no action of the pipeline. A folder's box marks the files it shows, only the filtered ones
  while a filter is typed.
- At most `LoadPullRequestFiles.MaxRead` changes are read, in one call, and a line says when there are more. A file's
  comment count opens the Comments tab with that file's threads only.
- **Open in editor**: [Local folders](local-checkouts.md#where-it-shows); the pane offers it only when its `Local` is
  set.

## Viewed marks on the phone

The same marks, writes and store class as the desktop's (`ViewedMarkWrites`, `SqliteSnapshotStore`), so another place to
keep them is another `IViewedFileStore` for both. The Files tab counts them, each file has a box that marks it without
opening it, "Hide viewed" lasts while the pull request is open, and under a file one button marks it and goes to the next
that is not (`ViewedViews`). Where the bar is one row, as a phone on its side, that button is an icon in the row
(`CodeTool.Viewed`), so the file keeps its height. Marking sends nothing.

`PhoneViewedMarks` keeps them per project in `viewed/viewed.db` in the app's private folder (Android backs none of it up; the iPhone trial does not say so yet), not
encrypted: each marked file's path, what it was then and when. They go with their project, on Disconnect and after 90
days, and are in memory only where the lists are off. Calls and deletions go one after another, and a mark given before
a deletion, or for a removed project, stores nothing (`IViewedFileStore.AsOfNow`); a deletion that was asked for says when
it failed.

## Since my last review

The Files tab's other choice (`ReviewSince`): the latest iteration compared with the newest one that existed at my
last vote or comment. All changes is the default for every pull request and is not saved.

- **My last review** is my latest vote or comment. A reset vote, a deleted comment, likes, thread status changes and
  viewed marks do not count. My own later push is part of what changed.
- **Off, with its reason**, when it cannot be told: no review of mine, threads not read, no signed-in user, or an
  iteration without a date where one is needed.
- **The starting point is fixed per selection**, from the threads read for this selection, never the list's older
  copy. A write of mine before that read does not count itself. A new comment moves it only at the next selection.
- **One set at a time**: tree, summary, count, marks, diff and comments use the same `PullRequestFiles` with its own
  `FileVersions`. While the comparison is read, what is shown stays; a failed first read goes back to All changes.
  An open file with no change in the comparison closes to the tree. **"Show in diff"** goes back to All changes for a
  thread of a file the comparison does not have, and while the comparison is being read.
- **Nothing pushed since**: it can still be chosen, reads nothing and says so.
- **A target branch merged in since** is said in one line; the changes are not filtered.
- The right side is the same latest iteration, so a comment there is sent exactly as from All changes. **The left side
  is not**: its threads are listed above the file, and Comment on line is off there, on a file All changes does not
  list, and past a list cut at one page.
- **Threads never run ahead of the content**: after a push the old comparison stays until the new one is read, and
  threads tracked to the new iteration are listed above the file until then.
- Viewed marks are All changes' (`SinceReviewFile.MarkId`), so a mark means the same in both.

## One commit's changes

A commit of the Commits tab, opened in the pane: its files in the same tree, each file's diff against the commit's
**first parent** in the same viewer (`LoadCommitFiles`, `CommitDiffViewModel`,
`PullRequestDetailViewModel.Commit.cs`).

- Two levels, the files first: a commit may change one file or a hundred, and the list says which before any side is
  read. Esc goes back one level, then to the Commits tab with the same commit under the cursor.
- The changes carry no object ids, so each side is read by path. A list that may be cut says so. An id that is not 40
  hex digits is refused before any request.
- **A merge commit** says that it is compared with its first parent. Which parent Azure DevOps uses is not documented:
  one with no change listed says that, and never that anything was compared.
- **Comments, thread actions and viewed marks are off** while a commit is open, with the reason under the buttons: threads belong to the pull request's
  iterations.
- One commit is kept: opening it again reads nothing, and a refresh neither closes nor reads it. Another tab closes
  it. Coming back to the pull request shows the Commits tab with the commit closed.

## What must change together

- **The model**: `DiffModelTests`. **A limit or reason**: `LoadFileDiff` and `FileDiffTests`. **The reads**:
  `GitContentTests`, `GitCommitTests`.
- **The drawing**: `DiffView`, the `Diff.*` and `Size.Diff.*` tokens with their pairs in `TokenContrastTests`, the
  gallery, `FileDiffLayoutTests`, `DiffThreadsLayoutTests`.
- **A key or action**: `DiffFiles`, `PullRequestActions` (`DiffActions`, `FileTreeActions`, `CommitDiffActions`),
  `PullRequestKeyboard`, the palette in `PullRequestsFeature`, `PullRequestKeyHints`, the [key
  table](shell-and-panes.md#pane-focus-and-keys), `PaneKeysTests`, `DiffActionTableTests`.
- **Where threads go**: `DiffThreads`, `DiffThreadLayout`, the phone's `FileRows`, `DiffLayout`'s pins, `PullRequestRules.AnchorOf` and `TrackingOf`,
  `DiffThreadAnchorTests`, `DiffThreadsTests`.
- **The tree's column**: `FileTreeLayout`, `FileTreeLimits`, `PullRequestDetailView`, `FileTreeLayoutTests`, and
  `LayoutWidths.Named`. **The marks**: `ViewedFileStoreTests`.
- **Fixtures**: `tools/fixtures/make_diff_4821.py` writes !4821's blobs and threads on its files (one of every
  placement above; the tracked answer is `threads-4821-tracked.json`), `make_commits_4821.py` a plain and a merge
  commit, `make_stress.py` !5102 (1,000 files) and !5103 (5,000 and 20,000 lines, 40 threads).

## Measuring

After a change to drawing, loading or the tree, compare with `main` on the published app. Good values on a
laptop: a 20,000-line file shown in under 30 ms, 5,000 coloured lines in about 0.3 s, and no pause of the
window over 60 ms but for the first time 40 threads show (0.3 s).

```
--fixtures fixtures/stress --view pullrequests --timing-probe <file>
  --action select-pull-request:5103,tab:files,memory,open-file:1,open-file:2,open-file:3,next-thread,close-diff,memory
  --action "select-pull-request:5102,tab:files,files-filter:order,files-filter:,expand-all-files,collapse-all-files,open-file:1,toggle-file-tree"
```
