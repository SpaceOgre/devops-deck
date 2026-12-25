using System.Net;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Settings;

/// <summary>
/// The check of the token is kept with the connection's local data (scopes, results and when, never the token), runs once
/// by itself after a new token, and goes with a new token, Clear stored lists and Disconnect.
/// </summary>
public class KeptTokenCheckTests
{
    private const string NewToken = "new-token-9876543210fedcba";

    private const string CheckScopeRead = "Sample%20Project/_apis/test/runs";

    [Test]
    public async Task A_check_is_there_after_a_restart_with_its_time_and_without_the_token()
    {
        using var test = Connected();
        await test.Services.Connection.TokenAccess.CheckAsync();
        await test.Services.Connection.TokenAccess.Saved;
        var sent = test.Handler.Requests.Count;

        var kept = await test.Snapshots.GetAsync(
            "https://dev.azure.com/sample-org/", TokenAccess.CheckKey, TokenAccessJsonContext.Default.KeptCheck);
        var json = System.Text.Json.JsonSerializer.Serialize(kept!.Value, TokenAccessJsonContext.Default.KeptCheck);
        await Assert.That(json).DoesNotContain(SampleJson.Token);
        await Assert.That(json).Contains("\"Refused\"");

        // The same store with nothing in memory, as after a restart, on the next day.
        var connection = test.Services.Connection;
        var restarted = new TokenAccess(() => connection.Primary, test.Snapshots, test.Time);
        await Assert.That(restarted.LastCheck).IsNull();
        await restarted.ReadCheckAsync();

        await Assert.That(restarted.LastCheck!.At).IsEqualTo(test.Time.GetUtcNow());
        await Assert.That(restarted.LastCheck.Project).IsEqualTo("Sample Project");
        await Assert.That(restarted.LastCheck.Results).IsEquivalentTo(connection.TokenAccess.LastCheck!.Results);
        await Assert.That(test.Handler.Requests.Count).IsEqualTo(sent);

        test.Time.Advance(TimeSpan.FromDays(1));
        using var tab = new TokenTabViewModel(test.Services);
        await tab.WhenIdleAsync();
        await Assert.That(tab.CheckedText).Matches(@"^checked 14 Dec \d\d:\d\d$");
        await Assert.That(tab.CheckText).IsEqualTo("Check again");
    }

    [Test]
    [Arguments("clear")]
    [Arguments("disconnect")]
    [Arguments("new token")]
    public Task What_was_checked_goes_with_the_token_and_the_stored_lists(string how) => OneThread.RunAsync(async () =>
    {
        using var test = Connected();
        var connection = test.Services.Connection;
        var current = connection.Primary!;
        await connection.TokenAccess.CheckAsync();

        // The page is open, and reads the stored check as soon as it hears that the one in memory is gone.
        using var tab = new TokenTabViewModel(test.Services);
        await tab.WhenIdleAsync();
        await Assert.That(tab.CheckedText).StartsWith("checked ");

        // Not waited for: a result still being stored must not come back after it was removed.
        await (how switch
        {
            "clear" => connection.ClearCachedDataAsync(),
            "disconnect" => connection.DisconnectAsync(),
            _ => connection.SaveAsync(
                current.Organization, NewToken, current.Project, current.ProjectId, current.Team, current.TeamId, "Test User"),
        });
        await connection.TokenAccess.Saved;
        await tab.WhenIdleAsync();

        await Assert.That(tab.CheckedText).IsEqualTo("not checked yet");
        await Assert.That(connection.TokenAccess.LastCheck).IsNull();
        var kept = await test.Snapshots.GetAsync(current.CacheKey, TokenAccess.CheckKey, TokenAccessJsonContext.Default.KeptCheck);
        await Assert.That(kept?.Value.Results).IsNull();
        await connection.TokenAccess.ReadCheckAsync();
        await Assert.That(connection.TokenAccess.LastCheck).IsNull();
    });

    [Test]
    public async Task Another_project_keeps_the_check_and_says_which_project_it_was_made_in()
    {
        using var test = Connected();
        await test.Services.Connection.TokenAccess.CheckAsync();
        var checkedAt = test.Services.Connection.TokenAccess.LastCheck;
        using var tab = new TokenTabViewModel(test.Services);

        await test.Services.Switcher.SwitchAsync(new ConnectOption(Guid.NewGuid(), "Zeta Project"), new ConnectOption(Guid.NewGuid(), "Zeta Team"), keepProfile: true);
        await tab.WhenIdleAsync();

        await Assert.That(test.Services.Connection.TokenAccess.LastCheck).IsSameReferenceAs(checkedAt);
        await Assert.That(tab.CheckedText).EndsWith(" in Sample Project");
    }

    [Test]
    public async Task A_replaced_token_is_checked_once_by_itself_and_a_press_meanwhile_starts_no_second()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var test = Connected(SampleJson.Organisation().Status(CheckScopeRead, HttpStatusCode.Forbidden).Delay("Sample%20Project/_apis/git/repositories", release.Task));
        using var tab = new TokenTabViewModel(test.Services);
        var asked = test.Services.ReplaceToken.AskAsync();
        var dialog = test.Services.ReplaceToken.Current!;
        dialog.Token = NewToken;
        await dialog.CheckCommand.ExecuteAsync(null);
        await Assert.That(await asked).IsTrue();

        var access = test.Services.Connection.TokenAccess;
        await Assert.That(access.IsChecking).IsTrue();
        await Assert.That(tab.CheckNote).IsEqualTo("Checking…");
        await Assert.That(tab.CheckCommand.CanExecute(null)).IsFalse();
        var second = access.CheckAsync();

        // Leaving Settings does not stop what started by itself.
        tab.StopChecking();
        release.SetResult();
        await tab.WhenIdleAsync();

        await Assert.That(await second).IsSameReferenceAs(access.LastCheck);
        await Assert.That(test.Handler.Requests.Count(r => r.RequestUri!.AbsolutePath.EndsWith("/git/repositories", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(tab.CheckedText).StartsWith("checked ");
        await Assert.That(tab.CheckNote).IsEqualTo(TokenTabViewModel.ReadyNote);
        await Assert.That(test.ReadLog()).DoesNotContain(NewToken);
    }

    [Test]
    public Task Each_line_has_a_word_beside_its_mark_and_approvals_never_get_a_tick() => OneThread.RunAsync(async () =>
    {
        using var test = Connected();
        using var tab = new TokenTabViewModel(test.Services);
        await tab.WhenIdleAsync();
        await Assert.That(tab.Abilities.Select(a => a.Note).Distinct()).IsEquivalentTo(["not checked"]);
        await Assert.That(tab.HasRefused).IsFalse();

        test.Services.Connection.TokenAccess.Track("approve-deployment")!(null);
        await test.Services.Connection.TokenAccess.Saved;

        // What was kept makes the tab read again, which nobody waits for: that read ends before the check.
        await tab.WhenIdleAsync();
        await tab.CheckCommand.ExecuteAsync(null);

        var lines = tab.Abilities.ToDictionary(a => a.Title);
        var approvals = lines["Deploy approvals"];
        await Assert.That((approvals.Note, approvals.IsGood, approvals.IsUnknown)).IsEqualTo(("worked 14 Dec, not certain", false, true));
        var tests = lines["Test results"];
        await Assert.That((tests.Note, tests.IsMissing)).IsEqualTo(("refused", true));
        await Assert.That(tab.HasRefused).IsTrue();
        await Assert.That(tab.Rows.Single(r => r.Name == "Project and Team").IsGood).IsFalse();
    });

    private static TestServices Connected(RouteHandler? handler = null)
    {
        var test = new TestServices(handler ?? SampleJson.Organisation().Status(CheckScopeRead, HttpStatusCode.Forbidden));
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        return test;
    }
}
