using System.Net;
using System.Net.Http.Json;
using System.Text;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Requests;

/// <summary>What is neither a listed read nor a write that was just allowed does not leave the phone, whatever asks for it.</summary>
public sealed class RequestGuardTests
{
    private const string Repository = "5a3c1e00-0000-4000-8000-000000000201";
    private const string Base = "https://dev.azure.com/fabrikam-sample/";
    private const string Search = "https://almsearch.dev.azure.com/fabrikam-sample/";

    private const string Comments = Base + "Sample%20Project/_apis/wit/workItems/4101/comments?format=markdown&api-version=7.2-preview.4";
    private const string Threads = Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/threads?api-version=7.1";
    private const string Comment = """{"text":"Hello"}""";
    private const string Item = Base + "_apis/wit/workitems/4101?api-version=7.1";
    private const string State = """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.State","value":"Active"}]""";
    private const string Patch = "application/json-patch+json";
    private const string PullRequest = Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821?api-version=7.1";
    private const string SetIt = """{"autoCompleteSetBy":{"id":"5a3c1e00-0000-4000-8000-000000000001"},"completionOptions":{"mergeStrategy":"squash","deleteSourceBranch":true}}""";
    private const string CancelIt = """{"autoCompleteSetBy":{"id":"00000000-0000-0000-0000-000000000000"}}""";
    private const string Publish = """{"isDraft":false}""";
    private const string Describe = """{"description":"Hello"}""";
    private const string Approvals = Base + "Sample%20Project/_apis/pipelines/approvals?api-version=7.1";
    private const string Answer = """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"approved"}]""";
    private const string CommentPath = "_apis/git/repositories/" + Repository + "/pullRequests/4821/threads/2/comments/1";
    private const string CommentItself = Base + "Sample%20Project/" + CommentPath + "?api-version=7.1";
    private const string LikeIt = Base + "Sample%20Project/" + CommentPath + "/likes?api-version=7.1";
    private const string OtherLike = Base + "Another%20Project/" + CommentPath + "/likes?api-version=7.1";
    private const string Reactions = Base + "Sample%20Project/_apis/wit/workItems/4101/comments/205/reactions/";
    private const string ReactionQuery = "?api-version=7.1-preview.1";
    private const string ReactIt = Reactions + "like" + ReactionQuery;
    private const string OtherReact = Base + "Another%20Project/_apis/wit/workItems/4101/comments/205/reactions/like" + ReactionQuery;
    private const string Thread = """{"comments":[{"parentCommentId":0,"content":"Hello","commentType":1}],"status":1}""";

    private static readonly string[] _methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    [Test]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/git/pullrequests/4821")]
    [Arguments("PUT", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/reviewers/me")]
    [Arguments("DELETE", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/labels/x")]
    [Arguments("POST", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/threads")]
    [Arguments("POST", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/statuses")]
    [Arguments("PATCH", Base + "_apis/wit/workitemsbatch")]
    [Arguments("POST", Base + "_apis/wit/$batch")]
    [Arguments("PATCH", Base + "_apis/wit/workitems/4110")]
    [Arguments("POST", Base + "Sample%20Project/_apis/wit/workitems/$Task")]
    [Arguments("POST", Base + "Sample%20Project/_apis/pipelines/7/runs")]
    [Arguments("POST", Base + "Sample%20Project/_apis/build/definitions")]
    [Arguments("GET", Base + "Sample%20Project/_apis/build/definitions/51/revisions")]
    [Arguments("PUT", Base + "Sample%20Project/_apis/build/definitions/51")]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/build/definitions/51")]
    [Arguments("DELETE", Base + "Sample%20Project/_apis/build/definitions/51")]
    [Arguments("POST", Base + "Sample%20Project/_apis/build/builds")]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/build/builds/9117")]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/build/builds/9117/stages/Deploy")]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/pipelines/approvals")]
    [Arguments("POST", Base + "Sample%20Project/_apis/pipelines/approvals")]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/test/runs/1")]
    [Arguments("GET", "https://dev.azure.com/another/_apis/connectionData")]
    [Arguments("GET", "https://images.example.com/_apis/connectionData")]
    [Arguments("GET", "http://dev.azure.com/fabrikam-sample/_apis/connectionData")]
    [Arguments("GET", Base + "a%2F_apis%2Fbuild/_apis/git/pullrequests")]
    [Arguments("GET", "https://vssps.dev.azure.com/another/_apis/identities?identityIds=x")]
    [Arguments("DELETE", "https://vssps.dev.azure.com/fabrikam-sample/_apis/graph/Subjects/aad.x/avatars")]
    [Arguments("POST", Search + "Another%20Project/_apis/search/workitemsearchresults")]
    [Arguments("POST", Search + "_apis/search/workitemsearchresults")]
    [Arguments("POST", "https://almsearch.dev.azure.com/another/Sample%20Project/_apis/search/workitemsearchresults")]
    [Arguments("POST", "http://almsearch.dev.azure.com/fabrikam-sample/Sample%20Project/_apis/search/workitemsearchresults")]
    [Arguments("POST", Search + "Sample%20Project/_apis/search/codesearchresults")]
    [Arguments("POST", Search + "Sample%20Project/_apis/search/wikisearchresults")]
    [Arguments("PUT", Base + "Sample%20Project/_apis/wiki/wikis/" + Repository + "/pages?path=%2FHome&api-version=7.1")]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/wiki/wikis/" + Repository + "/pages/12?api-version=7.1")]
    [Arguments("DELETE", Base + "Sample%20Project/_apis/wiki/wikis/" + Repository + "/pages?path=%2FHome&api-version=7.1")]
    [Arguments("POST", Base + "Sample%20Project/_apis/wiki/wikis?api-version=7.1")]
    [Arguments("POST", Base + "Sample%20Project/_apis/wiki/wikis/" + Repository + "/pagemoves?api-version=7.1")]
    [Arguments("GET", "https://dev.azure.com/another/Sample%20Project/_apis/wiki/wikis?api-version=7.1")]
    [Arguments("GET", Search + "Sample%20Project/_apis/search/workitemsearchresults")]
    [Arguments("POST", Search + "Sample%20Project/_apis/wit/wiql")]
    [Arguments("POST", Base + "Sample%20Project/_apis/search/workitemsearchresults")]
    [Arguments("POST", Base + "Sample%20Project/_apis/wit/workItems/4110/comments")]
    public async Task It_refuses_what_is_not_listed(string method, string address)
    {
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        using var request = new HttpRequestMessage(new HttpMethod(method), address);

        await Assert.That(async () => await client.SendAsync(request)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    [Test]
    [Arguments("X-HTTP-Method-Override", false)]
    [Arguments("x-http-method-override", true)]
    [Arguments("X-HTTP-Method", false)]
    [Arguments("X-Method-Override", true)]
    public async Task It_refuses_a_listed_post_that_asks_to_be_another_method(string header, bool isOnContent)
    {
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        using var request = new HttpRequestMessage(HttpMethod.Post, Base + "_apis/wit/workitemsbatch") { Content = JsonContent.Create("x") };
        await Assert.That(isOnContent
            ? request.Content.Headers.TryAddWithoutValidation(header, "PATCH")
            : request.Headers.TryAddWithoutValidation(header, "PATCH")).IsTrue();

        await Assert.That(async () => await client.SendAsync(request)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    [Test]
    public async Task Every_listed_request_passes_and_no_other_method_on_its_address_does()
    {
        foreach (var listed in PhoneRequests.All)
        {
            var path = string.Join('/', listed.Path.Split('/').Select(s => s switch
            {
                "{name}" => "x",
                "{n}" => "7",
                "{id}" => Repository,
                _ => s,
            }));
            var uri = listed.Client switch
            {
                "IdentitiesClient.ReadAsync" => Organisation().IdentitiesUri([Guid.Parse(Repository)]),
                "AvatarClient.GetAvatarAsync" => Organisation().GraphAvatarUri("aad.x"),
                "SearchClient.SearchWorkItemsAsync" => Organisation().SearchUri("x", AdoSearchKind.WorkItems),
                "SearchClient.SearchCodeAsync" => Organisation().SearchUri("x", AdoSearchKind.Code),
                "SearchClient.SearchWikiAsync" => Organisation().SearchUri("x", AdoSearchKind.Wiki),
                _ => new Uri(Base + path),
            };
            await Assert.That(PhoneRequests.Find(Organisation(), "x", listed.Method, uri)).IsNotNull().Because(listed.Path);
            foreach (var method in _methods.Where(m => m != listed.Method))
            {
                await Assert.That(PhoneRequests.Find(Organisation(), "x", method, uri)).IsNull().Because($"{method} {listed.Path}");
            }
        }
    }

    /// <summary>A token that is only being checked has no project yet, so nothing can be searched with it.</summary>
    [Test]
    public async Task Without_a_project_there_is_no_search()
    {
        var uri = Organisation().SearchUri("x", AdoSearchKind.WorkItems);
        await Assert.That(PhoneRequests.Find(Organisation(), "x", "POST", uri)).IsNotNull();
        await Assert.That(PhoneRequests.Find(Organisation(), null, "POST", uri)).IsNull();
    }

    /// <summary>The clients' own writes, asked for through the phone's transport: refused, not sent and not taken for a lost network.</summary>
    [Test]
    public async Task A_client_cannot_write_through_it()
    {
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        var http = new AdoHttp(client, Organisation(), new PatCredential("fixture-token"), PhoneSession.Options(TimeProvider.System));
        var connection = new ActiveConnection(http, "Sample Project", Guid.NewGuid(), "Sample Project Team", Guid.NewGuid());
        var repository = Guid.Parse(Repository);

        await Assert.That(async () => await connection.Git.SetThreadStatusAsync("Sample Project", repository, 4821, 1, CommentThreadStatus.Fixed)).Throws<RequestRefusedException>();
        await Assert.That(async () => await connection.Git.AddCommentAsync("Sample Project", repository, 4821, 1, "text")).Throws<RequestRefusedException>();
        await Assert.That(async () => await connection.Git.SetVoteAsync("Sample Project", repository, 4821, Guid.NewGuid(), 10)).Throws<RequestRefusedException>();
        await Assert.That(async () => await connection.Git.SetAutoCompleteAsync("Sample Project", repository, 4821, Guid.NewGuid(), new(PullRequestMergeStrategy.Squash, true, false))).Throws<RequestRefusedException>();
        await Assert.That(async () => await connection.Git.CancelAutoCompleteAsync("Sample Project", repository, 4821)).Throws<RequestRefusedException>();
        await Assert.That(async () => await connection.Git.SetDraftAsync("Sample Project", repository, 4821, isDraft: false)).Throws<RequestRefusedException>();
        await Assert.That(async () => await connection.Git.SetDraftAsync("Sample Project", repository, 4821, isDraft: true)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    /// <summary>Each of the writes with a body of JSON, allowed as it is: it goes once. The same again, or one more, does not.</summary>
    [Test]
    [Arguments("POST", Comments, Comment)]
    [Arguments("POST", Threads, Thread)]
    [Arguments("PATCH", Item, State)]
    [Arguments("PATCH", Approvals, Answer)]
    [Arguments("PATCH", PullRequest, SetIt)]
    [Arguments("PATCH", PullRequest, CancelIt)]
    [Arguments("PATCH", PullRequest, Describe)]
    [Arguments("PATCH", PullRequest, Publish)]
    [Arguments("PATCH", Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"rejected","comment":"Not today"}]""")]
    public async Task A_write_that_was_allowed_goes_once(string method, string address, string body)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using (permit.Allow(method, new Uri(address), Encoding.UTF8.GetBytes(body)))
        {
            using var sent = await SendAsync(client, method, address, body, TypeOf(method, address));
            await Assert.That(network.Sent).IsEqualTo(1);
            await Assert.That(async () => await SendAsync(client, method, address, body, TypeOf(method, address))).Throws<RequestRefusedException>();
        }

        await Assert.That(network.Sent).IsEqualTo(1);
    }

    /// <summary>A like and its end: no body, the exact address, once. With a body, by another method or elsewhere it does not go.</summary>
    [Test]
    [Arguments("POST", LikeIt, "POST", LikeIt, "", true)]
    [Arguments("DELETE", LikeIt, "DELETE", LikeIt, "", true)]
    [Arguments("POST", LikeIt, "DELETE", LikeIt, "", false)]
    [Arguments("PUT", LikeIt, "PUT", LikeIt, "", false)]
    [Arguments("PATCH", LikeIt, "PATCH", LikeIt, "", false)]
    [Arguments("POST", LikeIt, "POST", LikeIt, "{}", false)]
    [Arguments("DELETE", LikeIt, "DELETE", LikeIt, """{"isDeleted":true}""", false)]
    [Arguments("POST", LikeIt + "&x=1", "POST", LikeIt + "&x=1", "", false)]
    [Arguments("DELETE", CommentItself, "DELETE", CommentItself, "", false)]
    [Arguments("POST", OtherLike, "POST", OtherLike, "", false)]
    public async Task A_like_goes_only_as_it_is_listed(string allowed, string allowedAt, string method, string address, string body, bool goes)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using var one = permit.Allow(allowed, new Uri(allowedAt), Encoding.UTF8.GetBytes(body));
        using var request = new HttpRequestMessage(new HttpMethod(method), address) { Content = body.Length == 0 ? null : new StringContent(body, Encoding.UTF8, "application/json") };
        if (goes)
        {
            using var sent = await client.SendAsync(request);
        }
        else
        {
            await Assert.That(async () => await client.SendAsync(request)).Throws<RequestRefusedException>();
        }

        await Assert.That(network.Sent).IsEqualTo(goes ? 1 : 0);
    }

    /// <summary>
    /// A reaction and its end: one of the six, no body, the exact address, once. Another type, a body, another method or project does
    /// not go.
    /// </summary>
    [Test]
    [Arguments("PUT", ReactIt, "PUT", ReactIt, "", true)]
    [Arguments("DELETE", ReactIt, "DELETE", ReactIt, "", true)]
    [Arguments("PUT", ReactIt, "DELETE", ReactIt, "", false)]
    [Arguments("POST", ReactIt, "POST", ReactIt, "", false)]
    [Arguments("PATCH", ReactIt, "PATCH", ReactIt, "", false)]
    [Arguments("PUT", ReactIt, "PUT", ReactIt, "{}", false)]
    [Arguments("DELETE", ReactIt, "DELETE", ReactIt, """{"type":"heart"}""", false)]
    [Arguments("PUT", Reactions + "rocket" + ReactionQuery, "PUT", Reactions + "rocket" + ReactionQuery, "", false)]
    [Arguments("PUT", Reactions + "Like" + ReactionQuery, "PUT", Reactions + "Like" + ReactionQuery, "", false)]
    [Arguments("PUT", Reactions + "like/x" + ReactionQuery, "PUT", Reactions + "like/x" + ReactionQuery, "", false)]
    [Arguments("PUT", ReactIt + "&x=1", "PUT", ReactIt + "&x=1", "", false)]
    [Arguments("PUT", OtherReact, "PUT", OtherReact, "", false)]
    public async Task A_reaction_goes_only_as_it_is_listed(string allowed, string allowedAt, string method, string address, string body, bool goes)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using var one = permit.Allow(allowed, new Uri(allowedAt), Encoding.UTF8.GetBytes(body));
        using var request = new HttpRequestMessage(new HttpMethod(method), address) { Content = body.Length == 0 ? null : new StringContent(body, Encoding.UTF8, "application/json") };
        if (goes)
        {
            using var sent = await client.SendAsync(request);
        }
        else
        {
            await Assert.That(async () => await client.SendAsync(request)).Throws<RequestRefusedException>();
        }

        await Assert.That(network.Sent).IsEqualTo(goes ? 1 : 0);
    }

    /// <summary>One reaction was allowed: no other type, comment, work item or project goes in its place, and nothing with a body.</summary>
    [Test]
    [Arguments("PUT", Reactions + "heart" + ReactionQuery, "")]
    [Arguments("PUT", Base + "Sample%20Project/_apis/wit/workItems/4101/comments/204/reactions/like" + ReactionQuery, "")]
    [Arguments("PUT", Base + "Sample%20Project/_apis/wit/workItems/4102/comments/205/reactions/like" + ReactionQuery, "")]
    [Arguments("DELETE", ReactIt, "")]
    [Arguments("PUT", ReactIt, "{}")]
    public async Task Another_reaction_than_the_allowed_one_is_refused(string method, string address, string body)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using var allowed = permit.Allow("PUT", new Uri(ReactIt), []);
        // As the app sends one: with no content at all, so that the content's type refuses none of these.
        using var request = new HttpRequestMessage(new HttpMethod(method), address) { Content = body.Length == 0 ? null : new StringContent(body, Encoding.UTF8, "application/json") };
        await Assert.That(async () => await client.SendAsync(request)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    /// <summary>One was allowed, and another is tried: it is refused, and what was allowed is used up.</summary>
    [Test]
    [Arguments("PATCH", Comments, Comment)]
    [Arguments("POST", Base + "Sample%20Project/_apis/wit/workItems/4102/comments?format=markdown&api-version=7.2-preview.4", Comment)]
    [Arguments("POST", Base + "Another%20Project/_apis/wit/workItems/4101/comments?format=markdown&api-version=7.2-preview.4", Comment)]
    [Arguments("POST", Threads, Thread)]
    [Arguments("POST", Comments, """{"text":"Another"}""")]
    [Arguments("POST", Comments, """{"text":"Hello"} """)]
    [Arguments("POST", Comments, "")]
    [Arguments("PATCH", Item, State)]
    public async Task Another_write_than_the_allowed_one_is_refused(string method, string address, string body)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using var allowed = permit.Allow("POST", new Uri(Comments), Encoding.UTF8.GetBytes(Comment));
        await Assert.That(async () => await SendAsync(client, method, address, body, TypeOf(method, address))).Throws<RequestRefusedException>();
        await Assert.That(async () => await SendAsync(client, "POST", Comments, Comment)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    /// <summary>A change of one item to one state was allowed: no other item, state, revision or field goes in its place.</summary>
    [Test]
    [Arguments(Base + "_apis/wit/workitems/4102?api-version=7.1", State)]
    [Arguments(Item, """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.State","value":"Closed"}]""")]
    [Arguments(Item, """[{"op":"test","path":"/rev","value":10},{"op":"add","path":"/fields/System.State","value":"Active"}]""")]
    [Arguments(Item, """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.Title","value":"Active"}]""")]
    public async Task Another_change_than_the_allowed_one_is_refused(string address, string body)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using var allowed = permit.Allow("PATCH", new Uri(Item), Encoding.UTF8.GetBytes(State));
        await Assert.That(async () => await SendAsync(client, "PATCH", address, body, Patch)).Throws<RequestRefusedException>();
        await Assert.That(async () => await SendAsync(client, "PATCH", Item, State, Patch)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    /// <summary>Auto-complete was to be cancelled, or set in one way: no other body, pull request, repository or project goes in its place.</summary>
    [Test]
    [Arguments(CancelIt, PullRequest, SetIt)]
    [Arguments(SetIt, PullRequest, CancelIt)]
    [Arguments(Describe, PullRequest, CancelIt)]
    [Arguments(CancelIt, PullRequest, Describe)]
    [Arguments(Describe, PullRequest, """{"description":"Hello "}""")]
    [Arguments(Publish, PullRequest, """{"isDraft":true}""")]
    [Arguments(Publish, PullRequest, SetIt)]
    [Arguments(SetIt, PullRequest, Publish)]
    [Arguments(CancelIt, PullRequest, Publish)]
    [Arguments(Describe, PullRequest, Publish)]
    [Arguments(Publish, Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4822?api-version=7.1", Publish)]
    [Arguments(Publish, Base + "Another%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821?api-version=7.1", Publish)]
    [Arguments(Describe, Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4822?api-version=7.1", Describe)]
    [Arguments(SetIt, PullRequest, """{"autoCompleteSetBy":{"id":"5a3c1e00-0000-4000-8000-000000000001"},"completionOptions":{"mergeStrategy":"rebase"}}""")]
    [Arguments(SetIt, PullRequest, """{"status":"completed"}""")]
    [Arguments(SetIt, Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4822?api-version=7.1", SetIt)]
    [Arguments(SetIt, Base + "Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000502/pullRequests/4821?api-version=7.1", SetIt)]
    [Arguments(SetIt, Base + "Another%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821?api-version=7.1", SetIt)]
    public async Task Another_change_of_a_pull_request_than_the_allowed_one_is_refused(string allowed, string address, string body)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using var one = permit.Allow("PATCH", new Uri(PullRequest), Encoding.UTF8.GetBytes(allowed));
        await Assert.That(async () => await SendAsync(client, "PATCH", address, body)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    /// <summary>What no permit can allow on a pull request's own address: a draft made of it, or anything beside the end of one.</summary>
    [Test]
    [Arguments("""{"isDraft":true}""")]
    [Arguments("""{"isDraft":false,"status":"completed"}""")]
    [Arguments("""{"isDraft":false,"description":"Hello"}""")]
    [Arguments("""{"isDraft":false,"autoCompleteSetBy":{"id":"00000000-0000-0000-0000-000000000000"}}""")]
    public async Task A_permit_does_not_make_a_body_right(string body)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using var allowed = permit.Allow("PATCH", new Uri(PullRequest), Encoding.UTF8.GetBytes(body));
        await Assert.That(async () => await SendAsync(client, "PATCH", PullRequest, body)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    /// <summary>One approval was to be approved: no other approval, answer, comment or place goes in its place.</summary>
    [Test]
    [Arguments(Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a131","status":"approved"}]""")]
    [Arguments(Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"rejected"}]""")]
    [Arguments(Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"approved","comment":"More"}]""")]
    [Arguments(Base + "Another%20Project/_apis/pipelines/approvals?api-version=7.1", Answer)]
    public async Task Another_answer_than_the_allowed_one_is_refused(string address, string body)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using var allowed = permit.Allow("PATCH", new Uri(Approvals), Encoding.UTF8.GetBytes(Answer));
        await Assert.That(async () => await SendAsync(client, "PATCH", address, body, TypeOf("PATCH", address))).Throws<RequestRefusedException>();
        await Assert.That(async () => await SendAsync(client, "PATCH", Approvals, Answer, TypeOf("PATCH", Approvals))).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    /// <summary>Each kind of write has its own form, and neither goes in the other's.</summary>
    [Test]
    public async Task A_write_in_another_form_is_refused()
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using (permit.Allow("PATCH", new Uri(Item), Encoding.UTF8.GetBytes(State)))
        {
            await Assert.That(async () => await SendAsync(client, "PATCH", Item, State, "application/json")).Throws<RequestRefusedException>();
        }

        using (permit.Allow("POST", new Uri(Comments), Encoding.UTF8.GetBytes(Comment)))
        {
            await Assert.That(async () => await SendAsync(client, "POST", Comments, Comment, Patch)).Throws<RequestRefusedException>();
        }

        // No project is in its address, and without one it goes nowhere all the same.
        using var without = PhoneSession.ClientFor(Organisation(), null, network, permit);
        using (permit.Allow("PATCH", new Uri(Item), Encoding.UTF8.GetBytes(State)))
        {
            await Assert.That(async () => await SendAsync(without, "PATCH", Item, State, Patch)).Throws<RequestRefusedException>();
        }

        await Assert.That(network.Sent).IsEqualTo(0);
    }

    /// <summary>A read that is not listed, at the same moment as a comment: it is refused, and the comment still goes.</summary>
    [Test]
    public async Task A_read_that_is_refused_does_not_use_up_the_permit()
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using var allowed = permit.Allow("POST", new Uri(Comments), Encoding.UTF8.GetBytes(Comment));
        await Assert.That(async () => await client.GetAsync(new Uri("https://dev.azure.com/fabrikam-sample/_apis/not/listed"))).Throws<RequestRefusedException>();
        using var body = new StringContent(Comment, Encoding.UTF8, "application/json");
        using var answer = await client.PostAsync(new Uri(Comments), body);
        await Assert.That(answer.IsSuccessStatusCode).IsTrue();
    }

    /// <summary>Allowed, and not one of the writes in the list all the same: the permit alone opens nothing.</summary>
    [Test]
    [Arguments("PATCH", Item, """[{"op":"add","path":"/fields/System.State","value":"Closed"}]""")]
    [Arguments("PATCH", Item, """[{"op":"add","path":"/fields/System.State","value":"Closed"},{"op":"test","path":"/rev","value":9}]""")]
    [Arguments("PATCH", Item, """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.State","value":"Closed"},{"op":"add","path":"/fields/System.Title","value":"x"}]""")]
    [Arguments("PATCH", Item, """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.AssignedTo","value":"x"}]""")]
    [Arguments("PATCH", Item, """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/relations/-","value":"x"}]""")]
    [Arguments("PATCH", Item, """[{"op":"test","path":"/rev","value":9},{"op":"remove","path":"/fields/System.State","value":"x"}]""")]
    [Arguments("PATCH", Item, """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.State","value":""}]""")]
    [Arguments("PATCH", Item, """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.State","value":7}]""")]
    [Arguments("PATCH", Item, """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.State","value":"Closed","from":"/x"}]""")]
    [Arguments("PATCH", Item, """[{"op":"test","path":"/rev","value":0},{"op":"add","path":"/fields/System.State","value":"Closed"}]""")]
    [Arguments("PATCH", Item, """[{"op":"test","path":"/rev","value":"9"},{"op":"add","path":"/fields/System.State","value":"Closed"}]""")]
    [Arguments("PATCH", Item, """[{"op":"add","path":"/rev","value":9},{"op":"add","path":"/fields/System.State","value":"Closed"}]""")]
    [Arguments("PATCH", Item, """[{"op":"test","path":"/rev","value":9}]""")]
    [Arguments("PATCH", Item, """{}""")]
    [Arguments("PATCH", Base + "_apis/wit/workitems/4101?api-version=7.1&bypassRules=true", State)]
    [Arguments("PATCH", Base + "_apis/wit/workitems/4101", State)]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/wit/workitems/4101?api-version=7.1", State)]
    [Arguments("PATCH", Base + "_apis/wit/workitems/$Bug?api-version=7.1", State)]
    [Arguments("PATCH", "https://dev.azure.com/another/_apis/wit/workitems/4101?api-version=7.1", State)]
    [Arguments("POST", Item, State)]
    [Arguments("PUT", Item, State)]
    [Arguments("PUT", Comments, Comment)]
    [Arguments("DELETE", Comments, "")]
    [Arguments("POST", Base + "Sample%20Project/_apis/wit/workItems/4101/comments", Comment)]
    [Arguments("POST", Comments + "&x=1", Comment)]
    [Arguments("POST", Base + "Another%20Project/_apis/wit/workItems/4101/comments?format=markdown&api-version=7.2-preview.4", Comment)]
    [Arguments("POST", "https://dev.azure.com/another/Sample%20Project/_apis/wit/workItems/4101/comments?format=markdown&api-version=7.2-preview.4", Comment)]
    [Arguments("POST", "https://images.example.com/fabrikam-sample/Sample%20Project/_apis/wit/workItems/4101/comments?format=markdown&api-version=7.2-preview.4", Comment)]
    [Arguments("POST", Comments, """{"text":"Hello","more":1}""")]
    [Arguments("POST", Comments, """{"text":"Hello","text":"Hello"}""")]
    [Arguments("POST", Comments, """{"text":" "}""")]
    [Arguments("POST", Comments, """{"text":7}""")]
    [Arguments("POST", Comments, "[]")]
    [Arguments("POST", Comments, Comment + Comment)]
    [Arguments("POST", Threads, """{"comments":[{"parentCommentId":0,"content":"Hello","commentType":1}],"status":1,"threadContext":{"filePath":"/a"}}""")]
    [Arguments("POST", Threads, """{"comments":[{"parentCommentId":3,"content":"Hello","commentType":1}],"status":1}""")]
    [Arguments("POST", Threads, """{"comments":[{"parentCommentId":0,"content":"Hello","commentType":1}],"status":2}""")]
    [Arguments("POST", Threads, """{"comments":[],"status":1}""")]
    [Arguments("POST", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/threads/1/comments?api-version=7.1", """{"content":"Hello"}""")]
    [Arguments("PUT", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/reviewers/me?api-version=7.1", """{"vote":10}""")]
    [Arguments("PATCH", PullRequest, """{"status":"completed"}""")]
    [Arguments("PATCH", PullRequest, """{"description":"x","title":"y"}""")]
    [Arguments("PATCH", PullRequest, """{"title":"y"}""")]
    [Arguments("PATCH", Base + "Another%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821?api-version=7.1", Describe)]
    [Arguments("PATCH", PullRequest + "&bypass=true", SetIt)]
    [Arguments("PATCH", Base + "Another%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821?api-version=7.1", SetIt)]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/git/repositories/orders-api/pullRequests/4821?api-version=7.1", SetIt)]
    [Arguments("PUT", PullRequest, SetIt)]
    [Arguments("PATCH", Approvals, """[]""")]
    [Arguments("PATCH", Approvals, """{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"approved"}""")]
    [Arguments("PATCH", Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"approved"},{"approvalId":"5a3c1e00-0000-4000-8000-00000000a131","status":"approved"}]""")]
    [Arguments("PATCH", Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"skipped"}]""")]
    [Arguments("PATCH", Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":4}]""")]
    [Arguments("PATCH", Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130"}]""")]
    [Arguments("PATCH", Approvals, """[{"approvalId":"00000000-0000-0000-0000-000000000000","status":"approved"}]""")]
    [Arguments("PATCH", Approvals, """[{"approvalId":"a130","status":"approved"}]""")]
    [Arguments("PATCH", Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"approved","comment":""}]""")]
    [Arguments("PATCH", Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"approved","reassignTo":{"id":"5a3c1e00-0000-4000-8000-000000000002"}}]""")]
    [Arguments("PATCH", Approvals, """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"approved","status":"rejected"}]""")]
    [Arguments("PATCH", Approvals + "&bypass=true", Answer)]
    [Arguments("PATCH", Base + "Another%20Project/_apis/pipelines/approvals?api-version=7.1", Answer)]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/pipelines/approvals/5a3c1e00-0000-4000-8000-00000000a130?api-version=7.1", Answer)]
    [Arguments("POST", Approvals, Answer)]
    public async Task What_is_no_listed_write_is_refused_even_when_it_was_allowed(string method, string address, string body)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        using var allowed = permit.Allow(method, new Uri(address), Encoding.UTF8.GetBytes(body));
        await Assert.That(async () => await SendAsync(client, method, address, body, TypeOf(method, address))).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    [Test]
    public async Task A_permit_that_was_taken_back_or_names_another_method_or_form_opens_nothing()
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
        var body = Encoding.UTF8.GetBytes(Comment);
        permit.Allow("POST", new Uri(Comments), body).Dispose();
        await Assert.That(async () => await SendAsync(client, "POST", Comments, Comment)).Throws<RequestRefusedException>();
        using (permit.Allow("POST", new Uri(Comments), body))
        {
            await Assert.That(async () => await SendAsync(client, "POST", Comments, Comment, header: "X-HTTP-Method-Override")).Throws<RequestRefusedException>();
        }

        using (permit.Allow("POST", new Uri(Comments), body))
        {
            await Assert.That(async () => await SendAsync(client, "POST", Comments, Comment, type: "text/plain")).Throws<RequestRefusedException>();
        }

        // Not without a project, and not in a client that only checks a token.
        using var without = PhoneSession.ClientFor(Organisation(), null, network, permit);
        using (permit.Allow("POST", new Uri(Comments), body))
        {
            await Assert.That(async () => await SendAsync(without, "POST", Comments, Comment)).Throws<RequestRefusedException>();
        }

        await Assert.That(network.Sent).IsEqualTo(0);
    }

    private const string Attachments = Base + "Sample%20Project/_apis/wit/attachments?";
    private const string OnPullRequest = Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/attachments/";
    private const string Bytes = "application/octet-stream";

    /// <summary>An image that is clean goes once, under a name that says what it is.</summary>
    [Test]
    public async Task An_image_that_was_allowed_goes_once()
    {
        foreach (var (name, body, address) in new[]
        {
            ("a-1.png", SampleImages.Png(), Attachments + "fileName=a-1.png&api-version=7.1"),
            ("a_B.jpg", SampleImages.Jpeg(), Attachments + "fileName=a_B.jpg&api-version=7.1"),
            ("a.gif", SampleImages.Gif(), Attachments + "fileName=a.gif&api-version=7.1"),
            ("on a pull request", SampleImages.Png(), OnPullRequest + "a_B-0123456789ab.png?api-version=7.1"),
        })
        {
            var permit = new WritePermit();
            using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
            using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
            using var allowed = permit.Allow("POST", new Uri(address), body);
            using var sent = await UploadAsync(client, address, body);
            await Assert.That(network.Sent).IsEqualTo(1).Because(name);
            await Assert.That(async () => await UploadAsync(client, address, body)).Throws<RequestRefusedException>();
            await Assert.That(network.Sent).IsEqualTo(1);
        }
    }

    /// <summary>One image was allowed: no other name, project or picture goes in its place, and the permit is used up.</summary>
    [Test]
    public async Task Another_image_than_the_allowed_one_is_refused()
    {
        const string Address = Attachments + "fileName=a.png&api-version=7.1";
        foreach (var (address, body) in new[]
        {
            (Attachments + "fileName=b.png&api-version=7.1", SampleImages.Png()),
            (Address, SampleImages.Png(5)),
            (Base + "Another%20Project/_apis/wit/attachments?fileName=a.png&api-version=7.1", SampleImages.Png()),
        })
        {
            var permit = new WritePermit();
            using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
            using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
            using var allowed = permit.Allow("POST", new Uri(Address), SampleImages.Png());
            await Assert.That(async () => await UploadAsync(client, address, body)).Throws<RequestRefusedException>();
            await Assert.That(async () => await UploadAsync(client, Address, SampleImages.Png())).Throws<RequestRefusedException>();
            await Assert.That(network.Sent).IsEqualTo(0);
        }
    }

    /// <summary>Allowed, and no image that the phone may send: another file, one with its place in it, too large, or another address.</summary>
    [Test]
    public async Task What_is_no_clean_image_is_refused_even_when_it_was_allowed()
    {
        const string Address = Attachments + "fileName=a.png&api-version=7.1";
        var png = SampleImages.Png();
        (string What, string Address, byte[] Body, string Type)[] all =
        [
            ("nothing", Address, [], Bytes),
            ("text", Address, "Hello"u8.ToArray(), Bytes),
            ("SVG", Address, "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), Bytes),
            ("SVG by its name", Attachments + "fileName=a.svg&api-version=7.1", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), Bytes),
            ("a text in it", Address, SampleImages.Png(extra: SampleImages.Chunk("tEXt", Encoding.ASCII.GetBytes(SampleImages.Private))), Bytes),
            ("its place in it", Attachments + "fileName=a.jpg&api-version=7.1", SampleImages.Jpeg(SampleImages.Segment(0xE1, [.. "Exif\0\0"u8, .. SampleImages.Exif(1)])), Bytes),
            ("more after its end", Address, [.. png, 1], Bytes),
            ("half of it", Address, png[..^6], Bytes),
            ("too large", Address, SampleImages.Png(extra: SampleImages.Chunk("sPLT", new byte[PrepareImage.MaxBytes])), Bytes),
            ("another kind than its name", Attachments + "fileName=a.jpg&api-version=7.1", png, Bytes),
            ("no name", Attachments + "api-version=7.1", png, Bytes),
            ("an empty name", Attachments + "fileName=.png&api-version=7.1", png, Bytes),
            ("an escaped name", Attachments + "fileName=a%20b.png&api-version=7.1", png, Bytes),
            ("a path", Attachments + "fileName=..%2Fa.png&api-version=7.1", png, Bytes),
            ("a long name", Attachments + "fileName=" + new string('a', 65) + ".png&api-version=7.1", png, Bytes),
            ("more in the query", Address + "&uploadType=Chunked", png, Bytes),
            ("the other way round", Attachments + "api-version=7.1&fileName=a.png", png, Bytes),
            ("another project", Base + "Another%20Project/_apis/wit/attachments?fileName=a.png&api-version=7.1", png, Bytes),
            ("no project", Base + "_apis/wit/attachments?fileName=a.png&api-version=7.1", png, Bytes),
            ("another organisation", "https://dev.azure.com/another/Sample%20Project/_apis/wit/attachments?fileName=a.png&api-version=7.1", png, Bytes),
            ("another host", "https://images.example.com/fabrikam-sample/Sample%20Project/_apis/wit/attachments?fileName=a.png&api-version=7.1", png, Bytes),
            ("a pull request, under a name that may be taken", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/attachments/a.png?api-version=7.1", png, Bytes),
            ("a pull request, a name nearly its own", OnPullRequest + "a-0123456789a.png?api-version=7.1", png, Bytes),
            ("a pull request, no name", OnPullRequest + "-0123456789ab.png?api-version=7.1", png, Bytes),
            ("a pull request, another kind than its name", OnPullRequest + "a-0123456789ab.jpg?api-version=7.1", png, Bytes),
            ("a pull request, a path", OnPullRequest + "..%2Fa-0123456789ab.png?api-version=7.1", png, Bytes),
            ("a pull request, a text in it", OnPullRequest + "a-0123456789ab.png?api-version=7.1", SampleImages.Png(extra: SampleImages.Chunk("tEXt", Encoding.ASCII.GetBytes(SampleImages.Private))), Bytes),
            ("a pull request, more in the query", OnPullRequest + "a-0123456789ab.png?api-version=7.1&x=1", png, Bytes),
            ("a pull request, no version", OnPullRequest + "a-0123456789ab.png", png, Bytes),
            ("a pull request of another project", OnPullRequest.Replace("Sample%20Project", "Another%20Project", StringComparison.Ordinal) + "a-0123456789ab.png?api-version=7.1", png, Bytes),
            ("another form", Address, png, "image/png"),
        ];
        foreach (var (what, address, body, type) in all)
        {
            var permit = new WritePermit();
            using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
            using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit);
            using var allowed = permit.Allow("POST", new Uri(address), body);
            await Assert.That(async () => await UploadAsync(client, address, body, type)).Throws<RequestRefusedException>().Because(what);
            await Assert.That(network.Sent).IsEqualTo(0).Because(what);
        }
    }

    [Test]
    public async Task What_it_says_holds_no_address()
    {
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        var refused = await Assert.That(async () => await client.GetAsync(new Uri(Base + "secret-project/_apis/x?text=secret-words"))).Throws<RequestRefusedException>();
        await Assert.That(refused!.Message).DoesNotContain("secret");
    }

    // As the client says it: a patch of a work item has a form of its own.
    private static string TypeOf(string method, string address) =>
        method == "PATCH" && address.Contains("/wit/", StringComparison.Ordinal) ? Patch : "application/json";

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string address, byte[] body, string type = Bytes)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new ByteArrayContent(body) { Headers = { ContentType = new(type) } } };
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string address, string body, string type = "application/json", string? header = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), address) { Content = new StringContent(body, Encoding.UTF8, type) };
        if (header is not null)
        {
            request.Headers.Add(header, "PATCH");
        }

        return await client.SendAsync(request);
    }

    private static AdoOrganization Organisation() =>
        AdoOrganization.TryParse(Base, out var organisation, out var error) ? organisation : throw new InvalidOperationException(error);
}
