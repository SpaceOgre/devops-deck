using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>
/// What the app keeps of writes (<see cref="TokenAccess"/>, told by the action pipeline): only a success that proves the
/// scope or a 403 on the write, nothing but the scope, the kind of action and when, and gone with a new token, a
/// disconnect or Clear stored lists.
/// </summary>
public class TokenWritesTests
{
    private static readonly string[] _twoScopes = ["Code", "Work Items"];
    private static readonly Uri _address = new("https://dev.azure.com/sample-org/Sample%20Project/_apis/x?api-version=7.1");

    private static TestServices Connected()
    {
        var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        return test;
    }

    private static async Task RunAsync(TestServices test, string name, Exception? error = null, string? scopeKey = null)
    {
        var action = ActionRequest.ForWrite(
            "Do it?", "It is done.", new WriteRequest("PUT", _address, "{}"), "subject", "Do it",
            _ => error is null ? Task.CompletedTask : Task.FromException(error)) with
        { Name = name, ScopeKey = scopeKey };
        var run = test.Services.Actions.RunAsync(action);
        test.Services.Actions.Confirm();
        await run;
        await test.Services.Connection.TokenAccess.Saved;
    }

    private static AdoApiException Refusal(string path = "PUT Sample%20Project/_apis/x") =>
        new(AdoErrorKind.Forbidden, "Refused.", HttpStatusCode.Forbidden, path);

    private static async Task<IReadOnlyList<TokenWrite>> KeptAsync(TestServices test) =>
        await test.Services.Connection.TokenAccess.ReadWritesAsync();

    [Test]
    public async Task A_vote_that_worked_is_kept_as_the_scope_what_and_when()
    {
        using var test = Connected();

        await RunAsync(test, "approve");

        var kept = (await KeptAsync(test)).Single();
        await Assert.That(kept).IsEqualTo(new TokenWrite(SampleConnection.ProjectId.ToString("D"), "Code", "you voted", false, test.Time.GetUtcNow()));
    }

    [Test]
    public async Task A_403_on_the_write_is_kept_as_refused_and_a_later_success_replaces_it()
    {
        using var test = Connected();

        await RunAsync(test, "rerun-failed", Refusal());
        await Assert.That((await KeptAsync(test)).Single().Refused).IsTrue();

        await RunAsync(test, "cancel-run");
        var kept = (await KeptAsync(test)).Single();
        await Assert.That((kept.Scope, kept.Refused, kept.What)).IsEqualTo(("Build", false, "you cancelled a run"));
    }

    [Test]
    public async Task Each_scope_keeps_its_own()
    {
        using var test = Connected();

        await RunAsync(test, "approve");
        await RunAsync(test, "assign-to-me");

        await Assert.That((await KeptAsync(test)).Select(w => w.Scope)).IsEquivalentTo(_twoScopes);
    }

    [Test]
    public async Task A_name_both_a_pull_request_and_a_work_item_use_goes_by_its_scope_key()
    {
        using var test = Connected();

        await RunAsync(test, "add-tag");
        await Assert.That((await KeptAsync(test)).Single().Scope).IsEqualTo("Code");

        await RunAsync(test, "add-tag", scopeKey: ChangeWorkItemTags.ScopeKey);
        await Assert.That((await KeptAsync(test)).Select(w => w.Scope)).IsEquivalentTo(_twoScopes);
    }

    [Test]
    public async Task Nothing_is_kept_for_what_proves_nothing()
    {
        using var test = Connected();

        // A comment is allowed by other scopes too; a 403 on a read is not the write; a 401 is about the
        // token; other failures say nothing; an unknown name writes nothing.
        await RunAsync(test, "reply");
        await RunAsync(test, "approve", Refusal("GET Sample%20Project/_apis/git/pullrequests/1"));
        await RunAsync(test, "approve", new AdoApiException(AdoErrorKind.Unauthorized, "No.", HttpStatusCode.Unauthorized, "PUT x"));
        await RunAsync(test, "approve", new AdoApiException(AdoErrorKind.Server, "No.", HttpStatusCode.InternalServerError, "PUT x"));
        await RunAsync(test, "disconnect-nothing");

        await Assert.That(await KeptAsync(test)).IsEmpty();
    }

    [Test]
    public async Task An_answered_approval_is_kept_as_worked_and_says_that_another_scope_allows_it_too()
    {
        using var test = Connected();
        using var viewModel = new DevOpsDeck.App.Features.Settings.TokenTabViewModel(test.Services);
        var ability = viewModel.Abilities.Single(a => a.Title == "Deploy approvals");
        await Assert.That(ability.IsGood).IsFalse();

        await RunAsync(test, "approve-deployment");
        await viewModel.WhenIdleAsync();

        var row = viewModel.Rows.Single(r => r.Name == "Pipeline Resources");
        await Assert.That(row.Result).IsEqualTo("Worked");
        await Assert.That(row.Detail).Contains("Build (Read & execute) allows it too");

        // Never a plain tick: another scope could have allowed it.
        await Assert.That(ability.IsGood).IsFalse();
        await Assert.That(ability.Note).IsEqualTo("worked 14 Dec, not certain");
    }

    [Test]
    public async Task A_cancelled_dialog_keeps_nothing()
    {
        using var test = Connected();
        var run = test.Services.Actions.RunAsync(ActionRequest.ForWrite(
            "Do it?", "It is done.", new WriteRequest("PUT", _address, "{}"), "subject", "Do it", _ => Task.CompletedTask) with
        { Name = "approve" });
        test.Services.Actions.Cancel();
        await run;

        await Assert.That(await KeptAsync(test)).IsEmpty();
    }

    [Test]
    public async Task One_refusal_leaves_what_worked_and_is_told_beside_it()
    {
        using var test = Connected();
        using var viewModel = new DevOpsDeck.App.Features.Settings.TokenTabViewModel(test.Services);

        await RunAsync(test, "approve");
        await viewModel.WhenIdleAsync();
        var code = viewModel.Rows.Single(r => r.Name == "Code");
        await Assert.That((code.Result, code.Detail)).IsEqualTo(("Read and write", "you voted 14 Dec"));

        await RunAsync(test, "approve", Refusal());
        await viewModel.WhenIdleAsync();
        await Assert.That((code.Result, code.Detail)).IsEqualTo(("Read and write", "you voted 14 Dec; one write refused 14 Dec"));
        await Assert.That(code.IsGood).IsTrue();
    }

    [Test]
    public async Task Any_later_success_ends_a_refusal_also_one_that_proves_nothing()
    {
        using var test = Connected();

        await RunAsync(test, "approve", Refusal());
        await RunAsync(test, "approve-deployment", Refusal());
        await Assert.That((await KeptAsync(test)).Count).IsEqualTo(2);

        await RunAsync(test, "reply");
        await RunAsync(test, "approve-deployment");
        var approval = (await KeptAsync(test)).Single();
        await Assert.That((approval.Scope, approval.Refused, approval.IsUncertain)).IsEqualTo(("Pipeline Resources", false, true));

        // What worked before stays.
        await RunAsync(test, "approve");
        await RunAsync(test, "approve", Refusal());
        await RunAsync(test, "reply");
        await Assert.That((await KeptAsync(test)).Single(w => w.Scope == "Code").Refused).IsFalse();
    }

    [Test]
    public async Task A_refusal_after_part_of_the_write_was_accepted_is_not_kept()
    {
        using var test = Connected();

        await RunAsync(test, "create-story", new ActionFailedException("Created but not placed.", Refusal()) { PartWay = true });
        await Assert.That(await KeptAsync(test)).IsEmpty();

        await RunAsync(test, "create-story", new ActionFailedException("Nothing was created.", Refusal()));
        await Assert.That((await KeptAsync(test)).Single().Refused).IsTrue();
    }

    [Test]
    public async Task Each_project_keeps_its_own()
    {
        using var test = Connected();
        await RunAsync(test, "approve");

        await test.Services.Connection.SaveAsync(
            test.Services.Connection.Primary!.Organization, null, "Other Project", Guid.Parse("0a1b2c3d-0000-4000-8000-000000000109"), "Other Team", Guid.NewGuid(), "Test User");
        await Assert.That(await KeptAsync(test)).IsEmpty();
        await RunAsync(test, "approve", Refusal());
        await Assert.That((await KeptAsync(test)).Single().Refused).IsTrue();

        await SaveAsync(test, string.Empty);
        await Assert.That((await KeptAsync(test)).Single().Refused).IsFalse();
    }

    [Test]
    public async Task A_store_that_fails_keeps_nothing_from_disconnect_a_new_token_or_the_check()
    {
        var store = new FailingStore();
        using var test = TestServices.WithStore(SampleJson.Organisation(), inner => store.Over(inner));
        SampleConnection.Seed(test);
        var connection = test.Services.Connection;
        connection.LoadSaved();
        store.Fails = true;

        await RunAsync(test, "approve");
        await Assert.That(test.Services.Actions.LastResult!.Succeeded).IsTrue();
        await Assert.That(await KeptAsync(test)).IsEmpty();
        await Assert.That(await connection.TokenAccess.CheckAsync()).IsNotNull();

        await SaveAsync(test, "another-test-token");
        await Assert.That(test.Secrets.Read("pat/sample-org")).IsEqualTo("another-test-token");
        await Assert.That(connection.State).IsEqualTo(ConnectionState.Connected);

        var disconnecting = test.Services.Actions.RunAsync(DevOpsDeck.App.Features.Settings.Disconnect.Create(connection, connection.Primary!));
        test.Services.Actions.Confirm();
        await disconnecting;
        await Assert.That(test.Secrets.Read("pat/sample-org")).IsNull();
        await Assert.That(connection.Primary).IsNull();
        await Assert.That(test.Services.Settings.Current.Connection).IsNull();
        await Assert.That(test.Services.Actions.LastResult!.Message).Contains("the token is deleted, but the stored lists could not be deleted");
    }

    [Test]
    public async Task One_failed_save_does_not_fail_the_next_or_clear_cached_data()
    {
        var store = new FailingStore();
        using var test = TestServices.WithStore(SampleJson.Organisation(), inner => store.Over(inner));
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        store.Fails = true;
        await RunAsync(test, "approve");
        store.Fails = false;

        await RunAsync(test, "assign-to-me");
        await Assert.That((await KeptAsync(test)).Single().Scope).IsEqualTo("Work Items");

        await test.Services.Connection.ClearCachedDataAsync();
        await Assert.That(await KeptAsync(test)).IsEmpty();
    }

    [Test]
    [Arguments("disconnect")]
    [Arguments("clear")]
    [Arguments("new-token")]
    public async Task It_goes_with_the_connections_data_and_with_a_new_token(string how)
    {
        using var test = Connected();
        var connection = test.Services.Connection;
        var key = connection.Primary!.CacheKey;
        await RunAsync(test, "approve");

        switch (how)
        {
            case "disconnect":
                await connection.DisconnectAsync();
                break;
            case "clear":
                await connection.ClearCachedDataAsync();
                break;
            default:
                await SaveAsync(test, "another-test-token");
                break;
        }

        var kept = await test.Snapshots.GetAsync(key, TokenAccess.SourceKey, _keptType);
        await Assert.That(kept?.Value.Writes ?? []).IsEmpty();
    }

    [Test]
    public async Task Saving_the_same_token_again_keeps_it()
    {
        using var test = Connected();
        await RunAsync(test, "approve");

        await SaveAsync(test, SampleJson.Token);
        await SaveAsync(test, string.Empty);

        await Assert.That((await KeptAsync(test)).Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_write_that_ends_after_the_token_changed_is_dropped()
    {
        using var test = Connected();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var action = ActionRequest.ForWrite(
            "Do it?", "It is done.", new WriteRequest("PUT", _address, "{}"), "subject", "Do it",
            _ =>
            {
                sending.SetResult();
                return release.Task;
            }) with
        { Name = "approve" };
        var run = test.Services.Actions.RunAsync(action);
        test.Services.Actions.Confirm();

        // Without a UI thread the pipeline may still be on its way to the send.
        await sending.Task;
        await SaveAsync(test, "another-test-token");
        release.SetResult();
        await run;
        await test.Services.Connection.TokenAccess.Saved;

        await Assert.That(await KeptAsync(test)).IsEmpty();
    }

    /// <summary>A store that fails as a full disk or a locked database does, while told to.</summary>
    private sealed class FailingStore : ISnapshotStore
    {
        private ISnapshotStore _inner = null!;

        public bool Fails { get; set; }

        public FailingStore Over(ISnapshotStore inner)
        {
            _inner = inner;
            return this;
        }

        public Task<Snapshot<T>?> GetAsync<T>(string connection, string sourceKey, JsonTypeInfo<T> type, CancellationToken cancellationToken = default) =>
            Fails ? Task.FromException<Snapshot<T>?>(new IOException("disk")) : _inner.GetAsync(connection, sourceKey, type, cancellationToken);

        public Task SetAsync<T>(string connection, string sourceKey, T value, DateTimeOffset fetchedAt, JsonTypeInfo<T> type, CancellationToken cancellationToken = default) =>
            Fails ? Task.FromException(new IOException("disk")) : _inner.SetAsync(connection, sourceKey, value, fetchedAt, type, cancellationToken);

        public Task DeleteConnectionAsync(string connection, CancellationToken cancellationToken = default) =>
            Fails ? Task.FromException(new IOException("disk")) : _inner.DeleteConnectionAsync(connection, cancellationToken);

        public Task DeleteProjectAsync(ProjectKey project, CancellationToken cancellationToken = default) =>
            Fails ? Task.FromException(new IOException("disk")) : _inner.DeleteProjectAsync(project, cancellationToken);
    }

    private static readonly JsonTypeInfo<TokenWrites> _keptType =
        new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }.GetTypeInfo<TokenWrites>();

    private static Task<string?> SaveAsync(TestServices test, string token) => test.Services.Connection.SaveAsync(
        test.Services.Connection.Primary!.Organization, token, "Sample Project", SampleConnection.ProjectId,
        "Sample Project Team", SampleConnection.TeamId, "Test User");
}
