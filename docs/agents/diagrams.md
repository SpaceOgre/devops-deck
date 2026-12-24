# Diagrams

How Mermaid diagrams are drawn in every text of Azure DevOps, what is drawn and what is not, and the limits. The root
[AGENTS.md](../../AGENTS.md) rules apply: read it first, then [Markdown](markdown.md#markdown).

## From the text to the drawing

`::: mermaid` and a fenced block named `mermaid` are found by `DiagramExtension` (Core), so they work in a wiki page, a pull
request, a comment and a work item alike. `Shared/Design/Diagrams/` does the rest, off the UI thread, one diagram at a time:

1. `DiagramSource.Read` reads every line against the statements of its kind (`DiagramStatements`). A line that is not on that
   list, or is too much, ends it there: **the drawing library never gets a text that was not understood**.
2. `Mermaider` (MIT, C#, no script and no browser) places the parts and writes SVG.
3. `DiagramSvg` reads that SVG against a strict list of elements, attributes, classes and markers. Anything else ends it. DOCTYPE,
   entities and addresses are refused; nothing in it is run, followed or asked for.
4. `DiagramFacts` compares what the text says with what is drawn, and both must be equal ([below](#nothing-is-lost)).
5. `DiagramCanvas` draws it with Avalonia, in the theme's colours; `DiagramPainter` makes it again when the theme changes.

**What cannot be drawn whole is shown as its text, with the reason.** A drawing that leaves something out and does not say so is
the worst thing this can do, worse than none.

- Nothing here runs before the first diagram is shown ([Start-up path](platform.md#start-up-path)). Only diagrams near the
  view are drawn; the last ones are kept in memory, none on disk. Nothing of a text is logged.
- A height is known only once a diagram is drawn, so `HeadingScroll` corrects itself when those above a heading are done,
  unless the person has scrolled.
- A diagram is at most as wide as the text and never scaled up. A click, or Enter on it, opens it large (`DiagramLarge`,
  `DiagramOverlay`): wheel, `+`, `-`, `0`, the arrows, dragging, Esc. The focus goes back to where it was.
- Copy text copies what was written. Open in browser is shown where the text has an address of its own (`WebAddress`: a wiki
  page); a pull request's and a work item's pane have it in their header.
- A screen reader gets the kind and title as the name and the written text as the help text.

## Nothing is lost

The library leaves out what it does not know, and says nothing. So each kind has a reader (`DiagramSaid`: `SaidFlow`,
`SaidMessages`, ...) that turns the statements into a list of facts: each part with its shape and words, each line with both ends,
dashes, heads and words, each member, message, task and commit in its place. `DiagramFacts.Of` makes the same list from the SVG, and
**one fact too many or too few gives the text box**. Rules that keep it honest:

- Words are compared whole, never as a part of other words, and are taken from the `text` elements, not from what the library notes
  about them in `data-label`. A line's heads and dashes are taken from its markers. Its ends, a part's shape and a cardinality
  are the library's own notes, so `DiagramStatementsTests` compares the pictures of each.
- A reader follows **Mermaid's grammar**, not the library: which of two labels counts, where a semicolon ends a statement
  (`Semicolon`), that `---ops` ends in a circle. Where Mermaid is unclear, it refuses.
- A line taken out before drawing (`Left`: looks, `click`, `link`) has one exact form, and is looked for only when it is no
  statement. In the body of a class, an entity or a requirement only its members count (`Member`): one may be named `style`.
- What the library reads wrong and Mermaid allows is handed over in another form, never patched in the drawing: the label that counts
  moves to the first mention, `activate` becomes the sign of the message before it, `~` around a type becomes two marks of our own.
- `&lt;`, `&#35;` and Mermaid's `#35;` are read once, as characters (`DiagramText`), after the library.

Not compared: which group a part stands in, which messages a block holds, and what the library adds (an axis, a legend, percentages).

## What is drawn

These are the kinds Azure DevOps lists for a wiki. "Shown as text" is always with the reason.

| Kind | Drawn | Shown as text because of |
|---|---|---|
| Flowchart, `graph` | parts, shapes, links, labels, groups | `--x`, `--o` (also `---ops`), `**bold**`, new `@{}` shapes, pictures and tags in a label |
| Sequence | also its title, numbers, notes, activation, a participant created later | `activate` for another than the message before it reaches, `box`, `->` and `-->` (they would get an arrowhead), numbers that start or stop later |
| Class | also generics, namespaces, notes | `()--`, static `$`, relations with two ends, `*..` and `o..`, an annotation before its name, a `~` around no type |
| State | also groups, choice, fork, notes | `--` between regions, history, a second description, an empty group |
| Entity relationship | also keys | a column's comment, two keys, names in quotes, cardinality in words, an entity alone |
| Gantt | without the line for today (said below it) | `excludes`, `includes`, `until`, hours, two tags on a task, a date or name it does not know |
| Pie | all | a slice of 0, two of one name |
| User journey | all | a score outside 1 to 5 |
| Requirement | all | a field it does not know |
| Git graph | also tags | a commit's message, two tags, `cherry-pick` |
| Timeline | all | `<br>`, a colon without a space after it |

Any other kind (`mindmap`, `C4Context`, ...) and settings in front matter or `%%{init}%%` that change what is shown: as text.

**Drawn, but not as the text asks**, by choice: its own colours (`style`, `classDef`), said below the drawing; and, not said, a theme it names, a direction inside
a group, a git graph's direction and branch order, a longer link's length, a Gantt chart's axis format, bold inside a line.
`click` and `link` lines do nothing. A line may cross a group's heading, as the library places it.

## Limits

The text comes from others, and the library stops by itself in time only for some kinds: an entity diagram kept it busy for 14
seconds and a requirement diagram for 10. So the text is limited **before** the library is called: its length, lines, a line's length, and per kind
how many links and how many more links than parts (`DiagramStatements.Most`; "A & B --> C & D" is four). Reading a line has a
limit too. After it: how large the drawing and how many shapes. `DiagramLimitsTests` holds the worst cases; it checks that they are
refused, not a time.

One is drawn at a time, however many a page has. Eight at the edge of the limits take up to 12 GB of short-lived memory in all, but
never more than about 20 MB at once (December 2026).

A result is kept for the text only when the text decides it. One that ran out of time, or failed in a way nobody foresaw
(`Drawn.IsKept`), is tried again the next time it is shown: a busy moment must not last until the next start.

## An upgrade of Mermaider

It is a young library that changes often. Its version is pinned; before another one:

1. All of `Shared/Design/Diagrams` in the tests. `DiagramStatementsTests` has a case for each form that is drawn and each that is
   not: a form the library begins to draw may move, one it begins to leave out must be refused.
2. The names it gives in its SVG (`class`, `data-…`, markers) are what `DiagramFacts` reads. One that changes shows every diagram of
   the kind as text, so it is noticed; `A_piece_taken_out_of_a_drawing_is_noticed` says whether the comparison still sees each loss.
   Look at the wiki page "Diagrams" in both themes for the rest.
3. A new element, class or marker in its SVG gives the text box for everything that uses it. Add it to `DiagramSvg` after reading what
   it means, never by letting unknown ones pass.
4. The time of the largest texts `DiagramStatements.Most` lets through, for the kinds with links.
5. The size of the published app and [its start](platform.md#start-up-path), and the licences
   ([Publishing](../../AGENTS.md#publishing)).

## Fixtures

`tools/fixtures/diagrams.py` has one of each kind and five that are shown as text; `make_wiki.py` writes them as the pages "Diagrams"
and "Shown as text" (`--view wiki --action "open-page:/Diagrams"`).

**Not compared with Azure DevOps**: its own drawing places parts otherwise, and which version of Mermaid it uses is not known here.

What must change together: a kind or form: `DiagramStatements`, its `DiagramSaid`, `diagrams.py`, the table above, `DiagramStatementsTests`, `DiagramFactsTests`.
