using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.PullRequests;

public sealed class PullRequestPageTests
{
    [Test]
    public async Task Opening_one_reads_it_its_files_and_its_work_items_once()
    {
        using var phone = new InventedPhone();
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        await Assert.That(phone.Unanswered).IsEmpty();
        await Assert.That(page.Details.Trouble).IsNull();
        await Assert.That(page.Files.Value!.Shown).IsNotEmpty();
        await Assert.That(page.WorkItems.Trouble).IsNull();
        await Assert.That(page.WorkItems.Value!).IsNotEmpty();
        await Assert.That(phone.Requests.Distinct().Count()).IsEqualTo(phone.Requests.Count);
        Console.WriteLine($"!4821: {phone.Requests.Count} requests\n{string.Join('\n', phone.Requests)}");

        var before = phone.Requests.Count;
        await page.OpenAsync();
        await phone.Session.PullRequest(4821).OpenAsync();
        await Assert.That(phone.Requests.Count).IsEqualTo(before);
        await page.RefreshAsync();
        await Assert.That(phone.Requests.Count).IsGreaterThan(before);
    }

    [Test]
    public async Task Comments_are_the_open_ones_first_and_the_latest_on_top()
    {
        using var phone = new InventedPhone();
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        var open = page.ThreadsShown(null);
        await Assert.That(open.All(t => t.IsUnresolved)).IsTrue();
        await Assert.That(open.Count).IsEqualTo(page.OpenThreads);
        var all = page.ThreadsShown(true);
        await Assert.That(all.Count).IsEqualTo(page.Threads.Count);
        await Assert.That(all.Select(t => t.LastActivity)).IsInDescendingOrder();
    }

    [Test]
    public async Task One_that_is_gone_says_so_and_reads_no_more()
    {
        using var phone = new InventedPhone(network: inner => new FailingNetwork(inner)
        {
            Answer = r => r.RequestUri!.AbsolutePath.Contains("pullrequests/99", StringComparison.OrdinalIgnoreCase) ? new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) : null,
        });
        var page = phone.Session.PullRequest(99);
        await page.OpenAsync();
        await Assert.That(page.Details.Trouble!.Kind).IsEqualTo(TroubleKind.CannotBeRead);
        await Assert.That(page.Files.Trouble).IsNull();
        await Assert.That(phone.Requests.Count(r => r.Contains("99", StringComparison.Ordinal))).IsEqualTo(0);
    }

    [Test]
    public async Task A_file_shows_its_threads_under_their_lines()
    {
        using var phone = new InventedPhone();
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        var placed = 0;
        foreach (var changed in page.Files.Value!.Shown)
        {
            var file = phone.Session.File(4821, changed.Path);
            var before = phone.Requests.Count;
            await file.OpenAsync();
            await Assert.That(file.Trouble).IsNull();
            await Assert.That(phone.Requests.Count - before).IsLessThanOrEqualTo(2);
            await Assert.That(file.Rows).IsNotEmpty();
            var threads = file.Rows.OfType<ThreadRow>().ToList();
            await Assert.That(threads.Count).IsEqualTo(page.Threads.Count(t => DiffThreads.IsOn(t, changed)));
            for (var i = 1; i < file.Rows.Count; i++)
            {
                // An unchanged line has the new side's number, so a thread on the old side shows under another one.
                if (file.Rows[i] is ThreadRow { Thread: { Anchor.Side: DiffSide.Right } thread } && file.Rows[i - 1] is CodeRow code)
                {
                    placed++;
                    await Assert.That(code.Number).IsEqualTo((thread.Anchor?.EndLine ?? thread.Line)!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            file.Close();
        }

        await Assert.That(placed).IsGreaterThan(0);
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    [Arguments(0, "This file is not among the pull request's changed files.")]
    [Arguments(1, "The pull request has more changed files than the 1 the app reads, and this one is not among those. The browser shows them all.")]
    public async Task A_file_that_is_not_there_says_whether_all_were_read(int more, string text)
    {
        var changes = $$"""{ "changeEntries": [{ "changeTrackingId": 1, "changeType": "edit", "item": { "path": "/a.cs" } }], "nextSkip": {{more}}, "nextTop": {{more}} }""";
        using var phone = new InventedPhone(network: inner => new FailingNetwork(inner)
        {
            Answer = r => r.RequestUri!.AbsolutePath.EndsWith("/changes", StringComparison.Ordinal)
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(changes, System.Text.Encoding.UTF8, "application/json") }
                : null,
        });
        var file = phone.Session.File(4821, "/b.cs");
        await file.OpenAsync();
        await Assert.That(file.Trouble!.Text).IsEqualTo(text);
    }

    [Test]
    public async Task A_gap_opens_and_the_files_follow_each_other()
    {
        using var phone = new InventedPhone();
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        var files = page.Files.Value!.Shown;
        FilePage? withGap = null;
        for (var i = 0; i < files.Count; i++)
        {
            var file = phone.Session.File(4821, files[i].Path);
            await file.OpenAsync();
            await Assert.That(file.Index).IsEqualTo(i);
            await Assert.That(file.Neighbour(1)).IsEqualTo(i + 1 < files.Count ? files[i + 1].Path : null);
            await Assert.That(file.Neighbour(-1)).IsEqualTo(i > 0 ? files[i - 1].Path : null);
            withGap ??= file.Rows.OfType<GapRow>().Any() ? file : null;
        }

        var gap = withGap!.Rows.OfType<GapRow>().First();
        var rows = withGap.Rows.Count;
        withGap.OpenGap(gap.Key);
        await Assert.That(withGap.Rows.Count).IsEqualTo(rows - 1 + gap.Count);
    }

    [Test]
    public async Task A_link_to_a_pull_request_or_work_item_of_the_project_opens_here_and_others_do_not()
    {
        using var phone = new InventedPhone();
        await phone.Session.PullRequest(4821).OpenAsync();
        var address = phone.Session.PullRequest(4821).Address!;
        await Assert.That(phone.Session.ScreenFor(address)).IsEqualTo(new PullRequestScreen(4821));
        await Assert.That(phone.Session.ScreenFor(new Uri("https://example.com/_git/web/pullrequest/4821"))).IsNull();
        await Assert.That(phone.Session.ScreenFor(phone.Session.WorkItemAddress(4110))).IsEqualTo(new WorkItemScreen(4110));
        await Assert.That(phone.Session.ScreenFor(phone.Session.WorkItemAddress(4110, "Another Project"))).IsNull();
        await Assert.That(phone.Session.ScreenFor(new Uri("https://dev.azure.com/fabrikam-sample/Another/_workitems/edit/4110"))).IsNull();
    }

    [Test]
    public async Task Pictures_come_from_the_organisation_only()
    {
        using var phone = new InventedPhone();
        await Assert.That(async () => await phone.Session.Images.OpenAsync(new Uri("https://images.example.com/a.png"), CancellationToken.None)).Throws<NotSupportedException>();
        await Assert.That(async () => await phone.Session.Images.OpenAsync(
            new Uri("https://dev.azure.com/fabrikam-sample/_apis/build/builds"), CancellationToken.None)).Throws<Phone.Requests.RequestRefusedException>();
        await Assert.That(phone.Requests).IsEmpty();
    }

    [Test]
    public async Task A_page_on_no_screen_is_forgotten()
    {
        using var phone = new InventedPhone();
        var page = phone.Session.PullRequest(4821);
        phone.Session.Keep([new PlaceScreen(Place.MyWork), new FileScreen(4821, "/a")]);
        await Assert.That(phone.Session.PullRequest(4821)).IsEqualTo(page);
        phone.Session.Keep([new PlaceScreen(Place.MyWork)]);
        await Assert.That(phone.Session.PullRequest(4821)).IsNotEqualTo(page);
    }
}
