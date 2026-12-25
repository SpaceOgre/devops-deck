using System.Net;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Shared.Sync;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>
/// "Replace the token": the new token is checked by itself before the old one is overwritten. Cancelled, refused or
/// another person's, the secret store and the stored lists are as they were. The token shows in no text and no log.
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
            await Assert.That(dialog.OtherPerson).IsNotNull();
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
    public async Task Another_persons_token_says_whose_it_is_and_needs_a_second_press_before_anything_goes()
    {
        using var test = await ConnectedAsync(signedInAs: "Someone Else");
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.OtherPerson!).Contains("Test User's token");
        await Assert.That(dialog.OtherPerson!).Contains("signed in as Someone Else");
        await Assert.That(dialog.PrimaryText).IsEqualTo("Replace it anyway");
        await Assert.That(test.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        await Assert.That(await HasStoredListsAsync(test)).IsTrue();

        // Another token typed: checked again, from the start.
        dialog.Token = NewToken + "2";
        await Assert.That(dialog.OtherPerson).IsNull();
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
            await Assert.That(dialog.OtherPerson!).Contains("Your edits are dropped (Changes to a story, not saved); Cancel keeps them.");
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

    private static async Task<bool> HasStoredListsAsync(TestServices test) =>
        await test.Snapshots.GetAsync(test.Services.Connection.Primary!.CacheKey, "pull-requests", SyncTestJsonContext.Default.ItemList) is not null;
}
