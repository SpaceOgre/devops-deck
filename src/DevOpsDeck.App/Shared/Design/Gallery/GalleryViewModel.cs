using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.LogText;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>
/// The style gallery (<c>--gallery</c>): every token group and shared control in each of its states.
/// Holds token names and invented sample content only, no Avalonia types.
/// </summary>
public sealed class GalleryViewModel
{
    /// <summary>An invented profile for the CodeBox section; line 4 is marked as an error's.</summary>
    public string CodeSample { get; } =
        "{\n  \"name\": \"Fabrikam sample team\",\n  \"environments\": [\n    { \"name\": \"\", \"colour\": \"#E07B39\" },\n    { \"name\": \"Prod\", \"production\": true }\n  ]\n}\n";

    /// <summary>PageToolbar's views: two, three, and three with a badge.</summary>
    public PageViews TwoViews { get; } = SampleViews(null, "Runs", "Pipelines");

    public PageViews ThreeViews { get; } = SampleViews(null, "Sprints", "Backlog", "Plan");

    public PageViews BadgedViews { get; } = SampleViews("4 not sent", "Sprints", "Backlog", "Plan");

    /// <summary>The ColourChoice section's swatches: none, the environment colours and a custom one.</summary>
    public IReadOnlyList<ColourSwatch> Swatches { get; } =
    [
        new(null, "No colour"),
        new("#E07B39", "Orange"),
        new("#3FA34D", "Green"),
        new("#2BA39A", "Teal"),
        new("#64748B", "Slate"),
        new("#8B5CF6", "Custom #8B5CF6"),
    ];

    public IReadOnlyList<string> Surfaces { get; } =
        ["Surface.App", "Surface.Panel", "Surface.Raised", "Surface.Hover", "Surface.Pressed", "Surface.Selected", "Surface.Selected.Inactive"];

    /// <summary>A small invented diff for the DiffView section: a changed line (word changes), removed and added lines, a gap, and the missing newline at the end.</summary>
    public DiffLayout DiffUnified { get; }

    public DiffLayout DiffSideBySide { get; }

    /// <summary>The unified sample's find box places ("limit", the second current) and their marks beside it.</summary>
    public DiffMatches DiffFound { get; }

    /// <summary>The side-by-side sample's matching word (<c>TrySpend</c>, on both sides).</summary>
    public DiffMatches DiffWord { get; }

    public IReadOnlyList<DiffMark> DiffMarksSample { get; }

    public IReadOnlyList<SyntaxToken[]>? DiffOldTokens { get; }

    public IReadOnlyList<SyntaxToken[]>? DiffNewTokens { get; }

    // Invented views with the first selected and the badge on the last; choosing one selects it.
    private static PageViews SampleViews(string? badge, params string[] names)
    {
        PageViews? views = null;
        views = new PageViews(new PaneFocus(), i => views!.Select(i), names);
        views.Select(0);
        views.Tabs[^1].Badge = badge;
        return views;
    }

    public GalleryViewModel()
    {
        const string old = "namespace Sample;\n\npublic sealed class Budget\n{\n    private int _limit = 20;\n    // one\n    // two\n    // three\n    // four\n    // five\n    // six\n    // seven\n    // eight\n    // nine\n    // ten\n    // eleven\n    public bool TrySpend() => _limit-- > 0;\n}";
        const string @new = "namespace Sample;\n\npublic sealed class Budget\n{\n    private int _limitPerTenant = 20;\n    // one\n    // two\n    // three\n    // four\n    // five\n    // six\n    // seven\n    // eight\n    // nine\n    // ten\n    // eleven\n    public bool TrySpend(string tenant) => _limitPerTenant-- > 0;\n\n    public int Remaining => _limitPerTenant;\n}\n";
        var diff = FileDiff.Compute(DiffText.FromString(old), DiffText.FromString(@new), CancellationToken.None);
        DiffUnified = DiffLayout.Build(diff, DiffMode.Unified);
        DiffSideBySide = DiffLayout.Build(diff, DiffMode.SideBySide);
        DiffFound = DiffMatches.OfText(diff, DiffMode.Unified, "limit", matchCase: false);
        DiffWord = DiffMatches.OfWord(diff, DiffMode.SideBySide, "TrySpend");
        DiffMarksSample = DiffMarks.Of(DiffUnified, [], DiffMatches.None, DiffFound, 1);
        DiffOldTokens = CodeTokenizer.Shared.TokenizeFile("csharp", diff.Old.Lines);
        DiffNewTokens = CodeTokenizer.Shared.TokenizeFile("csharp", diff.New.Lines);
    }

    /// <summary>
    /// An invented job log for the LogView section: sections, a command, a folded group, a group with a warning (open),
    /// ANSI colour codes (stripped), an error line and a long line, with times in Azure DevOps's form (shown in UTC, so the gallery looks the same everywhere).
    /// </summary>
    public LogDocument LogSample { get; } = LogParser.Parse("gallery", [
        "2026-12-14T08:10:17.9000000Z ##[section]Starting: Run tests",
        "2026-12-14T08:10:18.1000000Z ##[command]/usr/bin/dotnet test tests/Search.Api.Tests/Search.Api.Tests.csproj --configuration Release --no-build",
        "2026-12-14T08:10:18.3000000Z \u001b[1mTest run for Search.Api.Tests.dll (.NETCoreApp,Version=v11.0)\u001b[0m",
        "2026-12-14T08:10:18.5000000Z ##[group]QueryParserTests",
        "2026-12-14T08:10:18.6000000Z   \u001b[32mPassed\u001b[0m QueryParserTests.Parses_quoted_phrase [4 ms]",
        "2026-12-14T08:10:18.7000000Z   \u001b[32mPassed\u001b[0m QueryParserTests.Parses_prefix [3 ms]",
        "2026-12-14T08:10:18.8000000Z ##[endgroup]",
        "2026-12-14T08:10:18.9000000Z ##[group]SynonymSearchTests",
        "2026-12-14T08:10:19.0000000Z   \u001b[32mPassed\u001b[0m SynonymSearchTests.Finds_sofa_for_sofa [8 ms]",
        "2026-12-14T08:10:19.2000000Z ##[warning]SynonymSearchTests.Ranks_exact_match_first took 5210 ms, over the 5000 ms budget.",
        "2026-12-14T08:10:19.4000000Z   \u001b[31mFailed\u001b[0m SynonymSearchTests.Finds_couch_for_sofa [212 ms]",
        "2026-12-14T08:10:19.5000000Z ##[error]SynonymSearchTests.Finds_couch_for_sofa: expected 3 results, got 0.",
        "2026-12-14T08:10:19.6000000Z ##[endgroup]",
        "2026-12-14T08:10:19.7000000Z     document: " + string.Join(' ', Enumerable.Range(0, 40).Select(i => $"term{i * 7919 % 10000}")),
        "2026-12-14T08:10:19.9000000Z ##[error]Process 'dotnet' exited with code 1.",
        "2026-12-14T08:10:20.0000000Z ##[section]Finishing: Run tests",
    ], zone: TimeZoneInfo.Utc);

    /// <summary>A work item's HTML with every allowed tag and some refused ones, for the HTML translation's gallery section.</summary>
    public string HtmlSample { get; } = """
<h3>Search by customer reference</h3>
<div>The reference is <b>bold</b>, <i>italic</i>, <s>struck</s> and <code>CustomerRef</code>;<br>a line break, and a link to <a href="https://example.test/spec">the spec</a> (a click opens it).</div>
<ul><li>Index the field<ul><li>nested item</li></ul></li><li>Show it in the results</li></ul>
<ol><li>First</li><li>Second</li></ol>
<blockquote>Quoted from the customer.</blockquote>
<pre>var orders = Search(reference);</pre>
<table><tr><th>Field</th><th>Shown</th></tr><tr><td>Reference</td><td>Yes</td></tr></table>
<hr>
<div>Refused: <script>alert(1)</script><span onclick="steal()">event handlers</span>, <a href="javascript:alert(1)">a script link</a>, **Markdown in the text** and &lt;b&gt;escaped tags&lt;/b&gt; show as text.</div>
""";

    /// <summary><see cref="HtmlSample"/> translated, as the work item pane renders it.</summary>
    public string HtmlSampleMarkdown => HtmlMarkdown.Translate(HtmlSample);

    /// <summary>A description for the readable width sample: prose and a table whose cells stay near their row.</summary>
    public string ReadableSample { get; } = """
The export worker now keeps a retry budget per tenant, so one noisy tenant can no longer use up the retries of everyone else. A wide pane keeps this text at a readable width; the space to its right stays empty.

| Setting | Default | Meaning |
|---|---|---|
| `Export:Retry:MaxAttempts` | 5 | Attempts per item before it is parked |
| `Export:Retry:Budget` | 200 | Retries a tenant may spend per hour |
""";

    /// <summary>Markdown with every element MarkdownView renders, for its gallery section.</summary>
    public string MarkdownSample { get; } = """
## Heading 2

### Heading 3

A paragraph with **bold**, *italic*, ***both***, ~~struck~~ and `inline code`, a [link](https://example.com/docs) and an autolink: https://example.com/runbook. Links open only through the app's launcher; [a script](javascript:alert(1)) and [a relative path](docs/readme.md) stay text. Mentions become chips once the page knows them: #4102 and !4817; #999999 is not known and stays text, and so do #fff, abc#123 and `#123` in code.
Resolved: #4102
Resolved: #4103 (a single newline is a line break, as in Azure DevOps)

People are mentioned as Azure DevOps stores them, by id: @<0A11E700-0000-4000-8000-000000000011> reviewed it and @<0a11e700-0000-4000-8000-000000000001> (you) wrote it; an id the page does not know is @<0A11E700-0000-4000-8000-0000000009FF>, never the raw id. `@<0A11E700-0000-4000-8000-000000000011>` in code, mail@<0A11E700-0000-4000-8000-000000000011> and @<not-an-id> stay text.

Emoji draw in the system's colour emoji font: 👍 🎉 ✅ ⭐ 🚀 🐛, with a skin tone 👍🏽, a ZWJ family 👨‍👩‍👧, a flag 🇸🇪 (Windows has no flags: two letters), keycaps 1️⃣ #️⃣, emoji presentation ❤️ ⚠️ ▶️ ©️ and a shortcode :tada:; as text © → ★ ✓ and ❤︎ keep the text font, and `code ✅` keeps the code font.

1. A numbered item
2. Another, with a nested list:
   - a bullet
   - another bullet

- [x] A task that is done
- [ ] A task still open

> A block quote.
>
> > A nested one.

| Column | Value | A wider column with longer text |
|---|---|---|
| alpha | 1 | Weighted by its content, so it takes the room it needs |
| beta | 22 | `code` and **bold** in a cell |

```csharp
var pipeline = new ResiliencePipelineBuilder().AddRetry(new RetryStrategyOptions { MaxRetryAttempts = 5, Delay = TimeSpan.FromSeconds(2) }).Build();
```

Syntax colours, one short block per language; a block with no language, or another one, stays in one colour:

```ts
export async function retry<T>(run: () => Promise<T>, attempts = 5): Promise<T> { /* doubles the delay */ }
```

```jsx
const Badge = ({ count }) => <span className="badge">{count > 99 ? "99+" : count}</span>;
```

```json
{ "maxAttempts": 5, "useJitter": true, "queue": null }
```

```yaml
trigger:
  branches: { include: [main] }  # every merge
```

```xml
<PackageVersion Include="Sample.Retry" Version="5.0.0" />
```

```html
<a href="https://example.com/runbook" class="link">Runbook</a> <!-- a comment -->
```

```sql
SELECT TOP (10) Id, Name FROM dbo.Exports WHERE Status = 'Failed' ORDER BY Id DESC;
```

```bash
for f in *.log; do grep -c "retry" "$f"; done
```

```dockerfile
FROM mcr.microsoft.com/dotnet/runtime:10.0  # the run stage
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Export.Worker.dll"]
```

```pwsh
Get-ChildItem -Filter *.log | Select-String -Pattern 'retry' | Measure-Object
```

```diff
@@ -12,2 +12,2 @@
-    MaxRetryAttempts = 3,
+    MaxRetryAttempts = 5,
```

```
No language: one colour.
```

<details> <summary> Coverage details </summary>

| Changed file | Lines covered | Changed lines covered |
|---|---|---|
| [services/orders/src/Orders.Api/Features/Invoices/Reminders/GetOverdueInvoicesEndpoint.cs](https://example.com/coverage/1) | 42/44 | 95.45 % |
| [apps/web/src/orders/list/overdue-invoices/overdue-invoices-panel.component.ts](https://example.com/coverage/2) | 70/70 | 100.00 % |

</details>

<details open>
<summary>An open section, with a nested one</summary>

- A list inside
- `code` inside

<details>
<summary>Nested</summary>

Text inside the nested section.

</details>

</details>

<details>
An unclosed section shows its tag as text.

![A diagram served by the gallery (=320x)]({GalleryImages.SampleUrl} =320x)

![An image that cannot load](https://images.example.com/missing.png)

A few inline tags read as formatting: <code>sample-package</code> 4.0.2 → 5.0.0, <b>bold</b>, <i>italic</i>, <s>struck</s>, <kbd>Ctrl</kbd>+<kbd>K</kbd><br>and a line break.

<p>A paragraph, with <span style="color:green">green</span> and <span style="color:#0057b8">blue</span> words.</p>

| Check | Result |
|---|---|
| Build | <span style="color:green">passed</span><br>in 4 minutes |

Any other tag, or one with another attribute, shows as text: <u>not underlined</u> <b class="x">not bold</b> <script>alert(1)</script>
""".Replace("{GalleryImages.SampleUrl}", GalleryImages.SampleUrl, StringComparison.Ordinal);

    /// <summary>The gallery's image loader: one bundled image; every other address fails, to show the placeholder.</summary>
    public IMarkdownImages MarkdownImages { get; } = new GalleryImages();

    /// <summary>The gallery's mentions: three invented ones (a stub of what a page reads from Azure DevOps).</summary>
    public IMarkdownMentions MarkdownMentions { get; } = new GalleryMentions();

    /// <summary>The gallery's avatar source: one bundled picture (<see cref="GalleryAvatars.WithPicture"/>), else none.</summary>
    public IAvatarSource Avatars { get; } = new GalleryAvatars();

    /// <summary>An invented person with a picture.</summary>
    public PersonKey PersonWithPicture { get; } = GalleryAvatars.WithPicture;

    /// <summary>An invented person without one: initials.</summary>
    public PersonKey PersonWithoutPicture { get; } = new("gallery-initials", "Robin Sample", Descriptor: "aad.Z2FsbGVyeS1pbml0aWFscw");

    /// <summary>A one-word name: one initial.</summary>
    public PersonKey PersonOneWord { get; } = PersonKey.NameOnly("Build");

    /// <summary>A name without letters: the question mark.</summary>
    public PersonKey PersonUnknown { get; } = PersonKey.NameOnly(string.Empty);

    /// <summary>A group: its icon, and no picture is ever asked for.</summary>
    public PersonKey Group { get; } = new("gallery-group", "[Sample Project]\\Release approvers", IsGroup: true);

    /// <summary>The signed-in user in the gallery's person cards.</summary>
    public PersonKey PersonMe { get; } = GalleryAvatars.Me;

    /// <summary>The id of a person the app could not read (an unknown user's card).</summary>
    public Guid? UnknownPersonId { get; } = Guid.Parse("7b1d2e00-0000-4000-8000-0000000009fe");

    /// <summary>Person mentions as the Markdown view draws them: a person, the signed-in user, and one not known.</summary>
    public MarkdownPerson MentionedPerson { get; } = new(Guid.Parse("7b1d2e00-0000-4000-8000-000000000003"), GalleryAvatars.WithPicture);

    public MarkdownPerson MentionedMe { get; } = new(Guid.Parse("7b1d2e00-0000-4000-8000-000000000001"), GalleryAvatars.Me, IsMe: true);

    /// <summary>What the gallery's cards copy with: nothing (no clipboard in the gallery).</summary>
    public IPersonCardActions PersonCardActions { get; } = new NoCardActions();

    public IReadOnlyList<string> Borders { get; } = ["Border.Subtle", "Border.Default", "Border.Strong"];

    public IReadOnlyList<string> Actions { get; } =
        ["Accent", "Accent.Hover", "Accent.Pressed", "Danger", "Danger.Hover", "Danger.Pressed", "FocusRing"];

    public IReadOnlyList<TokenPair> TextLevels { get; } =
    [
        new("Text.Primary", "Surface.Panel"),
        new("Text.Secondary", "Surface.Panel"),
        new("Text.Muted", "Surface.Panel"),
        new("Text.Disabled", "Surface.Panel"),
        new("Text.Accent", "Surface.Panel"),
        new("Text.OnAccent", "Accent"),
        new("Text.OnDanger", "Danger"),
    ];

    public IReadOnlyList<TokenPair> Statuses { get; } =
    [
        new("Status.Succeeded.Foreground", "Status.Succeeded.Background"),
        new("Status.Failed.Foreground", "Status.Failed.Background"),
        new("Status.Running.Foreground", "Status.Running.Background"),
        new("Status.Waiting.Foreground", "Status.Waiting.Background"),
        new("Status.Neutral.Foreground", "Status.Neutral.Background"),
    ];

    public IReadOnlyList<TokenPair> Environments { get; } =
    [
        new("Environment.Orange.Foreground", "Environment.Orange.Background"),
        new("Environment.Green.Foreground", "Environment.Green.Background"),
        new("Environment.Teal.Foreground", "Environment.Teal.Background"),
        new("Environment.Slate.Foreground", "Environment.Slate.Background"),
        new("Phase.Development.Foreground", "Phase.Development.Background"),
        new("Text.OnSolid", "Phase.Development.Foreground"),
        new("Phase.Test.Foreground", "Phase.Test.Background"),
        new("Text.OnSolid", "Phase.Test.Foreground"),
        new("Phase.Release.Foreground", "Phase.Release.Background"),
        new("Text.OnSolid", "Phase.Release.Foreground"),
        new("Phase.Running.Foreground", "Phase.Running.Background"),
        new("Text.OnSolid", "Phase.Running.Foreground"),
    ];

    /// <summary>Each file kind's colour on the panel a file row sits on (several kinds share the neutral one).</summary>
    public IReadOnlyList<TokenPair> FileKindColours { get; } =
        [.. FileType.All.Select(t => t.Token).Distinct().Select(token => new TokenPair(token, "Surface.Panel"))];

    /// <summary>Every file kind, for the File icons section.</summary>
    public IReadOnlyList<FileType> FileTypes { get; } = FileType.All;

    public IReadOnlyList<string> Environment { get; } = ["All environments", "Test", "Prod", "Demo", "Staging"];

    public IReadOnlyList<SampleRow> Rows { get; } =
    [
        new(StatusKind.Running, "Add retry budget to the export worker", "!4821", "Noor · 2h", [new("Test", BadgeTone.Orange)]),
        new(StatusKind.Succeeded, "Move invoice totals to decimal arithmetic", "!4817", "Ivo · 5h", [new("Approved", BadgeTone.Succeeded)]),
        new(StatusKind.Failed, "orders-api · main", "20261214.3", "4m 12s", [new("Prod", BadgeTone.Green)]),
        new(StatusKind.Waiting, "search-indexer · release/2.4", "20261213.4", "approval", [new("Demo", BadgeTone.Teal)]),
        new(StatusKind.Neutral, "Let reviewers filter checks by environment", "#10318", "Story · New", []),
    ];

    /// <summary>Invented project names for the SearchPicker samples.</summary>
    /// <summary>
    /// Work item states in Azure DevOps's usual colours, two per category to show they are told apart, the white and
    /// a near-black to show the ring, and one without a colour (its category's status instead).
    /// </summary>
    public IReadOnlyList<SampleState> States { get; } =
    [
        new("New", HexColour.Parse("b2b2b2"), StatusKind.Neutral),
        new("Active", HexColour.Parse("007acc"), StatusKind.Running),
        new("In review", HexColour.Parse("773b93"), StatusKind.Running),
        new("Resolved", HexColour.Parse("ff9d00"), StatusKind.Waiting),
        new("Ready to verify", HexColour.Parse("f2cb1d"), StatusKind.Waiting),
        new("Closed", HexColour.Parse("339933"), StatusKind.Succeeded),
        new("Removed", HexColour.Parse("ffffff"), StatusKind.Neutral),
        new("Blocked", HexColour.Parse("1e1e1e"), StatusKind.Neutral),
        new("No colour", null, StatusKind.Waiting),
    ];

    /// <summary>
    /// Work item type icons with sample Azure DevOps colours, plus white, near-black and a neutral fallback.
    /// </summary>
    public IReadOnlyList<SampleTypeIcon> TypeIcons { get; } =
    [
        new("Agent Note", "Icon.AgentNote", HexColour.Parse("009ccc")),
        new("Bug", "Icon.Bug", HexColour.Parse("cc293d")),
        new("Epic", "Icon.Epic", HexColour.Parse("ff7b00")),
        new("Feature", "Icon.Feature", HexColour.Parse("773b93")),
        new("Idea", "Icon.Idea", HexColour.Parse("93d6e8")),
        new("Issue", "Icon.Issue", HexColour.Parse("b4009e")),
        new("Objective", "Icon.Objective", HexColour.Parse("509e38")),
        new("Task", "Icon.Task", HexColour.Parse("f2cb1d")),
        new("Test Case", "Icon.TestCase", HexColour.Parse("004b50")),
        new("Test Plan", "Icon.TestPlan", HexColour.Parse("004b50")),
        new("Test Suite", "Icon.TestSuite", HexColour.Parse("004b50")),
        new("User Story", "Icon.Story", HexColour.Parse("009ccc")),
        new("White", KindIcons.WorkItem, HexColour.Parse("ffffff")),
        new("Near-black", KindIcons.WorkItem, HexColour.Parse("1e1e1e")),
        new("No colour", KindIcons.WorkItem, null),
    ];

    /// <summary>The message of the mention sample: one mention chosen, another being typed.</summary>
    public string MentionText { get; } = "Could you look at this too, @Robin Sample? Ask @ro";

    public IReadOnlyList<(int Start, int Length)> MentionRanges { get; } = [(28, 13)];

    /// <summary>The open list of suggested people for <c>@ro</c>, with invented people.</summary>
    public MentionSuggestions MentionList { get; } = SampleMentions();

    /// <summary>The open list of invented work items for <c>#exp</c>, with the search below them.</summary>
    public MentionSuggestions ItemList { get; } = SampleItems();

    private static MentionSuggestions SampleItems()
    {
        var draft = new MentionDraft();
        var list = new MentionSuggestions(draft, new MentionLookup(null, []) { Items = new SampleMentionItems() });
        draft.Update("#exp");
        list.Update(4, typed: true);
        return list;
    }

    private sealed class SampleMentionItems : IMentionItems
    {
        public IReadOnlyList<MentionItem> Held(MentionKind kind) =>
        [
            Item(4101, "Export invoices as CSV", "Icon.Story", "Active", StatusKind.Running),
            Item(4117, "Export credit notes for the whole year, with a title too long for its row", "Icon.Bug", "New", StatusKind.Neutral),
        ];

        public Task<MentionSearch> SearchAsync(string words) => Task.FromResult<MentionSearch>(new MentionItemsFound([], null));

        private static MentionItem Item(int id, string title, string icon, string state, StatusKind status) =>
            new(new MarkdownMention(MentionKind.WorkItem, id, title, icon, null, state, null, status));
    }

    private static MentionSuggestions SampleMentions()
    {
        static MentionPerson Person(int number, string name, string detail, bool isGroup = false)
        {
            var id = Guid.Parse($"5a3c1e00-0000-4000-8000-{number:D12}");
            return new MentionPerson(id, new PersonKey(id.ToString("D"), name, isGroup), detail);
        }

        var draft = new MentionDraft();
        var list = new MentionSuggestions(draft, new MentionLookup(null,
        [
            new SampleMentionSource(
            [
                Person(1, "Robin Sample", "Reviewer"),
                Person(2, "Rosa Example", "In your team"),
                Person(3, "Tove Rosen", "In your team"),
                Person(4, "Rota Sample Group", "Reviewer", isGroup: true),
            ]),
        ]));
        draft.Update("@ro");
        list.Update(3, typed: true);
        return list;
    }

    private sealed class SampleMentionSource(IReadOnlyList<MentionPerson> people) : IMentionSource
    {
        public Task<MentionSourceResult> LoadAsync() => Task.FromResult<MentionSourceResult>(new MentionPeopleRead(people));
    }

    public static IReadOnlyList<string> PickerNames { get; } =
        ["Billing Platform", "Data Lake", "Fleet Tracking", "Kundportal", "Lönesystem", "Mobile Apps", "Orders", "Search", "Webshop"];

    public SearchPickerItems<string> PickerEmpty { get; } = Picker(string.Empty);

    public SearchPickerItems<string> PickerPicked { get; } = Picker(string.Empty);

    /// <summary>The open sample: "o" typed, so the names containing an o in any case show.</summary>
    public SearchPickerItems<string> PickerOpen { get; } = Picker("o");

    public string PickerPickedItem { get; } = "Orders";

    /// <summary>Invented pipelines for the ComboField samples: the value stored is the id, the name is shown beside it.</summary>
    public static IReadOnlyList<PickOption> ComboPipelines { get; } =
    [
        new("41", "orders-api CI", "#41"),
        new("51", "orders-api Deploy", "#51"),
        new("53", "orders-api Redeploy", "#53"),
        new("50", "web Deploy", "#50"),
    ];

    /// <summary>The open ComboField sample: "deploy" typed, so the pipelines with deploy in their name show.</summary>
    public IReadOnlyList<PickOption> ComboTyped { get; } =
        [.. ComboPipelines.Where(o => o.Label.Contains("Deploy", StringComparison.OrdinalIgnoreCase))];

    /// <summary>Options in groups, each under its heading, with a quiet part at the end: what Deploy offers for "either".</summary>
    public IReadOnlyList<PickOption> ComboGroups { get; } =
    [
        PickOption.Heading("Versions"),
        new("v2.8.0", "v2.8.0"),
        PickOption.Heading("Branches"),
        new("main", "main") { EndDetail = "latest commit 1h ago, Noor Sample" },
        new("feature/export-retry", "feature/export-retry") { EndDetail = "12m ago, Alex Example" },
    ];

    public string ComboWarning { get; } = "Not among the project's pipelines read at 09:41: kept as typed. Check it, or the list is out of date.";

    public string ComboNote { get; } = "Could not read the pipelines: The request was not allowed (403). Type the value: it is kept as typed.";

    /// <summary>Invented pipelines for the CheckListPicker samples: every one shown.</summary>
    public CheckListItems CheckListAll { get; } = CheckList(string.Empty, []);

    /// <summary>Two hidden (unticked), as the Pipelines page's picker shows them.</summary>
    public CheckListItems CheckListSome { get; } = CheckList(string.Empty, ["orders-api Merge queue", "web Nightly"]);

    /// <summary>The open sample: "orders" typed, one of the matches unticked.</summary>
    public CheckListItems CheckListOpen { get; } = CheckList("orders", ["orders-api Merge queue"]);

    private static CheckListItems CheckList(string query, string[] unticked)
    {
        string[] names = ["billing-web CI", "docs-site CI", "orders-api CI", "orders-api Deploy", "orders-api Merge queue", "web Deploy", "web Nightly"];
        var items = new CheckListItems();
        items.Set(names.Select(n => ((object)n, n, !unticked.Contains(n))));
        items.Query = query;
        return items;
    }

    public CompositeViewModel Composite { get; } = new();

    private static SearchPickerItems<string> Picker(string query)
    {
        var items = new SearchPickerItems<string>(name => name);
        foreach (var name in PickerNames)
        {
            items.All.Add(name);
        }

        items.Query = query;
        return items;
    }
}

/// <summary>The gallery's card actions: a copy does nothing.</summary>
internal sealed class NoCardActions : IPersonCardActions
{
    public void Copy(string what, string text)
    {
    }
}
