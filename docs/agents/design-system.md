# Design system guide

Tokens, themes, icons, shared controls, the rules for views, contrast, the gallery and the app icon.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. Every `--action` name it mentions is also in the [arguments table](running-and-screenshots.md#fixture-mode-and-app-arguments).

## Bulk folding lists

Use the quiet, text-labelled **Expand all** and **Collapse all** actions in the list header above its viewport. Keep the two actions together with room for their labels at the minimum pane width. Normal button focus and the list's local palette entries make them available from the keyboard.

## Design system

A compact developer tool, dark first, with a light theme and the same look on Windows and macOS: our own
theme on top of Avalonia's Fluent base. Everything lives in `Shared/Design/`, in the app except the files without
Avalonia types that [Core](core.md) holds (`FileType`, `HexColour`, `StatusKind`, `BadgeTone`, `Diff/`'s model and most of
`Markdown/`'s rules):

```
Tokens.axaml            the design tokens: colours (ThemeDictionaries Dark and Light), spacing, radii, type, sizes
FileType.cs             a file's kind by its name: the one mapping to words, icon and colour (see "File kind icons")
Icons.axaml             our outline icon set as StreamGeometry (Icon.PullRequest, Icon.Search, Icon.MergeQueue: a branch with
                        a row of dots trailing from it, ...; see "Rail icons")
StockControls.axaml     control themes for Button, CheckBox, ListBoxItem, ToolTip, Separator, ScrollBar
Theme.axaml             app-wide styles: window defaults, text classes, the default focus ring; a dialog's
                        ContentControl has class dialog-body, not clipping its buttons' focus ring (DialogFocusRingTests)
Controls/               shared controls and their themes (Controls.axaml): GlyphIcon, FileIcon, ColourIcon, StatusDot, ColourDot,
                        StateLabel, Badge, KeyHint,
                        ListRow, SectionHeader, ConfirmDialog, CarefulPress (a button no Enter or double click presses), SearchPicker (+ SearchPickerItems<T>),
                        CheckListPicker (+ CheckListItems: tick several of a long list, with a search box),
                        ComboField (+ PickOption: a typed value with suggestions that filter as it is typed),
                        TitleFirstRowPanel (row parts by Role), ActionButton, PageToolbar (Extra: a page's own button), ErrorBanner,
                        DescriptionBlock, MarkdownView (see "Markdown"), MarkdownDetails (a <details> section's row),
                        MentionChip (a #123 or !123 mention), PersonMention (a @<GUID> mention, a button: @Name, or
                        "@unknown user"), PersonCard (a person's card in an overlay popup: the picture large, the
                        name, the sign-in name when known, Copy; see "Person card"), LinkButton (a Button that tells a Ctrl+click apart), KeyHintParser,
                        ReadableWidth (a detail pane's content stops at Size.PaneContent.Max, left; see "Readable width"),
                        TabBar + TabBarItem (a detail pane's tabs: title, count with an optional part in the waiting
                        tone (`CountAttention`, "1/3") and its words for the tooltip, shortcut; selected, hover, focus),
                        FilterChip (an active filter that a click removes; `IsRemovable` false: no close mark, a
                        click opens what it says),
                        Avatar (a person's picture over their initials; see "Avatars"),
                        CodeBox (code in the app's own TextBox, monospace, with line numbers on the same lines and an
                        error's line marked in the gutter; ErrorLine, CaretLine), ColourChoice (+ ColourSwatch: round
                        swatches, "none" as a slashed ring), ReorderRow (a row the user orders: its fields, then Move
                        up, Move down and Remove; Alt+Up and Alt+Down),
                        CommentBlock (one comment of a discussion: author line over its body, a reply indented on a
                        rule; see "Rules"),
                        SettingCard + SettingRow, Switch, ProjectRow (which project a page shows), ChoiceButtons, SideMenu (see "Setting rows"),
                        PriorityRowPanel (a row line whose parts give way in a stated order: the pull request row),
                        FitSwitch (full or compact form), TagChips (tags, then "+N"),
                        PaneFrame (a pane the keys go to: the focus frame while active), PaneChip (the footer's
                        "Detail · !4821"), PaneFooter (a pane page's one footer: chip, keys, hide keys),
                        ItemTab + ItemTabStrip (the side pane's tabs: an item each, raised like a browser's tab,
                        with the "+N" overflow menu; ItemTabStripLayout.cs is their width rule),
                        DiffView (a file's diff drawn row by row, virtualised: numbers, marks, words, colours, gaps,
                        selection and copy; see "Diff viewer"),
                        LogView + LogLines (a job's log: toolbar with find, and the drawn, virtualised lines)
LogText/                a log for showing, no Avalonia types: LogDocument.cs (LogDocument, LogParser, LogLineKind:
                        lines, kinds, times, groups, ANSI stripped), LogOutline.cs (folds, and LogSearch: find)
Markdown/               MarkdownView's rules: MarkdownText (pipeline, comments, image sizes), MarkdownLinks,
                        IMarkdownImages, WeightedTables, MarkdownImageLoads, MarkdownTheme.axaml (MarkView from tokens),
                        DetailsSections (<details>), InlineHtmlTags (<code>, <b>, <br>, …), HtmlMarkdown (work item HTML),
                        Mentions (#123, !123, @<GUID>), PathBreaks, EmojiPresentation, MarkdownRenderers (ours in MarkView),
                        code colours: CodeLanguages, CodeTokenizer, SyntaxScopes, CodeColours, PendingWork
Diagrams/               Mermaid diagrams: drawn and shown large; reading and checking them is in Core (see diagrams.md)
Diff/                   the diff model, no Avalonia types: DiffText (bytes to lines: encoding, line endings, final
                        newline), MyersDiff (lines and words), FileDiff (hunks, word changes, notes), DiffLayout (rows in
                        either mode, gaps, changes, positions)
RowDrag.cs              dragging a list row: the card that follows the pointer (Controls/DragCard), the cursor of a drop, no tooltips
HandCursor.cs           the hand that holds a dragged row (a Clarity icon), drawn into a bitmap at the window's scaling (tokens Cursor.Hand.*)
ListKeyboard.cs         the key router's view side (Shared/Panes/PaneKeys): keys, copy, pane focus kept in step with the keyboard focus
RowContextMenu.cs       a list row's right-click menu: Open beside (IOpensRowsBeside), Copy id, Copy link, Open in browser
ListSelection.cs        shows a page's IRowSelection on each of its ListBoxes, one way (see "Adding a list slice")
ListPaneSplitter.cs     the draggable list/detail divider, saved through Shared/Settings/ListPaneWidth, kept by PaneLayout
ItemTabStripLayout.cs   how the side pane's tabs share the strip: full, compact, then "+N" (the active tab always shows)
ResourceGeometryConverter.cs  an icon key from a view model (Icon.Story) to its geometry
HexColour.cs            a colour read from data (6 or 8 hex digits), and HexColourBrushConverter to show it
IconColour.cs           a colour from data made readable on the theme's surfaces (ColourIcon at 3:1, a span's text at 4.5:1)
CssColour.cs            a plain CSS colour as Markdown's span writes it
Contrast.cs             WCAG contrast; ThemeChoice.cs picks dark/light; StatusKind and BadgeTone enums
Gallery/                the style gallery (--gallery) and the three-pane composite
```

### Rules

- Views use tokens and shared controls, never literal colours, font sizes, margins, paddings or sizes:
  `Background="{DynamicResource Surface.Panel}"`, `Margin="{StaticResource Inset.4}"`,
  `Spacing="{StaticResource Space.2}"`, `<TextBlock Classes="small muted" />`. Colours are `DynamicResource`
  (they change with the theme); everything else is `StaticResource`.
- A detail pane's header and scrolled content go in a `ReadableWidth` (they stop at `Size.PaneContent.Max` on a wide
  window); an open diff, an open job log and anything that scrolls sideways by design keep the whole pane. See
  "Readable width".
- The Sprints page's Plan view shows its two lists while each gets `Size.PlanSide.Min`, else the one the keys are on.
- Colour is for status (`Status.*`), environments (`Environment.*`, the profile's choice), a sprint's phase (`Phase.*`) and a file's kind
  (`FileKind.*`, only its icon: see [File kind icons](#file-kind-icons)); the rest is neutral. Actions, selection and focus use `Accent`; destructive actions `Danger`.
- `Accent` is soft cyan. In the dark theme it is a light colour, so what
  sits on it is dark: always `Text.OnAccent`, never `Text.Primary` or white. In the light theme it is a deep cyan with
  white on it. `Status.Running` is a deeper blue than cyan so that the two stay apart; a new status or file kind colour
  keeps its distance from `Accent` too. With a rare form of colour blindness cyan and `Status.Succeeded` look
  alike, so a status always has its shape as well.
- Code in Markdown has its own tokens, used only by the code colours (see [Markdown](markdown.md#markdown)): `Syntax.Keyword`,
  `Syntax.String`, `Syntax.Comment`, `Syntax.Number`, `Syntax.Type`, `Syntax.Function`, `Syntax.Punctuation`,
  `Syntax.Added` and `Syntax.Removed` (diff lines); plain code is `Text.Primary`. Each reaches 4.5:1 on the code
  block's surface, `Surface.Raised`, in its theme.
- `Diff.Added.Tint`: lines changed while writing.
- A diff's lines use `Diff.Added.Line` / `Diff.Removed.Line` behind the row and `Diff.Added.Word` / `Diff.Removed.Word`
  behind a changed word (`Syntax.*` and `Text.Primary` reach 4.5:1 on all four; see
  `TokenContrastTests`), the `+` and `−` marks in `Status.Succeeded.Foreground` / `Status.Failed.Foreground`, and
  `Diff.Selection` for selected text; colour never carries the change alone (the mark column does too). The matching
  word is `Diff.Word.Match` with its `.Border`, a found place `Diff.Find.Match` and the current one `Diff.Find.Current`
  (each with a `.Border`, the current one drawn 2 px): the fill is under the code, so `Syntax.*`, `Text.*` and the
  status colours reach 4.5:1 on each fill, and each border reaches 3:1 against `Surface.Panel`, `Surface.Raised` and
  the four diff row colours, so a place shows on an added or removed row too (`TokenContrastTests`, both themes).
- `DiffMarkStrip` (`Size.Diff.Marks`) draws a diff's whole file beside its scroll bar: changes in the status
  foregrounds, threads in `Text.Accent`, the word and find places in their borders' colours, on `Surface.Panel` behind a
  `Border.Subtle` rule; each of those reaches 3:1 there.
- Two colours come from data instead of a token, both work items': a state's (`ColourDot`, `StateLabel`) and a type's
  (`ColourIcon`). Teams pick them in Azure DevOps and know their items by them, and a token cannot tell two states of
  one category, or two types, apart. Only a dot or an icon takes them, never text, so the text contrast rule holds
  whatever the colour. The dot has a neutral `Border.Strong` ring so a white dot on the light theme or a dark one on
  the dark theme still shows (one `Ellipse` with fill and stroke), and without a readable colour it falls back to a `Status.*` token. An outline icon has no
  ring to lean on, so `ColourIcon` darkens or lightens the colour in its hue until it reaches 3:1 on every surface of
  the theme (`IconColour.Readable`) and falls back to `Text.Secondary` without one. View models carry them as a
  `HexColour`, never an Avalonia type; the view converts them (`HexColourBrushConverter`, `ColourIcon.Colour`).
- A line in place of a section's rows (none, loading, an error) sits where a row's text would: `Inset.RowLine` (the
  row's sides, 8 px from the rule) or `Inset.RowLine.Flush` where the rows have no side inset (the pull request pane).
- `ErrorBanner` wraps its message at every width (a grid: text in a horizontal stack never
  wraps; `ErrorBannerTests`).
- A page's short lists use the `AllRowsPanel` items panel (a resource in `Controls.axaml`: a plain `StackPanel` that
  realises every row).
- For long lists with group headings, `VirtualizedListBox` owns the scroll viewport. The page supplies the rows, headings
  and notices in scroll order and gives each a data template. Set `SelectableItemType` to the row type so headings and
  notices use plain presenters. Bind `ListSelection.Rows` as for other lists, and avoid wrapping the list in a scroll viewer.
- Show a status with `StatusDot` (`ShowGlyph="True"` where the shape must carry it too), a label with `Badge`
  (`Tone`; `Draft` is the one outlined tone, `Inset.Chip.Outlined` keeping its size with the border), a work item state with `StateLabel`, a shortcut with `KeyHint`, a list row with `ListRow` inside a `ListBox` (32 px, hover, selected and
  focus come from the list item), a group title with `SectionHeader`, and every confirmation before something is
  sent to Azure DevOps with `ConfirmDialog` (under its title what it is about, in normal text, a line of code above it in
  monospace; the technical block is built only while Settings' Show technical details is on). Pick one item from a long list with `SearchPicker` (its view model
  owns a `SearchPickerItems<T>` and binds `Matches` and `Query`); a short fixed list stays a `ComboBox`. Tick several
  of a long list with `CheckListPicker` (`Items` a `CheckListItems`, keyed, with its own search, Show all and tick or
  untick the shown; `Text` the closed button's summary; `Size.CheckList` wide; Esc closes it and gives the focus back to
  its button). Edit code or JSON with `CodeBox` (`Text` two-way, `ErrorLine` marks a line's number in the gutter,
  `CaretLine` puts the caret on a line and scrolls to it; `Size.Code.Line` per line, `Inset.CodeBox` and
  `Inset.CodeBox.Gutter`, at least `Size.Code.Min` tall), choose a colour from a few with `ColourChoice` (a `ListBox` of
  `ColourSwatch`, `Size.Swatch` in a `Size.SwatchItem` ring, `Radius.Round`; the choice ringed in `Accent`), and put a
  list the user orders in `ReorderRow`s (`MoveUpCommand`, `MoveDownCommand`, `RemoveCommand`, `CanMoveUp`, `CanMoveDown`,
  `ItemName` for the buttons' tooltips; `CanRemove="False"` for a row that only moves; `Inset.ReorderRow`, a `Border.Subtle` rule under each). Boxes in a row of several
  are `Size.FieldBox` wide, the unsaved-changes bar
  `Inset.Bar`. Take a value that may be typed or picked from a list read elsewhere with `ComboField` (unlike
  `SearchPicker`, what is typed is the value: the list only suggests). `Text` and `SearchText` two-way (typing sets both
  and opens the list, nothing highlighted, so Enter keeps the typed text; Down opens the whole list or moves, Up moves,
  Enter picks the highlighted option, Esc and Tab close; a click picks only when released over an option, never on the
  list's padding or scroll bar), `ItemsSource` (`PickOption`s: `Value` stored, `Label` shown,
  muted `Detail` or `EndDetail`; `PickOption.Heading`; `PickOptionTemplate`), `EmptyText`, `IsDropDownOpen` two-way, `Hint` (what the value is, muted inside the box:
  a pipeline's name beside its id), `Warning` (one line under it with the `Waiting` dot: a value the list lacks, never a
  block), `Note` (one quiet line: reading, or why the list could not be read), `IsMonospace`, `PlaceholderText`. A value
  set by the view model does not scroll the page to the field (only a focused one may). Its list is drawn with the
  `SearchPickerDropDown` and `SearchPickerItem` themes; a field is `Size.PickField` wide. The Deployments form puts its
  app list `Size.AppList` wide with `Inset.AppList` beside it, and each environment's target in a card
  (`Border.Subtle`, `Radius.Medium`, `Inset.Card`).
- Show a person with `Avatar` (`Person` a `PersonKey`; class `row` 16 px beside a row's author, none 20 px for comments,
  reviewers, approvers and detail lines, `header` 28 px for the signed-in user): a circle with their initials on the
  neutral `Avatar.Background` / `Avatar.Foreground` (never a hue per person: colour is for status), their picture drawn
  over the initials only once loaded (so nothing moves), `Icon.Group` for a group, the name as tooltip. A `ListRow`
  takes `Person` for a reviewer's avatar after its status icon. In a `TitleFirstRowPanel` row the avatar goes inside
  the `Metadata` part, docked before the text (`DockPanel`), so it stays while the text trims and goes when the panel
  drops the part. A click on an avatar outside a list row opens the person's `PersonCard` (class `card`, 96 px,
  on the card itself); inside a `ListBoxItem` the click only selects the row (see [Person card](people-notifications.md#person-card)).
- A comment's likes are `CommentBlock`'s own (`LikeCount`, `IsLikedByMe`, `LikesToolTip`, `LikeCommand`): a ghost
  button with `Icon.Like` and the count at the author line's right, hidden while a likable comment has none (shown on
  hover or focus; hidden, it is not hit-testable), marked with `Surface.Selected` and `Text.Primary` when the signed-in user liked it (pairs in
  `TokenContrastTests`). A discussion without likes (work items) leaves `LikeCommand` unset and shows no thumb. `EditCommand`, `Face` ([reactions](reactions.md#reactions-on-a-comment)) likewise.
- A reviewer's flag is `Icon.Flag` (a pole and a pennant) in `Text.Secondary`, with its meaning in words as tooltip and
  automation name: at the right of a `ListRow` (`Trailing`) in the Reviewers section, and on a pull request or merge
  queue row as a `PriorityRowPanel` part that gives way first.
- `PriorityRowPanel` clips every part to the slot it gives it: `ClipToBounds` for the part's own bounds, and a `Clip`
  of the slot when the part is wider than its slot. Why both: Avalonia arranges a control that has a `Width` of its own
  (an icon, 16 px) at that width, centred on its slot, so a dropped part (a slot of no width) kept drawing over its
  neighbours with only `ClipToBounds` (the row sweeps saw the flag over the badges; `PriorityRowPanelClipTests`). A row's
  part needs no clipping wrapper of its own. A sweep's "where it draws" counts a part's `Clip` too.
- A discussion's comments are `CommentBlock`s (author, avatar and age over the body, which the slice gives as content)
  in a panel spaced `Space.Comment` (16) apart, four times the gap between an author line and its text (`Space.1`), so
  each comment reads as its own unit; every comment after the first has `IsReply` and is indented along a 2 px
  `Border.Subtle` rule (`Edge.ReplyRule`, under the first avatar's centre: `Inset.ReplyRule`, then `Inset.Reply`), and a
  collapsed thread's "N earlier replies" line sits on the rule too. Chosen over a 1 px separator between comments, which
  read as the thread splitting in two rather than as replies. Pull request threads use it in their shared `ThreadBody`
  template (Comments tab and the diff's bands), and the work item pane's Discussion tab uses it too (a flat list, newest
  first, so none is a reply).
- A list of people keeps the reviewers' rhythm: a `ListRow` (32 px, 20 px avatar centred, so consecutive avatars are 12
  px apart), or, where a line may wrap (`ApproverList`: an approver and their comment), `Inset.PersonRow` round a row
  whose dot and avatar stay on the first line. `AvatarLayoutTests` checks the approvers' gap with one to five approvers
  and a wrapping comment, under a stopped stage and in the approval pane.
- **Tabs change the kind of view; a drop-down changes what a list holds.** A page whose views are different things
  (Pipelines: its runs, or its pipelines) shows them as tabs in the title's place (`PageToolbar.Views`, see
  [Page views](shell-and-panes.md#page-views)). A choice of which items one list shows, with saved views of it (the Pull
  requests page's Mine and All active), stays a `ComboBox` in the filter rows.
- `PageToolbar` with `Views` draws a `TabBar` of `ToolbarTab`s where the title was: the title's text size and place
  (`Inset.ToolbarTabs`, `Inset.ToolbarTab`), the same height, the selected tab underlined, an optional `Badge` (tone
  Running). Narrow, the status goes first, then Refresh becomes its icon (tooltip and automation name kept); the tabs
  never shorten or go (`ToolbarViewsPanel`; three with a badge fit `Size.ListPane.Min`). The tab list's automation name
  is the page's title, and a `TabBar` and its items report as a tab list and tabs with a selected state, each named by
  its title, count (`CountDescription` when set) and badge, unless the view sets `AutomationProperties.Name`.
- A detail pane with more than one kind of content splits it with `TabBar` (items `TabBarItem`: `Title`, `Count`, `CountAttention` (a leading part in `Status.Waiting.Foreground`, "1/3"), `Notice`,
  `CountDescription` (the count in words, for the tooltip),
  `Shortcut` for the tooltip, `IsSelected`, `Command`): a bottom rule in `Border.Subtle`, the selected tab in semibold
  with a 2 px `Accent` bar, hover `Surface.Hover`, the focus ring on `:focus-visible`, Left/Right move between tabs and
  Enter or Space picks one. The pull request pane's spacing comes from `Inset.PaneHeader`, `Inset.PaneTabs` and
  `Inset.PaneBody`. A badge's text is centred, so a fixed-width
  letter badge (the Files tab's change letters) stays even.
- The side pane's tabs are `ItemTab`s on an `ItemTabStrip` (bound to `SidePaneTab`s), deliberately unlike `TabBar`: a
  `TabBar` switches sections of one item (flat words, a 2 px `Accent` underline, keys 1–4); an item tab names an item
  (raised on the strip's `Surface.Panel` with rounded top corners (`Radius.Tab`), the kind's icon in its colour, the id
  in mono, a state dot, the title and a close button; the shown one takes the pane's `Surface.App` and a 2 px bar on
  top, `Accent` while the side pane has the focus, `Border.Strong` otherwise; hover `Surface.Hover`; the focus ring on
  `:focus-visible`). They use existing colour tokens only (their pairs are already in `TokenContrastTests`); sizes are
  `Size.ItemTab.*`, `Inset.ItemTab`, `Inset.TabStrip`.
- `ListRow` lays out its identifier, metadata and trailing text in one auto column and leaves out the empty ones, so
  a row without trailing text has no spacing for it (the commit rows' ages used to sit 8 px left of the rows above).
- Buttons: no class (secondary), `primary`, `ghost`, `danger`, `danger-text`; `icon` for a square icon button and `active`
  for the current item of a group. Text classes: `heading`, `large`, `small`, `title`, `secondary`, `muted`,
  `mono` (ids, branches, versions).
- Keyboard focus must always be visible: stock controls show `FocusRing` through the themes; a new templated
  control draws a `FocusRing` border on `:focus-visible` and sets `ClipToBounds="False"` if the ring sits outside
  it (Avalonia 12 clips templated controls to their bounds). So does a templated control that holds such controls at
  its edges (`TabBar` holds its tabs: its clipping cut the ring's top and bottom and the first tab's left edge;
  `FocusReturnTests` checks that no ancestor clips the ring after a Tab).
- Icons are `<c:GlyphIcon Data="{StaticResource Icon.Search}" />`: 1.5 px outlines on a 16 px grid, compiled
  path data, no icon font or images (cheap and Native AOT safe). The path stays inside 1.5..14.5 so the stroke stays in
  the box; a dot is a near-zero line (`M8.75,7.75 L8.76,7.75`), whose round cap draws a 1.5 px dot (a circle of radius
  0.25 drew a faint smudge at 1:1). `IconTests` checks the bounds of every icon. One concept has one icon: a view model
  names it by key (`IconKey`), so a page, its rows, its palette rows and its side pane tabs change together. See
  "Rail icons".
- Fonts: Inter is bundled (`Avalonia.Fonts.Inter`), so text measures the same on Windows and macOS; monospace
  falls back through Cascadia Mono, Consolas, SF Mono, Menlo.
- Emoji draw in colour with the platform's own emoji font; nothing is bundled or downloaded. `Font.Ui` is
  `Inter, Segoe UI Emoji, Apple Color Emoji, Noto Color Emoji, $Default`: Avalonia gives each grapheme the first font
  of the list that has its characters (a missing family is skipped), so an emoji Inter lacks goes to the colour font
  before the system's text font (a keycap, 1️⃣, went to Segoe UI, monochrome, before). An emoji font cannot come
  first: Segoe UI Emoji also draws digits and Latin letters. What the list cannot fix: Avalonia leaves the variation
  selector out when it matches, so a symbol Inter has, written for emoji presentation (❤️, ⚠️, ▶️, ☀️, ⬆️, ↩️, ©️,
  ™️: the symbol and U+FE0F), is drawn by Inter as a monochrome outline. In Markdown every emoji goes to `Font.Emoji`
  (see [Markdown](markdown.md#markdown)); elsewhere (row and header titles, text boxes) those few stay monochrome. A line holding an emoji is
  1.7 px taller at 13 px (17.4 against 15.7): Avalonia adds the largest line gap of a line's fonts, and the colour
  fonts have one; a smaller emoji barely helps (11.7 px still gives 17.3) and a fixed `LineHeight` on Markdown text
  drew a line holding a mention chip over the next one, so neither is done (a chip makes its line taller too). Rows
  have fixed heights, so a title with an emoji does not move them. Windows' Segoe UI Emoji has no flags: 🇸🇪 shows as
  the two letters. A machine without a colour emoji font (a Linux without Noto Color Emoji) draws emoji with whatever
  its system fallback finds, monochrome or the missing-glyph box; the text is unchanged. Checked on Windows 11 only
  (`EmojiTests` asserts the Windows fonts and skips that part elsewhere); macOS is not yet checked.

### Rail icons

The rail's icons take the idea of Azure DevOps' own menu for the same thing, so a page is known at a glance by someone
who uses Azure DevOps daily; each is our own drawing in this set's grid and stroke (no Microsoft icon file, font or path
data is copied):

| Page | Key | Drawing | Azure DevOps' idea |
|---|---|---|---|
| My work | `Icon.Home` | a house | (none; ours) |
| Pull requests | `Icon.PullRequest` | a branch with a node at each end, a second node whose line curves into an arrow pointing back | the pull request mark (unchanged: it was already that idea) |
| Merge queue | `Icon.MergeQueue` | a branch with its node, a fork off it and three dots trailing from the fork (2.4 px on whole units: smaller ones almost vanish at 16 px) | (none; ours) |
| Sprints | `Icon.Sprint` | a calendar page | kept: Boards' sprint mark would be a loop of arrows, which reads as Refresh or our `Icon.AutoComplete` at 16 px |
| Releases | `Icon.Release` | a tag | Tags (unchanged: releases are version tags) |
| Pipelines | `Icon.Pipelines` | an arrow down into a machine | the Pipelines item, not the rocket, which is Azure DevOps' mark for the whole Pipelines group. A pipeline run, the item, shows the same drawing everywhere: one kind, one icon |
| Deployments | `Icon.Deployment` | a row of three boxes at the top with an arrow going up to the middle one | the Deployments item (the boxes at the top: at the bottom it is too close to the Pipelines icon) |
| Wiki | `Icon.Wiki` | a closed book with a line of its title | the Wiki item |
| Settings | `Icon.Settings` | two sliders | (none; ours) |

Each key is the one icon of its kind wherever the app shows it, and code names it only through `Shared/Items/KindIcons`
(a kind with a rail page uses that page's key), so a redraw of the rail reaches every place at once: the rail (the
page's `PageDefinition.IconKey`); a pull request's row, mention chip, palette row, side pane tab and pane
header (`Icon.PullRequest`); a pipeline run's row subject, palette row (`PipelineRunPeek`, and
`PaletteItems` for a pasted link or number), side pane tab and links to it from a release, a deploy target and an approval
(`KindIcons.PipelineRun`, the Pipelines page's icon); a deploy target's row and a deploy approval's row, tab and links
(`Icon.Deployment`: an approval is a deployment's); a version's row and header (`Icon.Release`); a work item before its
type is known (`Icon.WorkItem`; a type has its own icon); a help topic (`Icon.Help`). Toasts carry only the app's icon.
The gallery's Icons section has a row with the rail's icons in its order (`RailIcons`). Views (`.axaml`) name the same
keys with `StaticResource`.

What must change together: a rail page's icon: its key in `Icons.axaml` (with a comment saying what it draws),
`KindIcons` if the key changes, the table above, the gallery's `RailIcons` row, and the committed pictures (every page
shows the rail). `IconTests` checks that every icon is inside the grid, every page's key exists, no two rail pages share
a drawing, a run's, a pull request's and an approval's side pane tab show their rail page's icon (the run's the same
resource as the rail's Pipelines icon), no code but `KindIcons` spells a kind's key, and the gallery's rail row holds
exactly the rail's icons.

### File kind icons

A file's icon tells its kind by shape and by colour, so colour is never the only difference. `FileType` (no Avalonia
types) is the one mapping, by whole name first (`Dockerfile`; `package.json`, `global.json`, `NuGet.config`), then
extension, ignoring case; `FileIcon` (`Kind`) draws it, and its class `muted` greys it as a viewed file's name is
greyed. There are eleven kinds; other program code keeps the older page with angle
brackets in the neutral colour.

| Kind | Files | Icon | Colour |
|---|---|---|---|
| C# | `.cs .fs .vb` | the letters C# | `FileKind.CSharp` |
| TypeScript | `.ts .tsx .js .jsx .vue` | the letters TS | `FileKind.TypeScript` |
| Markup | `.axaml .xaml .html .cshtml .razor` | `</>` | `FileKind.Markup` |
| Style | `.css .scss .less` | a palette | `FileKind.Style` |
| Config | `.json .yaml .yml .xml .config .toml .ini .editorconfig .gitignore .resx` | braces | `FileKind.Config` |
| Project | `.csproj .fsproj .vbproj .props .targets .sln .slnx`, the three whole names | a box | `FileKind.Project` |
| SQL | `.sql` | a database | `FileKind.Sql` |
| Script | `.ps1 .sh .cmd .bat .tf .bicep`, `Dockerfile` | a terminal | `FileKind.Script` |
| Text | `.md .txt .rst .adoc` | a card with M and an arrow | `FileKind.Text` |
| Image | `.png .jpg .jpeg .gif .svg .webp .ico .avif .bmp` | a picture | `FileKind.Image` |
| Code | `.py .java .go .rs .c .cpp .h .kt .swift .rb .php .proto` | a page with angle brackets | `FileKind.Other` |
| Other | the rest | a page | `FileKind.Other` |

Each colour reaches 4.5:1 on every surface a row has, in both themes (`TokenContrastTests`), and none is a change mark's
colour; the marks M, A, D and R are filled squares and the file icons outlines, so the marks stay the strongest thing on
a row. Shown in the file tree (all three places) and on the palette's code search results. File names elsewhere (the
diff's header, comment threads, the coverage tree) have no icon. What must change together: `FileType`, the drawing in
`Icons.axaml`, the `c:FileIcon` theme in `Controls.axaml`, the tokens, this table, the gallery's "File icons" section
and `FileTypeTests` / `FileIconTests`.

### Setting rows

How a page of settings, or any pane that lists things to change, is built. None of these controls knows Settings: a detail
pane may use them as they are.

- **`SettingCard`**: rows on `Surface.Panel` with a rounded outline and a rule between the visible ones
  (`RuledStackPanel`), under an optional heading (`Title`, `Note`, and a "?" with `HelpCommand`).
- **`SettingRow`**: `Title`, `TitleNote` (a few muted words after it), `Description` (at most one short line; `IsProblem` gives
  it the waiting tone), `Leading` (an icon), the control as its content at the right, and `Detail` under both, as wide as the
  row. `MaxDescriptionLines` is for text of any length (the user's own values): cut with an ellipsis, the whole in its
  tooltip. `SettingRowPanel` puts the control under the text where there is no room beside it. The row names its control for
  a screen reader, and a click on its text flips a `Switch`. Class `inner` for a row inside a row's detail.
- **Which control**: on or off is a `Switch`; two or three choices are `ChoiceButtons` (joined `ChoiceButton`s, one
  chosen; Left and Right move, Enter or Space chooses; radio buttons to a screen reader); more are a `ComboBox` or a
  `SearchPicker`; something to do is a button, with "…" when it asks first. No radio circles, and no check box for a
  setting that takes effect at once.
- **`Switch`**: the knob's side says which, never colour alone; its outline is `Accent.Hover` (on) or `Text.Muted` (off), which
  reach 3:1 on `Surface.App`, `Surface.Panel` and `Surface.Raised` (`TokenContrastTests`): do not put one in a hovered or selected list row.
- **`SideMenu`** with `SideMenuItem`s (`Title`, `Icon`, `IsSelected`, `Command`, and `HasNews` for a dot, the style `news`) and plain headings between them: a page's
  menu down its left side (`Size.SideMenu`), one Tab stop, Up and Down show the page at once (`ShowsOnMove`; off in a drop-down).
- A `ghost` button with class `link` reads as a link (`Text.Accent`), also inside a data template.

The gallery shows them all. Checked by `SettingsPageTests`.

### Detail pane pieces

What a detail pane is made of, from the top. The panes take them over one after another; a new pane uses them from the start.

- **`PaneHeader`**: `Leading` (the kind's icon or a status), `Kind`, `Id`, `Place` (a repository) and a `Badge` on the first
  line, with `ReadAt` at its right ("Read 10:30", never a bare time; `IsReadOld`: "Read 10:12, press F5" in the waiting colour).
  `IsKindStrong` where the kind is what one looks for first (a work item's type), with a `Size.Icon.Large` icon.
  Then `Title`, `Project` (only where there are several), and who and where as the content, which wraps.
- **`AttentionBox`**: what needs attention first: `Status` as an edge and an icon, `Title` in words, at most two lines of
  `Detail`, and at most one button (the content). Without a title there is no box. It has the settings card's surface and
  outline: there is no second kind of card. Set `Subject` to the item's id: a screen reader hears a change of the same item, and
  not that another one was chosen.
- **`ActionRow`**: the pane's one row of `ActionButton`s and `ActionMenuButton`s, with More at its end.
  - It never takes a second line. The keys (small and muted, `TextBlock.key`) go first, all of them; then each button gives way at
    the step the view states (1 first): `ActionRow.Shortens` (to its `ShortText`), `ActionRow.DropsText` (to its icon),
    `ActionRow.Leaves` (to More). What states no step shortens, then leaves, from the right. The first button and More never go.
    The rule is `ActionRowLayout`.
  - `ActionRow.IsAtEnd="True"` puts a button at the row's right end, after More (a quiet choice of how the pane looks: the
    wiki page's width and "On this page"); it gives way like any other.
  - **Every action is in the row or in More, with the same key.** Leave out a button that does not apply with
    `ActionRow.IsOffered="False"`, never with `IsVisible`: the row sets that itself. In More a button keeps its words, its
    parameter and whether the view turned it off, and a menu button is a line to read over its own lines, between two rules.
  - `More` takes the pane's own lines (`MenuEntry`) in any order. It shows what left the row, then the pane's own, then Copy id,
    Copy link and Open in browser, on every pane (`MenuEntry.More`).
  - `Note` is a few muted words at the right end. `Reason` says under the row why a button is off, since a button that is off
    gives the keyboard no tooltip.
- **`ActionMenuButton`**: with `For` it is split: the main part acts, the arrow (named by `MenuName`) opens `Entries`. Without
  `For` the whole button opens the menu and never acts. A line that is chosen now (`IsCurrent`) is ticked and off, one that
  cannot be done says why (`Reason`), and one without a command is only read.
- **`FactsGrid`** with `Fact`s (`Label`, `Text`, `Leading`, `Note`, or a link as the content): two to four columns
  (`Size.Fact.Min`). A fact without a value is not there and leaves no hole: never an empty label, never 0 for what is not known.
  With `Subject` (the item's id) it does not get lower while the item stays, and `IsFilling` keeps a row for what is being read.
- **`FoldedContent`**: a long text cut at `Size.Folded` with **Show all** under it. What is only a little longer shows whole; a
  link reached with Tab below the cut opens it.
- **`SectionPair`**: two sections beside each other while each gets `Size.Section.Min`, else under each other.

Keys: Tab reaches each button and More. Enter presses a button of the row only while it shows the focus ring; after j or k the
keyboard is the pane's again, so Enter opens the link. Alt+Down opens a button's menu. An open menu, also a row's right-click
menu, keeps its keys from the page (`MenuKeys`): as in a Windows menu whose underlined letter chooses its line, the key a line
shows chooses that line, a line that is off does nothing, and Esc closes the menu and nothing else. A held key acts once.

**A menu never acts on another item than the one it was opened for.** Every `ActionRow` names its item in `Subject` (its id; a
test fails without it): when it changes, the open menu closes, and a line chosen just before does nothing.

What must change together: a width where the pieces change goes into `LayoutWidths.Named`. Checked by `ActionRowLayoutTests` and
`MenuEntryTests` (the order), `DetailPiecesLayoutTests` (every width, also with large text) and `ActionRowKeysTests` (menus,
focus, what a screen reader gets). `--gallery details` shows them all.

**A panel whose `ArrangeOverride` uses what `MeasureOverride` worked out calls `InvalidateArrange()` in its measure.** Avalonia
does not place the parts again when only the constraint changed and the panel's slot is the same: a tab whose count came while
the header above it wrapped lay under the next one.

### Readable width

On a very wide window (a 3440 px screen leaves the detail pane about 1,500 px wide) a pane that stretches its content
puts a table's cells over a thousand pixels from their row and makes text lines too long to read. So every detail pane's
content stops at `Size.PaneContent.Max` (880 px, not counting the pane's 24 px insets either side: a pane of 928 px),
left-aligned; the rest of the pane stays empty in its own surface. Why 880: a description's line holds about 120
characters and a check's or a reviewer's state stays near its name, and at 1440 px with the list at its default width
the content is 780 px, so nothing changes there (a narrower list, or the list hidden, at 1440 px does reach it) (the narrow stage and the side pane at its
default width stay below it). The content is not centred: the panes' text starts at the same place as their
headers and tab bars, and a centred column would move with every divider drag.

- **How**: `ReadableWidth` (`Shared/Design/Controls`), a decorator whose child is laid out at most `MaxContentWidth`
  wide inside the child's own margin, at the left; it takes the whole width itself, so a `ScrollViewer` around it keeps
  its scroll bar at the pane's edge. `Theme.axaml` sets `MaxContentWidth` to the token for every `ReadableWidth`; no view
  holds a number. Narrower than the maximum it is a plain decorator: the child's size and place are what they were.
- **A view opts in** with one element: `<c:ReadableWidth>` round the header (`DockPanel.Dock` moves to it) and round
  each tab's content inside its `ScrollViewer`. A new detail pane or section does the same; a section inside a capped
  body is capped with it (the work item pane's Environments table keeps its own narrower `Size.EnvironmentTable.Max`; a
  Markdown table or code block lays out inside the cap by its own rules).
- **Capped**: every detail pane's header (title, facts, action buttons, reason lines) and body: the pull request pane's
  Overview (description, checks, reviewers, work items), Comments, Files (the summary, and the file tree's filter
  row and rows: a file's counts and browser button stay near its name; beside a diff the tree's column is far narrower,
  so nothing changes there) and Commits; the work item pane's Overview (texts, children, Environments) and Discussion;
  the run pane's stages and jobs; the approval pane; a deploy target; a release version.
- **Not capped**: an open diff (`FileDiffView` with its tree column) and an open job log (`LogView` and the job's step
  list above it), which need the width; a wiki page where the person chose [full width](wiki.md#the-page); the section tab bars and their rule (a divider of the pane, like the focus
  frame); Settings and Connect (already at `Size.ListPane`). `PaneLayout` is unchanged: the columns are as wide as
  before, only what the detail column shows stops.
- `PaneContentWidthTests` sweeps every pane kind and tab from 2400 to 400 px (`LayoutWidths.Named` has the token and the
  pane width it starts at): content never wider than the maximum, the whole slot below it, at its inset, no text past it,
  and the diff and the log across the whole pane. The gallery's "ReadableWidth" section shows a 2000 px pane at 60 %.

What must change together: the value (`Size.PaneContent.Max`, this section, the token's comment); the mechanism
(`ReadableWidth`, its style in `Theme.axaml`, `PaneContentWidthTests`); a pane that opts in or out (its view, the lists
above, `PaneContentWidthTests`).

### Log view

`LogView` (with `LogLines` inside a `ScrollViewer`) shows a pipeline job's log; the gallery has a section with an
invented one. What was decided, and why:

- **Plain text only**: never Markdown or HTML, no link is found or opened, nothing in a line is run. The text is the
  log's, minus the time in front and the `##[...]` prefix, with ANSI escape codes (colours, cursor moves, titles)
  stripped rather than drawn in colour (colour is for status here, and a log's colours are its tools' own) and tabs as
  four spaces. Parsed once, off the UI thread (`LogParser.Parse`).
- **Drawn, not templated**: `LogLines` is a `Control` that implements `ILogicalScrollable` and draws only the rows in
  view (`VisibleRows`), each row one `FormattedText` of the visible columns, so 50,000 lines cost what 40 do. Every row
  is one line high: **long lines scroll sideways** (no wrapping), so row positions stay arithmetic and a line number
  always sits beside its line.
- **Look** (tokens only): `Font.Mono` at `FontSize.Small` on `Surface.App`; the gutter's line numbers and times in
  `Text.Muted` behind a `Border.Subtle` rule; `##[error]` in `Status.Failed.Foreground` on `Status.Failed.Background`,
  `##[warning]` in `Status.Waiting.Foreground`, `##[section]` and group titles semibold, `##[command]` in `Text.Accent`, `##[debug]`
  muted; matches on `Status.Waiting.Background`, the current match and the selection on `Surface.Selected`; the focus
  ring on `:focus-visible`. `TokenContrastTests` checks the text on a match's background (the other pairs were already there).
- **Times**: shown compact (`HH:mm:ss`, local time) in the gutter; the Times box hides them. Copying a selection never
  includes them; Copy all does while they are shown.
- **Groups** (`##[group]` … `##[endgroup]`, which do not nest in Azure Pipelines): a triangle before the title folds
  them (a click on it); a group starts folded unless it holds an error or a warning, or is still open
  at the end of the log (a running step's latest output). End lines are not shown. Find and First error open the group
  they land in. Reading the same log again (a refresh: the same `LogDocument.Key`) keeps the folds and the place, and
  stays at the end when it was there.
- **Find**: the box (Ctrl+F in the lines; `FindBox`, shared with the diff viewer, with `ShowsMatchCase` off here) finds
  every place, ignoring case, at most `LogSearch.MaxMatches` (10,000, `TextSearch.MaxMatches`, then "1 of 10000+"; the
  search and the count's words are `Shared/Design/TextFind/TextSearch`, the diff's too); the count beside it; Enter / F3 next, Shift+Enter / Shift+F3 previous, round. First error jumps
  to the first `##[error]` line (disabled without one). Copy all, Open in browser and Refresh show when the host gives
  their commands.
- Selection: a drag, Shift+click, Ctrl+A; Ctrl+C copies it (the window's Ctrl+C copies the log's selection first, see
  `ListKeyboard.SelectedText`).

- No matching word: a click in a word of the log highlights nothing. `LogLines` is its own control with its own hit
  testing and drawing; giving it the diff's word highlight would copy that code rather than share it, so only the find
  box and its search are shared.

What must change together: a line kind or prefix: `LogLineKind`, `LogParser`, `LogLines` (its brush), the gallery's
`LogSample`, `LogParserTests`; the look: the `c:LogLines` and `c:LogView` themes in `Controls.axaml`, the tokens
`Size.FindBox` (also the diff's find box: the `c:FindBox` theme), `Size.LogSteps.Max`, `Size.LogSample`, `Inset.LogSteps`, `Inset.LogToolbar`, `Inset.LogToolbar.Pane`,
and the gallery images; drawing or scrolling: `LogLines` and `LogViewTests`.

### Contrast

Every text, status, environment and syntax foreground must reach WCAG AA, 4.5:1, on each background it is used on, in
both themes; the focus ring 3:1 against the surfaces, and `Accent` 3:1 on the surfaces a button, tick or tab line sits on. `tests/DevOpsDeck.App.Tests/Shared/Design/TokenContrastTests.cs`
reads `Tokens.axaml` and fails the build below that; it lists the pairs. `Text.Disabled` is exempt (inactive UI).
Pick colours by computing the ratio, never by eye; the gallery shows the live ratio on each swatch.

### Adding a token or a control

- Token: add the key to both `Dark` and `Light` in `Tokens.axaml` (the test checks both define the same colour
  keys), add text/background pairs to `TokenContrastTests.TextPairs`, and show it in the gallery.
- Fluent-templated controls (TextBox, ComboBox) take tokens through Fluent's resource keys, mapped at the end of
  each theme dictionary in `Tokens.axaml`; map more keys there rather than restyling templates.
- Control: a `TemplatedControl` in `Controls/` with styled properties and no view model logic, its `ControlTheme`
  in `Controls/Controls.axaml` (states as pseudo-classes, values from tokens), and a section in the gallery showing
  every variant and state (the `preview-hover` and `preview-focus` classes draw those states without a pointer).

### Gallery and screenshots

```
dotnet run --project src/DevOpsDeck.App -- --gallery                  every token and control, then the composite
dotnet run --project src/DevOpsDeck.App -- --gallery composite        only the rail / list / detail composite
dotnet run --project src/DevOpsDeck.App -- --gallery details          only the detail pane pieces: wide, narrow, large text
dotnet run --project src/DevOpsDeck.App -- --gallery --theme light    --theme dark|light|system overrides the OS
```

`--screenshot <file.png>` renders the window's content at 1440 x 900, scale 1, once it has laid out, writes the
PNG and exits; `--full-height` keeps the width and uses the content's full height. It works with `--gallery` and
`--theme`, and is rendered off the window, so the screen size does not matter. The gallery's two images are
committed in `docs/design/` (regenerate them after a change to a token or control); the rows and composite images go to
`artifacts/screenshots/` like every other screenshot (see [Fixture mode and app arguments](running-and-screenshots.md#fixture-mode-and-app-arguments); the app creates the folder):

```
publish/win-x64/DevOpsDeck.exe --gallery --theme dark --full-height --screenshot docs/design/gallery-dark.png
publish/win-x64/DevOpsDeck.exe --gallery --theme light --full-height --screenshot docs/design/gallery-light.png
publish/win-x64/DevOpsDeck.exe --gallery rows --theme dark --full-height --screenshot artifacts/screenshots/rows-dark.png
publish/win-x64/DevOpsDeck.exe --gallery rows --theme light --full-height --screenshot artifacts/screenshots/rows-light.png
publish/win-x64/DevOpsDeck.exe --gallery composite --theme dark --screenshot artifacts/screenshots/composite-dark.png
publish/win-x64/DevOpsDeck.exe --gallery composite --theme light --screenshot artifacts/screenshots/composite-light.png
```

The gallery references no slice: sections a slice draws are added by the composition root (`App.axaml.cs`,
`GalleryView.AddSection`), above the composite; `--gallery rows` (`GallerySectionsView`) shows only those.

The app has no text size setting. The gallery's `large-text` class draws the sample panes (`DetailPaneSamples`) with text half
as large again, to see and test that they hold.

### Pull request rows and work item rows

The gallery sections "Pull request rows" (`PullRequestRowGalleryView`) and "Work item rows" (`WorkItemRowGalleryView`),
both in `artifacts/screenshots/rows-{dark,light}.png` and in the full gallery, show the shipped `PullRequestRow` and
`WorkItemRow` with the invented items of `PullRequestRowSamples` (selected with focus, hovered, the crowded case flagged
by me, a draft, one of mine, five tags and flagged, and an abandoned one: its title in the muted tone and only the neutral
"Abandoned" badge) and `WorkItemRowSamples` (a story with progress and environments, its task and an
unassigned bug indented under it, a story not mine, a task of mine) at the list pane's narrowest (360),
default (560) and a wide (900) width. `--gallery rows` stays for them: one small image to look at after a change to a
row, without the whole gallery.

Without `--theme` the app follows the OS light/dark setting and is dark when the OS states none (Windows without
`AppsUseLightTheme`). Gallery content is invented: no real organisation, project or person names.

### App icon

A "D" cut into three layers, a deck: dark (`Text.OnAccent`) on a soft cyan (`Accent`) rounded square, both of the dark theme.
`tools/app-icon/make_icon.py` (Python with Pillow) is the one source: it writes `src/DevOpsDeck.App/Assets/AppIcon.ico`
`src/DevOpsDeck.App/Assets/AppIcon.icns` (macOS)
and a 1024 px `tools/app-icon/AppIcon.png`. After a change, run `python tools/app-icon/make_icon.py --preview` and
commit the outputs; `--preview` also writes `docs/design/app-icon-sizes.png` (16 to 48 px at true size and enlarged,
on a dark and a light title bar; `--before <old.ico>` adds the old icon above for comparison). Look at it before
committing.

- The ICO has 16, 20, 24, 32, 40, 48, 64, 128 and 256 px frames, 32-bit with alpha (BMP with an AND mask up to
  48 px, PNG from 64 px). Windows picks by DPI: the title bar uses 16 / 20 / 24 at 100 / 125 / 150 %, the taskbar
  32 / 40 / 48.
- 64 px and up are the large drawing (`LARGE`, a 16-unit grid). `tools/app-icon/AppIcon.svg` is the same geometry; keep
  the two in step, and the phone's icon with them (`Resources/drawable/icon_front.xml` and `icon_back` in
  `Resources/values/colours.xml` of `DevOpsDeck.Android`).
- 48 px and below are not scaled from it: each is drawn on its own pixel grid (`SMALL`, one row per size, in pixels).
  Straight edges and the gaps between the layers sit on whole pixels, and the drawing is reduced with a box filter so
  only curves get in-between pixels. Change a small frame by editing its row and looking at the preview, never by
  scaling another frame.

The ICO is the exe's icon (`ApplicationIcon` in the csproj, Explorer and the taskbar) and the window's (`Icon` in
`MainWindow.axaml`, title bar and Alt+Tab).

The ICNS is the macOS bundle's icon (`tools/macos/make-app.sh`). The script writes the container itself (PNG entries from
16 px to 1024 px), so it needs no Mac. From 128 points up the square leaves the margin of Apple's icon grid (824 of 1024);
the smaller frames fill their pixels. `MacBundleTests` reads it back.
