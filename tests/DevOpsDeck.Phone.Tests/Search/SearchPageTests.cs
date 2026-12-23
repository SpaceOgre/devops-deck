using System.Net;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Search;

public sealed class SearchPageTests
{
    private readonly WatchedPhone _watched = new();

    [Test]
    public async Task Typing_looks_in_what_the_phone_holds_and_sends_nothing()
    {
        using var phone = _watched.Open();
        await phone.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await phone.Session.Sprints.OpenAsync();
        _watched.Clear();
        var page = phone.Session.Search();
        foreach (var text in (string[])["i", "in", "inv", "invoice"])
        {
            page.Type(text);
        }

        await Assert.That(page.OnThisPhone).IsNotEmpty();
        await Assert.That(page.OnThisPhone.All(h => (h.PullRequest?.Title ?? h.WorkItem!.Title).Contains("invoice", StringComparison.OrdinalIgnoreCase))).IsTrue();
        await Assert.That(page.Found.Value).IsNull();
        await Assert.That(page.Enter()).IsNull();
        await Assert.That(_watched.Asked).IsEmpty();
        page.Type(string.Empty);
        await Assert.That(page.OnThisPhone).IsEmpty();
        await Assert.That(page.CanAsk).IsFalse();
    }

    [Test]
    public async Task A_number_goes_straight_to_it()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Search();
        page.Type("4120");
        await Assert.That(page.Enter()).IsEqualTo(new WorkItemScreen(4120));
        await Assert.That(page.Straight.Select(s => s.Words)).IsEquivalentTo(["Open work item 4120", "Open pull request !4120"]);
        page.Type("!4821");
        await Assert.That(page.Enter()).IsEqualTo(new PullRequestScreen(4821));
        page.Type(" #4120 ");
        await Assert.That(page.Enter()).IsEqualTo(new WorkItemScreen(4120));
        page.Type("4120 tests");
        await Assert.That(page.Enter()).IsNull();

        // A bare number that the app knows as a pull request is that one.
        await phone.Session.Lists.RefreshAsync(Place.PullRequests, pulled: false);
        page.Type("4821");
        await Assert.That(page.Enter()).IsEqualTo(new PullRequestScreen(4821));
        await Assert.That(page.OnThisPhone[0].PullRequest!.Id).IsEqualTo(4821);
        await Assert.That(page.Straight.Select(s => s.Words)).IsEquivalentTo(["Open work item 4821"]);
    }

    [Test]
    public async Task A_pasted_link_opens_its_item_and_is_never_searched_for()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Search();
        page.Type("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4120");
        await Assert.That(page.Enter()).IsEqualTo(new WorkItemScreen(4120));
        await Assert.That(page.CanAsk).IsFalse();
        page.Type("https://images.example.com/secret?key=1");
        await Assert.That(page.Enter()).IsNull();
        await page.AskAsync();
        await Assert.That(_watched.Asked).IsEmpty();
    }

    [Test]
    public async Task Azure_devops_is_asked_once_when_the_person_asks()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Search();
        page.Type("invoice");
        await page.AskAsync();
        await Assert.That(_watched.Asked).IsEquivalentTo(["POST /fabrikam-sample/Sample Project/_apis/search/workitemsearchresults"]);
        await Assert.That(page.Found.Trouble).IsNull();
        await Assert.That(page.Found.Value!.Rows).IsNotEmpty();
        await Assert.That(page.Found.Value.Rows.All(r => !r.Title.Contains('<', StringComparison.Ordinal))).IsTrue();
        await Assert.That(page.Found.Value.HasMore).IsTrue();
        await page.AskMoreAsync();
        await Assert.That(_watched.Asked.Count).IsEqualTo(2);
        await Assert.That(page.Found.Value.HasMore).IsFalse();
        Console.WriteLine($"{page.Found.Value.Rows.Count} rows, {page.Found.Value.Words}");

        page.Type("nothing like it");
        await Assert.That(page.Found.Value).IsNull();
        await page.AskAsync();
        await Assert.That(page.Found.Value!.Words).IsEqualTo("No work items found.");
    }

    /// <summary>An answer for a text that is not there any more is not shown under the new one.</summary>
    [Test]
    public async Task Typing_on_drops_the_answer_that_is_on_its_way()
    {
        var answers = new TaskCompletionSource();
        using var phone = _watched.OpenWaiting(answers.Task);
        var page = phone.Session.Search();
        page.Type("invoice");
        var asking = page.AskAsync();
        page.Type("invoices");
        answers.SetResult();
        await asking;
        await Assert.That(page.Found.Value).IsNull();
        await Assert.That(page.Found.IsReading).IsFalse();
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    public async Task Without_the_scope_it_says_so_and_still_finds_what_is_here(HttpStatusCode status)
    {
        using var phone = _watched.Open(p => p.Contains("/_apis/search/", StringComparison.Ordinal) ? new HttpResponseMessage(status) : null);
        await phone.Session.Sprints.OpenAsync();
        phone.Session.Sprints.ChooseBacklog();
        await phone.Session.Sprints.OpenAsync();
        var page = phone.Session.Search();
        page.Type("invoice");
        await page.AskAsync();
        await Assert.That(page.Found.Trouble!.Kind).IsEqualTo(TroubleKind.MissingScope);
        await Assert.That(page.Found.Trouble.Text).Contains("Work Items: Read");
        await Assert.That(page.OnThisPhone).IsNotEmpty();
    }

    [Test]
    public async Task Asked_to_wait_it_does_not_ask_again_before()
    {
        using var phone = _watched.Open(p => p.Contains("/_apis/search/", StringComparison.Ordinal) ? WatchedPhone.Wait() : null);
        var page = phone.Session.Search();
        page.Type("invoice");
        await page.AskAsync();
        _watched.Clear();
        await page.AskAsync();
        page.Type("another");
        await page.AskAsync();
        await Assert.That(_watched.Asked).IsEmpty();
        await Assert.That(page.Found.Trouble!.Kind).IsEqualTo(TroubleKind.AskedToWait);
        _watched.Time.Advance(TimeSpan.FromMinutes(11));
        await page.AskAsync();
        await Assert.That(_watched.Asked).IsNotEmpty();
    }

    /// <summary>What is searched for is in the request and nowhere else.</summary>
    [Test]
    public async Task The_text_is_kept_nowhere()
    {
        const string Text = "a-word-nobody-else-writes";
        using var phone = _watched.Open();
        await phone.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);
        var navigation = new Navigation();
        navigation.Push(new SearchScreen());
        var page = phone.Session.Search();
        page.Type(Text);
        await page.AskAsync();
        await Assert.That(navigation.Save()).DoesNotContain(Text);
        var kept = WatchedPhone.TextIn(phone.Folder);
        await Assert.That(kept).IsNotEmpty();
        await Assert.That(kept).DoesNotContain(Text);

        // Still there under a work item opened from it; gone once its screen is.
        phone.Session.Keep([new PlaceScreen(Place.MyWork), new SearchScreen(), new WorkItemScreen(4101)]);
        await Assert.That(phone.Session.Search().Text).IsEqualTo(Text);
        phone.Session.Keep([new PlaceScreen(Place.MyWork)]);
        await Assert.That(page.Text).IsEmpty();
        await Assert.That(phone.Session.Search().Text).IsEmpty();
    }
}
