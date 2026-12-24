using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>What a comment suggests while @, # and ! are typed, and that a chosen person is that person or nobody.</summary>
public sealed class SuggestionTests
{
    private const string NoorId = "5A3C1E00-0000-4000-8000-000000000011";

    private static readonly CommentScreen _onItem = new(CommentOn.WorkItem, 4101);
    private static readonly CommentScreen _onPullRequest = new(CommentOn.PullRequest, 4821);

    [Test]
    public async Task The_team_is_read_once_when_an_at_is_typed_and_comes_after_the_items_own()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await PageAsync(phone, _onPullRequest);
        wire.Clear();
        page.Write("Hello #4 and !48 x");
        await Assert.That(wire.Read).IsEmpty();
        await TypeAsync(page, "@");
        await Assert.That(page.Suggestions.Note).IsNull();
        await Assert.That(page.Suggestions.Rows.Any(r => r.Detail == "In your team")).IsTrue();
        await Assert.That(page.Suggestions.Rows[0].Detail).IsNotEqualTo("In your team");
        await TypeAsync(page, "@noo");
        await TypeAsync(await PageAsync(phone, _onItem), "@r");
        await Assert.That(wire.Read.Where(r => r.Contains("/members", StringComparison.Ordinal))).HasSingleItem();
    }

    /// <summary>The box shows the name, Azure DevOps gets the id, and the line says who is told.</summary>
    [Test]
    public async Task A_chosen_person_is_shown_by_name_and_sent_by_id()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await PageAsync(phone, _onPullRequest);
        await TypeAsync(page, "Ask @noo");
        var caret = page.Choose(page.Suggestions.Rows[0]);
        await Assert.That(page.Text).IsEqualTo("Ask @Noor Sample ");
        await Assert.That(caret).IsEqualTo(page.Text.Length);
        await Assert.That(page.Suggestions.IsShown).IsFalse();
        await Assert.That(page.Notified).StartsWith("The author, the reviewers and Noor Sample are notified.");
        await page.SendAsync();
        await Assert.That(wire.Written.Single().ToUpperInvariant()).Contains(NoorId).And.DoesNotContain("@NOOR");
    }

    [Test]
    public async Task It_is_the_same_person_after_the_screen_and_the_app_were_closed()
    {
        using var phone = await OpenAsync(new Wire(), _onPullRequest);
        var page = await PageAsync(phone, _onPullRequest);
        await TypeAsync(page, "Ask @noo");
        page.Choose(page.Suggestions.Rows[0]);
        page.Write("So, ask @Noor Sample ", 4);
        phone.App.Back();
        phone.App.Texts.Flush();
        var next = phone.Again();
        await next.StartAsync();
        var again = next.Session!.Comment(_onPullRequest);
        await again.OpenAsync();
        await Assert.That(again.Text).IsEqualTo("So, ask @Noor Sample ");
        await Assert.That(again.Sent.ToUpperInvariant()).IsEqualTo($"SO, ASK @<{NoorId}> ");
    }

    /// <summary>What the kept text says about people counts only where their name still stands, whole.</summary>
    [Test]
    [Arguments("Ask @Noor Sample", 3)]
    [Arguments("Ask @Noor Sampl", 4)]
    [Arguments("Ask @Rosa Example", 4)]
    [Arguments("Ask @Noah Sample", 4)]
    [Arguments("@Noor Sample", 4)]
    [Arguments("Ask @Noor Sample", -1)]
    public async Task A_kept_person_whose_name_is_not_there_is_nobody(string text, int at)
    {
        using var phone = await OpenAsync(new Wire(), _onItem);
        var saved = phone.App.Session!.Saved;
        phone.App.Texts.Keep(new KeptFor(saved.Organisation, saved.UserId, saved.ProjectId, _onItem.On, _onItem.Id), new KeptText(text) { People = [new KeptPerson(at, Guid.Parse(NoorId), "Noor Sample")] });
        phone.App.Texts.Flush();
        var next = phone.Again();
        await next.StartAsync();
        var page = next.Session!.Comment(_onItem);
        await page.OpenAsync();
        await Assert.That(page.Sent).IsEqualTo(text);
        await Assert.That(page.People).IsEmpty();
    }

    /// <summary>A letter in the name, as a keyboard changes a word: it is text from then on.</summary>
    [Test]
    public async Task A_name_that_is_changed_inside_names_nobody()
    {
        using var phone = await OpenAsync(new Wire(), _onItem);
        var page = await PageAsync(phone, _onItem);
        await TypeAsync(page, "@noo");
        page.Choose(page.Suggestions.Rows[0]);
        page.Write("@Nora Sample ", 5);
        await Assert.That(page.Sent).IsEqualTo("@Nora Sample ");
        page.Write("@Noor Sample ", 5);
        await Assert.That(page.Sent).IsEqualTo("@Noor Sample ");
    }

    [Test]
    public async Task Work_items_the_app_holds_are_suggested_without_a_request()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onPullRequest);
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: true);
        var page = await PageAsync(phone, _onPullRequest);
        wire.Clear();
        await TypeAsync(page, "See #41");
        await Assert.That(page.Suggestions.Rows.Count).IsGreaterThan(1);
        await Assert.That(page.Suggestions.Rows.All(r => r.Written.StartsWith("#41", StringComparison.Ordinal))).IsTrue();
        await Assert.That(page.Offered).IsEqualTo($"{page.Suggestions.Rows.Count} work items");
        await TypeAsync(page, "See #4102");
        page.Choose(page.Suggestions.Rows[0]);
        await Assert.That(page.Text).IsEqualTo("See #4102 ");
        await Assert.That(page.Sent).IsEqualTo(page.Text);
        await Assert.That(wire.Read).IsEmpty();
    }

    [Test]
    public async Task Pull_requests_are_found_by_number_title_and_author_and_mine_say_so()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: true);
        var page = await PageAsync(phone, _onItem);
        wire.Clear();
        await TypeAsync(page, "After !4833");
        await Assert.That(page.Suggestions.Rows.Single().Written).IsEqualTo("!4833");
        await TypeAsync(page, "After !http");
        await Assert.That(page.Suggestions.Rows.Single().Written).IsEqualTo("!4809");
        await Assert.That(page.Suggestions.Rows.Single().Detail).IsEqualTo("You");
        await TypeAsync(page, "After !ivo");
        await Assert.That(page.Suggestions.Rows.Select(r => r.Written)).Contains("!4826");
        await Assert.That(page.Suggestions.SearchFor).IsNull();
        await Assert.That(wire.Read).IsEmpty();
    }

    /// <summary>Typing asks nothing; the row does, once.</summary>
    [Test]
    public async Task All_work_items_are_searched_only_when_that_row_is_chosen()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await PageAsync(phone, _onPullRequest);
        await TypeAsync(page, "See #export");
        wire.Clear();
        await Assert.That(page.Suggestions.SearchFor).IsEqualTo("export");
        await page.Suggestions.SearchAsync();
        await Assert.That(wire.Read.Count(r => r.Contains("workitemsearchresults", StringComparison.OrdinalIgnoreCase))).IsEqualTo(1);
        await Assert.That(page.Suggestions.IsShown).IsTrue();
        await Assert.That(page.Suggestions.SearchFor).IsNull();
        await Assert.That(page.Suggestions.IsSearching).IsFalse();
        await Assert.That(wire.Written).IsEmpty();
    }

    [Test]
    public async Task A_search_that_fails_says_so_in_the_list()
    {
        var wire = new Wire { OnRead = ("workitemsearchresults", () => Task.FromResult(Wire.Answered(500))) };
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await PageAsync(phone, _onPullRequest);
        await TypeAsync(page, "See #zebra");
        await page.Suggestions.SearchAsync();
        await Assert.That(page.Suggestions.IsShown).IsTrue();
        await Assert.That(page.Suggestions.Note).IsNotNull();
    }

    /// <summary>Android's back closes what is on top: the list, then the screen.</summary>
    [Test]
    public async Task Back_closes_the_list_first_and_it_stays_closed_for_that_mark()
    {
        using var phone = await OpenAsync(new Wire(), _onItem);
        var page = await PageAsync(phone, _onItem);
        await TypeAsync(page, "@r");
        await Assert.That(page.Suggestions.IsShown).IsTrue();
        phone.App.Back();
        await Assert.That(page.Suggestions.IsShown).IsFalse();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(_onItem);
        await TypeAsync(page, "@ro");
        await Assert.That(page.Suggestions.IsShown).IsFalse();
        phone.App.Back();
        await Assert.That(phone.App.Navigation.Top).IsTypeOf<WorkItemScreen>();
    }

    [Test]
    public async Task Another_projects_items_are_not_suggested()
    {
        var wire = new Wire { Project = "Another project" };
        using var phone = await OpenAsync(wire, _onItem);
        var page = await PageAsync(phone, _onItem);
        await phone.App.Session!.WorkItem(4101).OpenAsync();
        await TypeAsync(page, "#");
        await Assert.That(page.Suggestions.Rows).IsEmpty();

        // Nor from beside it, where the item itself is not left out.
        await Assert.That(phone.App.Session.WorkItem(4101).Read.Value).IsNotNull();
        var other = await PageAsync(phone, _onPullRequest);
        await TypeAsync(other, "#4101");
        await Assert.That(other.Suggestions.Rows).IsEmpty();
    }

    private static async Task TypeAsync(CommentPage page, string text)
    {
        page.Write(text);
        await page.Suggestions.WhenLoadedAsync();
    }

    private static async Task<InventedApp> OpenAsync(Wire wire, CommentScreen screen)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        phone.App.Navigation.Push(screen.On == CommentOn.WorkItem ? new WorkItemScreen(screen.Id) : new PullRequestScreen(screen.Id));
        phone.App.Navigation.Push(screen);
        return phone;
    }

    private static async Task<CommentPage> PageAsync(InventedApp phone, CommentScreen screen)
    {
        var page = phone.App.Session!.Comment(screen);
        await page.OpenAsync();
        return page;
    }
}
