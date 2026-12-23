using System.Xml.Linq;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Shared.Notifications;

/// <summary>What a Windows toast holds for each kind, in both text forms: worked out without Windows.</summary>
public class ToastContentTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    // One sample per kind, as the slices' rules build them (invented people and titles).
    private static readonly (NotificationKind Kind, ItemRef Item, NotificationText Titles, NotificationText Ids)[] _samples =
    [
        (NotificationKind.ReviewRequested, new("pullrequest", "4821"),
            new("Review requested by Noor Sample", "!4821 Key the retry budget by tenant · billing-web"),
            new("Review requested", "!4821 · billing-web")),
        (NotificationKind.MyPullRequestActivity, new("pullrequest", "4809"),
            new("2 new comments on your pull request", "!4809 Retry the export pipeline · orders-api"),
            new("New comments on your pull request", "!4809 · orders-api")),
        (NotificationKind.MyRunFailed, new("pipelinerun", "9117"),
            new("Your run failed in Integration tests", "search-indexer CI 20261214.1 · main"),
            new("Your run failed", "Run 9117")),
        (NotificationKind.ApprovalWaiting, new("approval", "5a3c1e00-0000-4000-8000-00000000a131"),
            new("Deploy to Test waits for your approval", "orders-api Deploy v2.8.0 · Test"),
            new("A deploy approval waits for you", "Run 9131")),
        (NotificationKind.WorkItemAssigned, new("workitem", "4150"),
            new("Robin Sample assigned you a task", "Task 4150 Write the tenant migration"),
            new("A work item was assigned to you", "Task 4150")),
    ];

    private static NotificationToast Toast(NotificationKind kind, ItemRef? item, NotificationText text, string? page = null, int count = 1) =>
        new(kind, "key", text.Title, text.Body, item, page, "https://dev.azure.com/sample-org/", count, _now + NotificationService.Expiry);

    private static XElement Parse(string xml) => XElement.Parse(xml);

    [Test]
    public async Task Every_kind_in_both_forms_is_two_lines_one_open_button_and_the_click_arguments()
    {
        foreach (var (kind, item, titles, ids) in _samples)
        {
            foreach (var text in new[] { titles, ids })
            {
                var toast = Toast(kind, item, text);
                var xml = Parse(ToastContent.Xml(toast));
                var arguments = $"kind={NotificationKinds.Name(kind)}&item={item}";

                await Assert.That(xml.Name.LocalName).IsEqualTo("toast");
                await Assert.That((string?)xml.Attribute("launch")).IsEqualTo(arguments);
                await Assert.That((string?)xml.Attribute("activationType")).IsEqualTo("foreground");
                var lines = xml.Descendants("text").Select(t => t.Value).ToList();
                await Assert.That(lines).IsEquivalentTo([text.Title, text.Body], TUnit.Assertions.Enums.CollectionOrdering.Matching);
                var action = xml.Descendants("action").Single();
                await Assert.That((string?)action.Attribute("content")).IsEqualTo("Open");
                await Assert.That((string?)action.Attribute("arguments")).IsEqualTo(arguments);

                // Nothing else: no image, input, header, audio or scenario of its own.
                await Assert.That(xml.Descendants().Select(e => e.Name.LocalName).Distinct())
                    .IsEquivalentTo(["visual", "binding", "text", "actions", "action"]);
                await Assert.That(xml.Attribute("scenario")).IsNull();
            }
        }
    }

    [Test]
    public async Task Ids_only_never_carries_a_title_and_neither_form_an_address()
    {
        foreach (var (kind, item, titles, ids) in _samples)
        {
            var xml = ToastContent.Xml(Toast(kind, item, ids));
            foreach (var word in titles.Body.Split(' ', '·').Where(w => w.Length > 4 && !ids.Body.Contains(w, StringComparison.Ordinal)))
            {
                await Assert.That(xml).DoesNotContain(word);
            }

            await Assert.That(xml).DoesNotContain("Sample");
            await Assert.That(ToastContent.Xml(Toast(kind, item, titles))).DoesNotContain("sample-org");
        }
    }

    [Test]
    public async Task Titles_are_escaped_so_markup_quotes_and_emoji_stay_text()
    {
        var title = "Fix <script>&amp; \"quotes\" 'and' 🚀 👩‍👩‍👧 <toast>";
        var xml = ToastContent.Xml(Toast(NotificationKind.ReviewRequested, new ItemRef("pullrequest", "1"), new NotificationText("Review requested by A & B", title)));

        var parsed = Parse(xml);
        await Assert.That(parsed.Descendants("text").Last().Value).IsEqualTo(title);
        await Assert.That(parsed.Descendants("text").First().Value).IsEqualTo("Review requested by A & B");
        await Assert.That(parsed.Descendants("toast")).IsEmpty();
        await Assert.That(xml).Contains("&lt;script&gt;&amp;amp; &quot;quotes&quot; &apos;and&apos; 🚀");
    }

    [Test]
    public async Task Control_characters_become_spaces_and_a_long_line_is_cut()
    {
        var xml = ToastContent.Xml(Toast(NotificationKind.ReviewRequested, null, new NotificationText("A\u0001B\nC", new string('x', 300) + "🚀")));

        var lines = Parse(xml).Descendants("text").Select(t => t.Value).ToList();
        await Assert.That(lines[0]).IsEqualTo("A B C");
        await Assert.That(lines[1]).IsEqualTo(new string('x', ToastContent.MaxLineLength) + "…");

        // An emoji at the cut is never split in half.
        var emoji = ToastContent.Xml(Toast(NotificationKind.ReviewRequested, null, new NotificationText("t", new string('x', ToastContent.MaxLineLength - 1) + "🚀🚀")));
        await Assert.That(Parse(emoji).Descendants("text").Last().Value).IsEqualTo(new string('x', ToastContent.MaxLineLength - 1) + "…");
    }

    [Test]
    public async Task A_summary_opens_its_kind_carries_no_item_and_replaces_the_kinds_last_summary()
    {
        var summary = Toast(NotificationKind.ReviewRequested, null, new NotificationText("5 pull requests need your review", "Open DevOpsDeck to see them."), "pullrequests", 5);

        var xml = Parse(ToastContent.Xml(summary));
        await Assert.That((string?)xml.Attribute("launch")).IsEqualTo("kind=review-requested");
        await Assert.That(ToastContent.Tag(summary)).IsEqualTo("summary");
        await Assert.That(ToastContent.Group(summary)).IsEqualTo("review-requested");
    }

    [Test]
    public async Task The_tag_is_the_item_and_the_group_the_kind_so_a_newer_one_about_the_same_item_replaces_it()
    {
        var first = Toast(NotificationKind.MyPullRequestActivity, new ItemRef("pullrequest", "4809"), new NotificationText("1 new comment", "!4809"));
        var later = first with { Key = "vote:4809:noor:10", Title = "Noor Sample approved" };
        var other = Toast(NotificationKind.MyPullRequestActivity, new ItemRef("pullrequest", "4810"), new NotificationText("1 new comment", "!4810"));
        var review = Toast(NotificationKind.ReviewRequested, new ItemRef("pullrequest", "4809"), new NotificationText("Review requested", "!4809"));

        await Assert.That((ToastContent.Tag(later), ToastContent.Group(later))).IsEqualTo((ToastContent.Tag(first), ToastContent.Group(first)));
        await Assert.That(ToastContent.Tag(first)).IsEqualTo("pullrequest:4809");
        await Assert.That(ToastContent.Group(first)).IsEqualTo("my-pull-request-activity");
        await Assert.That(ToastContent.Tag(other)).IsNotEqualTo(ToastContent.Tag(first));
        await Assert.That(ToastContent.Group(review)).IsNotEqualTo(ToastContent.Group(first));
    }

    [Test]
    public async Task The_test_notification_has_its_own_tag_group_and_arguments()
    {
        var test = Toast(NotificationKind.ReviewRequested, null, new NotificationText("Test notification", "!1234")) with { IsTest = true };

        await Assert.That(ToastContent.Tag(test)).IsEqualTo("test");
        await Assert.That(ToastContent.Group(test)).IsEqualTo("test");
        await Assert.That((string?)Parse(ToastContent.Xml(test)).Attribute("launch")).IsEqualTo("kind=test");
    }

    [Test]
    public async Task A_tag_over_64_characters_becomes_a_stable_hash()
    {
        var item = new ItemRef("pullrequest", new string('1', 70));
        var toast = Toast(NotificationKind.ReviewRequested, item, new NotificationText("t", "b"));

        var tag = ToastContent.Tag(toast);
        await Assert.That(tag.Length).IsEqualTo(ToastContent.MaxTagLength);
        await Assert.That(ToastContent.Tag(toast with { Title = "other" })).IsEqualTo(tag);

        // An item that is not valid for the arguments (too long an id) is left out of them, not sent.
        await Assert.That((string?)Parse(ToastContent.Xml(toast)).Attribute("launch")).IsEqualTo("kind=review-requested");
    }

    [Test]
    public async Task Silent_adds_only_a_silent_audio_element()
    {
        var toast = Toast(NotificationKind.ReviewRequested, null, new NotificationText("t", "b"));

        await Assert.That(ToastContent.Xml(toast)).DoesNotContain("audio");
        await Assert.That(ToastContent.Xml(toast, silent: true)).Contains("<audio silent=\"true\"/>");
    }
}
