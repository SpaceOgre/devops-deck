using System.Net;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Lists;

public sealed class PhoneListsTests
{
    [Test]
    public async Task Mine_reads_its_three_lists_and_nothing_twice()
    {
        using var phone = new InventedPhone();
        var lists = phone.Session.Lists;
        await lists.RefreshAsync(Place.MyWork, pulled: false);

        await Assert.That(lists.TroubleOf(Place.MyWork)).IsNull();
        await Assert.That(lists.ToReview.Value!).IsNotEmpty();
        await Assert.That(lists.Created.Value!).IsNotEmpty();
        await Assert.That(lists.WorkItems.Value!).IsNotEmpty();
        await Assert.That(phone.Unanswered).IsEmpty();
        await Assert.That(phone.Requests.GroupBy(r => r).Where(r => r.Count() > 1 && !r.Key.StartsWith("POST ", StringComparison.Ordinal)).Select(r => r.Key)).IsEmpty();
        Console.WriteLine($"My work: {phone.Requests.Count} requests, {lists.ToReview.Value!.Count} + {lists.Created.Value!.Count} pull requests, {lists.WorkItems.Value!.Count} work items");
        Console.WriteLine(string.Join('\n', phone.Requests));

        // Fresh, so the place that shares two of them reads nothing.
        var before = phone.Requests.Count;
        await lists.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(phone.Requests.Count).IsEqualTo(before);
        await lists.RefreshAsync(Place.PullRequests, pulled: true);
        await Assert.That(phone.Requests.Count).IsGreaterThan(before);
    }

    /// <summary>As on the phone's UI thread. Without it two lists that come back at once write the same rows' dictionary together.</summary>
    [Test]
    public async Task Every_read_comes_back_on_the_thread_that_asked()
    {
        using var phone = new InventedPhone();
        var asked = Environment.CurrentManagedThreadId;
        var changes = 0;
        var elsewhere = 0;
        phone.Session.Lists.Changed += () =>
        {
            Interlocked.Increment(ref changes);
            if (Environment.CurrentManagedThreadId != asked || SynchronizationContext.Current is null)
            {
                Interlocked.Increment(ref elsewhere);
            }
        };
        await phone.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(changes).IsGreaterThan(0);
        await Assert.That(elsewhere).IsEqualTo(0);
    }

    [Test]
    [Arguments(Place.Sprints)]
    [Arguments(Place.Code)]
    public async Task The_other_places_read_none_of_them(Place place)
    {
        using var phone = new InventedPhone();
        await phone.Session.Lists.RefreshAsync(place, pulled: true);
        await Assert.That(phone.Requests).IsEmpty();
    }

    [Test]
    public async Task A_row_says_the_one_thing_that_matters()
    {
        using var phone = new InventedPhone();
        await phone.Session.Lists.RefreshAsync(Place.PullRequests, pulled: false);
        var rows = phone.Session.Lists.ToReview.Value!.Concat(phone.Session.Lists.Created.Value!).ToDictionary(r => r.Id);
        await Assert.That(rows[4821].Badge).IsEqualTo("Checks running");
        await Assert.That(rows[4821].Status).IsEqualTo(StatusKind.Running);
        Console.WriteLine(string.Join('\n', rows.Values));
        await Assert.That(rows.Values.Select(r => r.Title)).DoesNotContain(string.Empty);
    }

    /// <summary>"Checks waiting" would say that something still runs.</summary>
    [Test]
    [Arguments(CheckState.Failed, false, CheckState.Succeeded, "Optional check failed")]
    [Arguments(CheckState.Failed, true, CheckState.Waiting, "Checks waiting")]
    [Arguments(CheckState.Waiting, false, CheckState.Succeeded, "Checks waiting")]
    [Arguments(CheckState.Succeeded, true, CheckState.Failed, "Check failed")]
    public async Task A_failed_optional_check_is_named_as_one(CheckState optional, bool otherBlocks, CheckState other, string badge)
    {
        using var phone = new InventedPhone();
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        var read = page.Details.Value!.Snapshot;
        var check = read.Checks[0] with { OnlyWhenAutoCompleteWaits = false };
        CheckSnapshot[] checks = [check with { State = optional, IsBlocking = false }, check with { State = other, IsBlocking = otherBlocks }];
        var pr = read with { IsDraft = false, Checks = checks, ChecksSummary = PullRequestRules.ChecksSummary(checks) };
        await Assert.That(PullRequestRow.Of(pr).Badge).IsEqualTo(badge);
    }

    [Test]
    public async Task My_done_work_items_are_not_shown()
    {
        using var phone = new InventedPhone();
        await phone.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(phone.Session.Lists.WorkItems.Value!.Select(w => w.State)).DoesNotContain("Closed");
    }

    [Test]
    public async Task Without_a_network_the_lists_stay_and_say_so()
    {
        FailingNetwork? network = null;
        using var phone = new InventedPhone(network: inner => network = new FailingNetwork(inner));
        var lists = phone.Session.Lists;
        await lists.RefreshAsync(Place.PullRequests, pulled: false);
        var rows = lists.ToReview.Value;
        network!.Answer = _ => throw new HttpRequestException("no route to secret host");
        await lists.RefreshAsync(Place.PullRequests, pulled: true);

        await Assert.That(lists.TroubleOf(Place.PullRequests)!.Kind).IsEqualTo(TroubleKind.NoNetwork);
        await Assert.That(lists.ToReview.Value).IsEqualTo(rows);
        await Assert.That(lists.TroubleOf(Place.PullRequests)!.Text).DoesNotContain("secret");
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized, TroubleKind.TokenRefused)]
    [Arguments(HttpStatusCode.Forbidden, TroubleKind.MissingScope)]
    [Arguments(HttpStatusCode.NotFound, TroubleKind.CannotBeRead)]
    [Arguments(HttpStatusCode.BadGateway, TroubleKind.Other)]
    public async Task What_azure_devops_answers_is_told_apart(HttpStatusCode status, TroubleKind kind)
    {
        using var phone = new InventedPhone(network: inner => new FailingNetwork(inner) { Answer = _ => new HttpResponseMessage(status) });
        await phone.Session.Lists.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(phone.Session.Lists.TroubleOf(Place.PullRequests)!.Kind).IsEqualTo(kind);
    }

    /// <summary>A scope that is missing is answered with a 401 too. The pull requests were read, so it is not the token.</summary>
    [Test]
    public async Task A_401_beside_a_list_that_was_read_is_a_missing_scope()
    {
        var refusesAll = false;
        using var phone = new InventedPhone(network: inner => new FailingNetwork(inner)
        {
            Answer = r => refusesAll || r.RequestUri!.AbsolutePath.Contains("/_apis/wit/", StringComparison.OrdinalIgnoreCase)
                ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                : null,
        });
        var lists = phone.Session.Lists;
        await lists.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(lists.TroubleOf(Place.MyWork)!.Kind).IsEqualTo(TroubleKind.MissingScope);
        await Assert.That(lists.WorkItems.Trouble!.Text).Contains("Work Items: Read");
        await Assert.That(lists.Created.Value!).IsNotEmpty();

        // What was read a moment ago does not count: now nothing is.
        refusesAll = true;
        await lists.RefreshAsync(Place.MyWork, pulled: true);
        await Assert.That(lists.WorkItems.Trouble!.Kind).IsEqualTo(TroubleKind.TokenRefused);
        await Assert.That(lists.TroubleOf(Place.MyWork)!.Kind).IsEqualTo(TroubleKind.TokenRefused);
    }

    [Test]
    public async Task A_refused_token_is_not_tried_again_by_itself()
    {
        var asked = 0;
        using var phone = new InventedPhone(network: inner => new FailingNetwork(inner)
        {
            Answer = _ =>
            {
                Interlocked.Increment(ref asked);
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            },
        });
        await phone.Session.Lists.RefreshAsync(Place.PullRequests, pulled: false);
        var before = asked;
        await phone.Session.Lists.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(asked).IsEqualTo(before);
        await phone.Session.Lists.RefreshAsync(Place.PullRequests, pulled: true);
        await Assert.That(asked).IsGreaterThan(before);
    }

    [Test]
    public async Task Asked_to_wait_it_says_until_when_and_waits()
    {
        var asked = 0;
        using var phone = new InventedPhone(network: inner => new FailingNetwork(inner)
        {
            Answer = _ =>
            {
                Interlocked.Increment(ref asked);
                var answer = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                answer.Headers.Add("Retry-After", "600");
                return answer;
            },
        });
        var lists = phone.Session.Lists;
        await lists.RefreshAsync(Place.PullRequests, pulled: false);
        var trouble = lists.TroubleOf(Place.PullRequests)!;
        await Assert.That(trouble.Kind).IsEqualTo(TroubleKind.AskedToWait);
        await Assert.That(trouble.Text).Contains("Try again after ");
        var before = asked;
        await lists.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(asked).IsEqualTo(before);
    }
}
