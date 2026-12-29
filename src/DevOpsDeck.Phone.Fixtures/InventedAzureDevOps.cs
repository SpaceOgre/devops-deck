using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>What the invented organisation does wrong, to see each of the app's wrong states.</summary>
public enum Pretend
{
    Nothing,
    NoNetwork,

    /// <summary>The token of now is refused; another one works.</summary>
    TokenExpired,

    /// <summary>Everything of Git is refused.</summary>
    NoCodeScope,

    /// <summary>A project without repositories.</summary>
    NoRepositories,

    /// <summary>The identity service is refused: no pictures.</summary>
    NoPictures,

    /// <summary>The search is refused, as for a token without the scope: with a 401.</summary>
    NoSearch,

    /// <summary>A token without Build and Test Management: refused with a 401, as an old token of this app is.</summary>
    NoPipelineScope,

    /// <summary>A person who may not see the pipelines: refused with a 403.</summary>
    NoPipelineAccess,

    /// <summary>Only the test results are refused.</summary>
    NoTestScope,

    /// <summary>A project without a wiki.</summary>
    NoWiki,

    /// <summary>A token without Wiki: refused with a 401, as a token made before the app had the wiki is.</summary>
    NoWikiScope,

    /// <summary>A person who may not see the wiki: refused with a 403.</summary>
    NoWikiAccess,

    /// <summary>A token that only reads: a write is refused with a 401, and everything else works.</summary>
    OnlyReads,

    /// <summary>A write arrives, and the connection breaks before its answer.</summary>
    BreaksWhileSending,

    /// <summary>Somebody changes a comment, a long text of a work item or the description of a pull request between its opening and the save, once for each.</summary>
    CommentOvertaken,

    /// <summary>Nothing ran, and nothing waits.</summary>
    NoRuns,
    AskedToWait,

    /// <summary>Each answer takes twelve seconds.</summary>
    Slow,

    /// <summary>No pull requests, no work items, nothing ran and nothing waits.</summary>
    EmptyDay,

    /// <summary>Noor Sample has set auto-complete on !4830, and mine is the last approval it waits for.</summary>
    VoteMerges,

    /// <summary>The policy of !4821, which is mine, counts my approval.</summary>
    OwnVoteCounts,

    /// <summary>It counts mine, and not that of who pushed last: me.</summary>
    IPushedLast,

    /// <summary>The policies of a pull request are read once, and refused after that.</summary>
    PoliciesFailLater,

    /// <summary>Somebody pushes to a pull request after it was first read.</summary>
    PushedMeanwhile,

    /// <summary>!4821, which is mine, has no auto-complete until it is set.</summary>
    NoAutoComplete,

    /// <summary>Nor has it then, and nothing is open on it: setting it merges it at once.</summary>
    NothingOpen,

    /// <summary>!4802, which is my draft, has auto-complete, set by me.</summary>
    DraftHasAutoComplete,

    /// <summary>Every pull request of the lists four times over; a copy has no auto-complete, so some are ready to complete.</summary>
    LongDay,
}

/// <summary>An invented organisation in a folder: its answers, its clock and what the phone is connected to in it.</summary>
public sealed class InventedAzureDevOps : IDisposable
{
    /// <summary>The token of the invented person; nothing checks it.</summary>
    public const string Token = "fixture-token";

    private readonly FixtureHandler _handler;
    private readonly string _items;
    private readonly string _details;
    private readonly string _waiting;
    private readonly string _pullRequests;
    private string? _lastToken;
    private string? _refused;

    private InventedAzureDevOps(string folder, FixtureManifest manifest, FixtureConnection saved)
    {
        Connection = new PhoneConnection(saved.OrganizationUrl, saved.Project, saved.ProjectId, saved.Team, saved.TeamId);
        _handler = new FixtureHandler(folder, new Uri(saved.OrganizationUrl.TrimEnd('/') + "/"), manifest.Responses ?? []) { HonoursDelays = false };
        Time = manifest.Now is { } now ? new FixtureClock(now, TimeProvider.System) : TimeProvider.System;
        Comments = new InventedComments(Time);
        _items = Path.Combine(folder, "workitems", "batch.json");
        _details = Path.Combine(folder, "workitems", "details.json");
        _waiting = Path.Combine(folder, "pipelines", "approvals-pending.json");
        _pullRequests = Path.Combine(folder, "pullrequests");
        WorkItems = new InventedWorkItems(FindAsync);
        Approvals = new InventedApprovals(FindApprovalAsync, Time);
        PullRequests = new InventedPullRequests(FindPullRequestAsync, () => Pretends);
    }

    public PhoneConnection Connection { get; }

    public TimeProvider Time { get; }

    private InventedComments Comments { get; }

    private InventedImages Images { get; } = new();

    private InventedWorkItems WorkItems { get; }

    private InventedApprovals Approvals { get; }

    private InventedTags Tags { get; } = new();

    private InventedPullRequests PullRequests { get; }

    /// <summary>Answers every request from the folder, or as <see cref="Pretends"/> says; nothing reaches a network.</summary>
    public HttpMessageHandler Network => new PretendingHandler(this, _handler);

    public Pretend Pretends
    {
        get;
        set
        {
            field = value;
            _refused = _lastToken;
        }
    }

    /// <summary>Every request it was asked, as <c>GET {path}?{query}</c>.</summary>
    public IReadOnlyList<string> Requests => _handler.Requests;

    /// <summary>Requests it has no answer for.</summary>
    public IReadOnlyCollection<string> Unanswered => _handler.Unmapped;

    public static InventedAzureDevOps Open(string folder)
    {
        var manifest = Read(folder);
        var own = Path.GetFullPath(folder);
        List<FixtureResponse> more = [];
        foreach (var project in manifest?.MoreProjects ?? [])
        {
            var from = Path.GetFullPath(Path.Combine(own, project.From));
            if (Read(from) is { Connection: { } connection } other)
            {
                more.AddRange(FixtureProjects.AnswersOf(from, project, connection, other.Responses));
            }
        }

        if (manifest?.BasedOn is { } under)
        {
            // Its own answers first, as on the desktop: of two that match a request as well, the first is taken.
            var first = manifest;
            folder = Path.Combine(folder, under);
            manifest = Read(folder) is { } rest
                ? rest with
                {
                    Connection = first.Connection ?? rest.Connection,
                    Responses = [.. (first.Responses ?? []).Select(r => r with { File = Path.Combine(own, r.File) }), .. rest.Responses ?? []],
                }
                : null;
        }

        manifest = manifest is null ? null : manifest with { Responses = [.. more, .. manifest.Responses ?? []] };

        return manifest?.Connection is { } saved
            ? new InventedAzureDevOps(folder, manifest, saved)
            : throw new InvalidDataException("The fixtures' manifest has no connection.");
    }

    // A work item as the fixtures have it: with its texts, where it has them.
    private async Task<JsonObject?> FindAsync(int id, CancellationToken cancellationToken) =>
        await FindAsync(_details, id, cancellationToken) ?? await FindAsync(_items, id, cancellationToken);

    private static async Task<JsonObject?> FindAsync(string path, int id, CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(path);
        var all = await JsonNode.ParseAsync(file, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip }, cancellationToken: cancellationToken);
        return all!["value"]!.AsArray().OfType<JsonObject>().FirstOrDefault(i => (int)i["id"]! == id)?.DeepClone().AsObject();
    }

    // An approval as the fixtures have it: among those that wait.
    private async Task<JsonObject?> FindApprovalAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(_waiting);
        var all = await JsonNode.ParseAsync(file, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip }, cancellationToken: cancellationToken);
        return all!["value"]!.AsArray().OfType<JsonObject>().FirstOrDefault(a => Guid.Parse((string)a["id"]!) == id)?.DeepClone().AsObject();
    }

    private async Task<JsonObject?> FindPullRequestAsync(int id, CancellationToken cancellationToken)
    {
        var path = Path.Combine(_pullRequests, $"pr-{id}.json");
        if (!File.Exists(path))
        {
            return null;
        }

        await using var file = File.OpenRead(path);
        return (await JsonNode.ParseAsync(file, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip }, cancellationToken: cancellationToken))!.AsObject();
    }

    private static FixtureManifest? Read(string folder)
    {
        using var file = File.OpenRead(Path.Combine(folder, FixtureManifest.FileName));
        return JsonSerializer.Deserialize(file, FixtureJsonContext.Default.FixtureManifest);
    }

    public void Dispose() => _handler.Dispose();

    /// <summary>The files a folder of fixtures needs, by its manifest's text: what the fixture build unpacks.</summary>
    /// <param name="manifest">The manifest.</param>
    /// <returns>The files, and the folders beside it that it takes answers from, relative to it.</returns>
    public static (IReadOnlyList<string> Files, IReadOnlyList<string> Folders) FilesOf(Stream manifest)
    {
        var read = JsonSerializer.Deserialize(manifest, FixtureJsonContext.Default.FixtureManifest);
        return (
            [FixtureManifest.FileName, .. (read?.Responses ?? []).Select(r => r.File).Distinct()],
            [.. new[] { read?.BasedOn }.OfType<string>(), .. (read?.MoreProjects ?? []).Select(p => p.From)]);
    }

    private sealed class PretendingHandler(InventedAzureDevOps invented, HttpMessageHandler answers) : DelegatingHandler(answers)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            invented._lastToken = request.Headers.Authorization?.Parameter;
            var isIdentityService = request.RequestUri!.Host.StartsWith("vssps.", StringComparison.Ordinal);
            switch (invented.Pretends)
            {
                case Pretend.NoNetwork:
                    throw new HttpRequestException(HttpRequestError.NameResolutionError, "There is no network, pretended.");
                case Pretend.TokenExpired when invented._lastToken == (invented._refused ??= invented._lastToken):
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                case Pretend.NoCodeScope when request.RequestUri.AbsolutePath.Contains("/_apis/git/", StringComparison.Ordinal):
                case Pretend.NoPictures when isIdentityService:
                    return new HttpResponseMessage(HttpStatusCode.Forbidden) { RequestMessage = request };
                case Pretend.NoSearch when request.RequestUri.Host.StartsWith("almsearch.", StringComparison.Ordinal):
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                case Pretend.NoPipelineScope when IsBuild(request.RequestUri) || IsTest(request.RequestUri):
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                case Pretend.NoPipelineAccess when IsBuild(request.RequestUri) || IsTest(request.RequestUri):
                case Pretend.NoTestScope when IsTest(request.RequestUri):
                    return new HttpResponseMessage(HttpStatusCode.Forbidden) { RequestMessage = request };
                case Pretend.NoRepositories when request.RequestUri.AbsolutePath.EndsWith("/_apis/git/repositories", StringComparison.Ordinal):
                case Pretend.NoWiki when request.RequestUri.AbsolutePath.EndsWith("/_apis/wiki/wikis", StringComparison.Ordinal):
                    return Json(request, NoValues);
                case Pretend.NoWikiScope when IsWiki(request.RequestUri):
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                case Pretend.NoWikiAccess when IsWiki(request.RequestUri):
                    return new HttpResponseMessage(HttpStatusCode.Forbidden) { RequestMessage = request };
                case Pretend.OnlyReads when IsWrite(request) || IsRun(request):
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                case Pretend.BreaksWhileSending when IsWrite(request) || await IsRealRunAsync(request, cancellationToken):
                    (await AnswerAsync(request, cancellationToken)).Dispose();
                    throw new HttpRequestException(HttpRequestError.ResponseEnded, "The connection broke, pretended.");
                case Pretend.CommentOvertaken:
                    await invented.Comments.OvertakeAsync(request, again => AnswerAsync(again, cancellationToken), cancellationToken);
                    await invented.WorkItems.OvertakeAsync(request, cancellationToken);
                    break;
                case Pretend.NoRuns when IsBuild(request.RequestUri):
                    return Json(request, NoValues);
                case Pretend.AskedToWait:
                    var wait = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { RequestMessage = request };
                    wait.Headers.RetryAfter = new(TimeSpan.FromMinutes(5));
                    return wait;
                case Pretend.Slow:
                    await Task.Delay(TimeSpan.FromSeconds(12), cancellationToken);
                    break;
                case Pretend.EmptyDay when EmptyAnswer(request.RequestUri) is { } empty:
                    return Json(request, empty);
                case Pretend.LongDay:
                    return await LongAsync(request, cancellationToken);
            }

            return await AnswerAsync(request, cancellationToken);
        }

        private async Task<HttpResponseMessage> AnswerAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            InventedImages.IsNew(request)
                ? await TakeImageAsync(request, cancellationToken)
                : invented.Images.Find(request) is { } image
                ? image
                : InventedComments.IsLike(request)
                ? invented.Comments.TakeLike(request)
                : InventedComments.IsReaction(request)
                ? invented.Comments.TakeReaction(request)
                : InventedComments.IsNew(request)
                ? await invented.Comments.TakeAsync(request, cancellationToken)
                : InventedComments.IsChange(request)
                ? await invented.Comments.ChangeAsync(request, cancellationToken)
                : invented.Comments.Find(request) is { } comment
                ? comment
                : InventedWorkItems.IsChange(request)
                ? await invented.WorkItems.TakeAsync(request, cancellationToken)
                : InventedApprovals.IsAnswer(request)
                ? await invented.Approvals.TakeAsync(request, cancellationToken)
                : InventedPullRequests.IsVote(request)
                ? await invented.PullRequests.TakeAsync(request, cancellationToken)
                : InventedPullRequests.IsChange(request)
                ? await invented.PullRequests.ChangeAsync(request, cancellationToken)
                : InventedTags.IsNew(request)
                ? await invented.Tags.TakeAsync(request, cancellationToken)
                : await invented.PullRequests.WithChangesAsync(request, await invented.Tags.WithMadeAsync(request, await invented.Approvals.WithAnswersAsync(request, await invented.WorkItems.WithChangedAsync(
                    request, await invented.Comments.WithSentAsync(request, await base.SendAsync(request, cancellationToken), cancellationToken), cancellationToken), cancellationToken), cancellationToken), cancellationToken);

        private async Task<HttpResponseMessage> TakeImageAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var answer = InventedImages.IsOnPullRequest(request) ? InventedImages.Answer(request) : await base.SendAsync(request, cancellationToken);
            if (answer.IsSuccessStatusCode)
            {
                await invented.Images.TakeAsync(request, cancellationToken);
            }

            return answer;
        }

        private static bool IsWrite(HttpRequestMessage request) => InventedComments.IsLike(request) || InventedComments.IsReaction(request) || InventedComments.IsNew(request) || InventedComments.IsChange(request) || InventedImages.IsNew(request) || InventedWorkItems.IsChange(request) || InventedApprovals.IsAnswer(request) || InventedPullRequests.IsVote(request) || InventedPullRequests.IsChange(request) || IsStageAgain(request) || InventedTags.IsNew(request);

        // A stage of a run once more: a roll back.
        private static bool IsStageAgain(HttpRequestMessage request) =>
            request.Method == HttpMethod.Patch && request.RequestUri!.AbsolutePath.Contains("/stages/", StringComparison.OrdinalIgnoreCase);

        // A run of a pipeline, or only its check.
        private static bool IsRun(HttpRequestMessage request) =>
            request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath is var path && path.Contains("/_apis/pipelines/", StringComparison.OrdinalIgnoreCase) && path.EndsWith("/runs", StringComparison.OrdinalIgnoreCase);

        private static async Task<bool> IsRealRunAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            IsRun(request) && !(await request.Content!.ReadAsStringAsync(cancellationToken)).Contains("\"previewRun\":true", StringComparison.Ordinal);

        private const string NoValues = """{"count":0,"value":[]}""";

        // A copy of pull request 4817 is 104817, 204817, …: what is read about it is read about the one it copies.
        private const int Copy = 100_000;

        private static readonly System.Text.RegularExpressions.Regex _copies = new(@"(?<=/|%2F|%2f)[1-3]0(\d{4})(?![0-9A-Za-z-])", System.Text.RegularExpressions.RegexOptions.Compiled);

        private static HttpResponseMessage Json(HttpRequestMessage request, string body) =>
            new(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

        private static string? EmptyAnswer(Uri address) =>
            IsBuild(address) || address.AbsolutePath.Contains("/_apis/git/pullrequests", StringComparison.OrdinalIgnoreCase) ? NoValues
            : address.AbsolutePath.EndsWith("/_apis/wit/wiql", StringComparison.OrdinalIgnoreCase) ? """{"queryType":"flat","workItems":[]}"""
            : null;

        private async Task<HttpResponseMessage> LongAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var isList = request.RequestUri!.AbsolutePath.EndsWith("/_apis/git/pullrequests", StringComparison.OrdinalIgnoreCase);
            var asked = request.RequestUri.AbsoluteUri;
            var copied = _copies.Replace(asked, "$1");
            if (copied != asked)
            {
                request.RequestUri = new Uri(copied);
            }

            var response = await AnswerAsync(request, cancellationToken);
            if (!isList || !response.IsSuccessStatusCode)
            {
                return response;
            }

            var list = System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!;
            var all = list["value"]!.AsArray();
            foreach (var pr in all.ToList())
            {
                for (var k = 1; k <= 3; k++)
                {
                    var copy = pr!.DeepClone().AsObject();
                    copy["pullRequestId"] = (int)copy["pullRequestId"]! + (k * Copy);
                    copy.Remove("autoCompleteSetBy");
                    all.Add((System.Text.Json.Nodes.JsonNode)copy);
                }
            }

            list["count"] = all.Count;
            return Json(request, list.ToJsonString());
        }

        private static bool IsBuild(Uri address) =>
            address.AbsolutePath.Contains("/_apis/build/", StringComparison.Ordinal) || address.AbsolutePath.Contains("/_apis/pipelines/", StringComparison.Ordinal);

        private static bool IsWiki(Uri address) =>
            address.AbsolutePath.Contains("/_apis/wiki/", StringComparison.Ordinal) || address.AbsolutePath.EndsWith("/wikisearchresults", StringComparison.Ordinal);

        private static bool IsTest(Uri address) => address.AbsolutePath.Contains("/_apis/test/", StringComparison.Ordinal);
    }
}
