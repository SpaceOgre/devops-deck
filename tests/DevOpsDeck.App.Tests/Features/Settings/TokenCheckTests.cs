using System.Net;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Settings;

/// <summary>
/// "Check the token" (<see cref="TokenAccess.CheckAsync"/>) and Settings › Connection: each result, the addresses it sends to
/// pass the unchanged token rule, nothing is sent without the button, and neither the token nor an address is logged.
/// </summary>
public class TokenCheckTests
{
    private const string Project = "Sample%20Project";
    private const string Descriptor = "aad.VGVzdC1Vc2Vy";

    private const string Repositories = $"{Project}/_apis/git/repositories";
    private const string Builds = $"{Project}/_apis/build/builds";
    private const string TeamSettings = $"{Project}/Sample%20Project%20Team/_apis/work/teamsettings";
    private const string Members = "_apis/projects/0a1b2c3d-0000-4000-8000-000000000101/teams/0a1b2c3d-0000-4000-8000-000000000202/members";
    private const string Identities = "_apis/identities";
    private const string Avatar = $"_apis/graph/Subjects/{Descriptor}/avatars";
    private const string TestRuns = $"{Project}/_apis/test/runs";
    private const string Wiki = $"{Project}/_apis/wiki/wikis";

    private const string VariableGroups = $"{Project}/_apis/distributedtask/variablegroups";

    private const string EmptyList = """{ "count": 0, "value": [] }""";

    private static RouteHandler AllWork() => SampleJson.Organisation()
        .Json(Repositories, EmptyList)
        .Json(Builds, EmptyList)
        .Json(TeamSettings, "{}")
        .Json(Members, EmptyList)
        .Json(Identities, EmptyList)
        .Json(Avatar, """{ "value": "iVBORw0KGgo=" }""")
        .Json(TestRuns, EmptyList)
        .Json(Wiki, EmptyList)
        .Json(VariableGroups, EmptyList);

    private static TestServices Connected(RouteHandler handler)
    {
        var test = new TestServices(handler);
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        return test;
    }

    private static async Task<TokenCheck> CheckAsync(TestServices test) => (await test.Services.Connection.TokenAccess.CheckAsync())!;

    [Test]
    public async Task With_every_read_working_each_scope_says_what_was_seen()
    {
        using var test = Connected(AllWork());

        var check = await CheckAsync(test);

        foreach (var scope in new[] { TokenScopes.Code, TokenScopes.Build, TokenScopes.WorkItems, TokenScopes.Identity, TokenScopes.Graph, TokenScopes.TestManagement, TokenScopes.Wiki, TokenScopes.VariableGroups })
        {
            await Assert.That(check.For(scope).Seen).IsEqualTo(ScopeSeen.Works);
        }

        await Assert.That(check.For(TokenScopes.ProjectAndTeam).Seen).IsEqualTo(ScopeSeen.NotCertain);
        await Assert.That(check.For(TokenScopes.PipelineResources).Seen).IsEqualTo(ScopeSeen.NotChecked);
        await Assert.That(check.Results.Count).IsEqualTo(TokenScopes.All.Count);
        await Assert.That(check.TokenProblem).IsNull();
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.Unauthorized)]
    public async Task A_refusal_is_the_scope_or_the_permission_while_the_token_is_accepted(HttpStatusCode status)
    {
        using var test = Connected(AllWork().Status(TestRuns, status));

        var check = await CheckAsync(test);

        await Assert.That(check.For(TokenScopes.TestManagement).Seen).IsEqualTo(ScopeSeen.Refused);
        await Assert.That(check.For(TokenScopes.Code).Seen).IsEqualTo(ScopeSeen.Works);
    }

    [Test]
    [Arguments(HttpStatusCode.InternalServerError)]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.NotFound)]
    [Arguments(HttpStatusCode.NonAuthoritativeInformation)]
    public async Task Anything_else_is_could_not_check_never_refused(HttpStatusCode status)
    {
        using var test = Connected(AllWork().Status(Wiki, status));

        var result = (await CheckAsync(test)).For(TokenScopes.Wiki);

        await Assert.That(result.Seen).IsEqualTo(ScopeSeen.CouldNotCheck);
        await Assert.That(result.Why).IsNotNull();
    }

    [Test]
    public async Task No_answer_is_could_not_check()
    {
        using var test = Connected(AllWork().Throw(Builds, new HttpRequestException("offline")));

        var result = (await CheckAsync(test)).For(TokenScopes.Build);

        await Assert.That(result.Seen).IsEqualTo(ScopeSeen.CouldNotCheck);
        await Assert.That(result.Why).IsEqualTo("No answer from Azure DevOps.");
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.NonAuthoritativeInformation)]
    public async Task A_token_that_is_not_accepted_checks_no_scope(HttpStatusCode status)
    {
        var handler = AllWork().Status("_apis/connectionData", status);
        using var test = Connected(handler);

        var check = await CheckAsync(test);

        await Assert.That(check.TokenProblem).Contains("did not accept the token");
        await Assert.That(check.Results.Select(r => r.Seen).Distinct()).IsEquivalentTo(new[] { ScopeSeen.CouldNotCheck });
        await Assert.That(handler.Requests.Count).IsEqualTo(1);
        await Assert.That(check.IsTokenRejected).IsTrue();
    }

    [Test]
    public async Task Every_request_goes_where_the_token_may_go_and_only_reads()
    {
        var handler = AllWork();
        using var test = Connected(handler);

        await CheckAsync(test);

        var organisation = test.Services.Connection.Primary!.Organization;
        foreach (var request in handler.Requests)
        {
            var uri = request.RequestUri!;
            var allowed = organisation.Owns(uri) || organisation.IsGraphAvatar(uri) || organisation.IsIdentitiesRead(uri);
            await Assert.That(allowed).IsTrue().Because(uri.AbsolutePath);
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        }

        // Who am I, then one request for each scope but Pipeline Resources.
        // One each, but for tag messages and for editing the wiki or a variable group: no read tells those scopes from the narrower ones.
        await Assert.That(handler.Requests.Count).IsEqualTo(TokenScopes.All.Count - 3);
        await Assert.That(handler.Requests.Single(r => r.RequestUri!.AbsolutePath.EndsWith("/builds", StringComparison.Ordinal)).RequestUri!.Query)
            .Contains("$top=1&");
        await Assert.That(handler.Requests.Single(r => r.RequestUri!.AbsolutePath.EndsWith("/test/runs", StringComparison.Ordinal)).RequestUri!.Query)
            .Contains("$top=1&");
    }

    [Test]
    public async Task Nothing_is_sent_until_the_button_is_pressed()
    {
        var handler = AllWork();
        using var test = Connected(handler);
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        viewModel.SelectTab("token");
        await viewModel.Connection.Token.WhenIdleAsync();

        await Assert.That(handler.Requests.Count).IsEqualTo(0);
        await Assert.That(viewModel.Connection.Token.Rows.Single(r => r.Name == "Code").Result).IsEqualTo("Not tried");
        await Assert.That(viewModel.Connection.Token.CheckedText).IsEqualTo("not checked yet");

        await viewModel.Connection.Token.CheckCommand.ExecuteAsync(null);

        await Assert.That(handler.Requests.Count).IsGreaterThan(0);
        await Assert.That(viewModel.Connection.Token.CheckedText).StartsWith("checked ");
    }

    [Test]
    public async Task The_rows_say_read_works_and_what_was_not_tested()
    {
        using var test = Connected(AllWork().Status(TestRuns, HttpStatusCode.Forbidden));
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(viewModel.StartAction(TokenTabViewModel.CheckActionName)).IsTrue();
        await viewModel.WhenLoadedAsync();

        var rows = viewModel.Connection.Token.Rows.ToDictionary(r => r.Name);
        await Assert.That((rows["Code"].Result, rows["Code"].Detail)).IsEqualTo(("Read works", "write not tested"));
        await Assert.That((rows["Build"].Result, rows["Build"].Detail)).IsEqualTo(("Read works", "execute not tested"));
        await Assert.That(rows["Project and Team"].Result).IsEqualTo("Not certain");
        await Assert.That(rows["Pipeline Resources"].Result).IsEqualTo("Not checked");
        await Assert.That(rows["Test Management"].Result).IsEqualTo("Refused");
        await Assert.That(rows["Wiki"].Result).IsEqualTo("Works");
        await Assert.That(viewModel.IsConnectionTab).IsTrue();
    }

    [Test]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(null)]
    public async Task After_a_throttled_read_or_no_answer_nothing_more_is_sent_and_nothing_is_retried(HttpStatusCode? status)
    {
        var handler = status is { } code ? AllWork().Status(Builds, code) : AllWork().Throw(Builds, new HttpRequestException("offline"));
        using var test = Connected(handler);

        var check = await CheckAsync(test);

        // Who am I, Code, and Build once.
        await Assert.That(handler.Requests.Count).IsEqualTo(3);
        await Assert.That(check.For(TokenScopes.Code).Seen).IsEqualTo(ScopeSeen.Works);
        await Assert.That(check.For(TokenScopes.PipelineResources).Seen).IsEqualTo(ScopeSeen.NotChecked);
        foreach (var scope in TokenScopes.All.Where(s => s != TokenScopes.Code && s != TokenScopes.PipelineResources))
        {
            await Assert.That(check.For(scope).Seen).IsEqualTo(ScopeSeen.CouldNotCheck);
        }
    }

    [Test]
    [Arguments("disconnect")]
    [Arguments("hidden")]
    [Arguments("dispose")]
    public async Task Leaving_stops_the_check_before_its_next_read(string how)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = AllWork().Delay(Repositories, release.Task);
        using var test = Connected(handler);
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());
        viewModel.StartAction(TokenTabViewModel.CheckActionName);
        await Wait.UntilAsync(() => handler.Requests.Count >= 2);

        // Pressed again while it runs: nothing new starts.
        await Assert.That(viewModel.StartAction(TokenTabViewModel.CheckActionName)).IsTrue();

        switch (how)
        {
            case "disconnect":
                await test.Services.Connection.DisconnectAsync();
                break;
            case "hidden":
                viewModel.OnHidden();
                break;
            default:
                viewModel.Connection.Token.Dispose();
                break;
        }

        release.SetResult();
        await viewModel.WhenLoadedAsync();

        await Assert.That(handler.Requests.Count).IsEqualTo(2);
        await Assert.That(test.Services.Connection.TokenAccess.LastCheck).IsNull();
        await Assert.That(viewModel.Connection.Token.CheckNote).IsEqualTo(TokenTabViewModel.ReadyNote);
    }

    [Test]
    public async Task A_check_newer_than_what_was_kept_wins_and_keeps_the_date_as_detail()
    {
        var early = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        var late = early.AddDays(1);
        TokenWrite Kept(TokenScope scope, bool refused) => new("p", scope.Scope, "you voted", refused, early);
        TokenCheck Checked(DateTimeOffset at, ScopeSeen seen, bool rejected = false) =>
            new(at, [.. TokenScopes.All.Select(s => new ScopeResult(s, seen))], null, rejected);
        (string Result, string Detail, TokenResultTone Tone) Shown(TokenScope scope, TokenCheck? check, params TokenWrite[] writes)
        {
            var row = new TokenScopeRow(scope);
            row.Show(check, writes, at => at.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture));
            return (row.Result, row.Detail, row.Tone);
        }

        var code = TokenScopes.Code;
        await Assert.That(Shown(code, null, Kept(code, true))).IsEqualTo(("Refused", "write refused 14 Dec", TokenResultTone.Bad));
        await Assert.That(Shown(code, Checked(early.AddDays(-1), ScopeSeen.Works), Kept(code, true)))
            .IsEqualTo(("Refused", "read works; write refused 14 Dec", TokenResultTone.Bad));
        await Assert.That(Shown(code, Checked(late, ScopeSeen.Works), Kept(code, true)))
            .IsEqualTo(("Read works", "write refused 14 Dec", TokenResultTone.Good));
        await Assert.That(Shown(TokenScopes.PipelineResources, Checked(late, ScopeSeen.NotChecked), Kept(TokenScopes.PipelineResources, true)))
            .IsEqualTo(("Not checked", "use refused 14 Dec", TokenResultTone.Neutral));

        await Assert.That(Shown(code, Checked(late, ScopeSeen.Refused), Kept(code, false)))
            .IsEqualTo(("Refused", "you voted 14 Dec", TokenResultTone.Bad));

        // The token itself is not accepted: no green mark. No answer says nothing about it.
        await Assert.That(Shown(code, Checked(late, ScopeSeen.CouldNotCheck, rejected: true), Kept(code, false)))
            .IsEqualTo(("Could not check", "you voted 14 Dec", TokenResultTone.Neutral));
        await Assert.That(Shown(code, Checked(late, ScopeSeen.CouldNotCheck), Kept(code, false)))
            .IsEqualTo(("Read and write", "you voted 14 Dec", TokenResultTone.Good));
    }

    [Test]
    public async Task The_tokens_page_is_on_the_organisations_own_address_and_opens_in_the_browser()
    {
        using var test = Connected(AllWork());
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await viewModel.Connection.Token.OpenTokensCommand.ExecuteAsync(null);

        var opened = test.Launcher.Opened.Single();
        await Assert.That(opened.AbsoluteUri).IsEqualTo("https://dev.azure.com/sample-org/_usersSettings/tokens");
        await Assert.That(test.Services.Connection.Primary!.Organization.Owns(opened)).IsTrue();
    }

    [Test]
    public async Task The_log_holds_no_token_no_address_and_no_query()
    {
        using var test = Connected(AllWork()
            .Status(TestRuns, HttpStatusCode.Forbidden)
            .Status(Wiki, HttpStatusCode.InternalServerError)
            .Status(Identities, HttpStatusCode.Unauthorized));

        await CheckAsync(test);

        var log = test.ReadLog();
        await Assert.That(log).DoesNotContain(SampleJson.Token);
        await Assert.That(log).DoesNotContain("Basic ");
        await Assert.That(log).DoesNotContain("https://");
        await Assert.That(log).DoesNotContain("$top");
        await Assert.That(log).DoesNotContain("identityIds=0a1b");
    }

    [Test]
    public async Task A_new_connection_or_cleared_cache_forgets_the_check()
    {
        using var test = Connected(AllWork());
        var access = test.Services.Connection.TokenAccess;
        await CheckAsync(test);
        await Assert.That(access.LastCheck).IsNotNull();

        await test.Services.Connection.ClearCachedDataAsync();

        await Assert.That(access.LastCheck).IsNull();
    }
}
