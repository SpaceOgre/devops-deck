# Wiki

The Wiki page (`Features/Wiki/`): the project's wikis, a wiki's pages as a tree, and a page read as it is written there;
and a wiki page as an item, beside or in the main area. It only reads. The root [AGENTS.md](../../AGENTS.md) rules apply:
read it first.

What has no UI is in Core (`src/DevOpsDeck.Core/Features/Wiki/`), for the phone too: `LoadWikis`, `WikiPages` (what was
read, kept per connection), `WikiTree`, `WikiText`, `WikiHeadings`, `WikiLinks`, `WikiPictures`, `WikiFiles`, `WikiAddress`.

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
- **Reading** (`WikiPageViewModel`, `WikiPageView`): where the page is, its title, who changed it and when, Copy link, and
  in More the path and the browser. "On this page" stands beside the text from two headings and a pane of
  `Size.PageOutline.PaneMin`; below that it is left out.
- **Keys**: the router's, with ← → for the tree and `O` for the browser (`WikiKeyboard`).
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
| F5 on a page beside | 2: the wikis and the page |

`WikiPagesTests`, `WikiPageTests`, `WikiBoardReadsTests` and `WikiPageItemTabTests` count them.

**Without an answer** (offline, a server's error) a page read before shows its text with the time it was read, under the error.
One that is gone or refused does not.

**Stored on this computer**: the list of wikis (their names, ids, repositories and branches) in `snapshots.db`, and the chosen
wiki of each project in `settings.json`. The pages, their titles and pictures are only in memory. Disconnect, another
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
- **Another project** the app works with opens too, in that project ([Projects](projects.md)).
- On the Wiki page a link to another of its pages goes there in the tree; beside, it opens another tab.
- A pull request's other links still open in the browser.

## Fixtures and `--action`

`tools/fixtures/make_wiki.py` writes `fixtures/default/wiki/` and the manifest's lines; `make_other_team.py` uses its functions for that
team's wiki. `fixtures/work-items-only` refuses the wiki. "What a page can hold" has one of everything above.

`--view wiki` with `open-page:<path>`, `wiki:<name>`, `find:<text>`, `toggle-page`, `copy-link`, `copy-path`, `open`.

## What is documented and assumed

Nothing here has been tried against Azure DevOps. From Microsoft Learn (REST 7.1 and "Wiki Markdown guidance", "Wiki file
structure", read 2026-12-24):

- **Documented**: Wikis - List and Pages - Get and Get By Id (scope `vso.wiki`), `recursionLevel`, `includeContent`,
  `versionDescriptor`; `order` on a page; the file names (a hyphen is a space, other marks escaped); the root branch
  `wikiMain`; `[[_TOC_]]` and `[[_TOSP_]]` once each and case-sensitive; `=WxH`; `::: mermaid`, `::: video`,
  `::: query-table`; formulas with `$` and `$$`.
- **Seen only in its examples**: the pages below come unsorted and without their number; `isParentPage` is left out when false.
- **Not documented**: a read of a wiki's attachments, so they are read as files of its repository (Git - Items).
- **Assumed**: a wiki published from a folder has its page paths and `/.attachments` below that folder; a token without the scope
  answers 401 and a person without access 403; the web's two address forms; a YAML header drawn as a table.

What must change together: a form of address: `ItemAddresses`, `WikiAddress`, the table in [quirks](quirks.md#quirks-found);
what a page may hold: `WikiText`, `make_wiki.py`, the table above, `WikiTextTests`.
