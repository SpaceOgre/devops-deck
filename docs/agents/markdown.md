# Markdown guide

How descriptions, comments and work item texts are rendered by `MarkdownView`, and the rules that keep it safe.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first.

## Markdown

Pull request descriptions and comments are Markdown in Azure DevOps and are rendered natively by `MarkdownView`
(`Shared/Design/Controls/MarkdownView.cs`), built on MarkView.Avalonia (Markdig underneath): no web view, no HTML
engine. Each comment is its own `MarkdownView` with the description's image loader, link command and mentions, so the
same image, link and mention rules hold. Work item texts are Markdown or HTML per field: Markdown as above, HTML
translated to Markdown first (see **HTML** below), never rendered as HTML.

Where things live, and why: the control and its rules are design system (`Shared/Design/`; the rules without Avalonia
types are in [Core](core.md)): the gallery shows them without a connection, and they know nothing of Azure DevOps. The image loader that knows the connection,
`DescriptionImages`, is in `Shared/Connection/` since the work item pane uses it too. The host rule is in the UI-free
client (`AdoOrganization.Owns`, `AdoHttp.GetFileAsync`), so it is tested next to the transport that sends the token.

What renders (`MarkdownText.Pipeline`, our own, not MarkView's default): headings, paragraphs, bold, italic,
strikethrough, inline code, fenced and indented code (language label, long lines wrapped: `WrapCodeBlockLines`),
ordered, bullet and nested lists, task lists, block quotes, pipe tables, thematic breaks, links, autolinks, images and
emoji shortcodes; YAML front matter is hidden. A single newline inside a paragraph is a line break, as Azure DevOps shows
it (`UseSoftlineBreakAsHardlineBreak`; code keeps its own lines). Mermaid is [drawn](diagrams.md). Footnotes, math and other extensions show as text. The text is
selectable. Theme: `Markdown/MarkdownTheme.axaml` maps MarkView's resource keys to our tokens in both themes (included
in `App.axaml` as XAML, which keeps it AOT clean; including it from code gives IL2026), plus `Inset.Code` and
`Inset.Cell`. Tables size each column by its longest cell (`WeightedTables`, clamped 10 to 40) instead of equal widths.

- **HTML**: `.DisableHtml()` parses every tag as literal text, so `<script>`, `<img>`, `<a>` or `<div>` show as
  written and nothing is run or loaded. The exceptions are `<details>` and a short fixed list of inline tags (both
  below), read by our own parsers, never as HTML: no attribute is ever honoured. MarkView's default pipeline (`UseGitHubExtensions`) would render a subset of
  HTML tags; it is not used. HTML comments (`<!-- -->`) are removed outside code, as Azure DevOps hides them (PR
  templates use them for instructions).
- **Work item HTML** (`Markdown/HtmlMarkdown.cs`, `HtmlMarkdownTests`): a work item's HTML field is translated into
  Markdown and then shown like any Markdown, so it is never rendered as HTML and nothing in it runs or loads except
  images under the image rule. Our own tolerant parser (no HTML engine): comments, doctype, CDATA and processing
  instructions go; `script`, `style`, `textarea`, `title`, `iframe`, `noscript`, `template` and the like go with their
  content (up to their closing tag, or the end); `object`, `embed`, `form` and its fields, `svg`, `math`, `video`,
  `audio`, `canvas`, `select` go with their content; every attribute but `href`, `src`, `alt` and `data-vss-mention` is
  dropped (no `style`, `class`, `on*`, `srcset`); unknown and harmless tags (`span`, `u`, `font`, `custom-widget`) go and
  keep their text. Allowed, each to the Markdown the view draws: `h1`–`h6` (`#`…), `p`, `div` and the other blocks
  (paragraphs), `br` (a line break), `b`/`strong`, `i`/`em`, `s`/`strike`/`del` and `code`/`kbd`/`tt`/`samp` (as the
  inline tags `<b>`, `<i>`, `<s>`, `<code>`, which the pipeline reads, so emphasis never depends on Markdown's flanking
  rules), `pre` (a fenced block longer than any backtick run inside, no language guessed), `ul`/`ol`/`li` (nested),
  `blockquote`, `hr`, `table` (first row the header; `<br>` for blocks in a cell, at most 50 columns), `a` with an
  absolute http(s) `href` without user info (anything else, `#`, relative, `javascript:`, `file:`, `data:`, is its
  text), `img` with such a `src` (else its alt text). Azure DevOps's own mentions: `<a … data-vss-mention="version:2.0,
  {GUID}">@Name</a>` becomes `@<GUID>` (the person mention), a link whose text is `#123` becomes `#123` (the chip).
  Text is escaped (every ASCII punctuation mark and symbol gets a backslash, except `#` and `!` before a digit, which
  stay mentions), so text that looks like Markdown or HTML shows as written; entities are decoded; whitespace collapses
  outside `pre`. Implied ends (`li`, `td`, `tr`, `p` before a block) and stray or unclosed tags are tolerated; nesting
  deeper than `MaxDepth` (40) is flattened. Malformed HTML never throws; anything that does, and a text over `MaxLength`
  (500,000 characters), is the plain-text fallback. `<u>` (underline) is not drawn: Markdown has none and MarkView none.
- **Details**: `<details>` and `<summary>` are read by our own block parser (`Markdown/DetailsSections.cs`), never as
  HTML: a line that holds only these tags (`<details>`, `<details open>`, `</details>`, `<summary>text</summary>`, in any
  combination, such as `<details> <summary> Details </summary>`) is a tag line, outside code (fenced, indented, inline)
  only. After parsing, `DetailsGrouper` pairs opening and closing tags within one container (so they nest) and puts the
  blocks between them in a `DetailsSection`. A summary right after the opening tag is its label. Exact, unescaped
  `<code>…</code>` pairs (case-insensitive, without attributes) use the inline-code style. The parser finds these pairs
  before decoding entities. It decodes the text once, including inside code spans, and displays it literally.
  A section without a label is called "Details", as browsers and Azure DevOps show it. Unpaired details tags stay
  literal. `DetailsSectionRenderer` draws a section as `MarkdownDetails` (a ghost button
  row with `Icon.ChevronRight`, turned down when open, and the summary; the focus ring; Enter, Space or a click toggle
  it) above its blocks, indented `Inset.Nested`; closed unless `open` is written. The row and the body are siblings in
  one panel (`MarkdownDetails.Section`), because MarkView finds selectable text only through panels: the body selects
  and copies with the rest of the text, the row as its summary. Opened or closed sections keep their state while the
  same text is shown (a re-render for mentions), keyed by where they start. Why this and not MarkView's own: MarkView
  renders `<details>` only from its HTML support, which `UseGitHubExtensions` brings and `DisableHtml` removes, and its
  details renderer is internal; a block parser of our own keeps every other tag literal and the HTML rule intact.
- **Inline tags** (`Markdown/InlineHtmlTags.cs`, `InlineHtmlTagsExtension`): exactly these, with no attribute and tag
  names in any case, outside code: `<code>…</code>` and `<kbd>…</kbd>` are inline code (what is between is text, as in a
  backtick span: no Markdown, mentions or path breaks; entities decoded, `&lt;T&gt;` shows `<T>`; line breaks become
  spaces; up to the first closing tag of the same name in the paragraph, so it may span lines); `<b>`/`<strong>` bold,
  `<i>`/`<em>` italic and `<s>`/`<del>`/`<strike>` strikethrough, paired after parsing within one run of inlines and
  properly nested (what is between is Markdown); `<br>`, `<br/>` and `<br />` a line break. They become Markdig's own
  `CodeInline`, `EmphasisInline` and `LineBreakInline`, so MarkView draws and copies them as it does backticks, `**`,
  `*`, `~~` and a line break (a copy is the text, not the tags). A tag with any attribute (`<b class="x">`), a space
  inside (`<b >`), without its pair, mis-nested (`<b><i>x</b></i>`: all four stay text), across Markdown emphasis
  (`<b>**x</b>**`) or not on the list (`<u>`, `<span>`, `<a>`, `<img>`, `<script>`, `<pre>`) shows as written. Why:
  bot comments (package update notes) write `<code>name</code>`, which Azure DevOps shows as code; a list of inert
  formatting tags with no attributes can load or run nothing. `<pre>` blocks are not read: a block parser would have
  to decide what an unclosed `<pre>` does to the lines after it, and fenced code covers the need; `<pre>` stays text.
- **Mentions**: `#123` (a work item) and `!123` (a pull request) become `MentionInline`s (`Markdown/Mentions.cs`) when
  the mark follows the start, whitespace or punctuation other than `&` and `_` (not `abc#123`, not `&#123;`), and is
  followed by 1 to 9 digits (an id above 0: the shared rule, `ItemAddresses.IdOf`, so `#0` stays text) and then no letter, digit or `_` (not `#123abc`, `#fff` or a `#heading`), outside code and
  outside a link's text. The view asks its `IMarkdownMentions` (`MarkdownView.Mentions`) for each; a known one is a
  `MentionChip` (an inline button: `ColourIcon` in the type's colour, id in mono, the title trimmed at
  `Size.Mention.Title`, and a `StateLabel`; tooltip and accessible name the full title), which runs `MentionCommand`
  with the `MarkdownMention`; an unknown one is its text. When the resolver raises `Changed` (its data came in), the view
  renders again. A chip copies as written (`#4102`, MarkView's `MarkdownSelection.CopyText`). The view knows nothing of
  Azure DevOps: the pull request pane's resolver is `PullRequestMentions` (see [Pull requests](pull-request-threads.md#mentions)), the gallery's a stub.
- **Person mentions**: `@<` + a GUID in its 8-4-4-4-12 hex form (any case) + `>` becomes a `PersonMentionInline`
  (`PersonMentionParser`) when the `@` follows the start, whitespace or punctuation other than `&` and `_` (not
  `mail@<…>`), outside code and outside a link's text; anything else starting with `@` (`@name`, `@<not-an-id>`, braces,
  a short or long id) stays text. Markdig alone leaves `<GUID>` as text (HTML is off, and an autolink needs a scheme or
  an `@` inside), and the parser takes the `@` before anything sees the `<`. The view asks `IMarkdownMentions.FindPerson`;
  every one renders as a `PersonMention`, a button (focus ring, hover and pressed as a mention chip's, its tooltip as
  accessible name) whose click, Enter or Space opens the person's card (see [Person card](people-notifications.md#person-card) under [Avatars](people-notifications.md#avatars)): known, a
  neutral chip with `@Name` and no picture (a 16 px one could not be made out; the card has it large), the full name as
  tooltip, the name semibold for the signed-in user (`:me`); unknown, `@unknown user` in `Text.Muted` with the id as
  tooltip (`:unknown`), never the raw id in the line, and a card that says the app could not read who it is. A known one
  copies as `@Name`, an unknown one as written.
- **Emoji** (`Markdown/EmojiPresentation.cs`, `EmojiPresentationExtension`, `EmojiTextRenderer`): in text outside code
  (paragraphs, headings, lists, table cells, block quotes, link text, the reply Preview), every emoji grapheme
  (`IsEmoji`: one with U+FE0F or a keycap U+20E3, or starting with U+1F000 to U+1FAFF or a BMP Emoji_Presentation
  character such as ✅ or ⭐, and without U+FE0E) becomes an `EmojiTextInline`, drawn as a run in `Font.Emoji` (Segoe UI
  Emoji, Apple Color Emoji, Noto Color Emoji) at the text's size, so ❤️ and ⚠️, which Inter would draw monochrome, are
  in colour too (see [Design system](design-system.md#design-system), fonts). Graphemes come from .NET's `StringInfo`, so skin tones, ZWJ sequences
  (a family) and flags stay whole; Markdig's `:shortcode:`s (`UseEmojiAndSmiley`) are literals and go the same way.
  Symbols as text (©, →, ★, ✓, ❤ without U+FE0F) keep the text font. The text is unchanged, so it copies as written.
- **Long paths**: in text outside code (paragraphs, table cells, link text), a word of 16 characters or more that holds
  `/` or `\` gets a zero-width space after each `/`, `\` and `.` except the extension's dot
  (`PathBreaksExtension`), so a long path breaks at its separators instead of letter by letter, and `RetryBudget.cs`
  stays whole. A word with `<` or `>` (HTML shown as text) is left as written. Only the shown text changes: a link's
  address does not, and the view takes the marks out of anything copied (`CopyingToClipboard`), so a copied path is the
  path.
- **Images**: every image goes through our `IMarkdownImages` (a MarkView `IResourceResolver` that never returns null:
  null would fall back to MarkView's own `HttpClient`, which keeps cookies). Only http(s) addresses are asked for.
  `DescriptionImages` sends an image to `AdoHttp.GetFileAsync` (with the token) only when `AdoOrganization.Owns` it:
  https, the organisation's exact host (compared on `IdnHost`, so a look-alike, a longer host, user info or another
  port does not match), on the default port, under the organisation's base path (`/{org}/` on dev.azure.com, which all
  organisations share). `GetFileAsync` checks it again and throws before sending anything. The profile picture exception
  (see [Avatars](people-notifications.md#avatars): `vssps.dev.azure.com`, its own `IsGraphAvatar` check and `GetGraphAvatarAsync`) does not reach
  images: `Owns` refuses that host, so an image there is read anonymously like any other. Every other image is read
  with `AppServices.AnonymousHttp` (`Shell/ImageHttp`: no credential, no cookies, 3 redirects; offline in fixture mode).
  .NET drops the Authorization header on a redirect, so a redirect never carries the token elsewhere. Each image is
  capped at `DescriptionImages.MaxBytes` (10 MB, declared or streamed) and `Timeout` (15 s), and loads off the UI
  thread. A failed image shows MarkView's placeholder with its alt text; while loading, the space stays empty (MarkView
  draws no loading placeholder and its image renderer is sealed).
- **Image size**: Azure DevOps's `![alt](url =WIDTHxHEIGHT)`, with either side left out (`=300x`, `=x200`), is
  rewritten by `MarkdownText.Prepare` into the title MarkView reads as a maximum size (`"=300x100000"`; a missing or 0
  side is `MarkdownText.Unbounded`), outside code only. The image keeps its aspect ratio and is never enlarged.
- **A wiki page's addresses** (`IMarkdownAddresses`) and headings: [Wiki](wiki.md#the-text).
- **Links**: nothing opens by itself. MarkView's own launcher is turned off (`LaunchableLinkSchemes` cleared); a click
  runs `LinkCommand` with the address **as a `Uri`** (a command must take a `Uri`: one typed for a string once ended the
  app; `MarkdownView.Run` now opens nothing instead when `CanExecute` refuses the type), and a Ctrl+click (Cmd+click)
  runs `LinkBrowserCommand` instead when it is set (the gesture is read from the pointer's modifiers, since MarkView's
  `LinkClicked` does not carry them). `PullRequestDetailViewModel.OpenLinkCommand` opens only an absolute
  http(s) address through `IUrlLauncher`; the work item pane's opens a work item or pull request page of the connected
  organisation and project beside (see [Work items](work-items-sprints.md#work-items)). Any other address (`javascript:`, `file:`, `mailto:`, relative paths) is not
  a link at all (`MarkdownLinks.Keep` in `UrlTransform`): its text shows as plain text. `#123` and `!123` mentions are
  chips once known (above). A same-document `#anchor` is MarkView's own link and only scrolls.
- **Bundled pictures and the app's own links (help topics only)**: `MarkdownView.Bundled` (an `IBundledMarkdown`) is
  null in every view of Azure DevOps text (descriptions, comments, work item texts, the gallery) and set only by
  `HelpTopicView` (see [Help topics](help.md#help-topics)). The rule, in `MarkdownLinks.Transform`: **without `Bundled`,
  nothing changes: an image or link is kept only as an absolute http(s) address. With `Bundled`, an image is only ever a
  bundled picture: its address must be a plain file name (`BundledPictures.IsName`: lowercase letters and digits in
  words joined by single hyphens, ending in `.png`, at most 80 characters; no folder, no `..`, no drive, no scheme, no
  query), which becomes `devopsdeck-picture:<name>` and is read by `IBundledMarkdown.OpenPicture` from the app's embedded
  resources (`help/pictures/<name>`), never from the file system or the network; every other image address is dropped
  (its alt text shows). A link stays only when `IBundledMarkdown.IsAppLink` knows it (`help:<topic>`
  for a topic in `HelpTopics`, `place:<name>` for a place in `HelpLinks.Places`); a click on an app link runs
  `LinkCommand`, which opens the topic beside or goes to the place; every other link, http(s) included, is plain text
  (nothing in a topic leads to the web).** The resolver (`BundledResolver`) reads only its own
  scheme with a name `IsName` accepts (`BundledPictures.NameOf`), a name the app does not ship fails as a missing image,
  and any other address goes to the usual `IMarkdownImages`. `BundledMarkdownRuleTests` holds the refusals (paths,
  drives, `..`, schemes, case, query) and checks that only `HelpTopicView.axaml` sets `Bundled`;
  `BundledMarkdownViewTests` renders the same text with and without it.
- **Code colours**: a fenced block whose language is one we know gets syntax colours; every other block (no language,
  an unknown one, an indented block) stays in one colour, and nothing guesses a language. Languages and aliases
  (`Markdown/CodeLanguages.cs`, case-insensitive): C# (`csharp`, `cs`, `c#`), TypeScript (`typescript`, `ts`, `tsx`),
  JavaScript (`javascript`, `js`, `jsx`), `json`, YAML (`yaml`, `yml`), `xml`, `html`, `sql`, shell (`bash`, `sh`,
  `shell`), PowerShell (`powershell`, `ps1`, `pwsh`), diff (`diff`, `patch`) and Dockerfile (`dockerfile`, `docker`). A
  file takes its language from its extension (`CodeLanguages.IdOfPath`), and a Dockerfile from its name: `Dockerfile`,
  `Containerfile`, `Dockerfile.<something>` (unless `<something>` is an extension the app knows) and
  `<something>.dockerfile`, in any case. The grammars are TextMate's
  (TextMateSharp and TextMateSharp.Grammars, managed regex, AOT clean); the renderer is MarkView's public
  `TextMateCodeBlockRenderer` (package MarkView.Avalonia.SyntaxHighlighting) with our own `IDualThemeCodeHighlighter`
  (`CodeHighlighter` in `Markdown/CodeColours.cs`), so no imported colour theme is used: `SyntaxScopes.KindOf` maps a
  token's TextMate scopes to one of a few kinds (keyword, string, comment, number, type, function, punctuation, added,
  removed, plain; the innermost scope with a rule wins, `markup.inserted`/`markup.deleted` anywhere first), and each
  kind is a `Syntax.*` token (see [Design system](design-system.md#design-system)). The highlighter gives both themes' brushes, so a theme switch
  recolours at once without a re-render. Code is text, so `<script>` in an html block is coloured text, never HTML.
  - **Off the UI thread**: TextMate's first use of a grammar is slow (its regexes are interpreted and compile on first
    use: hundreds of ms for a big block), so tokenising never runs on the UI thread. A view renders its text plain at
    once; `CodeColours.PrepareAsync` parses it (`MarkdownText.Pipeline`) and tokenises its fenced blocks on the thread
    pool into the shared `CodeTokenizer` cache (lines keyed by language, the previous line's state and the text); the
    highlighter only reads that cache (a miss leaves the rest of that block plain). When the job is done and a block
    missed, the view renders once more (only that once per text). A new text or a detached view cancels the job; the
    view holds nothing after it closes (`CodeColoursViewTests`).
  - **Caps** (`CodeTokenizer`, `CodeColours`): a block of more than 2,000 lines or 200,000 characters stays plain; a
    line over 500 characters, or one that takes more than 5 s, is one plain token (the next lines go on); and a block
    that would come to more than `CodeColours.MaxRuns` (1,600) coloured runs stays plain, because Avalonia lays out a
    text block in time that grows with the square of its runs: measured with `--timing-probe`, a dense C# block of 100
    lines (about 1,600 runs) added about 40 ms to selecting the pull request, 150 lines about 100 ms, 500 lines 0.35 s
    and 2,000 lines 6 s. The cache holds about 4 million characters and is cleared when full.
    The 5 s line limit is the app's (`CodeTokenizer.LineTimeLimit`, checked by `The_app_keeps_its_five_second_line_limit`);
    `Every_language_gets_colours` gives its own tokenizer a 2 minute limit (the internal constructor), because a first
    use of a grammar on a loaded machine (the whole suite in parallel) took longer than 5 s and turned a line plain,
    which failed the check that every language gets colours. The check itself is unchanged.
  - **Grammars shipped**: `TextMateGrammars.Substitutions.xml` (an ILC `--substitution` in the csproj) removes every
    grammar and theme the app does not use from the AOT exe (the package embeds about 60 languages); the publish is
    +2.8 MB with it, +7.8 MB without. A grammar that includes another (TypeScript React includes TypeScript, html
    includes css and javascript) needs that one kept too; `CodeTokenizerTests` tokenises every
    language, but only the published app reads the trimmed resources, so check a screenshot after changing the file.
  - Screenshots and `--timing-probe` wait for the colouring jobs (`CodeColours.WhenIdleAsync`, `PendingWork`), as for
    images.
- **Fallback**: if rendering throws, the control shows the description as plain selectable text with a muted note
  (`MarkdownView.FallbackNote`).
- **Long descriptions**: MarkView virtualises blocks and renders them lazily, inside the detail pane's scroll viewer;
  a description of about 10,000 lines (470 KB) opened in 2 to 3 s with the longest UI pause under 1.6 s, and one of
  3,200 lines in under 2 s, against a 3.5 s freeze for 3,200 lines with virtualisation off. With line breaks, details,
  mentions and path breaks: a 3,000-line description (72 KB: tables, long paths, a `<details>` section and a `#mention`
  per 25 lines) is selected in 90 to 130 ms against 65 to 80 ms before (`--timing-probe`, published app, 3 runs each),
  and the longest UI pause during a refresh stays as before (about 40 ms the first, under 20 ms after), once the mention
  ids are parsed off the UI thread. Screenshots turn both off (`MarkdownView.BuildsEverything`) so a full-height image has every
  block and image; `Screenshot` waits for the image loads (`MarkdownImageLoads`).

What must change together: a new element or extension needs `MarkdownText.Pipeline` (never `UseGitHubExtensions` or
anything that renders HTML), the theme's keys in both themes, the gallery's `MarkdownSample`, !4809's description in
`fixtures/default` and `MarkdownTextTests` or `MarkdownExtensionsTests`. Details: `DetailsSections.cs`,
`DetailsSectionRenderer`, `MarkdownDetails` and its theme, and the tests. Inline tags: `InlineHtmlTags.cs` (the list,
`TryReadTag`, the pairing), `InlineHtmlTagsTests`, the inline tag test in `MarkdownViewTests`, the line in !4809's
description and in !4821's pending thread, and the gallery's `MarkdownSample`. Mentions: `Mentions.cs` (rule, `IMarkdownMentions`,
`MarkdownMention`, `MarkdownPerson`, `PersonMentionParser`), `MentionRenderer` and `PersonMentionRenderer`,
`MentionChip` and `PersonMention` and their themes, `MarkdownView` (`Mentions`, `MentionCommand`), the person tests in
`MarkdownExtensionsTests` and `MarkdownViewTests`, and the gallery's `GalleryMentions`. Long
paths: `PathBreaks.cs` and `MarkdownView.OnCopying`. Emoji: `EmojiPresentation.cs` (`IsEmoji`, its Emoji_Presentation
table), `EmojiTextRenderer`, `Font.Ui` and `Font.Emoji` in `Tokens.axaml`, `EmojiTests`, the gallery's `MarkdownSample` and
type section, and !4821's thread. The image rule: `AdoOrganization.Owns`, `AdoHttp.GetFileAsync`,
`DescriptionImages`, `AdoHttpFileTests` and `DescriptionImagesTests`. The link rule: `MarkdownLinks`, `MarkdownView`,
`OpenLinkCommand` and `MarkdownViewTests`. The bundled rule: `MarkdownLinks.Transform` and `AppLink`, `BundledPictures`, `IBundledMarkdown`,
`MarkdownView.Bundled` and its `BundledResolver`, `HelpLinks.Bundled`, `BundledMarkdownRuleTests` and
`BundledMarkdownViewTests`; a second view that sets `Bundled` needs a decision in review (and the test's list). On a MarkView upgrade, check: the default `LaunchableLinkSchemes`, that a
null resolver result still falls back to its own client, the `=WxH` title format, the resource keys in
`MarkdownTheme.axaml`, that `EmphasisInline` is still drawn by its `DelimiterChar` and `DelimiterCount` (bold, italic,
strikethrough from the inline tags; `MarkdownViewTests` checks the runs), that selection still walks panels and reads `MarkdownSelection.CopyText` (details and chips copy
through them), that `CopyingToClipboard` still lets the text be changed, and that the AOT publish stays free of IL
warnings. Code colours: a new language needs `CodeLanguages`, its grammar (and any it includes) kept in
`TextMateGrammars.Substitutions.xml`, a case in `CodeTokenizerTests`, a block in the gallery's `MarkdownSample`, and
a rule in `SyntaxScopes` if its scopes are new; a new kind needs `SyntaxKind`, `SyntaxBrushes.Of`, a `Syntax.*`
token in both themes and its pair in `TokenContrastTests`. On a MarkView.Avalonia.SyntaxHighlighting or TextMateSharp
upgrade, check: that `TextMateCodeBlockRenderer` is still public, still renders plain text first and highlights lazily,
and still calls `IDualThemeCodeHighlighter.HighlightBoth` (a null result a plain line); that the resource names in the
substitution file still exist (a removed name is ignored, so a renamed grammar would silently ship again: compare the
exe's size); that the scopes the grammars emit still map (`CodeTokenizerTests`); that the AOT publish has no IL
warnings; and the run cost (a dense block at `MaxRuns` with `--timing-probe`).

Unverified against Azure DevOps: the attachment address forms (`{org}/{projectId}/_apis/git/repositories/
{repoId}/pullRequests/{id}/attachments/{name}` is from the REST reference; an organisation on `*.visualstudio.com`
whose attachments use dev.azure.com addresses would load them without the token and fail).

## Selecting on the phone

A word that is held is selected, with two handles and a bar: Copy, Select all, Share, and Copy link when the finger rested on
a link. MarkView 12.5.0 can only select everything, so the phone has a selection of its own (`TextSelection`), one at a time:

- **It is a place in the text**, not in a control (`SelectableText`): a block that is not drawn any more is still copied, and a text
  that is drawn anew and reads the same keeps it. Another text, another page, back or a tap beside it ends it.
- **Only what is seen can be pulled into it** (`TextSelection.PlaceAt`): not what is folded away under "Show all" or moved out
  sideways. "Select all" unfolds the text. What lies between two handles is copied, also cells that are moved out of sight.
- A mention, a picture or a diagram is taken whole. A picture without a text cannot be selected alone: nothing would be copied.
- A table is copied with a tab between its cells and a line for each row, which a sheet takes as cells.
- A second finger does nothing to a selection that is pulled. A handle at the side edge does not move a table or code sideways.
- What is copied is never logged.

**What of MarkView this rests on** (`TextPieces`; an upgrade can move it, and `TextPiecesTests` then fails, as it compares a whole
copy with MarkView's own): the viewer's `Content` is a grid whose first child is the panel of blocks, which keeps the ones it does
not draw; the classes `markdown-code-block`, `markdown-list` and `markdown-table`; a list's item is a grid with the mark in
column 0; code with line numbers is the second child of a grid; words are a `MarkdownSelectableTextBlock`, a link in them a
`MarkdownHyperlink`, and anything else says what it copies as through `MarkdownSelection`. `SelectAll` followed by
`ClearSelection` makes all blocks of a long text.
