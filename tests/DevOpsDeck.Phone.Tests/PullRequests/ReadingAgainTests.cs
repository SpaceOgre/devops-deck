using System.Net;
using System.Text;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.Phone.Tests.PullRequests;

/// <summary>
/// When an open pull request and its files are read again. Every tap on a tab and every return to the app asks, so what
/// is not due must send nothing.
/// </summary>
public sealed class ReadingAgainTests
{
    private const string File = "/src/Export/RetryBudget.cs";

    private readonly FakeTimeProvider _time = new(new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero));
    private readonly List<string> _asked = [];

    [Test]
    public async Task A_refused_token_is_not_tried_again_by_itself()
    {
        var refuses = false;
        using var phone = Phone(_ => refuses ? new HttpResponseMessage(HttpStatusCode.Unauthorized) : null);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        refuses = true;
        await page.RefreshAsync();
        await Assert.That(page.Details.Trouble!.Kind).IsEqualTo(TroubleKind.TokenRefused);

        _asked.Clear();
        await page.OpenAsync();
        await phone.Session.File(4821, File).OpenAsync();
        await Assert.That(_asked).IsEmpty();
        await page.RefreshAsync();
        await Assert.That(_asked).IsNotEmpty();
    }

    /// <summary>Whichever part was told to wait, the others wait too: Azure DevOps counts them together.</summary>
    [Test]
    [Arguments("/iterations")]
    [Arguments("/workitems")]
    public async Task Asked_to_wait_it_waits(string part)
    {
        using var phone = Phone(r => r.EndsWith(part, StringComparison.Ordinal) ? Wait(600) : null);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        await Assert.That(new[] { page.Files.Trouble, page.WorkItems.Trouble }.Single(t => t is not null)!.Kind).IsEqualTo(TroubleKind.AskedToWait);

        // Also when what is shown is no longer fresh.
        _asked.Clear();
        _time.Advance(TimeSpan.FromMinutes(5));
        await page.OpenAsync();
        await phone.Session.File(4821, File).OpenAsync();
        await Assert.That(_asked).IsEmpty();
        _time.Advance(TimeSpan.FromMinutes(6));
        await page.OpenAsync();
        await Assert.That(_asked).IsNotEmpty();
    }

    /// <summary>Azure DevOps named no time: the screen says a minute, and a minute it is.</summary>
    [Test]
    public async Task Asked_to_wait_without_a_time_it_waits_a_minute()
    {
        using var phone = Phone(r => r.EndsWith("/pullrequests/4821", StringComparison.OrdinalIgnoreCase) ? Wait(null) : null);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        await Assert.That(page.Details.Trouble!.Text).Contains("in a minute");
        _asked.Clear();
        _time.Advance(TimeSpan.FromSeconds(59));
        await page.OpenAsync();
        await Assert.That(_asked).IsEmpty();
        _time.Advance(TimeSpan.FromSeconds(1));
        await page.OpenAsync();
        await Assert.That(_asked).IsNotEmpty();
    }

    [Test]
    public async Task What_the_token_may_not_read_is_not_asked_for_at_every_tap()
    {
        using var phone = Phone(r => r.EndsWith("/iterations", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.Forbidden) : null);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        await Assert.That(page.Files.Trouble!.Kind).IsEqualTo(TroubleKind.MissingScope);
        _asked.Clear();
        await page.OpenAsync();
        await phone.Session.File(4821, File).OpenAsync();
        await Assert.That(_asked).IsEmpty();
    }

    /// <summary>
    /// A token without the scope for work items can be answered with a 401 as well. The pull request was read with it, so
    /// the token is accepted: its files open, and the screen names the scope.
    /// </summary>
    [Test]
    public async Task A_401_on_the_work_items_alone_is_a_missing_scope()
    {
        using var phone = Phone(r => r.EndsWith("/workitems", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.Unauthorized) : null);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        await Assert.That(page.WorkItems.Trouble!.Kind).IsEqualTo(TroubleKind.MissingScope);
        await Assert.That(page.WorkItems.Trouble.Text).Contains("Work Items: Read");
        await Assert.That(page.Stops).IsNull();

        _asked.Clear();
        await page.OpenAsync();
        await Assert.That(_asked).IsEmpty();
        var file = phone.Session.File(4821, File);
        await file.OpenAsync();
        await Assert.That(file.Trouble).IsNull();
        await Assert.That(file.Rows).IsNotEmpty();
    }

    /// <summary>Only the files could not be read again: the comments of now may be on lines the shown version does not have.</summary>
    [Test]
    public async Task New_comments_wait_for_the_files_they_are_on()
    {
        var fails = false;
        using var phone = Phone(r => !fails ? null
            : r.EndsWith("/iterations", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.BadGateway)
            : r.EndsWith("/threads", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"count\":0,\"value\":[]}", Encoding.UTF8, "application/json") }
            : null);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        var file = phone.Session.File(4821, File);
        await file.OpenAsync();
        var comments = file.Rows.OfType<ThreadRow>().Count();
        await Assert.That(comments).IsGreaterThan(0);

        fails = true;
        await file.RefreshAsync();
        await Assert.That(page.Details.Value!.Threads).IsEmpty();
        await Assert.That(file.Trouble).IsNotNull();
        await Assert.That(file.Rows.OfType<ThreadRow>().Count()).IsEqualTo(comments);

        fails = false;
        await file.RefreshAsync();
        await Assert.That(file.Trouble).IsNull();
        await Assert.That(file.Rows.OfType<ThreadRow>().Count()).IsEqualTo(comments);
    }

    [Test]
    public async Task One_that_could_not_be_read_at_all_is_not_asked_for_at_every_tap()
    {
        using var phone = Phone(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        await Assert.That(page.Details.Trouble!.Kind).IsEqualTo(TroubleKind.CannotBeRead);
        _asked.Clear();
        await page.OpenAsync();
        await Assert.That(_asked).IsEmpty();
        await Assert.That(page.Details.Value).IsNull();
    }

    [Test]
    public async Task Only_the_part_that_failed_is_read_again()
    {
        var fails = true;
        using var phone = Phone(r => fails && r.EndsWith("/iterations", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.BadGateway) : null);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        await Assert.That(page.Files.Trouble!.Kind).IsEqualTo(TroubleKind.Other);
        fails = false;
        _asked.Clear();
        await page.OpenAsync();
        await Assert.That(page.Files.Value).IsNotNull();
        await Assert.That(_asked.Where(a => !a.Contains("/iterations", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(_asked.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Old_checks_and_votes_are_read_again_when_it_is_shown()
    {
        using var phone = Phone(_ => null);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        var readAt = page.Details.ReadAt;
        _asked.Clear();
        _time.Advance(Load<PullRequestDetails>.FreshFor - TimeSpan.FromSeconds(1));
        await page.OpenAsync();
        await Assert.That(_asked).IsEmpty();
        _time.Advance(TimeSpan.FromSeconds(1));
        await page.OpenAsync();
        await Assert.That(_asked).IsNotEmpty();
        await Assert.That(page.Details.ReadAt).IsEqualTo(readAt + Load<PullRequestDetails>.FreshFor);
    }

    [Test]
    public async Task A_file_read_before_needs_no_request_and_the_last_few_are_kept()
    {
        using var phone = Phone(_ => null);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        var paths = page.Files.Value!.Shown.Take(PullRequestPage.MaxKeptFiles + 1).Select(f => f.Path).ToList();
        await Assert.That(paths.Count).IsEqualTo(PullRequestPage.MaxKeptFiles + 1);
        foreach (var path in paths)
        {
            var file = phone.Session.File(4821, path);
            await file.OpenAsync();
            await Assert.That(file.Rows).IsNotEmpty();
            file.Close();
        }

        _asked.Clear();
        var again = phone.Session.File(4821, paths[^1]);
        await again.OpenAsync();
        await Assert.That(again.Rows).IsNotEmpty();
        await Assert.That(_asked).IsEmpty();

        // Old, or pulled down: the pull request is read again, and the same version of the file is not.
        _time.Advance(TimeSpan.FromHours(1));
        await again.OpenAsync();
        await again.RefreshAsync();
        await Assert.That(_asked).IsNotEmpty();
        await Assert.That(_asked.Where(IsContent)).IsEmpty();

        await phone.Session.File(4821, paths[0]).OpenAsync();
        await Assert.That(_asked.Where(IsContent)).IsNotEmpty();
    }

    [Test]
    public async Task Without_a_network_a_file_in_memory_is_still_there()
    {
        var fails = false;
        using var phone = Phone(_ => fails ? throw new HttpRequestException("no route") : null);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        await phone.Session.File(4821, File).OpenAsync();
        fails = true;
        await page.RefreshAsync();
        var file = phone.Session.File(4821, File);
        await file.OpenAsync();
        await Assert.That(file.Rows).IsNotEmpty();
        await Assert.That(file.Trouble!.Kind).IsEqualTo(TroubleKind.NoNetwork);
    }

    /// <summary>The screen was closed while it was read: what comes after the answer is not asked for.</summary>
    [Test]
    public async Task A_page_that_was_closed_reads_no_more()
    {
        var answers = new TaskCompletionSource();
        using var phone = new InventedPhone(network: inner => new WaitingNetwork(inner, r =>
        {
            Note(r);
            return answers.Task;
        }));
        var page = phone.Session.PullRequest(4821);
        var file = phone.Session.File(4821, File);
        var reading = Task.WhenAll(page.OpenAsync(), file.OpenAsync());
        file.Close();
        phone.Session.Keep([new PlaceScreen(Place.MyWork)]);
        var before = _asked.Count;
        answers.SetResult();
        await reading;
        await page.OpenAsync();
        await file.OpenAsync();
        await Assert.That(before).IsGreaterThan(0);
        await Assert.That(_asked.Count).IsEqualTo(before);
        await Assert.That(page.Details.Value).IsNull();
    }

    /// <summary>Back from the file to its pull request, which is still being read: the file is not asked for after it.</summary>
    [Test]
    public async Task A_file_that_was_closed_is_not_read_when_its_pull_request_comes()
    {
        var answers = new TaskCompletionSource();
        using var phone = new InventedPhone(time: _time, network: inner => new WaitingNetwork(inner, r =>
        {
            Note(r);
            return answers.Task;
        }));
        var page = phone.Session.PullRequest(4821);
        var file = phone.Session.File(4821, File);
        var reading = file.OpenAsync();
        file.Close();
        answers.SetResult();
        await reading;
        await Assert.That(page.File(File)).IsNotNull();
        await Assert.That(_asked.Where(IsContent)).IsEmpty();

        // Nor is its pull request read again for it.
        _asked.Clear();
        _time.Advance(TimeSpan.FromHours(1));
        await file.OpenAsync();
        await Assert.That(_asked).IsEmpty();
        await Assert.That(file.Rows).IsEmpty();
    }

    private static bool IsContent(string path) => path.Contains("/blobs/", StringComparison.Ordinal) || path.EndsWith("/items", StringComparison.Ordinal);

    private static HttpResponseMessage Wait(int? seconds)
    {
        var answer = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        if (seconds is { } time)
        {
            answer.Headers.RetryAfter = new(TimeSpan.FromSeconds(time));
        }

        return answer;
    }

    /// <param name="answer">What a path is answered with, or null for the invented answer.</param>
    private InventedPhone Phone(Func<string, HttpResponseMessage?> answer) => new(time: _time, network: inner => new FailingNetwork(inner)
    {
        Answer = r =>
        {
            Note(r);
            return answer(r.RequestUri!.AbsolutePath);
        },
    });

    private void Note(HttpRequestMessage request)
    {
        lock (_asked)
        {
            _asked.Add(request.RequestUri!.AbsolutePath);
        }
    }
}
