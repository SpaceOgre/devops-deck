# Diagrams

How Mermaid diagrams are drawn in every text of Azure DevOps, what is drawn and what is not, and the limits. The root
[AGENTS.md](../../AGENTS.md) rules apply: read it first, then [Markdown](markdown.md#markdown).

## From the text to the drawing

`::: mermaid` and a fenced block named `mermaid` are found by `DiagramExtension` (Core), so they work in a wiki page, a pull
request, a comment and a work item alike. `Shared/Design/Diagrams/` does the rest, off the UI thread, one diagram at a time. All of it
without a UI (steps 1 to 5, `DiagramZoom`, `DiagramNames`) is in [Core](core.md) with `Mermaider`; step 6 and the views are the app's, and
[the phone](#on-the-phone) links the canvas and the painter:

1. `DiagramSource.Read` reads every line against the statements of its kind (`DiagramStatements`). A line that is not on that
   list, or is too much, ends it there: **the drawing library never gets a text that was not understood**.
2. `Mermaider` (MIT, C#, no script and no browser) places the parts and writes SVG. A [sequence](#sequences), a
   [flowchart](#flowcharts) and a [git graph](#git-graphs) the app places itself, in the same SVG, so all that follows is the same for it.
3. `DiagramSvg` reads that SVG against a strict list of elements, attributes, classes and markers. Anything else ends it. DOCTYPE,
   entities and addresses are refused; nothing in it is run, followed or asked for.
4. `DiagramFacts` compares what the text says with what is drawn, and both must be equal ([below](#nothing-is-lost)).
5. `DiagramLegible` and `DiagramPlaces` look at where everything stands ([below](#in-its-place)).
6. `DiagramCanvas` draws it with Avalonia, in the theme's colours; `DiagramPainter` makes it again when the theme changes.

**What cannot be drawn whole is shown as its text, with the reason.** A drawing that leaves something out and does not say so is
the worst thing this can do, worse than none.

- Nothing here runs before the first diagram is shown ([Start-up path](platform.md#start-up-path)). Only diagrams near the
  view are drawn; the last ones are kept in memory, none on disk. Nothing of a text is logged.
- A height is known only once a diagram is drawn, so `HeadingScroll` corrects itself when those above a heading are done,
  unless the person has scrolled.
- A text is rendered again when its mentions are read. The diagram taken away then changes theme once more, without the app's colours:
  `DiagramPainter` draws nothing for it.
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
- What the library reads wrong and Mermaid allows is handed over in another form, never patched in the drawing: a label that comes
  after the first mention goes first, `~` around a type becomes two marks of our own.
- `&lt;`, `&#35;` and Mermaid's `#35;` are read once, as characters (`DiagramText`), after the library.

Not compared: what the library adds (an axis, a legend, percentages). A Gantt task's state is one word in the drawing, so
whether a critical one is done or under way is read from how it looks (`GanttTask`).

**`excludes` is not done**: Mermaid moves the end of a task with a length past each excluded day, but not one with an end date,
and shades those days. The library does neither, so the bars would have to be moved and drawn here.

## In its place

The library also puts things on each other, or where they mean something else: a note in the wrong part of an `alt`, two lines as one.
`DiagramPlaces` works on the shapes that are drawn, and a diagram that fails shows as its text. **No two things lie on each other**
(parts, notes, a line's words, commits, headings), no line runs through one that is not its own, no two lines run along each other
unless they leave or reach the same end, and words stay in their frame. And what a place means is made into facts, compared with
what the text says (`DiagramSaid.Places`):

- which group each part, class, task and period is in, and what is written at its head; which part a note is tied to;
- a sequence from the top: each message, note, and start, part and end of a block after the one before. That holds for order, for
  what a block holds, and for blocks in blocks. Heads, bars and the ends of messages are at the line of the one they are about;
- a git graph's commits on their branch, going away from its name; a timeline's events below their period; a Gantt chart's tasks at their days, and each date of its axis at its own (`DayScale`).

How wide words are is reckoned from Inter's own widths (`DiagramPlaces.WidthOf`), as a typeface can be asked only on the UI thread:
a space that keeps words together is as wide as another, other spaces of Unicode are reckoned wide; no line is broken at them. Another typeface for the app needs another table, and `WikiDiagramWindowTests` compares it with the real widths.

`DiagramPlaces` knows things by what they are a part of, so it does not see two shapes of one part on each other, or a shape that is
no part's. `DiagramLegible` looks at every shape in the order it is drawn, whatever it is: no two words lie on each other, nothing
filled is drawn over a word, and no line or edge runs through one, unless something filled between them hides it. What it lets pass,
as the words can still be read: a Gantt chart's lines of days behind a
milestone's name, and a link into a group through the group's heading. **Not looked at**: shapes without words against each other,
where neither has a place to compare (a journey's faces and their line, the marks of a legend).

`DiagramRepairs` puts right what is only a size, a date or room for a word:

- the frame around a line's words, and the box of a note, which the library makes as high as one line;
- a legend beside a long title, the words "Done" and "Active" in it for a critical task that is also that, what "Planned" and "Active" look like in a Gantt chart (the colours its bars have), how much a slice is after its name, and a Gantt chart's days after its longest name, its frame after the name of a last milestone;
- the days of a Gantt axis as `axisFormat` asks (`GanttAxis`: English names, %W from Monday, %U from Sunday, %V by ISO 8601, as
  Mermaid). Words that would reach those before them are left out;
- the dates of a long Gantt axis, from `DayScale`: the two days farthest apart whose places are known, where tasks begin or a bar
  ends. A bar is at least 4 px wide, so a short one says nothing about how wide a day is. The library rounds places, so a mark may
  be a hair before its day: `Rounded` allows for that;
- one of two nearly equal colours for the people of a journey.

`DiagramSvg` makes the picture larger for words outside it. Nothing else is moved: what the library places wrong shows as text, or the app places the kind itself, as it does sequences, flowcharts and git graphs.

## Sequences

The library put notes, blocks and numbers of a sequence on each other, so the app places **all** of them itself: one set of rules is
simpler to keep right than two and a choice between them. `SaidMessages` reads the text into a `Sequence` (who takes part and the
steps) beside its facts, and `SequenceLayout` draws that:

- `SequenceColumns` says how far apart the lines stand. **Words of a message and of a heading always stand between two lines**, so
  gaps are made wider and words broken until they do; only a note and a head, which are filled, may cover a line.
- `SequenceLayout` goes through the steps from the top, and each starts below the one before. So the order is always kept, and a
  block is around exactly what is between its start and its end.
- `SequenceFrame` says which lines a block is around: from the first it has something of to the last. Its type is before the first
  line and its headings after it. An empty one stands at the first line of the block around it.
- `SequenceBars`: a message starts and ends at the edge of the innermost bar there. Work that never ends goes on to the bottom.
- `SequenceDrawing` writes the elements, in layers: boxes, blocks, lines, bars, messages, notes, heads.

It follows Mermaid where that decides what is said: a number counts also while numbers are off, a colour after `box` is no title,
one who is created comes in with the next message, and one who is destroyed goes with it. Its words may be in capitals, but not the
name of the kind. `activate` gives nobody a place: one named for the first time after it stands where that is. `SequenceLayoutTests` measures the drawing
by itself, without `DiagramPlaces`: hard cases by name, and 400 made from fixed seeds (`RandomSequences`). A failure names its seed.

## Flowcharts

The library put parts on each other and lines through them in charts with groups or links back, and drew 37 of the 400 random charts of
`FlowLayoutTests`. So the app places **all** flowcharts itself. Where both could, the app's are smaller and have fewer crossings
(December 2026). `SaidFlow` reads the text into a `Flow` (parts, groups, links) beside its facts, and `FlowLayout` draws that. It is
worked out as if every chart went down, and turned at the end:

1. `FlowRows` gives each part a row, so that links go on and are short (`FlowSolver`: network simplex, in whole numbers). A link that
   closes a circle goes back up. There are two ways, as a group's parts may be far apart: by the links alone, or with each group in one piece. Both are placed,
   and the one that costs less is drawn (`FlowLayout.Cost`: crossings, turns, length, size).
2. `FlowTree` puts everything in boxes: a group is a box in its box, a link that passes rows has a lane in each, and its words have a place in a row of their
   own. **What is in a box has one order for all its rows**, so groups are always rectangles around exactly what is theirs, whatever
   the order is.
3. `FlowOrder` looks for the order with the fewest crossings, within a number of steps (`MostWork`), not a time.
4. `FlowSizes` breaks the words, and says where on a part's side each link starts and ends. Links that look the same leave a part together;
   **each arrives at a place of its own**, or it could not be told whose head it is.
5. `FlowAcross` puts everything apart across, with as many links straight as can be; `FlowTracks` gives each link that goes aside a track of its own
   between two rows, and `FlowAlong` makes the room for them.
6. `FlowDrawing` writes the elements, in layers: groups, parts, links, headings, words.

Pieces of a chart that no link and no group holds together are placed one by one and then packed (`FlowPacking`): in rows about as wide as a page,
below each other when the chart goes to the side, single parts last.

**As the app draws what it reads, `DiagramFacts` sees no mistake of `SaidFlow`.** `FlowReadingTests` does: links, heads, words, lengths, shapes and
groups expected **by hand** for every form, the links of the random charts by the list their writer kept, and what the library draws of the
same text. A new form gets its cases there. Links are read as `flow.jison` and `flowDb.ts` of Mermaid 11.4.0 read them:

- The first end of a link's own family ends its words (`--`, `==`, `-.`); one of another family is words. So `-- a === b -->` is one link.
- An `x` or `o` that touches the dashes is part of the line: `--over-->`, `-- no-->` (Mermaid writes "n") and `---ops` show as text.
- `<---` has no head, and is one row longer. `<===` is drawn thin there, and shows as text, as does a head at the start alone with words.
- `A&B` without spaces is one name, and shows as text.

It is not done through the library's hook for a layout: that is one switch for the whole process, and stands behind the library's
own reader, which refuses forms Mermaid allows (`A --words--> B`, `a/b`, `A --> |"x"| B`). Nothing falls back to the library: a chart
that cannot be placed shows as text.

It follows Mermaid where that decides what is said: a part is in the first group that ends with it named, the last shape and label
count, a longer link goes over more rows, `~~~` only keeps a distance, `\n` breaks a line. A link between a group and what is in it, two
groups in each other, and a group and a part of one name are refused, also for `~~~`. `FlowLayoutTests` measures the drawing by itself (`FlowMeasure`), without
`DiagramPlaces`: hard cases by name, and 400 made from fixed seeds (`RandomFlowcharts`). A failure names its seed.

A **state diagram** has groups and links too, but starts, ends, forks and notes as well. The library still places it, so what it puts on each other there still shows as text.

## Git graphs

The library knew no cherry-pick and put long names and tags on each other, so the app places **all** git graphs itself.
`SaidCommits` reads the text into a `GitGraph` (branches in their order, commits with their lines), and `GitLayout` draws that. There is
nothing to search for: **each commit stands after the one before it** in the text, and each branch has a lane. Worked out as if it
went to the right, and turned at the end:

- A commit begins where its own lane is free of words and lines (`GitSizes`), so no words meet. To the right, commits on different lanes may
  so stand closer than their words are wide, as the drawing is made smaller to fit the page, but never closer than `GitLayout.Step`: along
  is the order in time. Down and up, each has a row of its own. To the right, tags are above the dot and the name
  below; down and up, both are to the right of it. Words are always level.
- A line between lanes crosses them only where each of them is free, at a place of its own. A new branch turns off right after
  the commit it starts at, a merge comes in right before its own.
- A line that would run over later commits of its lane (a cherry-pick of an old one) goes on a track of its own between two lanes.
- A line has the colour of the branch it comes from, or that it starts. A cherry-pick's is dashed: it is no part of the history.
  Branches past the eighth have the colours again, as the lane says which it is.

It is read as `gitGraph.langium` and `gitGraphAst.ts` of Mermaid 11.4.0 read it, and what they refuse shows as text with the reason
(`DiagramSaid.Refusal`): no space before a colon, a direction only with one after it, a name in no quotes only of ASCII and not beginning with
`title`. A type given to a merge takes the place of its double dot. Where the app does otherwise:

- Mermaid makes up a name for a commit without one. Here it has its message, or nothing.
- A second commit of one name (Mermaid lets it take the place of the first, as its own parent) and a merge that brings nothing new (a line
  that cannot be seen) show as text.
- `GitSettings` follows `mainBranchName`, `mainBranchOrder`, `showBranches` and `showCommitLabel` in an `%%{init}%%` line before the first
  statement; in front matter they show as text.

As for flowcharts, `DiagramFacts` sees no mistake of `SaidCommits`: `GitReadingTests` has each form with what it means **by hand**, and a new
one gets its cases there. `GitLayoutTests` measures the drawing by itself (`GitMeasure`): hard cases by name in all three directions, and
300 made from fixed seeds (`RandomGitGraphs`), compared with the list their writer kept. A failure names its seed.

## What is drawn

These are the kinds Azure DevOps lists for a wiki. "Shown as text" is always with the reason.

| Kind | Drawn | Shown as text because of |
|---|---|---|
| Flowchart, `graph` | parts, shapes, links, labels, groups in groups, links to groups and back to where they start | `--x`, `--o` (also `---ops` and `-- no-->`), `A&B`, `**bold**`, `` `code` ``, new `@{}` shapes, pictures and tags in a label, a link between a group and what is in it |
| Sequence | all arrows, notes, blocks in blocks, `rect`, `box`, activation, numbers, participants created and destroyed | half arrowheads (`-\|\`), `@{}` shapes of participants, `deactivate` of one who is not at work, a line after one is destroyed, a box around some who do not stand beside each other |
| Class | also generics, namespaces, a note | `()--`, static `$`, relations with two ends, `*..` and `o..`, an annotation before its name, a `~` around no type |
| State | also groups, choice, fork, notes | notes that lie on other states, `--` between regions, history, a second description, an empty group |
| Entity relationship | also a key | two keys on a column, names in quotes, cardinality in words |
| Gantt | without the line for today (said below it); `crit`, `milestone`, and `done` or `active`, also together; `axisFormat` with days, months, weeks and years | `excludes`, `includes`, `until`, hours, a milestone with a length that shows, `done` with `active`, a tag twice, a date or name it does not know |
| Pie | all | a slice of 0, two of one name |
| User journey | all | a score outside 1 to 5, more than eight people (there are eight colours) |
| Requirement | all | a field it does not know |
| Git graph | all: messages, many tags, types, `order`, `merge`, `cherry-pick` with `parent`, `LR`, `TB`, `BT` | what Mermaid refuses, a name used twice, a merge that brings nothing new, HTML or a backslash in a name |
| Timeline | all | `<br>`, a colon without a space after it |

Any other kind (`mindmap`, `C4Context`, ...) and settings in front matter or `%%{init}%%` that change what is shown: as text.

**Drawn, but not as the text asks, and said below the drawing** (`DiagramSource._notFollowed`): its own colours (`style`, `classDef`, `rect`,
`box`, a theme, other settings of its look), a direction inside a group, a git graph's `rotateCommitLabel` and `parallelCommits` and the message of a commit that has a name too, a Gantt chart's `tickInterval`,
`weekday` and an `axisFormat` with a letter not in `GanttAxis.Specifiers` (hours, `%-d`), the
comments on an entity's columns. Not said: bold inside a line. A title in front matter is read as YAML writes
one value on one line; another form shows as text.
`click` and `link` lines do nothing. A line into a group may go behind its heading.

## Limits

The text comes from others, and the library stops by itself in time only for some kinds: an entity diagram kept it busy for 14
seconds and a requirement diagram for 10. So the text is limited **before** the library is called: its length, lines, a line's length, and per kind
how many links and how many more links than parts (`DiagramStatements.Most`; "A & B --> C & D" is four). Links are counted before they are made: a line can mean thousands. Reading a line has a
limit too. A sequence has at most 60 who take part, 600 steps and 16 blocks in each other; a flowchart 250 parts and groups together, 160 links and 16 groups
in each other. The app's own placing looks at its time in every step and stops when it is up (`DiagramDrawing`), and is then tried once more.
After it: how large the drawing and how many shapes. `DiagramLimitsTests` holds the worst cases; it checks that they are
refused, not a time.

One is drawn at a time, however many a page has. Eight at the edge of the limits take up to 12 GB of short-lived memory in all, but
never more than about 20 MB at once (December 2026).

A result is kept for the text only when the text decides it. One that ran out of time, or failed in a way nobody foresaw
(`Drawn.IsKept`), is tried once more the next time it is shown, as a busy moment must not last until the next start. The second
answer is kept: the library cannot be stopped at a time of ours, and an entity diagram that took 5 s took them each time.

## An upgrade of Mermaider

It is a young library that changes often. Its version is pinned at 0.19.0: 0.20.0 to 0.20.2 (December 2026) draw a class
relation's number of the first end beside the second end (`Customer "1" --> "0..*" Order`), which `DiagramPlaces` rightly
refuses. Before another one:

1. All of `Shared/Design/Diagrams` in the tests. `DiagramStatementsTests` has a case for each form that is drawn and each that is
   not: a form the library begins to draw may move, one it begins to leave out must be refused.
2. The names it gives in its SVG (`class`, `data-…`, markers) are what `DiagramFacts` reads. One that changes shows every diagram of
   the kind as text, so it is noticed; `A_piece_taken_out_of_a_drawing_is_noticed` says whether the comparison still sees each loss.
   `A_thing_moved_onto_another_is_noticed` and `What_lies_on_a_word_is_noticed_whatever_it_is_a_part_of` say the same of places. A
   repair that is no longer needed goes. Look at the wiki page "Diagrams" in both themes for the rest.
3. A new element, class or marker in its SVG gives the text box for everything that uses it. Add it to `DiagramSvg` after reading what
   it means, never by letting unknown ones pass.
4. The time of the largest texts `DiagramStatements.Most` lets through, for the kinds with links.
5. The size of the published app and [its start](platform.md#start-up-path), and the licences
   ([Publishing](../../AGENTS.md#publishing)).

## On the phone

The phone app draws the same diagrams with the same code and limits, so what is drawn there and what shows as text is the same.
Its views are its own: `Controls/DiagramView`, a stand-in with the desktop's name and constructor, so the linked
`MarkdownView.Diagrams.cs` puts it into every text (a comment's Preview too), and `Screens/LargeDiagramView` over `LargeDiagram` and
`DiagramCard` in `DevOpsDeck.Phone`.

- **When it draws**: the phone builds a whole text at once, so the view itself draws only within one screen of what is in sight, and
  not under another screen. Before it is drawn it is one line, "Drawing the diagram…".
- **Its height is known late**: a card that begins above what is in sight moves the page by what it grew, and nothing grows while a
  finger rests on the page (`Shell.IsTouched`).
- **The line under it** is "Too wide to read here. Tap to open it large" when most of its letters would be under 10 dp, else "Tap to
  open it large" (`DiagramCard.Hint`).
- **What cannot be drawn** has its kind, the reason and its text, and "Open in browser" where the text has an address of its own.
- **Large** it starts with its words at the text's size, where the drawing begins: a side too long to fit shows its top or left edge
  when the first part (`DiagramPicture.Start`) is then in sight, else that part is in its middle, never an empty corner; a side
  that fits is in the middle. Two
  fingers change the size about the point between them, one moves it, two taps go between that size and all of it. The
  middle stays when the phone is turned. The app draws beside Android's bars here as everywhere, never under them.
- **The buttons lie on the drawing**, which has the whole screen: back and the name at the top left; copy, share and the
  browser at the top right; `-`, `+` and "Show all" at the bottom right. Each is at least 48 dp on a solid round
  `Surface.Raised` with a thin border, nothing between them. One tap hides or shows
  them, once no second one has followed (`Waited`); with a screen reader on they never hide, and hidden ones are only
  unseen and untouched, so other services still find them.
- **"Show all" and the first look** use the largest free part (`LargeDiagram.FreeOf`): upright between the buttons above
  and below; on its side also between them left and right, so a tall drawing gets the whole height.
- **The typeface** is Inter also here, for diagrams alone: the room for words is reckoned from it. It and `Mermaider` are loaded with
  the first diagram and never at the start.
- **A screen reader** has "Flowchart diagram, open it large", and in the large view the name and then the text. Both are the name: on
  Android a help text is read in the name's place.
- **Five seconds, not two**, may the library take (`DiagramDrawing`). On the emulator the first diagram after a start took 0.2 to 0.4 s, the
  others of the page "Diagrams" 10 to 60 ms, and the largest within the limits 0.2 to 0.6 s (December 2026); a real phone may be several
  times slower, and was not tried.
- A `DiagramScreen` holds the text, so it is never saved: after Android stopped the app, the page under it opens.

`DiagramCardTests`, `LargeDiagramTests` and `NavigationTests` hold this; how fingers reach the view is seen on the emulator only.

## Fixtures

`tools/fixtures/diagrams.py` has one of each kind, three flowcharts, two git graphs, and five that are shown as text; `make_wiki.py` writes them as the pages "Diagrams"
and "Shown as text" (`--view wiki --action "open-page:/Diagrams"`).

**Not compared with Azure DevOps**: its own drawing places parts otherwise, and which version of Mermaid it uses is not known here.

What must change together: a kind or form: `DiagramStatements`, its `DiagramSaid`, `diagrams.py`, the table above, `DiagramStatementsTests`, `DiagramFactsTests`, `DiagramPlacesTests`,
and for a sequence `SequenceLayoutTests`, for a flowchart `FlowLayoutTests` and `FlowReadingTests`, for a git graph `GitLayoutTests` and `GitReadingTests`, each with its generator. What the desktop's `DiagramView` gives `MarkdownView.Diagrams.cs`: the phone's too.
