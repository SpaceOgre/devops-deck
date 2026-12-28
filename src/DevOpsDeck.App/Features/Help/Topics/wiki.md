The Wiki page reads the project's wikis, and writes pages in them. It needs **Wiki** (Read) on the token, and without it the page is left out. Who changed a page, and pictures stored in the wiki, also need **Code** (Read).

## Reading

**/** finds a page by its title or the titles above it. It does not search the text of pages; the palette (Ctrl+K) does.

**W** switches between the readable width and the full width of the pane, and **T** hides or shows **On this page**. The choice is the same for every page.

Formulas, videos and queries are shown as text, with **Open in browser**. A Mermaid diagram is drawn, here and in pull requests, comments and work items; click it to see it large. One that cannot be drawn whole is shown as its text, with the reason.

## Writing

**E** edits the page, **N** starts a page below it. Writing needs **Wiki** (Read & write). The app does not rename, move or delete pages.

What you write is kept on this computer until it is saved, also if the app closes. A text without a row in the tree is listed under **Not saved**.

Before a save the page is read again. If somebody else changed it, nothing is sent: you see their change, and either put your change into their version or choose between the two where you both changed the same place. If a save gets no answer, the app says so and sends nothing again by itself.

In a wiki published from a repository, a save is a commit to its branch. A branch policy that refuses it is met in the browser.

[Images](help:images) are uploaded when you save.
