using System.Net;
using System.Text;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Lists;

/// <summary>All active and the filter of the Pull requests place.</summary>
public sealed class PullFilterTests
{
    private const string Me = "Alex Example";

    [Test]
    public async Task All_active_is_read_when_its_tab_is_shown_and_not_before()
    {
        using var phone = new InventedPhone();
        var lists = phone.Session.Lists;
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(lists.AllActive.Value).IsNull();
        Console.WriteLine($"Mine: {phone.Requests.Count} requests");

        var before = phone.Requests.Count;
        lists.Show(PullTab.AllActive);
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: false);
        var all = phone.Requests.Skip(before).ToList();
        Console.WriteLine($"All active: {all.Count} requests\n{string.Join('\n', all)}");
        await Assert.That(all).HasSingleItem();
        await Assert.That(lists.AllActive.Value!.Rows.Count).IsEqualTo(21);
        await Assert.That(lists.AllActive.Value.IsCut).IsFalse();
        await Assert.That(phone.Unanswered).IsEmpty();

        // Fresh: a switch of tab reads nothing, either way.
        before = phone.Requests.Count;
        lists.Show(PullTab.Mine);
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: false);
        lists.Show(PullTab.AllActive);
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(phone.Requests.Count).IsEqualTo(before);

        // Pulled down: the tab that is shown, and no other.
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: true);
        await Assert.That(phone.Requests.Count).IsEqualTo(before + 1);
    }

    [Test]
    public async Task The_rows_are_newest_first_with_drafts_and_no_approval_that_was_not_read()
    {
        using var phone = new InventedPhone();
        var rows = await AllAsync(phone);
        await Assert.That(rows.Select(r => r.CreatedAt)).IsEquivalentTo(rows.Select(r => r.CreatedAt).OrderByDescending(d => d), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(rows.Where(r => r.Badge == "Draft")).IsNotEmpty();
        await Assert.That(rows.Where(r => r.Facts!.ReviewState == ReviewState.Approved)).IsNotEmpty();
        await Assert.That(rows.Select(r => r.Badge)).DoesNotContain("Approved");
    }

    [Test]
    public async Task Choosing_filters_both_tabs_and_asks_for_nothing()
    {
        using var phone = new InventedPhone();
        var lists = phone.Session.Lists;
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await AllAsync(phone);
        var before = phone.Requests.Count;

        lists.Show(new PullFilter(Repository: "ORDERS-API"));
        await Assert.That(lists.Left ?? 0).IsGreaterThan(0);
        await Assert.That(lists.Filtered(lists.AllActive.Value!.Rows).Select(r => r.Repository).Distinct()).IsEquivalentTo(["orders-api"]);
        lists.Show(PullTab.Mine);
        await Assert.That(lists.Filtered(lists.Created.Value!).Select(r => r.Repository).Distinct()).IsEquivalentTo(["orders-api"]);
        lists.Show(PullFilter.None);
        await Assert.That(lists.Filtered(lists.Created.Value!)).IsEqualTo(lists.Created.Value!);
        await Assert.That(phone.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task Each_group_filters_by_what_the_list_said()
    {
        using var phone = new InventedPhone();
        var rows = await AllAsync(phone);
        var lists = phone.Session.Lists;

        async Task<int[]> Left(PullFilter filter)
        {
            lists.Show(filter);
            await Assert.That(lists.Left).IsEqualTo(lists.Filtered(rows).Count);
            return [.. lists.Filtered(rows).Select(r => r.Id).Order()];
        }

        await Assert.That(await Left(new(PullStatus.Conflicts))).IsEquivalentTo([4809, 4833, 4845]);
        await Assert.That(await Left(new(PullStatus.Draft))).IsEquivalentTo([4802, 4824, 4841, 4844, 4849]);
        // 4809 has a rejection, which is worse; 4826, 4833 and 4846 wait.
        await Assert.That(await Left(new(PullStatus.WaitsForAuthor))).IsEquivalentTo([4826, 4833, 4846]);
        await Assert.That(await Left(new(Into: "release/2026.12"))).IsEquivalentTo([4843, 4848]);
        await Assert.That(await Left(new(Reviewer: "[Sample Project]\\Sample Project Team"))).IsEquivalentTo([4821]);
        await Assert.That(await Left(new(Repository: "orders-api", Author: "Ivo Sample", Into: "release/2026.12"))).IsEquivalentTo([4848]);
        await Assert.That(await Left(new(Repository: "docs-site", Status: PullStatus.Conflicts))).IsEmpty();
    }

    [Test]
    public async Task The_choices_are_what_was_read_and_I_am_first_among_the_reviewers()
    {
        using var phone = new InventedPhone();
        await AllAsync(phone);
        var lists = phone.Session.Lists;
        var groups = lists.Filter.Groups(lists.ReadForTab, Me).ToDictionary(g => g.Name);
        await Assert.That(groups.Keys).IsEquivalentTo(["Status", "Repository", "Created by", "Reviewer", "Into"]);
        await Assert.That(groups["Status"].Options.Select(o => o.Label)).IsEquivalentTo(["Any", "Draft", "Conflicts", "Waits for author"]);
        await Assert.That(groups["Into"].Options.Select(o => o.Label)).IsEquivalentTo(["Any", "develop", "main", "release/2026.12"]);
        await Assert.That(groups["Reviewer"].Options[1].Label).IsEqualTo("Me");

        var people = groups["Created by"];
        await Assert.That(people.Shown(all: false).Count).IsEqualTo(PullFilterGroup.First + 1);
        await Assert.That(people.HasMore(all: false)).IsTrue();
        await Assert.That(people.Shown(all: true)).IsEqualTo(people.Options);

        // The chosen one is shown however far down it is.
        var last = people.Options[^1];
        var chosen = last.Gives.Groups(lists.ReadForTab, Me).Single(g => g.Name == "Created by");
        await Assert.That(chosen.Shown(all: false)[^1].Label).IsEqualTo(last.Label);
        await Assert.That(chosen.Shown(all: false)[^1].IsChosen).IsTrue();
    }

    [Test]
    public async Task A_choice_that_is_gone_from_the_list_stays()
    {
        using var phone = new InventedPhone();
        await AllAsync(phone);
        var lists = phone.Session.Lists;
        lists.Show(new PullFilter(Repository: "retired-repo", Author: "Gone Sample"));
        await Assert.That(lists.Left).IsEqualTo(0);
        var chips = lists.Filter.Chips(lists.ReadForTab, Me);
        await Assert.That(chips.Select(c => c.Label)).IsEquivalentTo(["retired-repo", "Gone Sample"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(chips[0].Without).IsEqualTo(new PullFilter(Author: "Gone Sample"));
        var repositories = lists.Filter.Groups(lists.ReadForTab, Me).Single(g => g.Name == "Repository");
        await Assert.That(repositories.Options.Single(o => o.IsChosen).Label).IsEqualTo("retired-repo");
    }

    [Test]
    public async Task A_chip_says_what_a_name_alone_would_not()
    {
        using var phone = new InventedPhone();
        await AllAsync(phone);
        var chips = new PullFilter(PullStatus.Conflicts, Reviewer: Me, Into: "release/2026.12").Chips(phone.Session.Lists.ReadForTab, Me);
        await Assert.That(chips.Select(c => c.Label)).IsEquivalentTo(["Conflicts", "Reviewer: Me", "Into release/2026.12"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_filter_is_kept_for_its_project_and_is_gone_with_the_connection()
    {
        using var both = await TwoProjects.OpenAsync();
        var filter = new PullFilter(Repository: "orders-api", Reviewer: Me);
        both.Session.Lists.Show(filter);
        await both.ToAsync(TwoProjects.Twin);
        await Assert.That(both.Session.Lists.Filter).IsEqualTo(PullFilter.None);
        both.Session.Lists.Show(new PullFilter(Into: "main"));
        await both.ToAsync(TwoProjects.Sample);
        await Assert.That(both.Session.Lists.Filter).IsEqualTo(filter);

        both.App.Disconnect();
        await both.App.SaveAsync(both.Phone.Invented.Connection, Fixtures.InventedAzureDevOps.Token);
        await Assert.That(both.Session.Lists.Filter).IsEqualTo(PullFilter.None);
    }

    [Test]
    public async Task The_filter_and_all_active_are_never_written()
    {
        using var phone = new InventedPhone();
        await AllAsync(phone);
        phone.Session.Lists.Show(new PullFilter(Author: "Zed Unwritten", Into: "unwritten/branch"));
        phone.Session.Lists.Show(PullTab.Mine);
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: true);
        await phone.Store.InUse;

        var written = string.Join('\n', Directory.EnumerateFiles(phone.Folder, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        await Assert.That(written).IsNotEmpty();
        await Assert.That(written).DoesNotContain("Zed Unwritten");
        await Assert.That(written).DoesNotContain("unwritten/branch");
        // One that is only in All active, and a target branch of none of mine.
        await Assert.That(written).DoesNotContain("Hotfix: dates in the December statement");
    }

    [Test]
    public async Task A_row_kept_from_before_says_too_little_to_be_filtered()
    {
        using var phone = new InventedPhone();
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await phone.Store.InUse;
        using var again = phone.Restarted();
        var lists = again.Session.Lists;
        await lists.ShowStoredAsync();
        await Assert.That(lists.NotFiltered).IsEqualTo(0);

        lists.Show(new PullFilter(Repository: "orders-api"));
        await Assert.That(lists.NotFiltered).IsEqualTo(lists.ToReview.Value!.Count + lists.Created.Value!.Count);
        await Assert.That(lists.Left).IsEqualTo(0);
        await again.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(lists.NotFiltered).IsEqualTo(0);
        await Assert.That(lists.Left ?? 0).IsGreaterThan(0);
    }

    [Test]
    public async Task Back_from_another_project_the_stored_rows_are_read_again_for_the_filter()
    {
        using var both = await TwoProjects.OpenAsync();
        await both.Session.RefreshAsync(Place.PullRequests, pulled: false);
        var filter = new PullFilter(Repository: "orders-api");
        both.Session.Lists.Show(filter);
        var left = both.Session.Lists.Left;
        var groups = Choices(both.Session.Lists);
        await both.ToAsync(TwoProjects.Twin);
        await both.ToAsync(TwoProjects.Sample);
        var lists = both.Session.Lists;

        // As stored: nothing to filter by. My work does not read them again for that.
        await both.Session.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(lists.NotFiltered).IsGreaterThan(0);

        await both.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(lists.NotFiltered).IsEqualTo(0);
        await Assert.That(lists.Left).IsEqualTo(left);
        await Assert.That(lists.Filtered(lists.Created.Value!).Select(r => r.Repository).Distinct()).IsEquivalentTo(["orders-api"]);
        await Assert.That(Choices(lists)).IsEquivalentTo(groups);

        // Once: what was read is fresh.
        var read = lists.Created.Value;
        await both.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(lists.Created.Value).IsSameReferenceAs(read);

        static string[] Choices(PhoneLists lists) =>
            [.. lists.Filter.Groups(lists.ReadForTab, Me).SelectMany(g => g.Options.Select(o => $"{g.Name}: {o.Label}"))];
    }

    [Test]
    public async Task The_tab_is_kept_for_its_project_and_my_work_reads_mine_whatever_it_is()
    {
        using var both = await TwoProjects.OpenAsync();
        both.Session.Lists.Show(PullTab.AllActive);
        await both.ToAsync(TwoProjects.Twin);
        await Assert.That(both.Session.Lists.Tab).IsEqualTo(PullTab.Mine);
        await both.ToAsync(TwoProjects.Sample);
        await Assert.That(both.Session.Lists.Tab).IsEqualTo(PullTab.AllActive);

        using var phone = new InventedPhone();
        var lists = phone.Session.Lists;
        lists.Show(PullTab.AllActive);
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(lists.ToReview.Value).IsNotNull();
        await Assert.That(lists.Created.Value).IsNotNull();
        await Assert.That(lists.AllActive.Value).IsNull();
    }

    [Test]
    public async Task A_list_that_was_cut_says_so()
    {
        using var phone = new InventedPhone(network: inner => new FailingNetwork(inner)
        {
            Answer = r => r.RequestUri!.AbsolutePath.EndsWith("/_apis/git/pullrequests", StringComparison.OrdinalIgnoreCase) ? Page(r.RequestUri) : null,
        });
        phone.Session.Lists.Show(PullTab.AllActive);
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(phone.Session.Lists.AllActive.Value!.Rows.Count).IsEqualTo(LoadPullRequests.MaxAllActive);
        await Assert.That(phone.Session.Lists.AllActive.Value.IsCut).IsTrue();

        static HttpResponseMessage Page(Uri address)
        {
            var skip = address.Query.Split('&', '?').FirstOrDefault(p => p.StartsWith("$skip=", StringComparison.Ordinal)) is { } part
                ? int.Parse(part[6..], System.Globalization.CultureInfo.InvariantCulture)
                : 0;
            var values = string.Join(',', Enumerable.Range(skip + 1, 100).Select(i => $$"""{"pullRequestId":{{i}},"title":"Change {{i}}","status":"active"}"""));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"value":[{{values}}],"count":100}""", Encoding.UTF8, "application/json") };
        }
    }

    private static async Task<IReadOnlyList<PullRequestRow>> AllAsync(InventedPhone phone)
    {
        phone.Session.Lists.Show(PullTab.AllActive);
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: false);
        return phone.Session.Lists.AllActive.Value!.Rows;
    }
}
