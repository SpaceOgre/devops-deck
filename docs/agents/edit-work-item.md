# Edit a work item guide

Shift+E, **Edit…** in the work item pane, the palette and `--action edit` open one form for a work item: title, assigned to,
state, parent, tags, and those of description and acceptance criteria its type has. Read it before changing the form, what it
sends or what it keeps. See also [Actions](actions.md) (the review step) and [quirks](quirks.md#quirks-found).

## What must stay true

- **Built from a read of its own.** `EditWorkItem.ReadAsync` reads the item again when the form opens, never what a list or
  the pane holds; the revision tested is that read's. Then the type's fields, its states, the parents, the signed-in user.
  Without the item or its type's fields the form does not open; the others only narrow it, with the reason.
- **Only what the person changed is sent.** `EditedChanges` holds the changed fields against the item as read, and
  `Operations` is the one place that turns them into a PATCH: `test /rev` first, then only those. A text whose line endings
  alone differ is not changed (a text box writes its own), and in a changed one each line left alone keeps its own ending (`TextChanges.WithEndingsOf`). Nothing else is
  normalised: a tab or a no-break space someone typed is a character.
- **A long text can be typed in only when Azure DevOps marks it as Markdown, or it is empty** (`EditTextKind`). HTML, and text
  without a mark, is shown with Open in browser and never sent: Markdown is for good. A changed text goes with its format. HTML can be
  [made Markdown](#html-made-markdown), only when asked.
- **The form holds its own item.** Its id, connection and read are fixed when it opens, so a selection that moves changes
  nothing; a choice made while it is still read opens nothing.
- **Someone else's change is never written over unseen.** After any refusal with an answer the item is read again; another
  revision is a conflict, whatever the refusal's words. Nothing is saved, the text stays, and **Show their change** lists every
  field that differs (`OtherChange`), also those the form lacks. Only then does **Put my changes on the new version**
  work; tags are added to and removed from theirs. A field both changed has **Use theirs**: it puts
  their value in the form **and makes it what that field is compared with** (`EditedItem.With`), so it is no change of the
  person's, and typing on is an edit of theirs. Which rows say "You changed it too" is worked out on every edit (`MarkBoth`).
  A conflict at Save opens the same form again. A text that became HTML meanwhile leaves the person's own to copy.
  A field put back as it was during a conflict says that theirs will be used.
- **[Images](images.md) added to a Markdown text** are uploaded by Save, after the review, never by the check, which sends the
  text with their names. The PATCH then has their addresses. They are kept with the typed text.
- **Always reviewed, no Undo.** The review (`EditReview`) names each field, old to new, and a text's lines behind Show; a
  completed or removed state, and a new tag, say what they mean. `validateOnly=true` checks it before Save. A rule's
  refusal shows at the field its words name, else in the dialog.
- **Sent once.** The PATCH is not repeated after a 503 (`PatchJsonPatchOnceAsync`). Without an answer the notice says it is not
  known; Edit reads the item again and shows what is not saved.
- **Typed text is kept** when the form closes, until the app closes: in memory, by organisation, project, item and person
  (`WorkItemEditStore`, an [unsent draft](actions.md#actions) that `IsPersonal`: Connect and Replace the token say that it goes
  when another person signs in, and drop it once the new token is saved). Edit brings it back on the revision it was typed on, so a change
  since then is a conflict to look at. The notice has Discard, the form Start over; closing the app, Disconnect and a switch ask.
- **After a save** the pane shows the answer (`WorkItemEditing.ShowSaved`), so the list's one refresh reads nothing more for it.
  The same item in another pane or tab keeps its old values until its own next read (its list's refresh, a shown tab's beat,
  F5). Nothing is saved on them: Edit there reads the item first, and every other write tests the revision it shows.

**Parents** are the open items of the backlog level above (`EditWorkItem.LevelOf`), read as for
[New user story](work-items-sprints.md#new-user-story). The parent is off, with why, when the type is on no level, the links do
not name one parent plainly, or it is in another project. People are Nobody, Me and those on the loaded items.

## HTML made Markdown

**Edit as Markdown…** on an HTML text converts it in the form (`HtmlConversion`); opening the form never does, and nothing is sent
before Save. Saving is for good, so the box has a warning and **Keep the older formatting** (which drops what was typed there),
and the review says it again. A text only converted can be saved: "Only its format changes".

- **One loss is enough to refuse.** The text stays as it is, the losses are named in plain words, and only Open in browser is left
  for it; the other fields can be saved. `HtmlMarkdown`, which shows HTML, drops things quietly: never decide by it.
- **An allowlist decides.** Every element, attribute, class and style that `HtmlConversion.Reader` does not name is a loss, and so is
  HTML a browser would have to guess about (a tag not closed, an unknown entity: `HtmlTree`), and a text over 100,000 characters.
- **Nothing leaves unseen.** The words, links and images of the HTML are compared with those of the blocks read from it (`HtmlContents`).
- **The result is read back** with the view's parser and compared with the HTML: words, look, links, images, structure
  (`MarkdownBlocks.Shape`; a no-break space counts as a character). A difference is "a layout Markdown cannot repeat", as in `<b>Note:</b>text`, where bold cannot end.
- **It belongs to the HTML it was made from** (`EditedChanges.ConvertedFrom`, with the Markdown it gave: a text is converted once, when asked), also when kept and opened again. Over someone's newer HTML
  a typed text is left to copy; a mere conversion goes, and their row says so; Use theirs brings their HTML back, to read.

Carried over: paragraphs, line breaks, headings, bold, italic, struck text, code, lists in lists and their first number, quotes, rules,
tables with one heading row and one line per cell, links and images with their exact http(s) address. Text that looks like Markdown,
a mention, `#1`, an emoji name or an address is escaped, so it stays text.

Losses: mentions of people and items; underline, colour, background, another font, size or weight; raised or lowered text; indents and
alignment; merged cells, a table without a heading row, a caption, several lines in a cell; an image with a size, or in the text itself;
a link that is no web page, or has no text; other list marks; formatting in code, and code of spaces alone; hidden comments; anything unknown.

Noise, left out without a word (`HtmlConversion.Look.cs`):

| What | Why nothing is lost |
|---|---|
| Black, `rgba(0,0,0,.9)`, `windowtext` and `--text-primary-color` or `--palette-black` by their whole names (a faint shade such as `--palette-black-alpha-4` is a colour); a white or transparent background | the default, which a dark theme has to replace |
| Azure DevOps's own fonts, 14 px outside a heading, 100%, 1em | what its editor writes for plain text |
| `box-sizing`, line height, space above and below, margins and paddings of 0, word breaking, `orphans`, `widows` | spacing, which Markdown leaves to the page |
| Values that switch something off (`normal`, `none`, `inherit`), the element's own `display`, a list's or its item's own mark | they change nothing |
| Borders, padding and width of a table, `max-width:100%` of an image, a span of 1 | a Markdown table and image have their own |
| Several empty lines after each other become one, and so does a line of no-break spaces alone; empty lines at an end, and an empty heading, quote or list, go | Markdown has one gap between paragraphs, and none of them holds a word |
| How many ordinary spaces part two words, and the look of a space | HTML shows one; a no-break space in a line with words is kept |
| No-break spaces at the edges of a table's cell, only there | editors fill a cell with them, a Markdown cell has none at its edges; one between two words is kept |
| A `<pre>` of nothing but spaces, and empty lines at the end of any | there is no code in it |
| `id`, `lang`, `dir=ltr`, a link's `target` and `rel`, the classes `x-hidden-focus` and `MsoNormal`, spans that say nothing | they hold no words and no look |

## Requests

| When | Requests |
|---|---|
| The form opens | the item (`workitemsbatch`), its type's fields, its states (cached a day), the signed-in user (once per connection), the team's areas and backlog settings (cached), the parents (WIQL and a batch) |
| Review | one PATCH with `validateOnly=true`, after the project check every write makes |
| Save | [the uploads](images.md#sending) of images added to its texts, the same PATCH without it, then the list's refresh |
| A refusal | the item once more, and its new parent when that is not listed |

## Documented and assumed

- Documented (Work Items - Update, 7.2-preview.3): `PATCH _apis/wit/workitems/{id}` with `validateOnly` and `$expand`; the
  samples `test /rev`, `remove /relations/{index}` for a link, `add /fields/System.AssignedTo` with `""` to clear it, and
  `add /multilineFieldsFormat/{field}` after the field's own operation (`"markdown"` there, `Markdown` in the blog below).
- Documented (the blog "Markdown support arrives for work items", July 2025): the format operation works for any large text
  field; a field once saved as Markdown cannot go back to HTML; the HTML to Markdown conversion is only in the web page.
- Assumed: what an update without the format operation does to a field's format is not said, so every changed text names it,
  also one that is Markdown already. `remove` empties a text and the tags. A new parent is a `remove` and an
  `add` of relations in one PATCH, and the index is the link's place in the batch read's `relations`. `$expand=all` brings
  the format and the links in the answer (without them the pane waits for its next read). Every type has the title,
  state, assignee and tags. How a failed `/rev` test is answered is not documented: the app reads the item again instead.
  A rule's refusal names its field as "Rule Error for field X".
- Documented for comments only: `@<user id>` as a mention in Markdown (Use @mentions). Nothing says it for a field, so a converted mention is a loss.
- Documented (release notes of sprint 156): people, work items and pull requests can be mentioned in all long text fields; `@` there
  notifies as in a comment, `#` makes a link between the two work items.
- Assumed: `@<user id>` is a mention in a Markdown field too, and a text saved through the REST API notifies and links as one saved on
  the web. If not, the web shows the id as text. The review therefore says "may link".
- Assumed: Azure DevOps reads the escapes and tables of a Markdown field as our parser does (CommonMark; its Markdown guidance says a
  backslash escapes a character), and an image in HTML keeps working by the same address in Markdown.
- Not yet tried against Azure DevOps.

## Fixtures and `--action`

`make_backlog.py` writes the types' fields and the answers. A title with "Refused" on 4101 shows a rule's refusal; 4101 has
Markdown texts, 4110 HTML ones, 4120 an unmarked one. After `edit`: `title:<text>`, `state:<name>`, `assignee:<name>`,
`parent:<id>` (0 for none), `add-tag:<tag>`, `remove-tag:<tag>`, `description:<text>`, `acceptance:<text>` (`\n` for a line
break), `preview`, `review`, `show` (a text's lines), `back`, `check`, `show-theirs`,
`use-theirs` (the first field both changed), `keep-mine`, `convert` (the first HTML text not refused yet: on 4110 the description is
refused, then the acceptance criteria are converted), `description-image:<path>`, `acceptance-image:<path>`. None of them saves.

## Mentions

`@`, `#` and `!` suggest in every long text that can be typed in, as [in a comment](pull-request-threads.md#suggesting-while-typing), here and in
[New user story](work-items-sprints.md#new-user-story). One `TextMentions` per text (`Shared/Mentions/`) holds who was chosen in it; a form's box takes
part through `MentionBox.Mentions`, and the dialog's one list goes to the box with the focus.

- **Two forms of one text.** The box shows `@Name`; what is compared, kept, laid on another version and sent has `@<ID>`
  (`TextMentions.Sent`, `EditedText.Mine`). The names chosen are kept beside it, by id (`KeptEdit.People`, `StoryDraft.People`).
- **Only Markdown is typed in**, so only Markdown's form is ever sent. An HTML text stays as it is; converted, it takes a person as Markdown.
- **A person the text named before** shows by name when the app knows it and goes back as it came, to the character; any other id is left as written.
- **A name typed by hand is text**, and notifies nobody.
- **Cut or copied, a mention stays one** in every text and comment of the organisation (`MentionClip`), by key or menu, only when exactly that text is pasted.
  A form's box tells its cuts and pastes for as long as it is there, not only while it has the focus: its menu takes that.
- **The review** says per text who is newly mentioned and which work items are newly named (`NewlyNamed`): not what was there before, nor the item itself; or
  that they could not be read. Who shares a name with anyone in the text before or after has the sign-in name too. Their change shows names the same way.
- A new story suggests the team and the items the app holds; it has no people of its own.

The phone changes [one long text at a time](android-writing.md#changing-a-long-text-of-a-work-item); which texts can be typed in is shared (`WorkItemLongText.KindOf`).

What must change together: `EditWorkItem*.cs`, `Edited*.cs`, `EditReview*.cs`, `OtherChange`, `TextChanges`, `WorkItemEditing`,
`WorkItemEditStore`, `WorkItemsClient.EditAsync` / `ValidateEditAsync`, and `EditWorkItemTests`, `EditedChangesTests`, `HtmlConversion*`, `HtmlContents`, `HtmlTree`, `MarkdownBlocks` and `HtmlConversionTests`,
`EditWorkItemWindowTests`.
