# Help topics

The in-app help: topics written in Markdown, shipped inside the app, opened beside the page.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. Every `--action` name it mentions is also in the [arguments table](running-and-screenshots.md#fixture-mode-and-app-arguments).

## Help topics

`Features/Help/` is a slice with no page: it registers an item kind, its view and palette commands
(`HelpFeature.Register`).

- **A topic** is one Markdown file in `Features/Help/Topics/<id>.md` and one line in `HelpTopics.All` (id, title, one-line
  summary, file). The csproj embeds every `Topics/*.md` as `help/<file>` and every `Pictures/*.png` as
  `help/pictures/<file>`, so a topic is read from the app itself (Native AOT, one folder), only when it is opened, never
  from disk or the network. The index (`help:index`, the palette's "Help") is generated from `HelpTopics.All`: no file.
- **Opening one**: the item kind `help` (`HelpFeature.ItemKind`, `HelpTopicTab`, `HelpTopicViewModel`,
  `HelpTopicView`): a side pane tab like any item (see [Side pane](shell-and-panes.md#side-pane)), so in a narrow window it
  takes the detail pane's place. It is a **local** kind (`ItemKindDefinition.IsLocal`, as `licences` is): it opens without a
  connection and its tabs survive a connection change. The palette has "Help" (the index) and "Help: <title>" for each
  topic; on a page with no side pane (Connect) they go to Settings first and open beside it.
  The other pages of Settings have a "?" at a heading (`ConnectionSettingsViewModel.OpenHelp`).
  Settings › Team profile has a "?" beside each section (`ProfileSections.HelpTopicOf`, see
  [Settings › Team profile](home-connect-settings.md#settings--team-profile)). `--action open-beside:help:<id>` opens one for a
  screenshot.
- **The tab**: label "Help", icon `Icon.Help`, the topic's title and summary above its text (`MarkdownView` in a
  `ReadableWidth`). No write action and no link cursor; Copy (Ctrl+C, Ctrl+Shift+C, `copy-id`, `copy-link`) copies the
  title. Its key kind maps no key. Its footer (`HelpTopicTab.HasLinkKeys` false, `FooterKeys`) names no J K links and
  says "Ctrl+C copy title".
- **Links in a topic**: `help:<id>` opens that topic beside (a new tab after this one); `place:<name>` goes to a place of
  the app the shell already has a route to (`HelpLinks.Places`: `settings-<page>` for each page of Settings but Claude, and
  `settings-profile-deployments` and `settings-profile-environments`: that form of Team profile) and focuses the page. When the page cannot
  go all the way (`IActionPage.WhyNot`: no connection, no profile yet, or Edit as JSON open with text that does not
  read, which the link leaves open as the editor's own rule does), it stops there and the footer says why. Nothing else is a link:
  an http(s) address shows as plain text, since nothing in a topic leads to the web (`MarkdownLinks.Transform`). A new place is a
  line in `HelpLinks.Places` with a page key and the page's own `--action` names, never a new route.
- **Pictures**: a topic names a picture by its plain file name, `![The Deploy dialog](deploy-dialog.png)`. Only the help
  view turns on `MarkdownView.Bundled`, and only a name `BundledPictures.IsName` accepts loads, from the embedded
  resources; the exact rule and its tests are in [Markdown](markdown.md#markdown). The pictures are crops of
  `--screenshot` on `fixtures/default`, made by `tools/help/make_pictures.py` (the stated exception to the screenshot
  policy: [Screenshots](running-and-screenshots.md#fixture-mode-and-app-arguments)).

**Adding a topic**: write `Topics/<id>.md` (plain language, for the person using the app; invented names only, those of
`profiles/example.profile.json` for profile fragments; say where each setting lives in Settings › Team profile), add its line
to `HelpTopics.All` (and an id constant if code names it), link it from a "?" in `ProfileSections.HelpTopicOf` when a
section is about it, and run `HelpTopicsTests` (every link resolves, every picture is shipped and named, the index lists
it). The palette and the index pick it up by themselves.

**Adding a picture**: add a shot to `SHOTS` in `tools/help/make_pictures.py` (its `--view`, `--action` and the box to
crop, in the 1440 x 900 screenshot), run it against a published or built app, look at the result, and name it in the
topic. Keep it a crop of what the text is about, under 60 KB (`HelpTopicsTests` checks the size and that every shipped
picture is named by a topic); every picture adds its bytes to the repository and to the published exe.

What must change together: a topic's id: its file, `HelpTopics.All`, every `help:` link to it, `ProfileSections.HelpTopicOf`.
A place: `HelpLinks.Places` and the page actions it names. The picture rule: [Markdown](markdown.md#markdown). The local
kind exception: [Side pane](shell-and-panes.md#side-pane).

Unverified: what the deploy topic says of an app with its own pipeline (queued with no ref and no parameters, so the
pipeline's default branch runs) and of Redeploy (queued at the repository's main branch) rests on the Deployments core,
whose requests are documented in [Deployments and Releases](deployments-releases.md#deployments-and-releases) and not yet seen on a real
organisation.
