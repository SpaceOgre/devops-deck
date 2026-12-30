# The wiki on the phone

The project's wikis, read only: the tab Wiki of the place that has the code (`src/DevOpsDeck.Phone/Wiki/`, `WikiViews`,
`WikiMarkdown`). What a wiki is, its tree, its text and its addresses are the desktop's, from Core ([Wiki](wiki.md)). Nothing
here writes: every request is a `GET`, or the search's `POST` that reads ([What the phone may send](android-writing.md)).

## The place

- **`CodePlace`** says which tabs there are, and the bar calls the place by them: "Code, wiki", "Code" without a wiki, "Wiki"
  without repositories. What is not known is taken to be there. Which tab was left is kept while the app runs. The tabs are
  drawn again when they change, and a tap means the tab that was drawn, never its number in the list of now.
- **No wiki, or a person who may not see it** (403 or 404 on the list of wikis): no tab. Whether there is one is asked once per
  run when the place is opened, and again when it is pulled down; the answer is stored, so that a start shows the right tabs.
- **A token without Wiki (Read)** (401) keeps the tab, which names the permission: gone, nobody would know why. The rest of
  the app needs nothing of it. Links to pages then go to the browser.
- The search icon over the tab searches the wiki; over the code it is the app's search.

## Pages

- **`WikiTreePage`**: a tap on a title opens the page, the sign at its right the level below it. "Find a page" matches titles, as
  the desktop's does, and reads them all once. When that fails it says why, with "Try again": another letter asks nothing more
  (`CanFindAgain`, `FindAgainAsync`), but after a wait that is over it does. Another wiki is chosen behind the title, when there
  are several, and empties the box.
- **`WikiReadPage`**: its title, who changed it, "On this page" (closed at first), the text, and the pages below it unless the
  text lists them. Offline a page read before stays, with the time it was read.
- **Links** in a text (`WikiReadPage.Follow`): a heading of the page moves to it, a page of the project's wikis opens on top, so
  back goes the way the person came. The page's own address, which stands under what the app does not draw, goes to the
  browser and never opens the page once more. Any other link opens as everywhere ([Links](android.md#links)).
- **Wider than the phone** (`WideBlock`): a table, as in every text ([columns](markdown.md#markdown)), and code with its
  lines whole move sideways with a finger in themselves ([whose a finger is](android.md#screens)). The page itself never moves sideways.
- **A diagram** is drawn as on the desktop, and a tap opens it large ([On the phone](diagrams.md#on-the-phone)). A formula, a video and a query are the boxes `WikiText` makes.
- **Pictures** come by the phone's rule, from the organisation's own host only. A token without Code (Read) gets one line that says so.

## Links from other apps

Both forms Azure DevOps has, `…/_wiki/wikis/{wiki}/{number}/{title}` and `?pagePath=…&wikiVersion=GB…`, open here. Only the wiki's
name, a path or a number, a branch and a heading go on, into a `WikiLinkScreen` that is never saved. `WikiLinkPage` reads the wikis,
and the path of a number, and gives way to the page. A wiki or a branch that is not there is said, with a button for the browser; once
that is known such links go there at once. Pulled down it reads the list of wikis again: one may have been made since. `LinkScreensTests` and `WikiTests` hold this.

## What is read

| Screen | Requests |
|---|---|
| The tab | 2: the wikis and the first level. Opened beside the code: 1, the wikis |
| A level | 1; none when it was read within 5 minutes (`WikiPages.MaxAge`) |
| Find a page | 1 for all titles, at the first letter; after a failure 1 for each Try again |
| A page | 1, and 1 for who changed it (Git). Then 1 for each picture, and what its text mentions as in a work item |
| A link from another app | The wikis when they are not known, 1 for a number, 1 for a wiki without a page; then as a page |
| Search | 1 each time it is asked, and for Show more |
| Pulled down | The wikis and each open level; or the page; or the wikis alone on a link whose wiki is not there |

A 401 or being asked to wait stops every read of the wiki, as for [the code](android.md#what-a-screen-reads) (`CodeStops`).

## What is stored

Whether the project has a wiki and which one was chosen, with its branch (`KeptWiki`). In Android's saved state the open page's wiki,
branch, path and heading, as for a file. **Never a page's text, a diagram, a title read from the tree, a picture or a search text**: they are in memory
and go when the app does. Nothing of them is in a log.
