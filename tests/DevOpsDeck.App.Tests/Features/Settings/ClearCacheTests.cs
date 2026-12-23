using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Shared.Sync;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Settings;

/// <summary>
/// <see cref="ClearCache"/>: the dialog says what goes and what stays; confirmed, the connection's sources stop before
/// its snapshots and pictures are deleted (a refresh in flight writes nothing back), other connections and the token,
/// connection and settings stay, and the connection is put in place again so the pages load afresh.
/// </summary>
public class ClearCacheTests
{
    private const string Other = "https://dev.azure.com/unrelated-org/";

    [Test]
    public async Task The_dialog_says_what_goes_and_what_stays()
    {
        using var test = Connected();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        var cancelled = viewModel.Connection.ClearCacheAsync();
        var pending = test.Services.Actions.Pending!;

        await Assert.That(pending.Title).IsEqualTo("Clear the stored lists of sample-org?");
        await Assert.That(pending.IsDestructive).IsFalse();
        await Assert.That(pending.ConfirmText).IsEqualTo("Clear stored lists");
        await Assert.That(pending.Consequence).Contains("profile pictures are deleted from this computer");
        await Assert.That(pending.Consequence).Contains("The token, the connection and your settings stay.");
        await Assert.That(pending.Details).IsEqualTo(
            "Deleted from this computer:\nstored lists of sample-org\nprofile pictures of sample-org\nwrites seen with the token on sample-org\nfiles written for Send to Claude\n\n"
            + "Kept: token pat/sample-org, connection sample-org · Sample Project · Sample Project Team, settings\n\n"
            + "Nothing is sent to Azure DevOps; the pages read everything again.");
        var before = test.Services.Connection.Current;
        test.Services.Actions.Cancel();
        await cancelled;
        await Assert.That(test.Services.Connection.Current).IsSameReferenceAs(before);
    }

    [Test]
    public async Task Confirmed_it_deletes_this_connections_cache_and_keeps_the_rest()
    {
        using var test = Connected();
        var before = test.Services.Connection.Current!;
        var key = before.CacheKey;
        var now = test.Time.GetUtcNow();
        await test.Snapshots.SetAsync(key, "pull-requests", new ItemList([]), now, SyncTestJsonContext.Default.ItemList);
        await test.Snapshots.SetAsync(Other, "pull-requests", new ItemList([]), now, SyncTestJsonContext.Default.ItemList);
        await test.Snapshots.SetAvatarAsync(key, "someone", [1, 2, 3], now, now.AddDays(-7), 1024);
        await test.Snapshots.SetAvatarAsync(Other, "someone", [1, 2, 3], now, now.AddDays(-7), 1024);
        var settingsBefore = test.Services.Settings.Current;
        var changed = 0;
        test.Services.Connection.Changed += (_, _) => changed++;
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(viewModel.StartAction(ClearCache.ActionName)).IsTrue();
        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message)
            .IsEqualTo("Cleared the stored lists of sample-org. Loading them again from Azure DevOps.");
        await Assert.That(await test.Snapshots.CountAsync(key)).IsEqualTo(0);
        await Assert.That(await test.Snapshots.CountAvatarsAsync(key)).IsEqualTo(0);
        await Assert.That(await test.Snapshots.CountAsync(Other)).IsEqualTo(1);
        await Assert.That(await test.Snapshots.CountAvatarsAsync(Other)).IsEqualTo(1);

        // The token, the saved connection and the settings stay; the connection is a new one on the same organisation.
        await Assert.That(test.Secrets.Read("pat/sample-org")).IsEqualTo(SampleJson.Token);
        await Assert.That(test.Services.Settings.Current).IsEqualTo(settingsBefore);
        var after = test.Services.Connection.Current!;
        await Assert.That(after).IsNotSameReferenceAs(before);
        await Assert.That(after.CacheKey).IsEqualTo(key);
        await Assert.That(after.Project).IsEqualTo(before.Project);
        await Assert.That(after.Team).IsEqualTo(before.Team);
        await Assert.That(changed).IsEqualTo(1);
        await Assert.That(viewModel.Connection.IsConnected).IsTrue();
    }

    [Test]
    public async Task It_stops_the_sources_first_so_a_refresh_in_flight_writes_nothing_back()
    {
        using var test = Connected();
        var key = test.Services.Connection.Current!.CacheKey;
        var fetchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var source = test.Sync.Create(new SyncSourceOptions("items", TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5)), key,
            SyncTestJsonContext.Default.ItemList, async _ =>
            {
                fetchStarted.TrySetResult();
                await release.Task;
                return new ItemList([new Item("late", "written after the clear")]);
            });
        source.Start();
        await fetchStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var clearing = test.Services.Connection.ClearCachedDataAsync(test.Avatars.ClearAsync);
        release.SetResult();
        await clearing.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.That(await test.Snapshots.CountAsync(key)).IsEqualTo(0);
        await Assert.That(source.Value).IsNull();
        await Assert.That(test.Sync.RunningCount).IsEqualTo(0);
    }

    [Test]
    public async Task Not_connected_it_is_not_offered()
    {
        using var test = new TestServices();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(ClearCache.Check(test.Services.Connection).CanRun).IsFalse();
        await Assert.That(viewModel.Connection.ClearCacheCommand.CanExecute(null)).IsFalse();
        await Assert.That(viewModel.StartAction(ClearCache.ActionName)).IsFalse();
    }

    private static TestServices Connected()
    {
        var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        return test;
    }
}
