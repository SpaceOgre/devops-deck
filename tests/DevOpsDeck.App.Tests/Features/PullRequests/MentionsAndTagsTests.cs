using System.Text.Json;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// A pull request's tags (Azure DevOps labels) and the <c>#123</c> / <c>!123</c> mentions in its description and
/// comments: which are shown, what they cost in requests, and the coverage comment's thread. The panel tests run on one
/// thread as the app does (see docs/agents/platform.md, "Sync"), so the two lists' values arrive one at a time.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class MentionsAndTagsTests
{
    private static readonly string[] _frontendBackend = ["Frontend", "Backend"];
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task Tags_are_the_active_named_labels_once_each()
    {
        var tags = PullRequestRules.Tags(
        [
            new WebApiTagDefinition("1", " Frontend ", true),
            new WebApiTagDefinition("2", "Backend", true),
            new WebApiTagDefinition("3", "Needs-design", false),
            new WebApiTagDefinition("4", "frontend", true),
            new WebApiTagDefinition("5", "  ", true),
            new WebApiTagDefinition("6", null, true),
        ]);

        await Assert.That(tags).IsEquivalentTo(_frontendBackend, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_row_tooltip_names_the_tags()
    {
        var pr = Snapshot.Sample() with { Tags = ["Frontend", "Backend"] };

        await Assert.That(PullRequestPresenter.ToolTip(pr)).EndsWith("\nTags: Frontend, Backend");
        await Assert.That(PullRequestPresenter.ToolTip(Snapshot.Sample())).DoesNotContain("Tags");
    }

    [Test]
    public async Task Tags_survive_the_snapshot_cache_and_an_older_snapshot_has_none_known()
    {
        var pr = Snapshot.Sample() with { Tags = ["Frontend"] };
        var json = JsonSerializer.Serialize(new PullRequestList([pr]), PullRequestsJsonContext.Default.PullRequestList);
        var read = JsonSerializer.Deserialize(json, PullRequestsJsonContext.Default.PullRequestList)!.Items.Single();
        var old = JsonSerializer.Deserialize(
            json.Replace(",\"Tags\":[\"Frontend\"]", string.Empty, StringComparison.Ordinal),
            PullRequestsJsonContext.Default.PullRequestList)!.Items.Single();

        await Assert.That(read.Tags).IsEquivalentTo(["Frontend"]);
        await Assert.That(old.Tags).IsNull();
    }

    [Test]
    public async Task A_row_whose_list_left_the_tags_out_reads_them_and_shows_them()
    {
        var row = new PullRequestRowViewModel(42);
        row.Update(Snapshot.Sample(), _now);

        await Assert.That(row.NeedsTags).IsTrue();
        await Assert.That(row.HasTags).IsFalse();

        row.LoadedTags = ["Backend"];

        await Assert.That(row.NeedsTags).IsFalse();
        await Assert.That(row.Tags).IsEquivalentTo(["Backend"]);
        await Assert.That(row.ToolTip).EndsWith("Tags: Backend");

        row.Update(Snapshot.Sample() with { Tags = [] }, _now);
        await Assert.That(row.NeedsTags).IsFalse();
    }

    [Test]
    public async Task Mentioned_ids_come_from_the_description_and_comments_once_each()
    {
        var threads = new[]
        {
            new PullRequestThread(1, ThreadStatus.Active, null, null,
            [
                new ThreadComment(1, "Noor Sample", "After !4817 and #4102 again; not `#9`.", null),
            ]),
        };

        var (workItems, pullRequests) = PullRequestMentions.Ids("Resolved: #4102\nResolved: #4103 and [#7](https://example.com)", threads);

        await Assert.That(workItems).IsEquivalentTo([4102, 4103], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(pullRequests).IsEquivalentTo([4817]);
    }

    [Test]
    public async Task Selecting_a_pull_request_shows_its_tags_and_reads_mentions_with_the_linked_work_items()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        // Without an automatic selection (as on home): with one, !4821 is the first row while only Created by me has
        // arrived, and its threads and work items may load and stay on the row before Needs my review moves the
        // selection on, so selecting it below would rightly read nothing.
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        await Assert.That(panel.Detail.Selected).IsNull();
        var before = fixtures.Requests.Count;

        var row = panel.CreatedByMe.Single(r => r.Id == 4821);
        panel.Detail.Selected = row;
        await panel.Detail.AllLoaded;

        var asked = fixtures.Requests.Skip(before).ToList();
        var mentions = panel.Detail.Mentions;

        // Tags came with the list: no labels call. Mentioned 4102 and 4103 are linked too and 4199 is new: one batch for
        // all. !4817 is in the list: no call.
        await Assert.That(row.Tags).IsEquivalentTo(_frontendBackend, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(row.ToolTip).Contains("Tags: Frontend, Backend");
        await Assert.That(asked.Count(r => r.Contains("/labels", StringComparison.Ordinal))).IsEqualTo(0);
        await Assert.That(asked.Count(r => r.Contains("workitemsbatch", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(asked.Count(r => r.Contains("/pullrequests/4817", StringComparison.OrdinalIgnoreCase))).IsEqualTo(0);
        await Assert.That(mentions.Find(MentionKind.WorkItem, 4102)!.Title).IsEqualTo("Write the CSV writer");
        await Assert.That(mentions.Find(MentionKind.WorkItem, 4103)!.State).IsEqualTo("Resolved");
        await Assert.That(mentions.Find(MentionKind.WorkItem, 4199)).IsNull();
        await Assert.That(mentions.Find(MentionKind.PullRequest, 4817)!.Title).IsEqualTo("Move invoice totals to decimal arithmetic");
        await Assert.That(row.WorkItems!.Select(w => w.Id)).IsEquivalentTo([4101, 4102, 4103]);
    }

    [Test]
    public async Task Selecting_a_pull_request_knows_the_people_it_carries_and_reads_the_others_by_id()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        var mentions = panel.Detail.Mentions;

        // A reviewer, someone only in thread 2's identities (with a descriptor: an avatar), the signed-in user, someone
        // read by id on the identity service (Sam Sample), and an id it did not return.
        var noor = mentions.FindPerson(Guid.Parse("5A3C1E00-0000-4000-8000-000000000011"));
        var rui = mentions.FindPerson(Guid.Parse("5a3c1e00-0000-4000-8000-000000000016"));
        var me = mentions.FindPerson(Guid.Parse("5a3c1e00-0000-4000-8000-000000000001"));
        await Assert.That(noor!.Text).IsEqualTo("@Noor Sample");
        await Assert.That(rui!.Text).IsEqualTo("@Rui Sample");
        await Assert.That(rui.HasPicture).IsTrue();
        await Assert.That(me!.IsMe).IsTrue();
        await Assert.That(noor.IsMe).IsFalse();
        var sam = mentions.FindPerson(Guid.Parse("5a3c1e00-0000-4000-8000-0000000009ff"));
        await Assert.That(sam!.Text).IsEqualTo("@Sam Sample");
        await Assert.That(sam.HasPicture).IsTrue();
        await Assert.That(fixtures.Connection.Descriptors.Find("5a3c1e00-0000-4000-8000-0000000009ff")).IsEqualTo("aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwOWZm");
        await Assert.That(mentions.FindPerson(Guid.Parse("5a3c1e00-0000-4000-8000-0000000009fe"))).IsNull();
        await Assert.That(MarkdownMentions.FindPeople(panel.Detail.Selected!.Description)).Contains(Guid.Parse("5a3c1e00-0000-4000-8000-0000000009fe"));
    }

    [Test]
    public async Task People_come_from_the_author_reviewers_comments_identities_and_me_first_name_winning()
    {
        const string Author = "0a11e700-0000-4000-8000-000000000001";
        const string Reviewer = "0A11E700-0000-4000-8000-000000000002";
        const string Commenter = "0a11e700-0000-4000-8000-000000000003";
        const string Related = "0a11e700-0000-4000-8000-000000000004";
        var pr = Snapshot.Sample() with
        {
            Author = "Robin Sample",
            AuthorId = Author,
            AuthorDescriptor = null,
            Reviewers = [new ReviewerSnapshot("Noor Sample", 0, false, false, false, Reviewer, "aad.bm9vcg")],
        };
        PullRequestThread[] threads =
        [
            new(1, ThreadStatus.Active, null, null, [new ThreadComment(1, "Ivo Sample", "hi", null, Commenter, null), new ThreadComment(2, "Robin S.", "x", null, Author.ToUpperInvariant(), "aad.cm9iaW4")])
            {
                Identities = [new DevOpsDeck.App.Shared.People.PersonKey(Related, "Rui Sample", Descriptor: "aad.cnVp"), new DevOpsDeck.App.Shared.People.PersonKey("not-an-id", "Nobody")],
            },
        ];

        var people = PullRequestMentions.People(pr, threads, Guid.Parse("0a11e700-0000-4000-8000-000000000005"), "Alex Example", "aad.YWxleA");
        var byId = people.ToDictionary(p => p.Id);

        await Assert.That(people.Count).IsEqualTo(5);
        await Assert.That(byId[Guid.Parse(Author)].Person.Name).IsEqualTo("Robin Sample");
        await Assert.That(byId[Guid.Parse(Author)].Person.Descriptor).IsEqualTo("aad.cm9iaW4");
        await Assert.That(byId[Guid.Parse(Reviewer)].Person.Name).IsEqualTo("Noor Sample");
        await Assert.That(byId[Guid.Parse(Commenter)].HasPicture).IsFalse();
        await Assert.That(byId[Guid.Parse(Related)].Person.Name).IsEqualTo("Rui Sample");
        await Assert.That(byId[Guid.Parse("0a11e700-0000-4000-8000-000000000005")].IsMe).IsTrue();
        await Assert.That(PullRequestMentions.People(null, null, null)).IsEmpty();
    }

    [Test]
    public async Task A_threads_identities_are_read_from_the_answer()
    {
        var json = """
            { "count": 1, "value": [{ "id": 3, "status": "active", "isDeleted": false,
               "comments": [{ "id": 1, "commentType": "text", "isDeleted": false, "content": "@<0A11E700-0000-4000-8000-000000000004>", "author": { "id": "0a11e700-0000-4000-8000-000000000001", "displayName": "Ivo Sample" } }],
               "identities": { "1": { "id": "0a11e700-0000-4000-8000-000000000004", "displayName": "Rui Sample", "descriptor": "aad.cnVp" }, "2": { "displayName": "No id" } } }] }
            """;
        var dtos = JsonSerializer.Deserialize(json, DevOpsDeck.AzureDevOps.Json.AdoJsonContext.Default.AdoListGitPullRequestCommentThread)!.Value;

        var thread = PullRequestRules.Threads(dtos).Single();

        await Assert.That(thread.Identities.Count).IsEqualTo(1);
        await Assert.That(thread.Identities[0].Name).IsEqualTo("Rui Sample");
        await Assert.That(thread.Identities[0].Descriptor).IsEqualTo("aad.cnVp");
    }

    [Test]
    public async Task The_preview_knows_the_same_people_and_no_pull_requests_or_work_items()
    {
        var mentions = new PullRequestMentions();
        var id = Guid.Parse("0a11e700-0000-4000-8000-000000000004");
        var raised = 0;
        mentions.PeopleOnly.Changed += (_, _) => raised++;
        mentions.Show(
            null,
            [new MentionedPullRequest(Snapshot.Sample() with { Id = 4817 }, PullRequestStatus.Active)],
            [new MarkdownPerson(id, new DevOpsDeck.App.Shared.People.PersonKey(id.ToString("D"), "Rui Sample"))]);

        await Assert.That(mentions.PeopleOnly.FindPerson(id)!.Text).IsEqualTo("@Rui Sample");
        await Assert.That(mentions.PeopleOnly.Find(MentionKind.PullRequest, 4817)).IsNull();
        await Assert.That(mentions.Find(MentionKind.PullRequest, 4817)).IsNotNull();
        await Assert.That(raised).IsEqualTo(1);
    }

    [Test]
    public async Task The_coverage_comment_is_a_thread_people_see()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;

        var coverage = panel.Detail.Comments.UnresolvedThreads.Single(t => t.Id == 7);
        var comment = coverage.Items.OfType<ThreadCommentRow>().Single();

        await Assert.That(comment.Author).IsEqualTo("Azure Pipelines Test Service");
        await Assert.That(comment.Content).Contains("<details> <summary> Details </summary>");
    }

    [Test]
    public async Task Mentioned_pull_requests_not_listed_are_read_one_call_each_at_most_ten()
    {
        using var fixtures = new DefaultFixtures();
        var listed = Snapshot.Sample() with { Id = 4817, Title = "Listed" };
        int[] ids = [4817, 4809, 4790, 4791, 4792, 4793, 4794, 4795, 4796, 4797, 4798, 4799, 4800];

        var found = await PullRequestMentions.LoadPullRequestsAsync(
            fixtures.Connection, ids, id => id == 4817 ? listed : null, CancellationToken.None);

        var reads = fixtures.Requests.Count(r => r.Contains("/_apis/git/pullrequests/", StringComparison.Ordinal));
        await Assert.That(reads).IsEqualTo(PullRequestMentions.MaxPullRequestReads);
        await Assert.That(found.Select(p => p.Snapshot.Id)).IsEquivalentTo([4817, 4809]);
        await Assert.That(found.Single(p => p.Snapshot.Id == 4809).Snapshot.Title).StartsWith("Bump the HTTP client");
    }
}
