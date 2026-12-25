using System.Net;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shared.Actions;

/// <summary>
/// What a comment suggests while <c>@</c>, <c>#</c> and <c>!</c> are typed, over the default fixtures: a comment on work item
/// 4101 and one on !4821. What must never happen: a letter typed asks Azure DevOps, or another person is told than the one chosen.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class CommentSuggestionsTests
{
    private const string Robin = "@<5A3C1E00-0000-4000-8000-000000000002>";
    private const string Searches = "/_apis/search/";
    private const string Uploads = "/attachments";

    private static ImageFile File(string name, Task? until = null) => new(name, async () =>
    {
        await (until ?? Task.CompletedTask);
        return SampleImages.Png(4, 3);
    });

    [Test]
    public async Task A_work_items_comment_offers_its_own_people_first_and_sends_the_chosen_one_by_id()
    {
        await using var open = await Open.OnWorkItemAsync();
        var people = (await open.TypeAsync("@")).Rows.Cast<MentionPersonRow>().Select(r => r.Person).ToList();
        var item = open.Item!;
        var own = WorkItemMentionSources.People(item.Snapshot, item.PaneData!.Discussion!.Comments).Select(p => p.Id).ToList();

        await Assert.That(own.Count).IsGreaterThan(1);
        await Assert.That(people.Where(p => p.Id != DefaultFixtures.Me).Take(own.Count(i => i != DefaultFixtures.Me)).All(p => own.Contains(p.Id))).IsTrue();
        await Assert.That(people.Any(p => p.Detail == "In your team")).IsTrue();

        await open.TypeAsync("Look @robin");
        open.Choose();
        await Assert.That(open.Actions.Comment).IsEqualTo("Look @Robin Sample ");
        await Assert.That(open.Actions.PendingMentionsText).IsEqualTo("Mentions Robin Sample");
        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.LastText).IsEqualTo($"Look {Robin} ");
    }

    [Test]
    public async Task A_work_items_comment_offers_what_is_around_it_first_and_never_itself()
    {
        await using var open = await Open.OnWorkItemAsync();
        var data = open.Item!.PaneData!;
        var near = data.Children!.Select(c => c.Item.Id).ToList();
        if (open.Item.Snapshot!.ParentId is { } parent)
        {
            near.Insert(0, parent);
        }

        var ids = (await open.TypeAsync("#")).Rows.Cast<MentionItemRow>().Select(r => r.Item.Id).ToList();
        await Assert.That(near).IsNotEmpty();
        await Assert.That(ids.Take(near.Count)).IsEquivalentTo(near, CollectionOrdering.Matching);
        await Assert.That(ids).DoesNotContain(4101);
        await Assert.That(ids.Distinct().Count()).IsEqualTo(ids.Count);
    }

    [Test]
    [Arguments(4137)]
    [Arguments(4138)]
    public async Task Of_a_work_items_own_pull_requests_the_open_ones_are_offered(int id)
    {
        await using var open = await Open.OnWorkItemAsync(id);
        var linked = open.Item!.PaneData!.PullRequests!;
        var active = linked.Where(p => p.State is LinkedPullRequestState.Active or LinkedPullRequestState.Draft).Select(p => p.Id).ToList();
        var requests = (await open.TypeAsync("!")).Rows.Cast<MentionItemRow>().Select(r => r.Item.Id).ToList();

        await Assert.That(linked.Count).IsGreaterThan(active.Count);
        await Assert.That(active).IsNotEmpty();
        await Assert.That(requests).IsEquivalentTo(active, CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_pull_requests_comment_offers_its_work_items_first_and_the_open_ones_without_itself()
    {
        await using var open = await Open.OnPullRequestAsync();
        var row = open.PullRequest!;
        var ids = (await open.TypeAsync("#")).Rows.Cast<MentionItemRow>().Select(r => r.Item.Id).ToList();
        await Assert.That(row.WorkItems!).IsNotEmpty();
        await Assert.That(ids.Take(row.WorkItems!.Count)).IsEquivalentTo(row.WorkItems.Select(i => i.Id), CollectionOrdering.Matching);

        var requests = (await open.TypeAsync("!")).Rows.Cast<MentionItemRow>().ToList();
        await Assert.That(requests).IsNotEmpty();
        await Assert.That(requests.Select(r => r.Item.Id)).DoesNotContain(4821);
        await Assert.That(requests.Any(r => r.Detail == "You")).IsTrue();
        await Assert.That(requests.Any(r => r.Detail.Length > 0 && r.Detail != "You")).IsTrue();

        var closed = open.Fixtures.Connection is var connection
            ? RunningPullRequests.Of(connection).SelectMany(l => l.Rows).Where(r => r.Snapshot!.State != PullRequestState.Active).Select(r => r.Id).ToList()
            : [];
        await Assert.That(requests.Select(r => r.Item.Id).Intersect(closed)).IsEmpty();
    }

    [Test]
    public async Task Typing_asks_nothing_and_the_search_asks_once()
    {
        await using var open = await Open.OnWorkItemAsync();
        var before = open.Fixtures.Requests.Count;
        foreach (var text in new[] { "#", "#r", "#re", "#ret", "#retr", "#retry", "!", "!4", "!48", "#4101", "#99999" })
        {
            await open.TypeAsync(text);
        }

        await Assert.That(open.Fixtures.Requests.Count).IsEqualTo(before);

        // A number that is not held stays as it is typed: there is nothing to search for.
        await Assert.That(open.List.IsShown).IsFalse();

        var list = await open.TypeAsync("#retry");
        await Assert.That(list.SearchFor).IsEqualTo("retry");
        await list.SearchAsync();
        await Assert.That(open.Fixtures.Requests.Skip(before).Count()).IsEqualTo(1);
        await Assert.That(open.Fixtures.Requests[^1]).Contains(Searches);
        await Assert.That(list.SearchFor).IsNull();
        await Assert.That(list.Rows.Cast<MentionItemRow>().Select(r => r.Item.Id)).Contains(4160).And.DoesNotContain(4101);
        await Assert.That(list.Note).IsEqualTo("Azure DevOps found more. Type more of it to see others.");

        // The answer is kept for the words it is about.
        await open.TypeAsync("#retr");
        await open.TypeAsync("#retry");
        await Assert.That(open.Fixtures.Requests.Count).IsEqualTo(before + 1);
        await Assert.That(open.Test.ReadLog()).DoesNotContain("retry");
    }

    [Test]
    public async Task A_search_that_is_refused_says_why_and_can_be_asked_again()
    {
        await using var open = await Open.OnWorkItemAsync();
        open.Fixtures.Capture.Status = (_, uri) => uri.Contains(Searches, StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        var list = await open.TypeAsync("#zzz");
        await Assert.That(list.IsShown).IsTrue();
        await list.SearchAsync();

        await Assert.That(list.Note).StartsWith("No access: the token needs the Work Items (Read) scope");
        await Assert.That(list.SearchFor).IsEqualTo("zzz");
        open.Fixtures.Capture.Status = null;
        await list.SearchAsync();
        await Assert.That(list.Note).IsEqualTo("No work items found.");
        await Assert.That(list.SearchFor).IsNull();
        await Assert.That(open.Actions.IsConfirming).IsTrue();
    }

    [Test]
    public async Task Another_projects_item_is_not_offered_though_a_pane_showed_it()
    {
        await using var open = await Open.OnWorkItemAsync();
        using var other = await open.ShowAsync(4190);
        await Assert.That(other.Detail.Selected!.Snapshot!.Id).IsEqualTo(4190);
        await Assert.That((await open.TypeAsync("#4190")).Rows).IsEmpty();

        // One of this project, which no list holds, is offered once a pane showed it.
        await Assert.That((await open.TypeAsync("#4150")).Rows).IsEmpty();
        using var shown = await open.ShowAsync(4150);
        await Assert.That((await open.TypeAsync("#4150")).Rows.Cast<MentionItemRow>().Select(r => r.Item.Id)).IsEquivalentTo([4150]);
    }

    [Test]
    public async Task Another_projects_item_near_the_comments_own_is_not_offered()
    {
        await using var open = await Open.OnWorkItemAsync();
        using var other = await open.ShowAsync(4190);
        var near = new[] { other.Detail.Selected!.Snapshot!, open.Item!.Snapshot! }.Select(s => LinkedWorkItem.Create(s, null)).ToList();
        var items = new SuggestedItems(open.Fixtures.Connection, (MentionKind.WorkItem, 0), null, () => near, () => []);

        await Assert.That(items.Held(MentionKind.WorkItem).Select(i => i.Shown.Id)).Contains(4101).And.DoesNotContain(4190);
    }

    [Test]
    public async Task A_pull_request_a_pane_showed_is_offered_until_it_is_completed()
    {
        await using var open = await Open.OnPullRequestAsync();
        var shown = open.PullRequest!.Snapshot! with { Id = 4999 };
        SuggestedPullRequests.Shown(open.Fixtures.Connection, shown);
        await Assert.That((await open.TypeAsync("!4999")).Rows.Count).IsEqualTo(1);

        SuggestedPullRequests.Shown(open.Fixtures.Connection, shown with { State = PullRequestState.Completed });
        await Assert.That((await open.TypeAsync("Now !4999")).Rows).IsEmpty();
    }

    /// <summary>What the pane showed says active still, and a list that has it no more says otherwise.</summary>
    [Test]
    public async Task A_pull_request_the_lists_have_let_go_is_offered_no_more()
    {
        await using var open = await Open.OnPullRequestAsync();
        var connection = open.Fixtures.Connection;
        var mine = PullRequestLists.Peek(connection)!;
        var leaves = mine.CreatedByMe.First(r => r.Id != 4821).Snapshot!;
        SuggestedPullRequests.Shown(connection, leaves);
        await Assert.That((await open.TypeAsync($"!{leaves.Id}")).Rows.Count).IsEqualTo(1);

        open.Fixtures.Capture.MapBody = (uri, body) => uri.Contains("creatorId=", StringComparison.Ordinal) ? Without(body, leaves.Id) : body;
        mine.RefreshNow();
        await Wait.UntilAsync(() => mine.CreatedByMe.All(r => r.Id != leaves.Id), "the list lets it go");
        await Assert.That((await open.TypeAsync($"Now !{leaves.Id}")).Rows).IsEmpty();

        // The pane is drawn again with what it had: that says nothing new.
        SuggestedPullRequests.Shown(connection, leaves);
        await Assert.That((await open.TypeAsync($"Still !{leaves.Id}")).Rows).IsEmpty();

        // Reactivated, the list has it again.
        open.Fixtures.Capture.MapBody = null;
        mine.RefreshNow();
        await Wait.UntilAsync(() => mine.CreatedByMe.Any(r => r.Id == leaves.Id), "the list has it again");
        await Assert.That((await open.TypeAsync($"Again !{leaves.Id}")).Rows.Count).IsEqualTo(1);
    }

    private static string Without(string body, int id)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(body)!;
        var value = json["value"]!.AsArray();
        value.Remove(value.Single(p => p!["pullRequestId"]!.GetValue<int>() == id));
        return json.ToJsonString();
    }

    [Test]
    public async Task Chosen_items_are_sent_as_their_numbers()
    {
        await using var open = await Open.OnPullRequestAsync();
        await open.TypeAsync("After #41");
        var id = ((MentionItemRow)open.List.Rows[0]).Item.Id;
        open.List.Move(1);
        open.Choose();
        await Assert.That(open.Actions.Comment).IsEqualTo($"After #{id} ");
        await Assert.That(open.Actions.PendingMentionsText).IsNull();
        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.LastText).IsEqualTo($"After #{id} ");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_dialog_that_comes_back_after_a_failed_upload_still_tells_the_chosen_person(bool onWorkItem)
    {
        await using var open = onWorkItem ? await Open.OnWorkItemAsync() : await Open.OnPullRequestAsync();
        await open.TypeAsync("Look @robin");
        open.Choose();
        await open.Images.AddAsync([File("plan.png")]);
        open.Fixtures.Capture.NoAnswer = (_, uri) => uri.Contains(Uploads, StringComparison.Ordinal);

        open.Actions.ConfirmCommand.Execute(null);
        await Wait.UntilAsync(() => open.Running.IsCompleted || (open.Actions.Pending is not null && open.Images.Failure is not null), "the dialog opens again");
        await Assert.That(open.Running.IsCompleted).IsFalse();
        await Assert.That(open.Actions.PendingMentionsText).IsEqualTo("Mentions Robin Sample");
        await Assert.That(open.Actions.Comment).StartsWith("Look @Robin Sample ");

        // And it suggests as before.
        await open.TypeAsync(open.Actions.Comment + " #41");
        open.List.Move(1);
        open.Choose();
        open.Fixtures.Capture.NoAnswer = null;
        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.LastText).StartsWith($"Look {Robin} ").And.Contains("/attachments/").And.Contains("#41");
    }

    [Test]
    public async Task Choosing_while_an_image_is_read_keeps_both()
    {
        await using var open = await Open.OnWorkItemAsync();
        var read = new TaskCompletionSource();
        await open.TypeAsync("Look @ro");
        var adding = open.Images.AddAsync([File("plan.png", read.Task)]);
        await open.TypeAsync("Look @robin");
        open.Choose();
        read.SetResult();
        await adding;

        await Assert.That(open.Actions.Comment).StartsWith("Look @Robin Sample ").And.Contains("![plan](plan.png)");
        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.LastText).StartsWith($"Look {Robin} ").And.Contains("/attachments/");
    }

    [Test]
    public async Task A_draft_with_a_chosen_person_and_an_uploaded_image_is_edited_with_both()
    {
        await using var open = await Open.OnPullRequestAsync();
        await open.Images.AddAsync([File("plan.png")]);
        await open.TypeAsync(open.Actions.Comment + " by @robin");
        open.Choose();

        // The image is in Azure DevOps once a try has uploaded it; the text itself was refused.
        open.Fixtures.Capture.Status = (method, uri) => method == "POST" && uri.Contains("/threads", StringComparison.Ordinal) ? HttpStatusCode.BadRequest : null;
        open.Actions.ConfirmCommand.Execute(null);
        await Wait.UntilAsync(() => open.Running.IsCompleted || (open.Actions.Pending is not null && open.Images.Failure is not null), "the dialog opens again");
        await Assert.That(open.Running.IsCompleted).IsFalse();
        open.Actions.Drafting.Save();
        await open.Running;

        var draft = open.Test.Services.CommentDrafts.For(open.Fixtures.Connection.CacheKey).All.Single();
        await Assert.That(draft.Text).Contains("/attachments/");
        var person = draft.Mentions.Single();
        await Assert.That(draft.Text.Substring(person.Start, "@Robin Sample".Length)).IsEqualTo("@Robin Sample");

        // Editing it suggests #, and the person is still the one chosen.
        var drafts = open.Detail!.Comments.Drafts;
        var editing = drafts.EditAsync(drafts.All.Single());
        await open.Actions.WhenConfirmingAsync();
        await Assert.That(open.Actions.PendingMentionsText).IsEqualTo("Mentions Robin Sample");
        await open.TypeAsync(open.Actions.Comment + "#41");
        open.List.Move(1);
        open.Choose();
        await Assert.That(open.Actions.SentComment).Contains(Robin).And.Contains("#41");
        open.Actions.Cancel();
        await editing;
    }

    /// <summary>A comment's dialog of a real pane.</summary>
    private sealed class Open : IAsyncDisposable
    {
        private readonly List<IDisposable> _open = [];

        public DefaultFixtures Fixtures { get; } = new(withApprovals: false);

        public TestServices Test { get; private set; } = null!;

        public WorkItemRowViewModel? Item { get; private set; }

        public PullRequestRowViewModel? PullRequest { get; private set; }

        public PullRequestDetailViewModel? Detail { get; private set; }

        public ActionPipeline Actions => Test.Services.Actions;

        public Task<ActionOutcome> Running => Actions.LastRun;

        public TextImages Images => Actions.Imaging.Images!;

        public MentionSuggestions List => Actions.Mentions!.Suggestions;

        public string LastText => System.Text.Json.Nodes.JsonNode.Parse(Fixtures.Bodies.Last(b => b.Method == "POST" && b.Body.StartsWith('{')).Body)!
            is var body && body["text"] is { } text ? text.GetValue<string>() : body["comments"]![0]!["content"]!.GetValue<string>();

        public static async Task<Open> OnWorkItemAsync(int id = 4101)
        {
            var open = new Open();
            open.Test = open.Fixtures.Services();
            var tab = await open.ShowAsync(id);
            open._open.Add(tab);
            open.Item = tab.Detail.Selected;
            tab.Detail.StartAction(WorkItemActions.NewComment.Name);
            await open.Actions.WhenConfirmingAsync();
            return open;
        }

        public static async Task<Open> OnPullRequestAsync()
        {
            var open = new Open();
            open.Test = open.Fixtures.Services();
            var panel = new PullRequestPanel(open.Fixtures.Connection, open.Test.Services, showOther: false) { AutoSelect = false };
            open._open.Add(panel);
            await panel.WhenLoadedAsync();
            open.PullRequest = panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            open.Detail = panel.Detail;
            await panel.Detail.AllLoaded;
            panel.Detail.StartAction(PullRequestActions.NewComment.Name);
            await open.Actions.WhenConfirmingAsync();
            return open;
        }

        public async Task<WorkItemItemTab> ShowAsync(int id)
        {
            var tab = new WorkItemItemTab(id, Fixtures.Connection, Test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            return tab;
        }

        /// <summary>The whole text, with the caret at its end.</summary>
        public async Task<MentionSuggestions> TypeAsync(string text)
        {
            Actions.Comment = text;
            List.Update(text.Length, typed: true);
            await List.WhenLoadedAsync();
            return List;
        }

        /// <summary>What Enter does in the box.</summary>
        public void Choose() => Actions.Comment = Actions.Mentions!.Put(List.Accept()!).Text;

        public async Task<ActionOutcome> ConfirmAsync()
        {
            Actions.ConfirmCommand.Execute(null);
            return await Running;
        }

        public async ValueTask DisposeAsync()
        {
            Actions.CancelCommand.Execute(null);
            await Running;
            _open.ForEach(o => o.Dispose());
            Test.Dispose();
            Fixtures.Dispose();
        }
    }
}
