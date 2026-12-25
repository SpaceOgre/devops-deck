using System.Collections.Immutable;
using System.Text.Json;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>What an edit of a work item counts as changed, and how the changes and someone else's are put in words.</summary>
public class EditedChangesTests
{
    private const string Description = "System.Description";

    [Test]
    [Arguments("a\r\nb", "a\nb", false)]
    [Arguments("a\r\nb", "a\r\nb ", true)]
    [Arguments("a\u2028b", "a\nb", true)]
    [Arguments("a\u00A0b", "a b", true)]
    [Arguments("a\tb\n", "a\tb\n", false)]
    public async Task A_text_is_changed_by_its_characters_not_by_how_its_lines_end(string before, string after, bool changed)
    {
        var item = Item(before, "markdown");

        await Assert.That(Text(after).Against(item).Count).IsEqualTo(changed ? 1 : 0);
    }

    [Test]
    public async Task A_text_is_converted_once_and_what_that_gave_is_used_from_then_on()
    {
        // One place converts, when asked.
        var calls = Directory.EnumerateFiles(Path.Combine(AppSources.Root(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Contains("obj"))
            .SelectMany(f => File.ReadLines(f).Where(l => l.Contains("HtmlConversion.Of(", StringComparison.Ordinal)).Select(_ => Path.GetFileName(f)));
        await Assert.That(string.Join(", ", calls)).IsEqualTo("EditedText.cs");

        // Everything else goes by the Markdown kept with the HTML: here one that converting again would not give.
        var item = Item("<div>a</div>", "html");
        var changes = Text("kept") with { ConvertedFrom = ImmutableSortedDictionary<string, ConvertedText>.Empty.Add(Description, new("<div>a</div>", "kept")) };
        using var fixtures = new DefaultFixtures();
        var text = new EditedText(Description, "Description", isOnType: true, ImageTarget.ForWorkItem(fixtures.Connection, 1, "Bug 1"), () => { });
        var row = EditReview.Of(item, changes, _ => WorkItemStateCategory.InProgress, StoryParent.None, [text]).Single();
        await Assert.That(row.Change).IsEqualTo("Only its format changes");
        await Assert.That(changes.NoteOver(Item("<div>b</div>", "html"), Description)).StartsWith("You only turned it into Markdown");
        await Assert.That(changes.Against(Item("<div>b</div>", "html")).Count).IsEqualTo(0);
        await Assert.That(changes.Against(item).ConvertedFrom[Description]).IsSameReferenceAs(changes.ConvertedFrom[Description]);
    }

    [Test]
    public async Task A_changed_text_keeps_the_way_its_lines_ended()
    {
        var operations = Text("a\nc").Operations(Item("a\r\nb", "markdown"), _ => new Uri("https://dev.azure.com/x"));

        await Assert.That(operations.Select(o => o.Path)).IsEquivalentTo(["/rev", "/fields/System.Description", "/multilineFieldsFormat/System.Description"]);
        await Assert.That(operations[1].Value!.ToString()).IsEqualTo("a\r\nc");
    }

    [Test]
    [Arguments("a\r\nb\nc\r\nd", "a\nB\nc\nd", "a\r\nB\nc\r\nd")]
    [Arguments("a\r\nb\nc\r\nd", "a\nb\nnew\nc\nd", "a\r\nb\nnew\r\nc\r\nd")]
    [Arguments("a\r\nb\nc\r\nd", "b\nc\nD", "b\nc\r\nD")]
    [Arguments("a\rb\nc\nd", "a\nb\nc\nd\ne", "a\rb\nc\nd\ne")]
    public async Task Only_a_changed_line_of_a_text_with_mixed_endings_is_touched(string before, string typed, string sent)
    {
        var operations = Text(typed).Operations(Item(before, "markdown"), _ => new Uri("https://dev.azure.com/x"));

        await Assert.That(operations[1].Value!.ToString()).IsEqualTo(sent);
    }

    [Test]
    [Arguments("<p>See <a href=\"https://a.example.test\">notes</a></p>", "<p>See <a href=\"https://b.example.test\">notes</a></p>", "The words are the same; its formatting, a link or an image changed")]
    [Arguments("<p>Some words</p>", "<p>Some <b>words</b></p>", "The words are the same; its formatting, a link or an image changed")]
    [Arguments("<p>Some\nwords</p>", "<p>Some\r\nwords</p>", "Only its line endings changed")]
    public async Task A_change_of_HTML_that_keeps_its_words_says_what_it_can_be(string before, string after, string said)
    {
        var changes = OtherChange.Between(Item(before, "html"), Item(after, "html"), new Dictionary<string, string>());

        await Assert.That(changes.Single().After).IsEqualTo(said);
    }

    [Test]
    [Arguments("", null, EditTextKind.Empty)]
    [Arguments("<div><br></div>", "html", EditTextKind.Empty)]
    [Arguments("<div>&nbsp;</div>", null, EditTextKind.Empty)]
    [Arguments("<div><img src=\"x\"></div>", "html", EditTextKind.Html)]
    [Arguments("Plain words", null, EditTextKind.Unmarked)]
    [Arguments("Plain words", "Markdown", EditTextKind.Markdown)]
    public async Task Only_a_marked_or_an_empty_text_can_be_typed_in(string text, string? format, EditTextKind kind)
    {
        var item = Item(text, format);

        await Assert.That(item.KindOf(Description)).IsEqualTo(kind);
        await Assert.That(item.TakesText(Description)).IsEqualTo(kind is EditTextKind.Empty or EditTextKind.Markdown);
    }

    [Test]
    public async Task A_text_that_is_not_Markdown_is_not_sent_even_when_it_is_asked_for()
    {
        var operations = Text("Mine").Operations(Item("<p>Theirs</p>", "html"), _ => new Uri("https://dev.azure.com/x"));

        await Assert.That(operations.Select(o => o.Path)).IsEquivalentTo(["/rev"]);
    }

    [Test]
    public async Task Another_person_is_sent_by_their_sign_in_name()
    {
        var operations = new EditedChanges(Assignee: new StoryPerson("Robin Sample", "robin@example.test")).Operations(Item("", null), _ => new Uri("https://dev.azure.com/x"));

        await Assert.That(operations.Select(o => $"{o.Path} {o.Value}")).IsEquivalentTo(["/rev 2", "/fields/System.AssignedTo robin@example.test"]);
    }

    [Test]
    public async Task A_parent_named_without_one_clear_link_is_not_replaced()
    {
        var item = new EditedItem(Read("""{"id":1,"rev":2,"fields":{"System.WorkItemType":"T","System.Title":"A","System.Parent":7}}"""));

        await Assert.That(item.IsParentClear).IsFalse();
        var operations = new EditedChanges(Parent: new StoryParent(8, "T", "B")).Operations(item, _ => new Uri("https://dev.azure.com/x"));
        await Assert.That(operations.Select(o => o.Path)).IsEquivalentTo(["/rev"]);
    }

    [Test]
    [Arguments("a\nb", "a\nb\nc\nd", "2 lines added")]
    [Arguments("a\nb", "a", "1 line removed")]
    [Arguments("a\nb", "a\nx\ny", "2 lines added, 1 removed")]
    [Arguments("", "a", "1 line added")]
    public async Task A_long_text_is_said_by_its_lines(string before, string after, string summary) =>
        await Assert.That(TextChanges.Between(before, after).Summary).IsEqualTo(summary);

    [Test]
    public async Task Another_persons_change_names_every_field_but_Azure_DevOps_own()
    {
        var before = new EditedItem(Read("""{"id":1,"rev":2,"fields":{"System.WorkItemType":"T","System.Title":"A","System.ChangedDate":"2026-12-01T00:00:00Z","Custom.Size":3,"System.AreaPath":"P"}}"""));
        var now = new EditedItem(Read("""{"id":1,"rev":3,"fields":{"System.WorkItemType":"T","System.Title":"A","System.ChangedDate":"2026-12-02T00:00:00Z","Custom.Size":5,"System.State":"New"},"relations":[{"rel":"Related","url":"https://dev.azure.com/x/_apis/wit/workItems/5"}]}"""));

        var changes = OtherChange.Between(before, now, new Dictionary<string, string> { ["Custom.Size"] = "Size in days" });

        await Assert.That(changes.Select(c => (c.Name, c.Before, c.After))).IsEquivalentTo(
        [
            ("AreaPath", "P", "(empty)"),
            ("Links", "", "1 added, 0 removed"),
            ("Size in days", "3", "5"),
            ("State", "(empty)", "New"),
        ]);
    }

    private static EditedChanges Text(string text) => new() { Texts = ImmutableSortedDictionary<string, string>.Empty.Add(Description, text) };

    private static EditedItem Item(string text, string? format) =>
        new(new WorkItem(1, 2, new Dictionary<string, JsonElement> { [Description] = JsonElement.Parse(JsonSerializer.Serialize(text)) }, null)
        {
            MultilineFieldsFormat = format is null ? null : new Dictionary<string, string?> { [Description] = format },
        });

    private static WorkItem Read(string json) => JsonSerializer.Deserialize(json, AdoJsonContext.Default.WorkItem)!;
}
