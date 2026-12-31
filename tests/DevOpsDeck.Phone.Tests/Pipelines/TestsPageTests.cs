using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Pipelines;

/// <summary>The tests of a run: the line on the run, the page with what failed, and one failed test. What is read, when, and what is said.</summary>
public sealed class TestsPageTests
{
    private const string Area = "/_apis/test/";

    private readonly WatchedPhone _watched = new();

    // --- What is read ---

    /// <summary>Opening a run asks once for its tests, whatever they are; the page asks for the rest, and once for a finished run.</summary>
    [Test]
    public async Task A_run_reads_only_the_numbers_and_the_page_reads_the_tests_once()
    {
        using var phone = _watched.Open();
        var run = phone.Session.Run(9117);
        await run.OpenAsync();
        // The run, its stages, its YAML (which stage waits for which) and its test runs.
        await Assert.That(_watched.Asked.Count).IsEqualTo(4);
        await Assert.That(OfTests).IsEquivalentTo(["GET /fabrikam-sample/Sample Project/_apis/test/runs"]);
        await Assert.That(run.Results.Failed).IsNull();

        _watched.Clear();
        await run.Results.OpenAsync();

        // The failed tests of 2 test runs, both ends of 4 for their names, the coverage; and not the run again.
        Console.WriteLine(string.Join('\n', _watched.Asked));
        await Assert.That(_watched.Asked.Count).IsEqualTo(2 + 8 + 1);
        await Assert.That(phone.Unanswered).IsEmpty();

        _watched.Clear();
        await run.Results.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
        _watched.Time.Advance(TimeSpan.FromMinutes(30));
        await run.Results.OpenAsync();
        await Assert.That(_watched.Asked).IsEquivalentTo(["GET /fabrikam-sample/Sample Project/_apis/build/builds"]);

        _watched.Clear();
        await run.Results.RefreshAsync();
        await Assert.That(OfTests.Count).IsEqualTo(12);
    }

    /// <summary>After a restart only the ids are known: the page of one test reads its run first.</summary>
    [Test]
    public async Task A_failed_test_alone_finds_itself()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Run(9117).Results;
        var screen = new FailedTestScreen(9117, 30452, 100001);
        await Assert.That(page.Find(screen)).IsNull();
        await page.OpenAsync();
        await Assert.That(page.Find(screen)!.Name).IsEqualTo("Finds_couch_for_sofa");
        await Assert.That(page.Find(screen with { ResultId = 5 })).IsNull();
    }

    [Test]
    public async Task A_run_is_kept_while_its_tests_are_open_and_the_screens_come_back()
    {
        using var phone = _watched.Open();
        var run = phone.Session.Run(9117);
        foreach (Screen screen in new Screen[] { new TestsScreen(9117), new FailedTestScreen(9117, 30452, 100001) })
        {
            phone.Session.Keep([new PlaceScreen(Place.Pipelines), screen]);
            await Assert.That(phone.Session.Run(9117)).IsSameReferenceAs(run);
        }

        phone.Session.Keep([new PlaceScreen(Place.Pipelines)]);
        await Assert.That(phone.Session.Run(9117)).IsNotSameReferenceAs(run);

        var navigation = new Navigation();
        navigation.Push(new RunScreen(9117));
        navigation.Push(new TestsScreen(9117));
        navigation.Push(new FailedTestScreen(9117, 30452, 100001));
        var again = new Navigation();
        again.Restore(navigation.Save());
        await Assert.That(again.Stack.SequenceEqual(navigation.Stack)).IsTrue();
    }

    [Test]
    public async Task Nothing_of_the_tests_is_stored()
    {
        using var phone = _watched.Open();
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        var page = phone.Session.Run(9117).Results;
        await page.OpenAsync();
        await phone.Store.InUse;
        var stored = WatchedPhone.TextIn(phone.Folder);
        await Assert.That(stored).Contains("search-indexer CI");
        foreach (var test in page.Failed!.Failed)
        {
            await Assert.That(stored).DoesNotContain(test.Name);
        }

        await Assert.That(stored).DoesNotContain("Sample.Search.Unit.Tests");
    }

    // --- What the page says ---

    [Test]
    public async Task What_failed_comes_first_three_of_them_and_the_rest_in_place()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Run(9117).Results;
        await page.OpenAsync();
        await Assert.That(TestWords.Numbers(page.Run.TestNumbers!)).IsEquivalentTo(
            [new TestNumber("Failed", 6, StatusKind.Failed), new TestNumber("Passed", 1087, StatusKind.Succeeded), new TestNumber("Skipped", 9, StatusKind.Neutral)]);
        await Assert.That(TestWords.Total(page.Run.TestNumbers!)).IsEqualTo("1,102 tests");
        await Assert.That(page.ShownFailed.Count).IsEqualTo(3);
        await Assert.That(page.MoreText).IsEqualTo("3 more failed");
        var first = page.ShownFailed[0];
        await Assert.That(TestWords.FirstLine(first)).IsEqualTo("Expected 3 results, got 0.");
        await Assert.That(TestWords.Place(first)!).StartsWith("SynonymSearchTests, ");
        await Assert.That(TestWords.WholePlace(first)!).StartsWith("Sample.Search.Api.Tests, SynonymSearchTests, ");
        await Assert.That(page.AllPassed).IsFalse();

        page.ShowAll();
        await Assert.That(page.ShownFailed.Count).IsEqualTo(6);
        await Assert.That((page.MoreText, page.FailedCutText)).IsEqualTo((null, null));

        // Those with failures lead to the browser. An earlier attempt is not among them, and that is said.
        var (heading, lines) = TestWords.Runs(page.Run.TestNumbers!, page.Named);
        await Assert.That(heading).IsEqualTo("Test projects");
        await Assert.That(lines.Select(l => (l.Name, l.Status, l.Address is not null))).IsEquivalentTo(
        [
            ("Sample.Search.Unit.Tests", StatusKind.Succeeded, false), ("Sample.Search.Api.Tests", StatusKind.Failed, true),
            ("Sample.Indexer.Tests", StatusKind.Failed, true), ("Sample.Search.Contract.Tests", StatusKind.Succeeded, false),
        ]);
        await Assert.That(lines[1].Text).IsEqualTo("4 of 145 failed");
        await Assert.That(lines[0].Text).IsEqualTo("812 passed, 6 skipped, 1m 31s");
        await Assert.That(TestWords.Notes(page.Run.TestNumbers!, isGoing: false)).IsEquivalentTo(["1 test run of an earlier attempt is not counted."]);
        await Assert.That(page.Covered).IsEqualTo(new CoverageLine("77.3 % of the lines", "18,342 of 23,710"));
    }

    [Test]
    public async Task A_run_whose_tests_all_passed_says_so()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Run(9145).Results;
        await page.OpenAsync();
        await Assert.That(page.Run.TestsLine!.Whole).IsEqualTo("1,204 passed");
        await Assert.That(page.AllPassed).IsTrue();
        await Assert.That(page.Covered!.Percent).IsEqualTo("88.0 % of the lines");
        await Assert.That(TestWords.Runs(page.Run.TestNumbers!, page.Named).Lines.Single().Name).IsEqualTo("Sample.Orders.Domain.Tests");
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    public async Task A_run_that_goes_on_says_so_far_and_reads_no_coverage()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Run(9120).Results;
        await page.OpenAsync();
        await Assert.That(page.Run.TestsLine!.Whole).IsEqualTo("640 passed so far");
        await Assert.That(TestWords.Notes(page.Run.TestNumbers!, isGoing: true)).IsEquivalentTo(["The run is still running: these results may be partial."]);
        await Assert.That(page.AllPassed).IsFalse();
        await Assert.That(_watched.Asked.Where(a => a.Contains("codecoverage", StringComparison.Ordinal))).IsEmpty();

        // It can have more in a while, not at once.
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(OfTests).IsEmpty();
        _watched.Time.Advance(TimeSpan.FromMinutes(3));
        await page.OpenAsync();
        await Assert.That(OfTests).IsNotEmpty();
    }

    // --- When something is not known ---

    /// <summary>Two test runs of one name and no place can be one and its rerun: no sum, and the desktop's words.</summary>
    [Test]
    public async Task Test_runs_that_may_be_reruns_are_not_added_up()
    {
        var file = Runs(Run(1, "Unit tests", 90, 2), Run(2, "Unit tests", 92, 0));
        using var phone = _watched.Open(p => IsRuns(p) ? Json(file) : null);
        var page = phone.Session.Run(9117).Results;
        await page.OpenAsync();
        var tests = page.Run.TestNumbers!;
        await Assert.That(page.Run.TestsLine).IsEqualTo(new TestsLine("Some failed", "2 test runs, some may be reruns"));
        await Assert.That(TestWords.Numbers(tests)).IsEmpty();
        await Assert.That(TestWords.Total(tests)).IsNull();
        await Assert.That(TestWords.Notes(tests, isGoing: false)).IsEquivalentTo(
            ["Some tests failed. How many in all is not known.", "2 test runs, some may be reruns: they are not added up."]);
        var (heading, lines) = TestWords.Runs(tests, null);
        await Assert.That((heading, lines.Count)).IsEqualTo(("Test runs", 2));
    }

    /// <summary>A count that the answer lacks has no box and no 0.</summary>
    [Test]
    public async Task What_is_not_known_is_left_out()
    {
        var file = """{"count":1,"value":[{"id":1,"name":"Unit tests","state":"Completed","totalTests":20,"passedTests":17}]}""";
        using var phone = _watched.Open(p => IsRuns(p) ? Json(file) : null);
        var page = phone.Session.Run(9145).Results;
        await page.OpenAsync();
        await Assert.That(TestWords.Numbers(page.Run.TestNumbers!).Select(n => n.Name)).DoesNotContain("Skipped");
        await Assert.That(page.Run.TestsLine!.Whole).DoesNotContain("skipped");
        await Assert.That(page.AllPassed).IsFalse();

        await Assert.That(TestWords.Line(new RunTests([new TestRunNumbers("Unit tests", null, null, null, null, null, false)], [], false), isGoing: false).Whole).IsEqualTo("1 test run");
    }

    /// <summary>"All tests passed" needs all of them: read, completed, and accounted for.</summary>
    [Test]
    public async Task All_passed_is_said_only_when_it_is_known()
    {
        var good = new TestRunNumbers("Unit tests", 12, 10, 0, 2, null, false) { HasCompleted = true };
        await Assert.That(Is(good)).IsTrue();
        await Assert.That(Is(good with { Failed = 1, Passed = 9 })).IsFalse();
        await Assert.That(Is(good with { Failed = null })).IsFalse();
        await Assert.That(Is(good with { NotExecuted = null })).IsFalse();
        await Assert.That(Is(good with { Total = 13 })).IsFalse();
        await Assert.That(Is(good with { HasCompleted = false })).IsFalse();
        await Assert.That(Is(good with { Passed = 0, NotExecuted = 12 })).IsFalse();
        await Assert.That(new RunTests([good], [], RunsCut: true).AllPassed).IsFalse();
        await Assert.That(new RunTests([good, good], [], false).AllPassed).IsFalse();
        await Assert.That(new RunTests([], [], false).AllPassed).IsFalse();

        static bool Is(TestRunNumbers run) => new RunTests([run], [], false).AllPassed;
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    public async Task Without_the_scope_nothing_is_said_of_the_tests_but_why(HttpStatusCode refusal)
    {
        using var phone = _watched.Open(p => p.Contains(Area, StringComparison.Ordinal) ? new HttpResponseMessage(refusal) : null);
        var page = phone.Session.Run(9145).Results;
        await page.OpenAsync();
        await Assert.That(page.Trouble!.Text).Contains("Test Management: Read");
        await Assert.That(page.Run.TestsLine!.Failed).IsNull();
        await Assert.That(page.Run.TestNumbers).IsNull();
        await Assert.That(page.AllPassed).IsFalse();
        await Assert.That(OfTests.Count).IsEqualTo(1);
    }

    /// <summary>Coverage is an extra: when it is refused, the page is whole without it.</summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.NotFound)]
    public async Task Coverage_that_is_refused_is_left_out(HttpStatusCode refusal)
    {
        using var phone = _watched.Open(p => p.Contains("codecoverage", StringComparison.Ordinal) ? new HttpResponseMessage(refusal) : null);
        var page = phone.Session.Run(9145).Results;
        await page.OpenAsync();
        await Assert.That((page.Trouble, page.Covered)).IsEqualTo((null, null));
        await Assert.That(page.AllPassed).IsTrue();
    }

    [Test]
    public async Task No_network_on_the_page_keeps_the_numbers()
    {
        var fails = false;
        using var phone = _watched.Open(_ => fails ? throw new HttpRequestException("gone") : null);
        var page = phone.Session.Run(9117).Results;
        await page.Run.OpenAsync();
        fails = true;
        await page.OpenAsync();
        await Assert.That(page.Trouble!.Kind).IsEqualTo(TroubleKind.NoNetwork);
        await Assert.That(page.Run.TestNumbers!.FailedTotal).IsEqualTo(6);
        await Assert.That(page.Failed).IsNull();
        fails = false;
        await page.RefreshAsync();
        await Assert.That(page.Trouble).IsNull();
        await Assert.That(page.Failed!.Failed.Count).IsEqualTo(6);
    }

    // --- Many, long and again ---

    /// <summary>A list that the limit cut says so once all that were read are shown, and that the browser has the rest.</summary>
    [Test]
    public async Task A_list_that_is_cut_says_so()
    {
        var file = Runs(Run(7, "Unit tests", 40, 63));
        using var phone = _watched.Open(p => IsRuns(p) ? Json(file) : p.EndsWith("/Runs/7/results", StringComparison.OrdinalIgnoreCase) ? Json(Failed(50, "No.")) : null);
        var page = phone.Session.Run(9117).Results;
        await page.OpenAsync();
        await Assert.That(page.MoreText).IsEqualTo("Show 47 more failed");
        await Assert.That(page.FailedCutText).IsNull();
        page.ShowAll();
        await Assert.That(page.ShownFailed.Count).IsEqualTo(RunTestRules.MaxFailedShown);
        await Assert.That(page.MoreText).IsNull();
        await Assert.That(page.FailedCutText).IsEqualTo("Showing the first 50 of 63 failed tests. The browser has all of them.");
    }

    /// <summary>The page of one test has more of a message than the desktop's list, and says when that is not all.</summary>
    [Test]
    public async Task A_long_message_is_there_and_a_longer_one_is_cut()
    {
        var text = string.Join('\n', Enumerable.Range(1, 60).Select(i => $"line {i}"));
        var file = Runs(Run(7, "Unit tests", 40, 1));
        using var phone = _watched.Open(p => IsRuns(p) ? Json(file) : p.EndsWith("/Runs/7/results", StringComparison.OrdinalIgnoreCase) ? Json(Failed(1, text)) : null);
        var page = phone.Session.Run(9117).Results;
        await page.OpenAsync();
        var test = page.Failed!.Failed.Single();
        await Assert.That((test.Message, test.IsMessageCut)).IsEqualTo((text, false));
        await Assert.That(TestWords.Copied(test)).IsEqualTo($"Sample.Tests.CartTests.Test_1\n\n{text}\n\nat Sample");

        text = new string('x', 30_000);
        await page.RefreshAsync();
        test = page.Failed!.Failed.Single();
        await Assert.That(test.IsMessageCut).IsTrue();
        await Assert.That(test.Message!.Length).IsBetween(9_000, 10_002);
        await Assert.That(TestWords.FirstLine(test)!.Length).IsLessThanOrEqualTo(TestWords.MaxFirstLine + 1);
    }

    /// <summary>A rerun has other tests: those of the attempt before are not shown while the new ones are not read.</summary>
    [Test]
    public async Task A_rerun_reads_its_tests_again()
    {
        var finish = "2026-12-14T07:08:30Z";
        using var phone = _watched.Open(p => p.EndsWith("/_apis/build/builds", StringComparison.Ordinal) && finish.StartsWith("2027", StringComparison.Ordinal)
            ? Json(Changed("pipelines/runs-9117.json", finish)) : null);
        var page = phone.Session.Run(9117).Results;
        await page.OpenAsync();
        await Assert.That(page.Failed).IsNotNull();
        finish = "2027-01-01T07:08:30Z";
        _watched.Time.Advance(TimeSpan.FromMinutes(3));
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(OfTests.Count).IsEqualTo(12);
        await Assert.That(page.Failed).IsNotNull();
    }

    /// <summary>Two test projects of one name stay two rows, told apart by where they ran.</summary>
    [Test]
    public async Task Rows_of_one_name_stay_apart()
    {
        TestRunNumbers One(int id, string place) => new("Unit tests", 5, 5, 0, 0, null, false) { Id = id, Place = place, Attempt = (1, 1, 1), Assembly = "Sample.Tests", HasCompleted = true };
        var tests = new RunTests([One(1, "Build / Linux"), One(2, "Build / Windows")], [], false);
        var (heading, lines) = TestWords.Runs(tests, tests);
        await Assert.That(heading).IsEqualTo("Test runs");
        await Assert.That(lines.Select(l => l.Name)).IsEquivalentTo(["Sample.Tests (Unit tests, Build / Linux)", "Sample.Tests (Unit tests, Build / Windows)"]);
    }

    // --- The run and its page of tests say the same ---

    /// <summary>More was published after the page was read: the box on the run has the new count, as the line under it.</summary>
    [Test]
    public async Task What_failed_and_the_line_have_the_same_count()
    {
        var file = Runs(Run(7, "Unit tests", 40, 1));
        using var phone = _watched.Open(p => IsRuns(p) ? Json(file) : p.EndsWith("/Runs/7/results", StringComparison.OrdinalIgnoreCase) ? Json(Failed(1, "No.")) : null);
        var run = phone.Session.Run(9117);
        await run.Results.OpenAsync();
        await Assert.That(run.Problem!.Lines[0]).IsEqualTo("1 of 41 tests failed");

        file = Runs(Run(7, "Unit tests", 40, 1), Run(8, "More tests", 50, 4));
        await run.RefreshAsync();
        await Assert.That(run.TestsLine!.Whole).IsEqualTo("5 failed, 90 passed");
        await Assert.That(run.Problem!.Lines[0]).IsEqualTo("5 of 95 tests failed");
    }

    /// <summary>One test run says that 3 failed, another gives no such number: there is no sum, but it is said that some failed.</summary>
    [Test]
    public async Task Failures_without_a_sum_are_said_without_a_number()
    {
        var file = Runs(Run(7, "Unit tests", 600, 3), """{"id":8,"name":"More tests","state":"Completed","totalTests":400,"passedTests":400}""");
        using var phone = _watched.Open(p => IsRuns(p) ? Json(file) : null);
        var run = phone.Session.Run(9117);
        await run.OpenAsync();
        await Assert.That(run.TestsLine).IsEqualTo(new TestsLine("Some failed", "1,000 passed"));
        await Assert.That(run.TestsLine!.Spoken).IsEqualTo("Some failed, 1,000 passed");
        await Assert.That(TestWords.Numbers(run.KnownTests!).Select(n => n.Name)).IsEquivalentTo(["Passed"]);
        await Assert.That(TestWords.Notes(run.KnownTests!, isGoing: false)).IsEquivalentTo(["Some tests failed. How many in all is not known."]);
        await Assert.That(run.Problem!.Lines[0]).IsEqualTo("Tests failed");
    }

    /// <summary>The numbers stay when they cannot be read again, and the row says from when they are.</summary>
    [Test]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.BadRequest)]
    public async Task Numbers_from_before_say_so(HttpStatusCode refusal)
    {
        var fails = false;
        using var phone = _watched.Open(p => !fails || !IsRuns(p) ? null : refusal == HttpStatusCode.TooManyRequests ? WatchedPhone.Wait() : new(refusal));
        var run = phone.Session.Run(9117);
        await run.OpenAsync();
        var line = run.TestsLine!;
        await Assert.That(line.Before).IsNull();
        var at = Trouble.Clock(run.Tests.ReadAt!.Value, _watched.Time);

        fails = true;
        _watched.Time.Advance(TimeSpan.FromMinutes(5));
        await run.RefreshAsync();
        await Assert.That(run.TestsLine!.Before).IsEqualTo($"From {at}: could not be read again");
        await Assert.That(run.TestsLine.Spoken).IsEqualTo($"{line.Whole}. From {at}: could not be read again");

        fails = false;
        await run.RefreshAsync();
        await Assert.That(run.TestsLine).IsEqualTo(line);
    }

    /// <summary>The tests that ran all passed, but the run was cancelled or failed: perhaps not all of them ran.</summary>
    [Test]
    [Arguments("succeeded", true)]
    [Arguments("partiallySucceeded", false)]
    [Arguments("failed", false)]
    [Arguments("canceled", false)]
    public async Task All_passed_is_said_only_of_a_run_that_went_well(string result, bool isSaid)
    {
        var file = Runs(Run(7, "Unit tests", 40, 0));
        using var phone = _watched.Open(p => IsRuns(p) ? Json(file)
            : p.EndsWith("/_apis/build/builds", StringComparison.Ordinal) ? Json(Changed("pipelines/runs-9117.json", "2026-12-14T08:41:30Z", result)) : null);
        var page = phone.Session.Run(9117).Results;
        await page.OpenAsync();
        await Assert.That(page.AllPassed).IsEqualTo(isSaid);
        await Assert.That(page.Run.TestsLine!.Whole).IsEqualTo("40 passed");
    }

    // --- When to ask again ---

    /// <summary>Just after its end a run can publish more test runs: asked again at the usual pace, and what is the same is not read again.</summary>
    [Test]
    public async Task Numbers_of_a_run_that_just_ended_are_asked_for_again()
    {
        var file = Runs(Run(7, "Unit tests", 40, 1));
        using var phone = _watched.Open(p => IsRuns(p) ? Json(file)
            : p.EndsWith("/results", StringComparison.OrdinalIgnoreCase) ? Json(Failed(1, "No."))
            : p.EndsWith("/_apis/build/builds", StringComparison.Ordinal) ? Json(Changed("pipelines/runs-9117.json", "2026-12-14T08:58:00Z")) : null);
        var page = phone.Session.Run(9117).Results;
        await page.OpenAsync();
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(OfTests).IsEmpty();

        // The same numbers: neither the failed tests nor anything else for them.
        _watched.Time.Advance(TimeSpan.FromMinutes(3));
        await page.OpenAsync();
        await Assert.That(OfTests.Count(IsRuns)).IsEqualTo(1);
        await Assert.That(OfTests.Where(a => a.Contains("/Runs/7/results", StringComparison.OrdinalIgnoreCase) && !IsRuns(a))).IsEmpty();

        file = Runs(Run(7, "Unit tests", 40, 1), Run(8, "More tests", 50, 0));
        _watched.Time.Advance(TimeSpan.FromMinutes(3));
        await page.OpenAsync();
        await Assert.That(page.Run.TestsLine!.Whole).IsEqualTo("1 failed, 90 passed");

        // Ten minutes after its end that is over.
        _watched.Time.Advance(TimeSpan.FromMinutes(5));
        _watched.Clear();
        await page.Run.OpenAsync();
        await Assert.That(OfTests).IsEmpty();
    }

    /// <summary>A name that could not be read is asked for again later, and only that one.</summary>
    [Test]
    public async Task A_name_that_failed_is_asked_for_again()
    {
        var fails = true;
        using var phone = _watched.Open(p => fails && p.EndsWith("/Runs/30451/results", StringComparison.OrdinalIgnoreCase) ? new(HttpStatusCode.BadRequest) : null);
        var page = phone.Session.Run(9117).Results;
        await page.OpenAsync();
        await Assert.That(page.Trouble).IsNull();
        await Assert.That(page.Named!.Counted.Count(r => r.Assembly is null)).IsEqualTo(1);

        fails = false;
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(OfTests).IsEmpty();
        _watched.Time.Advance(TimeSpan.FromMinutes(3));
        await page.OpenAsync();
        await Assert.That(OfTests.Count).IsEqualTo(2);
        await Assert.That(page.Named!.Counted.All(r => r.Assembly is not null)).IsTrue();
        await Assert.That(TestWords.Runs(page.Run.TestNumbers!, page.Named).Heading).IsEqualTo("Test projects");
    }

    /// <summary>Asked to wait at any read of the page, neither it nor its run asks anything before the time is over.</summary>
    [Test]
    [Arguments("outcomes")]
    [Arguments("names")]
    [Arguments("codecoverage")]
    public async Task Asked_to_wait_nothing_more_is_asked(string at)
    {
        var waits = true;
        var results = 0;
        using var phone = _watched.Open(p =>
        {
            var isResults = p.EndsWith("/results", StringComparison.OrdinalIgnoreCase);

            // The first two reads of results are the failed tests, the others the names.
            var isIt = at == "codecoverage" ? p.Contains(at, StringComparison.Ordinal) : isResults && (at == "outcomes" || Interlocked.Increment(ref results) > 2);
            return waits && isIt ? WatchedPhone.Wait() : null;
        });
        var page = phone.Session.Run(9117).Results;
        await page.OpenAsync();

        // Names are asked for side by side, six at a time at most; what had not been sent is not.
        await Assert.That(OfTests.Count).IsLessThan(12);

        waits = false;
        _watched.Clear();
        _watched.Time.Advance(TimeSpan.FromMinutes(5));
        await page.OpenAsync();
        await page.Run.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();

        _watched.Time.Advance(TimeSpan.FromMinutes(6));
        await page.OpenAsync();
        await Assert.That(page.Trouble).IsNull();
        await Assert.That(page.Named!.Counted.All(r => r.Assembly is not null)).IsTrue();
        await Assert.That(page.Covered).IsNotNull();
    }

    /// <summary>A test without a title is called by its whole name, which has its class: Copy says it once.</summary>
    [Test]
    public async Task Copy_has_the_class_once()
    {
        FailedTest Of(string? title) => RunTestRules.Failed(
            new(1, title, "Sample.Tests.CartTests.Adds", null, "Failed", null, "No.", null, null), new TestRunNumbers("Unit tests", 1, 0, 1, 0, null, false));
        await Assert.That(TestWords.Copied(Of("Adds"))).IsEqualTo("Sample.Tests.CartTests.Adds\n\nNo.");
        await Assert.That(TestWords.Copied(Of(null))).IsEqualTo("Sample.Tests.CartTests.Adds\n\nNo.");
    }

    /// <summary>A test that ran as several may have its messages in its parts, which are not read: it is not said that it gave none.</summary>
    [Test]
    public async Task No_message_says_no_more_than_is_known()
    {
        await Assert.That(TestWords.NoMessage).IsEqualTo("There is no message here. The browser may have more.");
        await Assert.That(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "phone-ui", "Screens", "TestViews.cs"))).Contains("TestWords.NoMessage");
    }

    private IReadOnlyList<string> OfTests => [.. _watched.Asked.Where(a => a.Contains(Area, StringComparison.Ordinal))];

    private static bool IsRuns(string path) => path.EndsWith("/_apis/test/runs", StringComparison.Ordinal);

    private static string Runs(params string[] runs) => $$"""{"count":{{runs.Length}},"value":[{{string.Join(',', runs)}}]}""";

    private static string Run(int id, string name, int passed, int failed) =>
        $$"""{"id":{{id}},"name":"{{name}}","state":"Completed","totalTests":{{passed + failed}},"runStatistics":[{"outcome":"Passed","count":{{passed}}},{"outcome":"Failed","count":{{failed}}}]}""";

    private static string Failed(int count, string message) => new JsonObject
    {
        ["count"] = count,
        ["value"] = new JsonArray([.. Enumerable.Range(1, count).Select(i => new JsonObject
        {
            ["id"] = i,
            ["testCaseTitle"] = $"Test_{i}",
            ["automatedTestName"] = $"Sample.Tests.CartTests.Test_{i}",
            ["outcome"] = "Failed",
            ["errorMessage"] = message,
            ["stackTrace"] = "at Sample",
        })]),
    }.ToJsonString();

    private static string Changed(string file, string finish, string? result = null)
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), file)))!;
        json["value"]![0]!["finishTime"] = finish;
        json["value"]![0]!["result"] = result ?? json["value"]![0]!["result"]!.GetValue<string>();
        return json.ToJsonString();
    }

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
}
