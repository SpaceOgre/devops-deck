using System.Net;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// The work item pane's Pull requests section: every pull request the item links, in its order, each read once for its
/// title and state (also in another repository of the project), one in another project unread, a failed read kept as a
/// row, the cap, the repository named when it is not the versioned one, the link cursor, the Environments section reading
/// none of its own, F5 and a profile without versioning. Task 4137 of the default fixtures: five links, three in
/// orders-api (!4870 merged, !4871 abandoned, !4872 a draft) and two in older repositories (!1203, !388, both abandoned).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class WorkItemPullRequestsTests
{
    private static readonly string[] _rows4137 =
    [
        "!1203 Export orders from the legacy order screen · orders-legacy · Abandoned · muted",
        "!4870 Export button on the customer page ·  · Completed · ",
        "!388 Export link on the customer portal · customer-portal-old · Abandoned · muted",
        "!4871 Export button in the order list ·  · Abandoned · muted",
        "!4872 Disable the export button while an export runs ·  · Draft · ",
    ];

    [Test]
    public async Task Every_linked_pull_request_is_listed_in_link_order_with_its_state_and_read_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);

        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);

        await Assert.That(Rows(board).Select(Describe)).IsEquivalentTo(_rows4137, CollectionOrdering.Matching);
        await Assert.That(board.Detail.PullRequestsCount).IsEqualTo("5");
        await Assert.That(Rows(board).Select(r => r.Tone)).IsEquivalentTo(
            [BadgeTone.Neutral, BadgeTone.Succeeded, BadgeTone.Neutral, BadgeTone.Neutral, BadgeTone.Draft], CollectionOrdering.Matching);

        // One Get Pull Request By Id each, the older repositories' too; the Environments section reads none of its own.
        await Assert.That(PullRequestReads(fixtures)).IsEquivalentTo(
            ["1203", "4870", "388", "4871", "4872"], CollectionOrdering.Matching);

        // Environments looks at the versioned repository's merged and open ones and says so.
        var section = board.Detail.Environments;
        await Assert.That(section.Rows.Select(r => r.Label)).IsEquivalentTo(["!4870", "!4872"], CollectionOrdering.Matching);
        await Assert.That(section.LooksAt).IsEqualTo("Looks at 2 of 5 pull requests: the merged and open ones in orders-api. All 5 are under Pull requests.");
        await Assert.That(section.AlsoLinked).IsEmpty();

        // Selected again: nothing more is read (kept with the item's revision).
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4136);
        var before = PullRequestReads(fixtures).Count;
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);
        await Assert.That(PullRequestReads(fixtures).Count).IsEqualTo(before);
        await Assert.That(Rows(board).Select(Describe)).IsEquivalentTo(_rows4137, CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_rows_follow_the_children_on_the_link_cursor_and_open_beside_or_in_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new Opener();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test, opener);
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);

        // The parent (4135), then the five pull requests (4137 has no children).
        var links = board.Detail.Links.Items.Select(i => i.Value).ToList();
        await Assert.That(links[0] is ItemLink).IsTrue();
        await Assert.That(links.Skip(1).Select(l => ((WorkItemPullRequestRow)l).Label)).IsEquivalentTo(
            ["!1203", "!4870", "!388", "!4871", "!4872"], CollectionOrdering.Matching);

        await board.Detail.Links.OpenAsync(board.Detail.Links.Items[3]);
        await Assert.That(opener.Opened).IsEquivalentTo([new ItemRef("pullrequest", "388")]);

        // Story 4131's !77 is in another project: not read, a row all the same, the browser only.
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4131);
        var other = Rows(board).Single(r => r.Label == "!77");
        await Assert.That((other.Title, other.HasState, other.IsMuted, other.Ref)).IsEqualTo(("In another project: not read", false, true, (ItemRef?)null));
        await Assert.That(PullRequestReads(fixtures)).DoesNotContain("77");
        await Assert.That(other.ToolTip).EndsWith("Opens in the browser.");
    }

    [Test]
    public async Task A_read_that_fails_keeps_its_row_and_a_read_on_its_way_shows_reading()
    {
        using var fixtures = new DefaultFixtures();
        var held = new TaskCompletionSource();
        fixtures.Capture.Status = (_, uri) => uri.Contains("/pullrequests/388?", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null;
        fixtures.Capture.Hold = uri => uri.Contains("/pullrequests/4872?", StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);

        board.Detail.Selection.SelectRow(board.VisibleRows().Single(r => r.Id == 4137));
        // The reads run side by side: wait for every answer but the held one, in whatever order they land.
        await Wait.UntilAsync(() => Rows(board) is { Count: 5 } rows && rows[0].HasState && rows[1].HasState && rows[3].HasState && rows[2].Title == "Could not be read");

        // The answers so far are shown, in place; !4872 is still on its way; !388 failed and keeps its row.
        await Assert.That(Rows(board).Select(r => r.Title)).IsEquivalentTo(
        [
            "Export orders from the legacy order screen",
            "Export button on the customer page",
            "Could not be read",
            "Export button in the order list",
            "Reading…",
        ], CollectionOrdering.Matching);
        await Assert.That(Rows(board)[2].IsMuted).IsTrue();
        await Assert.That(Rows(board)[2].ToolTip).Contains("(HTTP 500)");
        await Assert.That(board.Detail.Environments.Rows).IsEmpty();

        held.SetResult();
        await board.Detail.WhenIdleAsync();
        await Assert.That(Rows(board)[4].StateText).IsEqualTo("Draft");
        await Assert.That(Rows(board)[2].Title).StartsWith("Could not be read");
        await Assert.That(board.Detail.Environments.Rows.Select(r => r.Label)).IsEquivalentTo(["!4870", "!4872"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Past_the_cap_a_link_is_listed_by_id_and_not_read()
    {
        using var fixtures = new DefaultFixtures();
        var project = fixtures.Connection.ProjectId;
        var links = Enumerable.Range(1, LoadWorkItemPullRequests.MaxReads + 2)
            .Select(i => new GitArtifact(GitArtifactKind.PullRequest, project, Guid.Empty, null, 5000 + i))
            .Append(new GitArtifact(GitArtifactKind.PullRequest, Guid.NewGuid(), Guid.Empty, null, 77))
            .ToList();

        var before = LoadWorkItemPullRequests.Before(links, project);

        await Assert.That(before.Count(p => p.State == LinkedPullRequestState.Reading)).IsEqualTo(LoadWorkItemPullRequests.MaxReads);
        await Assert.That(before.Skip(LoadWorkItemPullRequests.MaxReads).Select(p => p.State)).IsEquivalentTo(
            [LinkedPullRequestState.NotRead, LinkedPullRequestState.NotRead, LinkedPullRequestState.OtherProject], CollectionOrdering.Matching);
        var row = new WorkItemPullRequestRow(before[^2], false, fixtures.Connection, () => Task.CompletedTask);
        await Assert.That(row.Title).IsEqualTo("Not read: only the first 20 linked pull requests are read");
        await Assert.That(row.Ref).IsEqualTo(new ItemRef("pullrequest", "5022"));
    }

    [Test]
    public async Task Without_versioning_the_section_shows_and_names_repositories_once_they_are_several()
    {
        using var fixtures = new DefaultFixtures(withDeployments: false, profile: p => p with { Versioning = null });
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);

        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);

        await Assert.That(board.Detail.Environments.IsShown).IsFalse();
        await Assert.That(Rows(board).Select(r => r.Repository)).IsEquivalentTo(
            ["orders-legacy", "orders-api", "customer-portal-old", "orders-api", "orders-api"], CollectionOrdering.Matching);

        // One repository only: no row names it.
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4132);
        await Assert.That(Rows(board).All(r => !r.HasRepository)).IsTrue();

        // No pull request linked: the section says so.
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4133);
        await Assert.That((board.Detail.HasPullRequests, board.Detail.HasNoPullRequests)).IsEqualTo((false, true));
    }

    [Test]
    public async Task F5_reads_the_pull_requests_again_once_and_shows_the_last_read_until_then()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);
        var first = PullRequestReads(fixtures).Count;

        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/pullrequests/", StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
        await Assert.That(board.Detail.RefreshInPane(SelectionLoad.Mark())).IsTrue();
        await Wait.UntilAsync(() => fixtures.Capture.Sent.Count(s => s.Uri.Contains("/pullrequests/1203?", StringComparison.Ordinal)) == 2);

        // While the new read is on its way the rows read before stay.
        await Assert.That(Rows(board).Select(Describe)).IsEquivalentTo(_rows4137, CollectionOrdering.Matching);

        held.SetResult();
        await board.Detail.WhenIdleAsync();
        await Assert.That(PullRequestReads(fixtures).Count).IsEqualTo(first * 2);
        await Assert.That(Rows(board).Select(Describe)).IsEquivalentTo(_rows4137, CollectionOrdering.Matching);
    }

    // The section's cap must not change the Environments section's answer. 4137 with twenty more
    // links to an older repository before its own: the section reads the first 20 (those), and the Environments section
    // reads the versioned repository's past them itself (!4870, !4871, !4872), uncapped, as it did before the section.
    [Test]
    public async Task Past_the_cap_the_Environments_section_still_reads_every_pull_request_of_the_versioned_repository()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("workitemsbatch", StringComparison.Ordinal) ? WithOlderLinks(body, 20) : body;
        fixtures.Capture.MapUri = uri => _extraRead.Replace(uri, "/pullrequests/1203?");
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);

        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);

        var section = board.Detail.Environments;
        await Assert.That(section.Rows.Select(r => $"{r.Label} {r.State}")).IsEquivalentTo(
            ["!4870 merged into main", "!4872 open into main: not merged yet"], CollectionOrdering.Matching);
        await Assert.That(section.Overall).DoesNotContain("read");
        // 20 by the section, 3 by the Environments section; !1203 and !388 (older repositories, past the cap) are not read.
        await Assert.That(fixtures.Capture.Sent.Count(s => s.Uri.Contains("/_apis/git/pullrequests/", StringComparison.Ordinal))).IsEqualTo(23);
        // What the Environments section read shows in the section too; the older ones past the cap say they were not read.
        var rows = Rows(board);
        await Assert.That(rows.Count).IsEqualTo(25);
        await Assert.That(rows.Where(r => r.Label is "!4870" or "!4871" or "!4872").Select(r => r.StateText)).IsEquivalentTo(
            ["Completed", "Abandoned", "Draft"], CollectionOrdering.Matching);
        await Assert.That(rows.Where(r => r.Label is "!1203" or "!388").Select(r => r.Title)).IsEquivalentTo(
            ["Not read: only the first 20 linked pull requests are read", "Not read: only the first 20 linked pull requests are read"], CollectionOrdering.Matching);
    }

    // A pull request left unread is "not read", never "could not be read".
    [Test]
    public async Task A_change_not_read_says_so_and_not_that_its_read_failed()
    {
        var project = Guid.Parse("5a3c1e00-0000-4000-8000-000000000101");
        var link = new GitArtifact(GitArtifactKind.PullRequest, project, Guid.Empty, null, 5001);

        var change = LoadWorkItemEnvironments.Changes([link], [new LinkedPullRequest(link, LinkedPullRequestState.NotRead)], project, null).Single();

        await Assert.That(change.Status).IsEqualTo(ChangeStatus.NotRead);
        await Assert.That(WorkItemEnvironmentsRule.UncheckedReason(change)).IsEqualTo("!5001 was not read");
        await Assert.That(WorkItemEnvironmentsRule.IsUnchecked(change, null)).IsTrue();
    }

    // F5 while a read is on its way, then the details read fails: no row stays "Reading…".
    [Test]
    public async Task A_stopped_read_leaves_no_row_reading()
    {
        using var fixtures = new DefaultFixtures();
        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/pullrequests/4872?", StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);
        board.Detail.Selection.SelectRow(board.VisibleRows().Single(r => r.Id == 4137));
        await Wait.UntilAsync(() => Rows(board).Count(r => r.HasState) == 4);

        fixtures.Capture.Status = (method, uri) => method == "POST" && uri.Contains("workitemsbatch", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null;
        await Assert.That(board.Detail.RefreshInPane(SelectionLoad.Mark())).IsTrue();
        await Wait.UntilAsync(() => !board.Detail.Details.IsLoading);

        await Assert.That(board.Detail.Details.Error).IsNotNull();
        await Assert.That(Rows(board).Any(r => r.Title == "Reading…")).IsFalse();
        held.SetResult();
    }

    // Another revision of the item keeps the rows it showed until its own read lands.
    [Test]
    public async Task Another_revision_shows_the_last_read_until_its_own_lands()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);
        var row = board.VisibleRows().Single(r => r.Id == 4137);
        var read = row.PaneData!;

        // As if the list's refresh had brought revision Rev + 1: the pane data kept is an earlier revision's.
        var earlier = new WorkItemPaneData(read.Rev - 1) { Details = read.Details };
        earlier.SetPullRequests(read.PullRequests!, test.Time.GetUtcNow());
        row.PaneData = earlier;
        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => _reads4137.Any(id => uri.Contains($"/pullrequests/{id}?", StringComparison.Ordinal)) ? held.Task : Task.CompletedTask;
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4136);
        board.Detail.Selection.SelectRow(row);
        await Wait.UntilAsync(() => !board.Detail.Details.IsLoading && board.Detail.PullRequestReads.IsLoading);

        await Assert.That(Rows(board).Select(Describe)).IsEquivalentTo(_rows4137, CollectionOrdering.Matching);
        held.SetResult();
        await board.Detail.WhenIdleAsync();
        await Assert.That(Rows(board).Select(Describe)).IsEquivalentTo(_rows4137, CollectionOrdering.Matching);
    }

    // A pull request's state changes without the item's revision changing; selected again after more than
    // five minutes, the item's pull requests are read again (within five, not).
    [Test]
    public async Task Selected_again_after_five_minutes_the_pull_requests_are_read_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);
        var first = PullRequestReads(fixtures).Count;

        test.Time.Advance(TimeSpan.FromMinutes(4));
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4136);
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);
        await Assert.That(PullRequestReads(fixtures).Count).IsEqualTo(first);

        test.Time.Advance(TimeSpan.FromMinutes(2));
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4136);
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);
        await Assert.That(PullRequestReads(fixtures).Count).IsEqualTo(first * 2);
        await Assert.That(Rows(board).Select(Describe)).IsEquivalentTo(_rows4137, CollectionOrdering.Matching);
    }

    // The reads run side by side, so one slow read holds only its own row.
    [Test]
    public async Task One_slow_read_holds_only_its_own_row()
    {
        using var fixtures = new DefaultFixtures();
        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/pullrequests/1203?", StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);

        board.Detail.Selection.SelectRow(board.VisibleRows().Single(r => r.Id == 4137));
        await Wait.UntilAsync(() => Rows(board).Count(r => r.HasState) == 4);

        await Assert.That(Rows(board)[0].Title).IsEqualTo("Reading…");
        held.SetResult();
        await board.Detail.WhenIdleAsync();
        await Assert.That(Rows(board).Select(Describe)).IsEquivalentTo(_rows4137, CollectionOrdering.Matching);
    }

    // An answer that is not JSON (not an Azure DevOps error) still ends the read, keeps its row as
    // "Could not be read", and lets the Environments section answer.
    [Test]
    public async Task A_read_that_fails_in_any_way_keeps_its_row_and_the_environments_answer()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/pullrequests/4871?", StringComparison.Ordinal) ? "not json" : body;
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);

        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);

        await Assert.That(Rows(board)[3].Title).IsEqualTo("Could not be read");
        await Assert.That(board.Detail.PullRequestReads.Error).IsNull();
        await Assert.That(board.Detail.Environments.Answer).IsNotNull();
    }

    // Two pull requests with the same id in two other projects are two links, not one.
    [Test]
    public async Task Same_ids_in_two_other_projects_stay_two_links()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("workitemsbatch", StringComparison.Ordinal) ? WithOtherProjects(body) : body;
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);

        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4137);
        var links = board.Detail.Links.Items.Select(i => i.Value).OfType<WorkItemPullRequestRow>().Where(r => r.Label == "!91").ToList();
        await Assert.That(links.Count).IsEqualTo(2);

        // The cursor on the second keeps it through a refresh of the links (the key tells them apart).
        await Assert.That(board.Detail.Links.MoveTo(links[1])).IsTrue();
        board.Detail.RefreshLinks();
        await Assert.That(board.Detail.Links.Current?.Value is WorkItemPullRequestRow { Label: "!91" } current
            && current.PullRequest.Artifact.ProjectId == Guid.Parse("5a3c1e00-0000-4000-8000-000000000198")).IsTrue();
    }

    // While the versioned repository is not known (the version tags could not be read) the table looks at every
    // repository's pull requests, and the line says so instead of naming the repository.
    [Test]
    public async Task While_the_versioned_repository_is_not_known_the_line_says_every_repository()
    {
        var project = Guid.Parse("5a3c1e00-0000-4000-8000-000000000101");
        var links = WorkItemGitLinks.Of(
        [
            new WorkItemRelation("ArtifactLink", $"vstfs:///Git/PullRequestId/{project:D}%2F{Guid.NewGuid():D}%2F1", null),
            new WorkItemRelation("ArtifactLink", $"vstfs:///Git/PullRequestId/{project:D}%2F{Guid.NewGuid():D}%2F2", null),
        ]);
        var listed = links.Artifacts.Take(1).Select(a => new WorkItemChange(a, ChangeStatus.Open)).Append(new WorkItemChange(links.Artifacts[1], ChangeStatus.Abandoned)).ToList();

        await Assert.That(WorkItemEnvironmentsRule.LooksAt(listed, links, "orders-api", repositoryKnown: false)).IsEqualTo(
            "Looks at 1 of 2 pull requests: the merged and open ones in every repository, since the versioned repository is not known yet. All 2 are under Pull requests.");
        await Assert.That(WorkItemEnvironmentsRule.LooksAt(listed, links, "orders-api")).Contains("ones in orders-api.");
    }

    private static readonly int[] _reads4137 = [1203, 4870, 388, 4871, 4872];

    private static readonly System.Text.RegularExpressions.Regex _extraRead = new("/pullrequests/60[0-9][0-9]\\?", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));

    // 4137's relations with `count` links to orders-legacy pull requests 6001… first (each answered as !1203).
    private static string WithOlderLinks(string body, int count) => WithRelations(body, Enumerable.Range(6001, count).Select(id =>
        $"vstfs:///Git/PullRequestId/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000503%2F{id}"));

    // 4137's relations with !91 in two other projects first.
    private static string WithOtherProjects(string body) => WithRelations(body,
    [
        "vstfs:///Git/PullRequestId/5a3c1e00-0000-4000-8000-000000000199%2F5a3c1e00-0000-4000-8000-000000000601%2F91",
        "vstfs:///Git/PullRequestId/5a3c1e00-0000-4000-8000-000000000198%2F5a3c1e00-0000-4000-8000-000000000602%2F91",
    ]);

    private static string WithRelations(string body, IEnumerable<string> urls)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(body)!;
        // The list's batch shares the address: only the details' answer for 4137 (with its relations) is changed.
        if (json["value"]?.AsArray().FirstOrDefault(v => (int?)v?["id"] == 4137)?["relations"]?.AsArray() is not { } relations)
        {
            return body;
        }

        var index = 1;
        foreach (var url in urls)
        {
            relations.Insert(index++, new System.Text.Json.Nodes.JsonObject { ["rel"] = "ArtifactLink", ["url"] = url, ["attributes"] = new System.Text.Json.Nodes.JsonObject { ["name"] = "Pull Request" } });
        }

        return json.ToJsonString();
    }

    // The guard for the 30 s fixture (!4874, task 4138's held-back read): the app waits for a manifest entry's delay, the
    // test fixtures never do (FixtureHandler.HonoursDelays off in DefaultFixtures), so a test, a sweep or a palette run
    // that selects 4138 answers at once. Only the documented screenshot command shows it "Reading…".
    [Test]
    public async Task Task_4138s_delayed_read_answers_at_once_in_tests()
    {
        using var fixtures = new DefaultFixtures();
        await Assert.That(fixtures.Handler.HonoursDelays).IsFalse();
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4138);

        await Assert.That(clock.Elapsed).IsLessThan(TimeSpan.FromSeconds(10));
        await Assert.That(Rows(board).Select(r => $"{r.Label} {r.Title} {r.StateText}")).IsEquivalentTo(
            ["!4873 Could not be read ", "!4874 Limit exports to the last two years Active"], CollectionOrdering.Matching);
    }

    private static List<WorkItemPullRequestRow> Rows(SprintBoard board) =>
        [.. board.Detail.PullRequestLinks.Select(i => (WorkItemPullRequestRow)i.Value)];

    private static string Describe(WorkItemPullRequestRow row) =>
        $"{row.Label} {row.Title} · {row.Repository} · {row.StateText} · {(row.IsMuted ? "muted" : string.Empty)}";

    private static List<string> PullRequestReads(DefaultFixtures fixtures) =>
        [.. fixtures.Requests.Where(r => r.StartsWith("GET Sample Project/_apis/git/pullrequests/", StringComparison.Ordinal))
            .Select(r => r["GET Sample Project/_apis/git/pullrequests/".Length..].Split('?')[0])
            .Where(id => id is "1203" or "388" or "77" or "4870" or "4871" or "4872" or "4873" or "4874" or "4785" or "4786" or "4787")];

    private sealed class Opener : IItemOpener
    {
        public List<ItemRef> Opened { get; } = [];

        public IItemTab? OpenBeside(ItemRef item)
        {
            Opened.Add(item);
            return null;
        }
    }
}
