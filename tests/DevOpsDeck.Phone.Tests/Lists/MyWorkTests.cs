using System.Text.Json;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Lists;

public sealed class MyWorkTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    private static PullRequestRow Pull(int id, PullRequestStop? stop = null, bool ready = false, int age = 0, bool detailed = true) =>
        new(id, $"Pull {id}", "Sam Sample", null, "orders-api", StatusKind.Neutral, null, StatusKind.Neutral, _now.AddDays(-age))
        {
            Stop = stop,
            IsReady = ready,
            IsDetailed = detailed,
        };

    private static ApprovalRow Approval(int id) => new(new Guid(id, 0, 0, new byte[8]), id, $"api to Test {id}", null, "Robin Sample", _now.AddHours(-id));

    private static RunRow Run(int id) => new(id, 1, "search-indexer", $"20261214.{id}", "main", "failed", StatusKind.Failed, false, true, "Tests failed", StatusKind.Failed, _now.AddHours(-id));

    private static WorkItemRow Item(int id, bool? started) => new(id, "Task", $"Item {id}", "Active", StatusKind.Running, null, null) { IsStarted = started };

    private static Known<T> Read<T>(params T[] rows) => new(rows, IsNow: true);

    private static MyWork Of(
        Known<PullRequestRow>? toReview = null, Known<PullRequestRow>? mine = null, Known<WorkItemRow>? items = null,
        Known<ApprovalRow>? approvals = null, Known<RunRow>? failed = null, bool cut = false) =>
        MyWork.Of(toReview ?? Read<PullRequestRow>(), mine ?? Read<PullRequestRow>(), items ?? Read<WorkItemRow>(),
            approvals ?? Read<ApprovalRow>(), failed ?? Read<RunRow>(), cut);

    private static string Said(NeedLine line) => line switch
    {
        NeedApproval a => $"approval {a.Approval.RunId}",
        NeedRun r => $"run {r.Run.Id}",
        NeedMine m => $"mine {m.Pull.Id}: {m.Reason}",
        NeedReview r => $"review {r.Pull.Id}",
        NeedMore m => m.Words,
        _ => "?",
    };

    [Test]
    public async Task Needs_you_is_in_a_fixed_order_and_stuck_ones_the_worst_first()
    {
        var page = Of(
            toReview: Read(Pull(30, age: 1), Pull(31, age: 5)),
            mine: Read(Pull(20, ready: true), Pull(21, PullRequestStop.WaitsForAuthor), Pull(22, PullRequestStop.ChecksFailed), Pull(23, PullRequestStop.Conflicts), Pull(24)),
            approvals: Read(Approval(1)),
            failed: Read(Run(9)));

        await Assert.That(string.Join(" | ", page.Lines.Select(Said))).IsEqualTo(
            "approval 1 | run 9 | mine 23: Merge conflicts | mine 22: Checks failed | mine 21: Waiting for you as author | " +
            "mine 20: Approved, ready to complete | review 31 | review 30");
        await Assert.That(page.Count).IsEqualTo(8);
        await Assert.That(page.Nothing).IsNull();
    }

    [Test]
    public async Task A_day_with_fifty_of_each_is_cut_with_a_line_for_every_cut_and_counts_all()
    {
        var fifty = Enumerable.Range(1, 50).ToArray();
        var page = Of(
            toReview: Read(fifty.Select(i => Pull(i, age: i)).ToArray()),
            mine: Read(fifty.Select(i => Pull(100 + i, i % 2 == 0 ? PullRequestStop.ChecksFailed : null, ready: i % 2 == 1)).ToArray()),
            items: Read(fifty.Select(i => Item(i, i <= 9)).ToArray()),
            approvals: Read(fifty.Select(Approval).ToArray()),
            failed: Read(fifty.Take(MyRuns.MaxFailed).Select(Run).ToArray()));

        await Assert.That(page.Lines.OfType<NeedMore>().Select(m => m.Words)).IsEquivalentTo(
            ["47 more approvals", "7 more failed runs", "22 more of yours are stuck", "22 more ready to complete", "48 more to review"]);
        await Assert.That(page.Lines.Count).IsEqualTo(3 + 3 + 3 + 3 + 2 + 5);
        await Assert.That(page.Count).IsEqualTo(50 + 10 + 25 + 25 + 50);
        await Assert.That(page.Working.Count).IsEqualTo(MyWork.MaxWorking);
        await Assert.That(page.WorkingCount).IsEqualTo(9);
        await Assert.That(page.Numbers.Select(n => n.Count)).IsEquivalentTo([(int?)50, 50, 50, 10]);
        await Assert.That(page.Numbers[^1].OrMore).IsTrue();
    }

    [Test]
    public async Task A_day_with_a_few_of_each_has_no_cut()
    {
        var page = Of(toReview: Read(Pull(1), Pull(2)), approvals: Read(Approval(1), Approval(2), Approval(3)), items: Read(Item(1, true), Item(2, false)));
        await Assert.That(page.Lines.OfType<NeedMore>()).IsEmpty();
        await Assert.That(page.Count).IsEqualTo(5);
        await Assert.That(page.WorkingCount).IsEqualTo(1);
    }

    [Test]
    public async Task Nothing_at_all_is_said_calmly()
    {
        var page = Of();
        await Assert.That(page.Lines).IsEmpty();
        await Assert.That(page.Count).IsEqualTo(0);
        await Assert.That(page.Nothing).IsEqualTo("Nothing needs you.");
        await Assert.That(page.Numbers.Select(n => n.Count)).IsEquivalentTo([(int?)0, 0, 0, 0]);
        await Assert.That(page.WorkingSays).IsEqualTo("You have no open work items in the current sprints.");
    }

    [Test]
    public async Task Nothing_needs_you_is_never_said_when_something_is_not_known()
    {
        Known<ApprovalRow>[] unknown =
        [
            new(null),
            new(null, IsReading: true),
            new(null, IsFailed: true),
            new([], IsNow: false),
        ];
        foreach (var approvals in unknown)
        {
            await Assert.That(Of(approvals: approvals).Nothing).IsNotEqualTo("Nothing needs you.");
        }

        await Assert.That(Of(cut: true).Nothing).IsNotEqualTo("Nothing needs you.");
        await Assert.That(Of(mine: Read(Pull(1, detailed: false))).Nothing).IsNotEqualTo("Nothing needs you.");
    }

    [Test]
    public async Task A_number_that_is_not_known_is_not_zero()
    {
        var page = Of(toReview: new(null), failed: new(null, IsFailed: true));
        await Assert.That(page.Numbers[0].Count).IsNull();
        await Assert.That(page.Numbers[3].Count).IsNull();
    }

    [Test]
    public async Task Ready_is_not_said_of_a_list_that_was_not_read_now()
    {
        var page = Of(mine: new([Pull(1, ready: true)], IsNow: false, IsFailed: true));
        await Assert.That(page.Lines).IsEmpty();
    }

    [Test]
    public async Task What_is_worked_on_is_not_guessed_from_a_row_of_an_older_version()
    {
        var page = Of(items: Read(Item(1, null)));
        await Assert.That(page.Working).IsEmpty();
        await Assert.That(page.WorkingCount).IsNull();
        await Assert.That(page.WorkingSays).IsEqualTo("Pull down to read what you are working on.");
    }

    [Test]
    public async Task Only_states_in_progress_or_resolved_are_worked_on()
    {
        using var phone = new InventedPhone();
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        var rows = phone.Session.Lists.WorkItems.Value!;
        await Assert.That(rows.Select(r => r.IsStarted)).DoesNotContain((bool?)null);
        await Assert.That(rows.Where(r => r.State == "New").Select(r => r.IsStarted)).DoesNotContain((bool?)true);
        await Assert.That(rows.Where(r => r.State == "Active").Select(r => r.IsStarted)).DoesNotContain((bool?)false);
    }

    [Test]
    public async Task The_invented_day_has_what_the_page_says_and_asks_for_nothing_more()
    {
        using var phone = new InventedPhone();
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        var requests = phone.Requests.Count;
        var page = MyWork.Of(phone.Session);

        await Assert.That(phone.Requests.Count).IsEqualTo(requests);
        await Assert.That(page.Lines.OfType<NeedMine>().Select(m => m.Pull.Id)).IsEquivalentTo([4809]);
        await Assert.That(page.Count).IsGreaterThan(0);
        Console.WriteLine(string.Join('\n', page.Lines.Select(Said)));
    }

    [Test]
    public async Task The_long_day_has_some_that_are_ready_and_reads_every_copy()
    {
        using var phone = new InventedPhone();
        phone.Pretends = Pretend.LongDay;
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        var page = MyWork.Of(phone.Session);

        await Assert.That(phone.Unanswered).IsEmpty();
        await Assert.That(page.Lines.OfType<NeedMine>().Select(m => m.Reason)).Contains("Approved, ready to complete");
        await Assert.That(page.Lines.OfType<NeedMore>()).IsNotEmpty();
    }

    [Test]
    public async Task The_empty_day_needs_nothing()
    {
        using var phone = new InventedPhone();
        phone.Pretends = Pretend.EmptyDay;
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        var page = MyWork.Of(phone.Session);

        await Assert.That(page.Nothing).IsEqualTo("Nothing needs you.");
        await Assert.That(page.Numbers.Select(n => n.Count)).IsEquivalentTo([(int?)0, 0, 0, 0]);
    }

    [Test]
    public async Task Stored_rows_say_from_when_and_never_ready()
    {
        using var first = new InventedPhone();
        first.Pretends = Pretend.LongDay;
        await first.Session.RefreshAsync(Place.MyWork, pulled: false);
        await first.Store.InUse;

        using var again = first.Restarted();
        await again.Session.Lists.ShowStoredAsync();
        var lists = again.Session.Lists;
        await Assert.That(lists.Created.Value!.Select(r => r.IsReady)).DoesNotContain(true);
        await Assert.That(lists.Created.Value!.Select(r => r.Stop)).Contains(PullRequestStop.Conflicts);
        await Assert.That(lists.Created.IsStored).IsTrue();
        await Assert.That(MyWork.Of(again.Session).Lines.OfType<NeedMine>().Select(m => m.Status)).DoesNotContain(StatusKind.Succeeded);
    }

    [Test]
    public async Task A_store_of_an_older_version_is_read_without_the_new_fields()
    {
        var pulls = JsonSerializer.Deserialize(
            """[{"Id":1,"Title":"Old","Author":"Sam Sample","AuthorId":null,"Repository":"api","Status":"Failed","Badge":"Conflict","BadgeStatus":"Failed","CreatedAt":null}]""",
            RowsJsonContext.Default.IReadOnlyListPullRequestRow)!;
        var items = JsonSerializer.Deserialize(
            """[{"Id":2,"Type":"Task","Title":"Old","State":"Active","Status":"Running","StateColour":null,"TypeColour":null}]""",
            RowsJsonContext.Default.IReadOnlyListWorkItemRow)!;

        await Assert.That(pulls[0].Stop).IsNull();
        await Assert.That(items[0].IsStarted).IsNull();
    }

    [Test]
    public async Task A_whole_list_is_on_the_stack_again_after_a_restart()
    {
        var navigation = new Navigation();
        navigation.Push(new MyListScreen(MyList.WorkItems, WorkFilter.Working));
        var again = new Navigation();
        again.Restore(navigation.Save());

        await Assert.That(again.Top).IsEqualTo(new MyListScreen(MyList.WorkItems, WorkFilter.Working));
        await Assert.That(again.Back()).IsTrue();
        await Assert.That(again.Top).IsEqualTo(new PlaceScreen(Place.MyWork));
    }
}
