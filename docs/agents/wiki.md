# Wiki

The Wiki page (`Features/Wiki/`): the project's wikis, a wiki's pages as a tree, and a page read as it is written there;
a page [written](#editing) on the Wiki page; and a wiki page as an item, beside or in the main area. The root [AGENTS.md](../../AGENTS.md) rules apply:
read it first.

What has no UI is in Core (`src/DevOpsDeck.Core/Features/Wiki/`), for the phone too: `LoadWikis`, `WikiPages` (what was
read, kept per connection), `WikiTree`, `WikiText`, `WikiContent`, `WikiPageNames`, `LineMerge`, `TextChanges`, `MarkdownEdits`, `WikiHeadings`, `WikiLinks`, `WikiPictures`, `WikiFiles`, `WikiAddress`.

## The page

- **A wiki** (`WikiPlace`) is one entry of the choice: a project's own wiki, or one published from a repository, once per
  branch, then named with its branch. One that is switched off is not listed. The first is the project's own. The choice is
  kept per project (`WikiPageSettings`), and no choice shows when there is one wiki. Another wiki chosen stops what was being
  looked for in the one before.
- **The tree** (`WikiBoard`) is in the wiki's own order (`order`; the answer is not sorted). A level is read when it is
  opened, and again once it is older than `WikiPages.MaxAge`; until the answer it shows as it was. A link's page that the kept
  levels lack is looked for once more, all levels read again, before the footer says that there is none. → opens a row or goes in, ← closes it or goes to the page above, a click on the chevron does the same without
  leaving the page being read.
- **Finding** (`/`, Ctrl+F) matches every word in a page's title or in those above it, ignoring case. The first letter
  reads all titles of the wiki, once: letters typed meanwhile wait for the same read. At most `WikiTree.MaxFound` rows, with a line that says so. It never searches the
  texts: the [palette's search](shell-and-panes.md#palette-search) does.
- **Reading** (`WikiPageViewModel`, `WikiPageView`): where the page is, its title, who changed it and when, Edit, New subpage, Copy
  link, and in More the path, the browser and Rename, move or delete there (the app does none of the three). "On this page" stands beside the text from two headings and a pane of
  `Size.PageOutline.PaneMin`; below that it is left out.
- **Width and "On this page"** (W, T): two quiet buttons at the right end of the button row, saying what a press does. Full
  width takes the header, the text and the outline to the pane's edges; the readable width is the default. One choice for
  every wiki page and project (`WikiPageSettings.FullWidth`, `HideOutline`), in effect at once in every open one, page and side
  pane. The width button is there when the pane is wider than the readable width or full width is chosen; the other only where
  "On this page" has the room and headings. Where they are not there, W and T do nothing. In a narrow row they go to More
  first; the palette has them for the wiki page; the Wiki page's footer only where there is room (`PaneFooter.Extra`). The
  heading or line at the top stays where it was (`HeadingScroll.KeepPlace`). The editor has neither.
- **Keys**: the router's, with ← → for the tree, `E` to edit, `N` for a new subpage, `O` for the browser, `W` for the width
  and `T` for "On this page" (`WikiKeyboard`).
- **No wiki, no pages, no access** is said in words. Refused twice, the page is [left out](limited-access.md) (`AccessArea.Wiki`);
  a token without the scope gets the error that names it.

## What is read, and when

Nothing before the page is shown, and a page that is open is never polled.

| What | Requests |
|---|---|
| The page shown the first time | 3: the wikis, the first level, the first page (a page's read brings the level below it) |
| Selecting a page | 1; none within `WikiPages.MaxAge` (5 minutes) |
| Opening a level | 1; none when it, or the page above it, was read within `MaxAge` |
| A link to a page of the wiki shown | the levels down to it that are not that new, and the page; when it is not among them, those levels once more |
| Another wiki | its first level and those open there that are not that new, and the page |
| The first letter in Find | 1 for the whole wiki, none after |
| Who changed a page | 1 more per page read, in Git (Code (Read)); after a refusal none |
| Work items and people a page names | as in [Markdown](markdown.md#markdown), only when there are any |
| A picture stored in the wiki | 1 each per read of its page, in Git (Code (Read)): shown again without a read, the page keeps its pictures (`WikiPages.PicturesOf`) |
| F5, the Refresh button, the palette | the wikis, the first level, each open level but the selected page's, the page and its pictures; while finding, all titles in place of the levels |
| While the page is shown | the wikis every 10 minutes |
| A page beside | 1, with the wikis before it when they were not read or lack the link's wiki (1) and the path when the link has only a number (1) |
| Edit | 1: the page again, with its version. In a repository's wiki 1 more, once: the repositories, for the name the dialog says |
| New page | 1 for the whole wiki, unless it was read; then 1 for the page the title would make |
| Save | 3: the page, the save, and the page shown again (with its level and who changed it). 2 more for each picture: the upload, and its bytes read back |
| A save that failed, or got no answer | 1 more: the page. Nothing is ever sent again by itself |
| F5 on a page beside | 2: the wikis and the page |

`WikiPagesTests`, `WikiPageTests`, `WikiBoardReadsTests` and `WikiPageItemTabTests` count them.

**Without an answer** (offline, a server's error) a page read before shows its text with the time it was read, under the error.
One that is gone or refused does not.

**Stored on this computer**: the list of wikis (their names, ids, repositories and branches) in `snapshots.db`, and the chosen
wiki of each project in `settings.json`. The pages, their titles and pictures are only in memory, but for [a text that is written](#a-text-is-never-lost). Disconnect, another
organisation and the removal of a project delete both; Clear stored lists deletes the first, as the choice is a setting.

**The wiki never needs the code.** Without Code (Read) the line that says who changed the page is left out, and a picture is
a box with its name; the text says once why.

## The text

`WikiText` turns what only a wiki has into plain Markdown before [`MarkdownView`](markdown.md#markdown) draws it, so the
rules there hold: no HTML, pictures and links by the same host rules.

| In the page | Shown as |
|---|---|
| `[[_TOC_]]`, the first | Contents: the headings as links |
| `[[_TOSP_]]`, the first | Child pages: the pages below, as links |
| A YAML header | a table |
| `#123`, `@<id>` | the work item or person, as in every text |
| `![](x.png =300x200)` | the picture, at most that large |
| Mermaid | [the diagram](diagrams.md), or its text and why it is not drawn |
| A formula, a video, a query | its text in a box that says what it is, with Open in browser |

Code is never changed, fenced or indented (`WikiText.IndentedCode` asks the parser which lines are). **A link** (`WikiLinks`) may be absolute, from the wiki's root, relative to the page's file, or a
heading alone; a file name's hyphens are spaces and its escapes are read back (`WikiFiles`); `?anchor=` names a heading as `#` does. A title may end as a file does (`Node.js`):
what is under `.attachments` is a file, else the pages that were read decide (`WikiPages.HasPage`), else a picture's or a
document's ending is a file's and any other a page's. A link to the same page on another branch is another page. What is not understood opens in
the browser. `WikiText` writes a link to a heading of the page itself (`#heading`, and the contents list) as the page's own address with
it: MarkView keeps `#…` for itself and scrolls its own viewer, which stands still in the pane.

**Headings.** `WikiHeadings` gives each the id the Markdown view would, and finds one by its letters alone when the marks
differ. Scrolling there is `MarkdownView.ScrollToHeading`: the Markdown control scrolls only itself and draws only what is near,
so `HeadingScroll` goes there in steps. A heading asked for before the page is read or drawn waits (`TakeWaitingHeading`),
and one in a closed `<details>` section opens it.

## Editing

The page is written over the whole Wiki page (`WikiEditor`, `WikiEditorView`; the list is hidden, `HasList` false): the text to the
left, how it will look to the right by the page's own `WikiText` and `MarkdownView`, one of the two below
`Size.WikiEditor.BothFrom` (Ctrl+Shift+P changes sides). `WikiEditing` opens, saves and settles; the editor sends nothing. A page
beside opens on the Wiki page to be written in. A click on a link to a heading scrolls how it will look, any other opens in the browser. The buttons (`MarkdownEdits`) change the box as typing does, so Ctrl+Z takes them
back. The lines changed are tinted (`WikiEditor.RangesOf`). Suggestions for `@`, `#` and `!` are not there yet, nor is finding in the text: Ctrl+F does nothing here.
Tab and Shift+Tab move the list lines that are selected one level in and out (`MarkdownEdits.Indent`). Without a selection, with another
line in it (`- - -` is one: a rule), or with nothing to move out, Tab leaves the box as everywhere, so the keyboard is never caught.

### Nobody's work is overwritten

Every rule is in `WikiSave`, tested in `WikiEditingTests` over a wiki that refuses what Azure DevOps would.

- **A save always names a version** (`If-Match`), and `WikiClient.SavePageAsync` cannot be called without one. A page whose answer
  has no version is not opened to be written in. Making a page names none, which Azure DevOps answers for a page that is there
  by refusing (assumed); the app looks right before.
- **Before every save the page is read.** It is sent only while its text is the one this was written from, with the version of
  that very read. Texts are compared, never versions alone.
- **After every failure it is read again**, whatever the failure: the text is there (saved), another is (changed meanwhile), or after a
  refusal the old one is (not saved). When it cannot be read either, that is said, and the next save looks first.
- **While a save has no answer, only the page with that very text settles it.** What was sent stays in the draft (`WikiDraft.Sent`, on disk
  before the request leaves), through closing, a new start, a page that is gone for a while and "Keep writing". The page with the text from
  before proves nothing: a colleague may have put it back. Its version does not either, since equal texts may have equal versions
  ([not known](#what-is-documented-and-assumed)). So a save asks (`WikiSettling`): "Save it again…", or choose for each change. A new page that is not
  there is asked about too (`WikiMadeOrNot`): it may have been made, and deleted. The price is one question after a save that never arrived.
- **Changed meanwhile**: who and when, and their lines. `LineMerge` puts the two together line by line against the text both came
  from; only when no place is touched by both is "Put mine into the new version" offered. Two changes right beside each other touch.
  Else "Compare both", where each such place is chosen by hand. Either gives a text to look over: **nothing is sent by it**, and the
  next save names their version.
- **Mine may have been there**: once a text went out without an answer (`Sent` is kept, `WikiChangedMeanwhile.MayHoldMine`), a line
  that is as it was may have been taken out by them. So nothing is put together by itself: each of my changes is chosen
  (`LineMerge.WithMineInDoubt`), and no word says that mine was not saved.
- **Somebody goes on typing** while the app reads or asks. What is compared, moved or saved is the box after the last wait
  (`WikiEditor.WhenKeptAsync`), and a text put together takes the box's place only while the box is what was compared; else it
  is compared again. What was typed after a save was confirmed stays in the editor, and the toast says that it is not saved.
- **A new page somebody made meanwhile** is not written over: another title, or the two compared. **A page that is gone** is not made
  again: the text can go on another page.
- **A branch policy** (a repository's wiki) is said in words with Open in browser. The dialog says that a save is a commit, and to
  which branch of which repository.
- **Only what was changed is sent**: line ends, a byte order mark and the last line stay (`WikiContent.ToSend`).

## A text is never lost

`Shared/Drafts/WikiDraftStore`: a file for each page in the drafts folder, beside [the draft comments](draft-comments.md), with the
text, what it was written from and the pictures. It is written at every change, on a thread that keeps the app alive until it is
done. It stays through a crash, a closed window, F5, Clear stored lists and the removal of a project; only a save, Discard (it asks)
and Disconnect (it says how many) delete it; a Discard that fails leaves it and its row. One that cannot be read is set aside, one of a newer version left alone, and a disk that
refuses is said over the text. A page is written in by one window at a time (a lock file, `WikiPageLocks`): only a sharing violation means another window. This window
letting go of the page, or a lock file Windows has not quite deleted, is waited for, a second at most, and a newer opening waits for
the one it overtook. When the
file is opened again and the last write had failed, the later of the two texts counts, and one only in memory is written again.
A kept text that cannot be read is said in the editor (`ProblemOf`) and over the tree (`Problem`), with where its file is.

**A file that another program holds** (`WikiDraftFiles`) is looked at again before each write. If its text was never read, what was written
meanwhile was not made from it: once it opens it is set aside with its pictures, and the editor says where. A write that failed is tried again
when the editor closes and when the app ends; if it fails then too, closing the app asks first (`UnwrittenWikiTexts`). Windows
shutting down does not ask.

"Not saved" shows on its row, and a new page has a row
before it is saved, below another new one too.

**Every text can be reached.** One of this wiki without a row in the tree now stands in the list "Not saved" above it
(`WikiKeptText.Without`): its level is closed, its page was renamed or deleted, or the page above it was discarded. So does one whose
branch or wiki the project no longer shows: nothing is read or saved there, and Save asks where to put it (`WikiEditing.PlaceFor`). Wikis
that are refused or not read are said as that (`WikiPlaceState`), never as taken away. The list has the texts of the page's own project alone: with
two projects, the other's are not in it, but are kept, and Disconnect counts them.
Each opens with Edit, also after a refused save and when the wikis cannot be read, and offers Discard and "Put it on another page…",
which its page also has in More.

**Typing never waits for the disk**: what is in memory has a lock of its own (`_gate`), and only the writer's thread, opening and saving
take `_disk`. Pictures are read back after the editor opens. What is typed meanwhile is kept with all their names, and one that cannot
be read stays the text's: it is tried again the next time, and the text is not moved without it.

**Compare both** says that "Keep theirs" deletes my lines without Undo, and offers "Copy my text".

`Close` ends the editor before its box goes away: a box taken away may still say that its text is empty. A closed
editor writes no draft and sends nothing more: its page may be open in another by then. The page is free once its last text is on
disk (`Released`).

## The box of a long text

Avalonia's box shapes its whole text again for each letter. The `LongTextBox` theme has two steps
against that. (1) Selected text keeps its own colour, on `Diff.Selection`: a colour of its own would shape everything again
when the caret moves. (2) `LongTextPresenter` keeps the shaped lines above the changed one, with Avalonia's `TextRunCache`, a
preview API. **Look at it at each Avalonia upgrade**: `LongTextPresenterTests` compares every line, the caret and clicks with
Avalonia's own presenter. When it breaks, write `TextPresenter` in the theme and delete the class: step 1 stands without it.
A character being composed is laid out by Avalonia's own.

## Pictures, new pages, access

- **Pictures** are the parts of [images.md](images.md) with `ImageTarget.ForWiki`: uploaded after the confirmation and before the page,
  read back, and named by the path Azure DevOps answers (`AttachmentAddress.OfWiki` takes only the file's own). One that fails stops the
  save; those already uploaded are named in the text and not sent twice.
- **A new page**: title, place and what it starts from. `WikiPageNames` has the documented rules and refuses a title that is taken before
  anything is sent. The page is made when it is saved.
- **Access**: `vso.wiki_write` is optional. Nothing tells before the first save whether the token has it; after a refusal Edit says why
  (`WikiEditAccess`), until F5. Reading goes on.

## A page as an item

The kind is `wikipage` (`WikiLink.ItemKind`). Its id is the wiki, the branch and the page's path or number, each escaped
(`WikiLink.ItemId`), so a name with `/`, `@` or a comma cannot be read as another part.

**One page, one reference**: the wiki's id, the branch and the path as the wiki writes it (`WikiAddress.RefOf`), as the tree's
rows have. A link's is brought to it when its tab is made, as far as the wikis and pages read so far tell, and else once the tab
has read the page (`IItemTab.Ref` changes): the side pane then closes another tab of the same page
(`SidePaneTab`).

- **Ways in**: a link in a work item, a pull request, a comment or a wiki page (`WorkItemTextLinks`), an address pasted in the
  palette, a result of its search, and `--action open-beside:wikipage:<wiki>/<branch>/<page>`. An address with a heading
  scrolls to it (`go-to:<heading>`).
- **Addresses** are read by `ItemAddresses` (`ItemAddress.Wiki`) and built by `WikiAddress`:
  `{project}/_wiki/wikis/{wiki}?pagePath=…` and `…/{wiki}/{number}/{name}`, with `wikiVersion=GB{branch}` and an anchor. A tag's
  or a commit's version, and a wiki without a page, open in the browser.
- **Another project** the app works with opens too, in that project. The page shows [one at a time](projects.md#the-project-a-page-shows); its
  row goes while a page is written, and Edit on a page beside goes to the page of its own project.
- On the Wiki page a link to another of its pages goes there in the tree; beside, it opens another tab.
- A pull request's other links still open in the browser.

## Fixtures and `--action`

`tools/fixtures/make_wiki.py` writes `fixtures/default/wiki/` and the manifest's lines; `make_other_team.py` uses its functions for that
team's wiki. `fixtures/work-items-only` refuses the wiki. "What a page can hold" has one of everything above.

The wiki of fixture mode is written in (`FixtureWiki`): a save is there until the app closes, needs the page's version and gets a new
one, and an upload can be read back. The first save of "/Orders/Order states" finds another person's (`wikiChanges` in the manifest),
and the handbook's branch release/2.8 refuses one as a branch policy may.

`--view wiki` with `open-page:<path>`, `wiki:<name>`, `find:<text>`, `toggle-page`, `copy-link`, `copy-path`, `open`,
`wiki-width`, `wiki-outline`, `edit-wiki-page`, `new-wiki-subpage`, `new-wiki-page`, `put-wiki-text-elsewhere`, `discard-wiki-text` (each opens the editor or its dialog), and while a page is
written `write:<text>` (added at its end, `\n` for a line break), `save-wiki-page`, `see-wiki-changes`, `close-wiki-editor`;
`rearrange-wiki-page` opens the browser. `edit-page:<item id>` and `new-below:<item id>` are what a page beside starts.

## What is documented and assumed

Nothing here has been tried against Azure DevOps. From Microsoft Learn (REST 7.1 and "Wiki Markdown guidance", "Wiki file
structure", read 2026-12-24):

- **Documented**: Wikis - List and Pages - Get and Get By Id (scope `vso.wiki`), `recursionLevel`, `includeContent`,
  `versionDescriptor`; `order` on a page; the file names (a hyphen is a space, other marks escaped); the root branch
  `wikiMain`; `[[_TOC_]]` and `[[_TOSP_]]` once each and case-sensitive; `=WxH`; `::: mermaid`, `::: video`,
  `::: query-table`; formulas with `$` and `$$`.
- **Documented for writing** (scope `vso.wiki_write`): Pages - Create Or Update makes a page without `If-Match` (201) and edits one with
  the version its `ETag` gave (200); Attachments - Create Or Update answers the file's path; a title's rules and the limits of 18 MB a
  page, 19 MB an attachment and 235 characters a path.
- **Seen only in its examples**: the pages below come unsorted and without their number; `isParentPage` is left out when false.
- **Not documented**: a read of a wiki's attachments, so they are read as files of its repository (Git - Items).
- **Not documented for writing**: what a version that is not the newest answers (412 is what others report), what a page that is there
  answers without a version, what a branch policy answers (a key with "Policy" or `TF402455` is taken for one), and whether an
  attachment's body is its bytes or their Base64. Nor is it known whether a page put back to an equal text has an equal
  version. The app rests on none of these: it reads the page again after every
  failure. It sends Base64, and a picture that does not come back as it was stops the save.
- **Assumed**: a wiki published from a folder has its page paths and `/.attachments` below that folder; a token without the scope
  answers 401 and a person without access 403; the web's two address forms; a YAML header drawn as a table.

What must change together: a form of address: `ItemAddresses`, `WikiAddress`, the table in [quirks](quirks.md#quirks-found);
a rule of saving: `WikiSave`, `FixtureWiki`, `WikiEditingTests`, [above](#nobodys-work-is-overwritten);
what a page may hold: `WikiText`, `make_wiki.py`, the table above, `WikiTextTests`.
