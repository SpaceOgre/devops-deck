using System.Net;
using System.Text;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Shared.Sync;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>
/// "Replace the token": the new token is checked by itself before the old one is overwritten. Cancelled, refused, another
/// person's or blind to another project, the secret store and the stored lists are as they were until a second press.
/// The token shows in no text and no log.
/// </summary>
public class ReplaceTokenTests
{
    private const string Key = "pat/sample-org";
    private const string NewToken = "new-token-9876543210fedcba";

    [Test]
    public async Task A_new_token_of_the_same_person_is_checked_and_then_replaces_the_old_one()
    {
        using var test = await ConnectedAsync();
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = $" {NewToken} ";

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(await asked).IsTrue();
        await Assert.That(test.Services.ReplaceToken.IsOpen).IsFalse();
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(NewToken);
        await Assert.That(dialog.Token).IsEmpty();
        await Assert.That(await HasStoredListsAsync(test)).IsTrue();
        await Assert.That(test.Services.Connection.Primary!.Team).IsEqualTo("Sample Project Team");
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("The token is replaced.");
        await test.Services.Connection.TokenAccess.Started;

        // Nothing is written: the check's wiki search is a read sent as a POST.
        await Assert.That(test.Handler.Requests.All(r => r.Method == HttpMethod.Get || r.RequestUri!.AbsolutePath.EndsWith("/wikisearchresults", StringComparison.Ordinal))).IsTrue();
        await Assert.That(test.ReadLog()).DoesNotContain(NewToken);
    }

    [Test]
    [Arguments("before")]
    [Arguments("checking")]
    [Arguments("other person")]
    public async Task Cancel_touches_neither_the_token_nor_the_stored_lists(string when)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = SampleJson.Organisation();
        if (when == "checking")
        {
            handler.Delay("_apis/connectionData", release.Task);
        }

        using var test = await ConnectedAsync(handler, signedInAs: when == "other person" ? "Someone Else" : "Test User");
        var before = test.Services.Connection.Primary;
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;
        var check = when == "before" ? Task.CompletedTask : dialog.CheckCommand.ExecuteAsync(null);
        if (when == "other person")
        {
            await check;
            await Assert.That(dialog.Notice).IsNotNull();
        }

        dialog.Cancel();
        release.SetResult();
        await check;

        await Assert.That(await asked).IsFalse();
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        await Assert.That(await HasStoredListsAsync(test)).IsTrue();
        await Assert.That(test.Services.Connection.Primary).IsSameReferenceAs(before);
        await Assert.That(dialog.Token).IsEmpty();
    }

    [Test]
    [Arguments("_apis/connectionData", HttpStatusCode.Unauthorized)]
    [Arguments("_apis/projects", HttpStatusCode.Forbidden)]
    public async Task A_token_that_is_not_accepted_leaves_the_old_one_in_use(string path, HttpStatusCode status)
    {
        using var test = await ConnectedAsync(SampleJson.Organisation().Status(path, status));
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.Error!).EndsWith("The old token is still in use.");
        await Assert.That(dialog.Error!).DoesNotContain(NewToken);
        await Assert.That(asked.IsCompleted).IsFalse();
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        await Assert.That(await HasStoredListsAsync(test)).IsTrue();
        await Assert.That(test.ReadLog()).DoesNotContain(NewToken);
        dialog.Cancel();
    }

    [Test]
    public async Task A_token_that_cannot_see_the_project_is_not_used()
    {
        using var test = await ConnectedAsync(SampleJson.Organisation().Json("_apis/projects", """{ "count": 0, "value": [] }"""));
        _ = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.Error).IsEqualTo("This token cannot see Sample Project. The old token is still in use.");
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        dialog.Cancel();
    }

    [Test]
    public async Task Both_requests_are_on_their_way_before_either_is_answered()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = SampleJson.Organisation().Delay("_apis/connectionData", release.Task).Delay("_apis/projects", release.Task);
        using var test = await ConnectedAsync(handler);
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;

        var check = dialog.CheckCommand.ExecuteAsync(null);

        await Wait.UntilAsync(() => handler.Requests.Count == 2, "both requests are sent");
        await Assert.That(handler.Requests.Select(r => r.RequestUri!.AbsolutePath)).IsEquivalentTo(["/sample-org/_apis/connectionData", "/sample-org/_apis/projects"]);
        await Assert.That(check.IsCompleted).IsFalse();
        release.SetResult();
        await check;
        await Assert.That(await asked).IsTrue();
    }

    [Test]
    [Arguments("_apis/connectionData")]
    [Arguments("_apis/projects")]
    public async Task A_refused_token_says_the_same_whichever_answer_comes_first_and_stops_the_other(string held)
    {
        // The held request is never answered: the check ends only if it is stopped.
        var handler = SampleJson.Organisation()
            .Status("_apis/connectionData", HttpStatusCode.Unauthorized)
            .Status("_apis/projects", HttpStatusCode.Unauthorized)
            .Delay(held, new TaskCompletionSource().Task);
        using var test = await ConnectedAsync(handler);
        _ = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;

        var check = dialog.CheckCommand.ExecuteAsync(null);

        await Wait.UntilAsync(() => check.IsCompleted, "the held request is stopped");
        await check;
        await Assert.That(dialog.Error).IsEqualTo(
            "Azure DevOps did not accept the token: it is wrong, expired or revoked. Create a new one and try again. The old token is still in use.");
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        dialog.Cancel();
    }

    [Test]
    public async Task Cancel_stops_both_requests()
    {
        var never = new TaskCompletionSource().Task;
        var handler = SampleJson.Organisation().Delay("_apis/connectionData", never).Delay("_apis/projects", never);
        using var test = await ConnectedAsync(handler);
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;
        var check = dialog.CheckCommand.ExecuteAsync(null);
        await Wait.UntilAsync(() => handler.Requests.Count == 2, "both requests are sent");

        dialog.Cancel();

        await Wait.UntilAsync(() => check.IsCompleted, "both requests are stopped");
        await check;
        await Assert.That(await asked).IsFalse();
        await Assert.That(dialog.Error).IsNull();
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        await Assert.That(test.ReadLog()).Contains("cancelled.");
    }

    [Test]
    [Arguments("Billing", null, "This token cannot see Billing. Its lists will not load until a token can.")]
    [Arguments("Billing", "Payroll", "This token cannot see Billing and Payroll. Their lists will not load until a token can.")]
    public async Task A_token_that_cannot_see_another_project_says_which_and_needs_a_second_press(string first, string? second, string notice)
    {
        using var test = await ConnectedAsync();
        Add(test, first);
        if (second is not null)
        {
            Add(test, second);
        }

        var projects = test.Services.Connection.Projects.Count;
        var typed = new Draft(true);
        test.Services.Drafts.Add(typed);
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.Notice).IsEqualTo(notice);
        await Assert.That(dialog.Error).IsNull();
        await Assert.That(dialog.PrimaryText).IsEqualTo("Replace it anyway");
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(await asked).IsTrue();
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(NewToken);
        await Assert.That(test.Services.Connection.Projects.Count).IsEqualTo(projects);
        // The same person: nothing is thrown away.
        await Assert.That(await HasStoredListsAsync(test)).IsTrue();
        await Assert.That(typed.Unsent).IsNotNull();
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("The token is replaced.");
    }

    [Test]
    public async Task A_token_that_cannot_see_the_first_project_is_refused_whatever_else_it_misses()
    {
        using var test = await ConnectedAsync(SampleJson.Organisation().Json("_apis/projects", """{ "count": 0, "value": [] }"""));
        Add(test, "Billing");
        _ = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.Error).IsEqualTo("This token cannot see Sample Project. The old token is still in use.");
        await Assert.That(dialog.Notice).IsNull();
        await Assert.That(dialog.PrimaryText).IsEqualTo("Check and replace");
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        dialog.Cancel();
    }

    [Test]
    public async Task Another_persons_token_and_a_missing_project_are_one_notice_and_one_second_press()
    {
        using var test = await ConnectedAsync(signedInAs: "Someone Else");
        Add(test, "Billing");
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.Notice!).Contains("Test User's token");
        await Assert.That(dialog.Notice!).EndsWith("This token cannot see Billing. Its lists will not load until a token can.");
        dialog.Token = NewToken + "2";
        await Assert.That(dialog.Notice).IsNull();
        await dialog.CheckCommand.ExecuteAsync(null);
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(await asked).IsTrue();
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(NewToken + "2");
        await Assert.That(await HasStoredListsAsync(test)).IsFalse();
    }

    [Test]
    [Arguments("in order")]
    [Arguments("a project missing")]
    [Arguments("another person")]
    [Arguments("refused")]
    public async Task A_token_changed_while_it_is_checked_is_not_saved_and_the_next_press_checks_the_new_one(string answer)
    {
        const string Other = NewToken + "2";
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = SampleJson.Organisation().Delay("_apis/connectionData", release.Task).Delay("_apis/projects", release.Task);
        if (answer == "refused")
        {
            handler.Status("_apis/connectionData", HttpStatusCode.Unauthorized);
        }

        using var test = await ConnectedAsync(handler, signedInAs: answer == "another person" ? "Someone Else" : "Test User");
        if (answer == "a project missing")
        {
            Add(test, "Billing");
        }

        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;
        var check = dialog.CheckCommand.ExecuteAsync(null);
        await Wait.UntilAsync(() => handler.Requests.Count == 2, "both requests are sent");

        dialog.Token = Other;
        release.SetResult();
        await check;

        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        await Assert.That(asked.IsCompleted).IsFalse();
        await Assert.That(dialog.Notice).IsNull();
        await Assert.That(dialog.Error).IsNull();
        await Assert.That(dialog.PrimaryText).IsEqualTo("Check and replace");
        await Assert.That(dialog.Token).IsEqualTo(Other);

        await dialog.CheckCommand.ExecuteAsync(null);
        await test.Services.Connection.TokenAccess.Started;

        // Two new requests, with the new token.
        var again = handler.Requests.Skip(2).Take(2).ToList();
        await Assert.That(again.Select(r => r.RequestUri!.AbsolutePath)).IsEquivalentTo(["/sample-org/_apis/connectionData", "/sample-org/_apis/projects"]);
        await Assert.That(again.Select(r => r.Headers.Authorization!.Parameter!).Distinct())
            .IsEquivalentTo([Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + Other))]);
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(answer == "in order" ? Other : SampleJson.Token);
        await Assert.That(dialog.Notice is not null).IsEqualTo(answer is "a project missing" or "another person");
        await Assert.That(test.ReadLog()).Contains("token changed.");
        dialog.Cancel();
    }

    [Test]
    public async Task The_log_has_one_line_for_each_press_with_times_and_no_name()
    {
        using var test = await ConnectedAsync(signedInAs: "Someone Else");
        Add(test, "Billing");
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;
        await dialog.CheckCommand.ExecuteAsync(null);
        await dialog.CheckCommand.ExecuteAsync(null);
        await asked;
        await test.Services.Connection.TokenAccess.Started;

        var log = test.ReadLog();
        var lines = log.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l.Contains("Replace the token", StringComparison.Ordinal)).Select(l => l.TrimEnd()).ToList();

        await Assert.That(lines.Count).IsEqualTo(2);
        await Assert.That(lines[0]).Matches(@"connection: Replace the token: connectionData \d+ ms, projects \d+ ms, asked to confirm\.$");
        await Assert.That(lines[1]).Matches(@"connection: Replace the token: save \d+ ms, replaced\.$");
        foreach (var name in (string[])["Billing", "Sample Project", "sample-org", "Test User", "Someone Else", NewToken])
        {
            await Assert.That(string.Join('\n', lines)).DoesNotContain(name);
        }

        await Assert.That(log).DoesNotContain(NewToken);
    }

    [Test]
    public async Task Another_persons_token_says_whose_it_is_and_needs_a_second_press_before_anything_goes()
    {
        using var test = await ConnectedAsync(signedInAs: "Someone Else");
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.Notice!).Contains("Test User's token");
        await Assert.That(dialog.Notice!).Contains("signed in as Someone Else");
        await Assert.That(dialog.PrimaryText).IsEqualTo("Replace it anyway");
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        await Assert.That(await HasStoredListsAsync(test)).IsTrue();

        // Another token typed: checked again, from the start.
        dialog.Token = NewToken + "2";
        await Assert.That(dialog.Notice).IsNull();
        await Assert.That(dialog.PrimaryText).IsEqualTo("Check and replace");
        await dialog.CheckCommand.ExecuteAsync(null);
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(await asked).IsTrue();
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(NewToken + "2");
        await Assert.That(await HasStoredListsAsync(test)).IsFalse();
        await Assert.That(test.Services.Connection.SignedInAs).IsEqualTo("Test User");
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("The token is replaced. You are signed in as Test User.");
    }

    [Test]
    [Arguments("Someone Else", true)]
    [Arguments("Test User", false)]
    public async Task What_a_person_typed_and_did_not_send_goes_only_with_another_persons_token(string signedInAs, bool goes)
    {
        using var test = await ConnectedAsync(signedInAs: signedInAs);
        var (typed, plan) = (new Draft(true), new Draft(false));
        test.Services.Drafts.Add(typed);
        test.Services.Drafts.Add(plan);
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;
        await dialog.CheckCommand.ExecuteAsync(null);
        if (goes)
        {
            await Assert.That(dialog.Notice!).Contains("Your edits are dropped (Changes to a story, not saved); Cancel keeps them.");
            await Assert.That(typed.Unsent).IsNotNull();
            await dialog.CheckCommand.ExecuteAsync(null);
        }

        await Assert.That(await asked).IsTrue();
        await Assert.That(typed.Unsent is null).IsEqualTo(goes);
        await Assert.That(plan.Unsent).IsNotNull();
    }

    private sealed class Draft(bool isPersonal) : IUnsentDraft
    {
        public string? Unsent { get; private set; } = "Changes to a story, not saved";

        public string Noun => "edits";

        public string? PageKey => null;

        public string? ShowAction => null;

        public bool IsPersonal => isPersonal;

        public bool BelongsTo(Uri organization, Guid projectId, Guid teamId) => true;

        public void Discard() => Unsent = null;

        public string? PlannedFor(ActiveConnection project, int workItemId) => null;

        public void Remove(ActiveConnection project, int workItemId)
        {
        }
    }

    [Test]
    public async Task The_guide_names_what_to_tick_and_opens_the_users_own_tokens_page_only_when_pressed()
    {
        using var test = await ConnectedAsync();
        _ = test.Services.ReplaceToken.AskAsync();
        var guide = test.Services.ReplaceToken.Current!.Guide;

        await Assert.That(guide.Needed.Concat(guide.Optional)).IsEquivalentTo(TokenScopes.All);
        await Assert.That(guide.OptionalText).IsEqualTo("9 more are optional: what they give you");
        await Assert.That(test.Launcher.Opened).IsEmpty();

        await guide.CreateInBrowserCommand.ExecuteAsync(null);

        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).IsEqualTo("https://dev.azure.com/sample-org/_usersSettings/tokens");
        await Assert.That(test.Handler.Requests).IsEmpty();
        test.Services.ReplaceToken.Close();
    }

    private static async Task<TestServices> ConnectedAsync(RouteHandler? handler = null, string signedInAs = "Test User")
    {
        var test = new TestServices(handler ?? SampleJson.Organisation());
        SampleConnection.Seed(test, signedInAs: signedInAs);
        test.Services.Connection.LoadSaved();
        await test.Snapshots.SetAsync(
            test.Services.Connection.Primary!.CacheKey, "pull-requests", new ItemList([]), test.Time.GetUtcNow(), SyncTestJsonContext.Default.ItemList);
        return test;
    }

    private static void Add(TestServices test, string project) =>
        test.Services.Connection.AddProject(SavedProject.Create(project, Guid.NewGuid(), project + " Team", Guid.NewGuid(), ProjectFollow.Everything, null));

    private static async Task<bool> HasStoredListsAsync(TestServices test) =>
        await test.Snapshots.GetAsync(test.Services.Connection.Primary!.CacheKey, "pull-requests", SyncTestJsonContext.Default.ItemList) is not null;
}
