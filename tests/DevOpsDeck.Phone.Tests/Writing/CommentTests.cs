using System.Net;
using System.Text;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Writing a comment and sending it, over the whole app without its screens.</summary>
public sealed class CommentTests
{
    private const string Text = "A comment, *invented*: \"å\" <b> & ' 👍";

    private static readonly CommentScreen _onItem = new(CommentOn.WorkItem, 4101);
    private static readonly CommentScreen _onPullRequest = new(CommentOn.PullRequest, 4821);

    /// <summary>What was sent, byte for byte, and that it is in the list because it was read there.</summary>
    [Test]
    public async Task One_on_a_work_item_is_sent_once_and_read_back()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await WriteAsync(phone, _onItem);
        wire.Clear();
        await page.SendAsync();

        await Assert.That(wire.Written).IsEquivalentTo(
            ["POST /fabrikam-sample/Sample%20Project/_apis/wit/workItems/4101/comments?format=markdown&api-version=7.2-preview.4 {\"text\":" + Json(Text) + "}"]);
        var discussion = phone.App.Session!.WorkItem(4101).Discussion.Value!;
        await Assert.That(discussion.Comments.Count(c => c.RawText == Text)).IsEqualTo(1);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4101) { Tab = WorkItemTab.Discussion });
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Commented on 4101.");
        await Assert.That(phone.App.TakeWords()).IsNull();
        await Assert.That(phone.App.Session.KeptComment(_onItem)).IsNull();
    }

    [Test]
    public async Task One_on_a_pull_request_is_a_new_thread_of_its_own()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await WriteAsync(phone, _onPullRequest);
        wire.Clear();
        await page.SendAsync();

        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(wire.Written[0]).StartsWith("POST /fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/threads?api-version=7.1 ")
            .And.Contains($"\"content\":{Json(Text)}").And.DoesNotContain("threadContext");
        await Assert.That(phone.App.Session!.PullRequest(4821).Details.Value!.Threads.Count(t => t.Comments[0].Content == Text)).IsEqualTo(1);
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Commented on !4821.");

        // The comments, and not the files and work items of it.
        await Assert.That(wire.Read.Count).IsEqualTo(4);
    }

    /// <summary>Everything but the button: opening, writing, the preview's names, closing, leaving, coming back and a restart.</summary>
    [Test]
    public async Task Nothing_but_the_button_sends()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await WriteAsync(phone, _onItem);
        _ = page.Mentions;
        phone.App.Back();
        phone.App.Left();
        phone.App.Returned();
        phone.App.Navigation.Push(_onItem);
        await page.ReadCommentsAsync();
        var next = phone.Again();
        await next.StartAsync();
        next.Navigation.Push(new WorkItemScreen(4101));
        next.Navigation.Push(_onItem);
        await next.Session!.Comment(_onItem).OpenAsync();
        await Assert.That(next.Session.Comment(_onItem).Text).IsEqualTo(Text);
        await Assert.That(wire.Written).IsEmpty();
    }

    [Test]
    [Arguments("")]
    [Arguments(" \n\t ")]
    public async Task An_empty_text_is_not_sent(string text)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await WriteAsync(phone, _onItem, text);
        await Assert.That(page.CanSend).IsFalse();
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
    }

    [Test]
    public async Task A_double_tap_sends_one_and_no_other_goes_beside_it()
    {
        var answer = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task };
        using var phone = await OpenAsync(wire, _onItem);
        var page = await WriteAsync(phone, _onItem);
        var other = await WriteAsync(phone, _onPullRequest);
        var first = page.SendAsync();
        var second = page.SendAsync();
        await Assert.That(second.IsCompleted).IsTrue();
        await Assert.That(page.IsSending).IsTrue();
        page.Write("Changed while it is on its way");
        await Assert.That(page.Text).IsEqualTo(Text);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await other.SendAsync();
        await Assert.That(other.NotSent!.Outcome).IsEqualTo(SendOutcome.NotSent);
        answer.SetResult();
        await first;
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>What each answer to the write means, and that the text stays whatever it was.</summary>
    [Test]
    [Arguments(400, SendOutcome.NotSent)]
    [Arguments(401, SendOutcome.Refused)]
    [Arguments(403, SendOutcome.Refused)]
    [Arguments(404, SendOutcome.NotSent)]
    [Arguments(409, SendOutcome.NotSent)]
    [Arguments(412, SendOutcome.NotSent)]
    [Arguments(429, SendOutcome.NotSent)]
    [Arguments(203, SendOutcome.Refused)]
    [Arguments(302, SendOutcome.MayHaveBeenSent)]
    [Arguments(408, SendOutcome.MayHaveBeenSent)]
    [Arguments(500, SendOutcome.MayHaveBeenSent)]
    [Arguments(503, SendOutcome.MayHaveBeenSent)]
    public async Task An_answer_that_is_no_yes(int status, SendOutcome wanted)
    {
        foreach (var screen in new[] { _onItem, _onPullRequest })
        {
            var wire = new Wire { Answer = _ => Answered(status) };
            using var phone = await OpenAsync(wire, screen);
            var page = await WriteAsync(phone, screen);
            await page.SendAsync();
            await Assert.That(page.NotSent?.Outcome ?? SendOutcome.MayHaveBeenSent).IsEqualTo(wanted);
            await Assert.That(page.MayHaveBeenSent is not null).IsEqualTo(wanted == SendOutcome.MayHaveBeenSent);
            await Assert.That(page.Text).IsEqualTo(Text);
            await Assert.That(page.CanSend).IsTrue();
            await Assert.That(wire.Written).HasSingleItem();
            await Assert.That(phone.App.Navigation.Top).IsEqualTo(wanted == SendOutcome.Refused ? new WriteRefusedSheet() : screen);
            await Assert.That(page.NotSent?.Text ?? page.MayHaveBeenSent).DoesNotContain("a server's own words");

            // What the token does read goes on.
            await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: true);
            await Assert.That(phone.App.Session.Lists.Created.Trouble).IsNull();
        }
    }

    [Test]
    [Arguments(HttpRequestError.NameResolutionError, false)]
    [Arguments(HttpRequestError.ConnectionError, false)]
    [Arguments(HttpRequestError.SecureConnectionError, false)]
    [Arguments(HttpRequestError.ResponseEnded, true)]
    [Arguments(HttpRequestError.Unknown, true)]
    public async Task A_connection_that_was_not_there_and_one_that_broke(HttpRequestError error, bool mayHaveArrived)
    {
        var wire = new Wire { Answer = _ => throw new HttpRequestException(error) };
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await WriteAsync(phone, _onPullRequest);
        await page.SendAsync();
        await Assert.That(page.MayHaveBeenSent is not null).IsEqualTo(mayHaveArrived);
        await Assert.That(page.NotSent?.Text).IsEqualTo(mayHaveArrived ? null : "There is no connection to Azure DevOps.");
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>A 503 that says when to come back, a time-out, and a yes that cannot be read.</summary>
    [Test]
    public async Task What_the_client_would_try_again_is_sent_once_all_the_same()
    {
        foreach (var screen in new[] { _onItem, _onPullRequest })
        {
            var unavailable = new Wire
            {
                Answer = _ =>
                {
                    var answer = Answered(503);
                    answer.Headers.RetryAfter = new(TimeSpan.FromMilliseconds(1));
                    return answer;
                },
            };
            await Assert.That(await IsUnsureAfterAsync(unavailable, screen)).IsTrue();
            await Assert.That(await IsUnsureAfterAsync(new Wire { Answer = _ => throw new TaskCanceledException() }, screen)).IsTrue();
            await Assert.That(await IsUnsureAfterAsync(new Wire { Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[", Encoding.UTF8, "application/json") } }, screen)).IsFalse();
        }

        static async Task<bool> IsUnsureAfterAsync(Wire wire, CommentScreen screen)
        {
            using var phone = await OpenAsync(wire, screen);
            var page = await WriteAsync(phone, screen);
            await page.SendAsync();
            await Assert.That(wire.Written).HasSingleItem();
            await Assert.That(page.NotSent).IsNull();
            await Assert.That(page.Text.Length == 0).IsEqualTo(page.MayHaveBeenSent is null);
            return page.MayHaveBeenSent is not null;
        }
    }

    /// <summary>The next start could not know that it may have been sent, so it is not.</summary>
    [Test]
    public async Task One_that_cannot_be_stored_first_is_not_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await WriteAsync(phone, _onItem);
        phone.Keys.Made = () => throw new TokenKeyException("no");
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.NotSent!.Outcome).IsEqualTo(SendOutcome.NotSent);
        await Assert.That(page.MayHaveBeenSent).IsNull();
        await Assert.That(page.Text).IsEqualTo(Text);
        phone.Keys.Made = null;
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>The whole network is gone: the check before a comment on a work item fails, and nothing was sent.</summary>
    [Test]
    public async Task Without_a_network_nothing_was_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await WriteAsync(phone, _onItem);
        phone.Invented.Pretends = Pretend.NoNetwork;
        await page.SendAsync();
        await Assert.That(page.NotSent).IsEqualTo(new SendResult(SendOutcome.NotSent, "There is no connection to Azure DevOps."));
        await Assert.That(page.MayHaveBeenSent).IsNull();
        await Assert.That(page.Text).IsEqualTo(Text);
    }

    [Test]
    public async Task A_token_that_works_nowhere_asks_for_a_new_one()
    {
        var wire = new Wire { Answer = _ => Answered(401) };
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await WriteAsync(phone, _onPullRequest);
        phone.Invented.Pretends = Pretend.TokenExpired;
        await page.SendAsync();
        await Assert.That(page.NotSent!.Outcome).IsEqualTo(SendOutcome.TokenRefused);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(_onPullRequest);
        await Assert.That(page.Text).IsEqualTo(Text);
    }

    /// <summary>It arrived, and its answer was lost. Looking shows it, a restart still knows it, and only a tap sends it again.</summary>
    [Test]
    public async Task One_that_may_have_been_sent_is_never_sent_again_by_itself()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await WriteAsync(phone, _onItem);
        phone.Invented.Pretends = Pretend.BreaksWhileSending;
        await page.SendAsync();
        await Assert.That(page.MayHaveBeenSent).IsEqualTo("The connection broke before Azure DevOps answered. Look in the discussion before you send it again.");
        await page.ReadCommentsAsync();
        await Assert.That(phone.App.Session!.WorkItem(4101).Discussion.Value!.Comments.Count(c => c.RawText == Text)).IsEqualTo(1);

        phone.Invented.Pretends = Pretend.Nothing;
        var next = phone.Again();
        await next.StartAsync();
        page = next.Session!.Comment(_onItem);
        await page.OpenAsync();
        await Assert.That(page.MayHaveBeenSent).IsNotNull();
        await Assert.That(wire.Written).HasSingleItem();
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(page.Text).IsEmpty();
    }

    /// <summary>Android stops the app while a comment is on its way: the next start does not take it for one that was not sent.</summary>
    [Test]
    public async Task An_app_that_ends_while_sending_says_so_at_the_next_start()
    {
        var wire = new Wire { Until = new TaskCompletionSource().Task };
        using var phone = await OpenAsync(wire, _onItem);
        var sending = (await WriteAsync(phone, _onItem)).SendAsync();
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Session!.Comment(_onItem).MayHaveBeenSent).IsNotNull();
        await Assert.That(next.Session.Comment(_onItem).Text).IsEqualTo(Text);
        await sending;
        await Assert.That(next.Session.Comment(_onItem).Text).IsEqualTo(Text);
    }

    /// <summary>The screen was closed meanwhile: the comment goes on, and the screen the person is on stays.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Closing_the_screen_does_not_stop_it(bool isTaken)
    {
        var answer = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task, Answer = isTaken ? null : _ => Answered(403) };
        using var phone = await OpenAsync(wire, _onItem);
        var sending = (await WriteAsync(phone, _onItem)).SendAsync();
        phone.App.Back();
        phone.App.Navigation.Push(new SettingsScreen());
        answer.SetResult();
        await sending;
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new SettingsScreen());
        await Assert.That(phone.App.TakeWords()).IsEqualTo(isTaken
            ? "Commented on 4101."
            : "Azure DevOps refused the comment on 4101: the token may only read, or you may not comment there. The text is kept.");
        await Assert.That(phone.App.Session!.KeptComment(_onItem)).IsEqualTo(isTaken ? null : Text);
    }

    /// <summary>Sent while the app is left: the file does not go on saying that it may have been.</summary>
    [Test]
    public async Task Once_sent_it_is_in_no_file_either()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        await (await WriteAsync(phone, _onItem)).SendAsync();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "comments"))).IsFalse();
    }

    /// <summary>Pulled down while only the comments are read: all of it is read all the same.</summary>
    [Test]
    public async Task Reading_the_comments_does_not_stand_in_for_reading_all()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onPullRequest);
        _ = await WriteAsync(phone, _onPullRequest);
        wire.Clear();
        var page = phone.App.Session!.PullRequest(4821);
        await Task.WhenAll(page.ReadCommentsAsync(), page.RefreshAsync());
        await Assert.That(wire.Read.Any(r => r.Contains("/iterations/", StringComparison.Ordinal))).IsTrue();
        await Assert.That(page.Details.Trouble).IsNull();
    }

    /// <summary>What another person's token finds on the phone.</summary>
    [Test]
    public async Task Another_persons_token_removes_the_texts_and_a_new_one_of_the_same_person_does_not()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        _ = await WriteAsync(phone, _onItem);
        await phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token);
        await Assert.That(phone.App.Session!.KeptComment(_onItem)).IsEqualTo(Text);
        await phone.App.SaveAsync(phone.Invented.Connection with { UserId = Guid.NewGuid() }, InventedAzureDevOps.Token);
        await phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token);
        await Assert.That(phone.App.Session!.KeptComment(_onItem)).IsNull();
    }

    [Test]
    public async Task Disconnecting_deletes_the_texts_and_the_app_keeps_none_as_plain_text()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        _ = await WriteAsync(phone, _onItem);
        phone.App.Left();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "comments"))).IsTrue();
        await Assert.That(PlainText.Find(phone.Folder, "A comment, *invented*").Found).IsEmpty();
        await Assert.That(phone.App.Navigation.Save()).DoesNotContain("invented*");

        phone.App.Disconnect();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "comments"))).IsFalse();
        await Assert.That(phone.Keys.Names).IsEmpty();
    }

    [Test]
    public async Task Without_remembered_lists_a_text_is_in_memory_only()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        phone.App.Set(s => s with { RememberLists = false });
        var page = await WriteAsync(phone, _onItem);
        phone.App.Left();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "comments"))).IsFalse();
        await Assert.That(page.Text).IsEqualTo(Text);
    }

    [Test]
    public async Task Words_wait_until_the_app_may_be_seen()
    {
        var answer = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task };
        using var phone = await OpenAsync(wire, _onItem);
        var sending = (await WriteAsync(phone, _onItem)).SendAsync();
        phone.App.Left();
        answer.SetResult();
        await sending;
        await Assert.That(phone.App.TakeWords()).IsNull();
        phone.App.Returned();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Commented on 4101.");
    }

    /// <summary>A completed pull request takes no comment, as in the desktop app.</summary>
    [Test]
    public async Task A_closed_pull_request_waits_for_nothing()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await WriteAsync(phone, _onPullRequest);
        var pr = phone.App.Session!.PullRequest(4821).Shown!;
        await Assert.That(page.Waits).IsNull();
        await Assert.That(PullRequestRules.Closed(pr)).IsNull();
        wire.IsCompleted = true;
        await page.ReadCommentsAsync();
        await Assert.That(page.Waits).IsNotNull();
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
    }

    private static async Task<InventedApp> OpenAsync(Wire wire, CommentScreen screen)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        phone.App.Navigation.Push(screen.On == CommentOn.WorkItem
            ? new WorkItemScreen(screen.Id) { Tab = WorkItemTab.Discussion }
            : new PullRequestScreen(screen.Id) { Tab = PullRequestTab.Comments });
        phone.App.Navigation.Push(screen);
        return phone;
    }

    private static async Task<CommentPage> WriteAsync(InventedApp phone, CommentScreen screen, string text = Text)
    {
        var page = phone.App.Session!.Comment(screen);
        await page.OpenAsync();
        page.Write(text);
        return page;
    }

    private static HttpResponseMessage Answered(int status)
    {
        var answer = new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = status == 203
                ? new StringContent("<html>sign in</html>", Encoding.UTF8, "text/html")
                : new StringContent("""{"message":"a server's own words"}""", Encoding.UTF8, "application/json"),
        };
        if (status == 302)
        {
            answer.Headers.Location = new Uri("https://elsewhere.example.com/");
        }

        return answer;
    }

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    /// <summary>What goes over the invented network: each write is noted, waits and is answered as told.</summary>
    private sealed class Wire
    {
        private readonly List<string> _written = [];
        private readonly List<string> _read = [];
        private readonly TaskCompletionSource _arrived = new();

        internal Func<HttpRequestMessage, HttpResponseMessage>? Answer { get; init; }

        internal Task Until { get; init; } = Task.CompletedTask;

        /// <summary>The pull request is completed from now on.</summary>
        internal bool IsCompleted { get; set; }

        internal List<string> Written => _written;

        internal List<string> Read => _read;

        /// <summary>The first write has come.</summary>
        internal Task Arrived => _arrived.Task;

        internal void Clear() => _read.Clear();

        internal HttpMessageHandler Around(HttpMessageHandler inner) => new Handler(this, inner);

        private sealed class Handler(Wire wire, HttpMessageHandler inner) : DelegatingHandler(inner)
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.PathAndQuery;
                if (request.Method == HttpMethod.Post && (path.Contains("/comments?", StringComparison.Ordinal) || path.Contains("/threads?", StringComparison.Ordinal)))
                {
                    var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                    wire._written.Add($"{request.Method} {path} {body}");
                    _ = wire._arrived.TrySetResult();
                    await wire.Until.WaitAsync(cancellationToken);
                    if (wire.Answer is { } answer)
                    {
                        return answer(request);
                    }
                }
                else
                {
                    lock (wire._read)
                    {
                        wire._read.Add(path);
                    }
                }

                var response = await base.SendAsync(request, cancellationToken);
                if (wire.IsCompleted && response.Content.Headers.ContentType?.MediaType == "application/json")
                {
                    var text = await response.Content.ReadAsStringAsync(cancellationToken);
                    response.Content = new StringContent(System.Text.RegularExpressions.Regex.Replace(text, "\"status\":\\s*\"active\"", "\"status\":\"completed\""), Encoding.UTF8, "application/json");
                }

                return response;
            }
        }
    }
}
