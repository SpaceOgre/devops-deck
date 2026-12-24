using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>The notification service over feeds the test raises by hand: baseline, memory, coalescing, settings, leases.</summary>
public class NotificationServiceTests
{
    private sealed class FakeFeed : INotificationFeed
    {
        public event EventHandler<NotificationCheck>? Checked;

        public bool Disposed { get; private set; }

        public void Raise(params string[] keys) =>
            Checked?.Invoke(this, new NotificationCheck(context => Result(context, keys)));

        public void RaiseFailing() =>
            Checked?.Invoke(this, new NotificationCheck(_ => throw new InvalidOperationException("broken rule")));

        public void Dispose() => Disposed = true;
    }

    // Every key is present; the unseen ones notify, as the slices' rules do.
    private static NotificationResult Result(NotificationContext context, string[] keys) => new(
        keys,
        [.. keys.Where(k => !context.IsSeen(k)).Select(k => new NotificationEvent(
            NotificationKind.ReviewRequested,
            k,
            new ItemRef("pullrequest", k.Split(':')[1]),
            new NotificationText("Review requested by Noor Sample", $"!{k.Split(':')[1]} Secret title · sample-repo"),
            new NotificationText("Review requested", $"!{k.Split(':')[1]} · sample-repo"),
            context.Now))]);

    private sealed class Setup : IDisposable
    {
        public Setup(INotificationMemory? memory = null, bool connected = true, AccessArea? area = null)
        {
            Test = memory is null ? new TestServices() : TestServices.WithMemory(memory);
            if (connected)
            {
                SampleConnection.Seed(Test);
                Test.Services.Connection.LoadSaved();
            }

            Feeds =
            [
                new NotificationFeed(NotificationKind.ReviewRequested, "pullrequests", (_, _, _) => Track(NotificationKind.ReviewRequested)) { Area = area },
                new NotificationFeed(NotificationKind.WorkItemAssigned, "home", (_, _, _) => Track(NotificationKind.WorkItemAssigned)),
            ];
            Service = new NotificationService(Feeds, Test.Services, Navigator);
        }

        public TestServices Test { get; }

        public RecordingNavigator Navigator { get; } = new();

        public IReadOnlyList<NotificationFeed> Feeds { get; }

        public NotificationService Service { get; }

        public List<(NotificationKind Kind, FakeFeed Feed)> Subscriptions { get; } = [];

        public FakeFeed Live(NotificationKind kind) => Subscriptions.Last(s => s.Kind == kind && !s.Feed.Disposed).Feed;

        public List<NotificationToast> Shown => Test.Notifier.Shown;

        public void Settings(bool enabled, bool reviews = true, bool workItems = true, NotificationTextMode text = NotificationTextMode.Titles) =>
            Test.Services.Settings.Update(s => s with
            {
                Notifications = new NotificationSettings(
                    enabled,
                    NotificationKindSettings.Default with { ReviewRequested = reviews, WorkItemAssigned = workItems },
                    text),
            });

        private FakeFeed Track(NotificationKind kind)
        {
            var feed = new FakeFeed();
            Subscriptions.Add((kind, feed));
            return feed;
        }

        public void Dispose()
        {
            Service.Dispose();
            Test.Dispose();
        }
    }

    [Test]
    public async Task With_notifications_off_nothing_is_subscribed_and_no_request_is_made()
    {
        using var setup = new Setup();
        setup.Service.Start();

        await Assert.That(setup.Service.Subscribed).IsEmpty();
        await Assert.That(setup.Subscriptions).IsEmpty();
        await Assert.That(setup.Test.Handler.Requests).IsEmpty();
        await Assert.That(setup.Service.StatusText).IsEqualTo("Off. Nothing is checked for notifications.");
    }

    /// <summary>With one project: the memory of the one left went, so what came meanwhile was never told.</summary>
    [Test]
    public async Task Another_project_starts_silent_and_back_in_the_one_before_only_what_came_meanwhile_is_told()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true, workItems: false);
        setup.Service.Start();
        await RaiseAsync(setup, "review:1", "review:2");

        await SwitchAsync(setup, _another);
        await RaiseAsync(setup, "review:7", "review:8");
        await Assert.That(setup.Shown).IsEmpty();
        await RaiseAsync(setup, "review:7", "review:8", "review:9");
        await Assert.That(setup.Shown.Single().Item!.Value.Id).IsEqualTo("9");
        setup.Shown.Clear();

        setup.Test.Time.Advance(TimeSpan.FromDays(1));
        await SwitchAsync(setup, SampleConnection.ProjectId);
        await RaiseAsync(setup, "review:1", "review:2", "review:3");
        await Assert.That(setup.Shown.Single().Item!.Value.Id).IsEqualTo("3");
        await RaiseAsync(setup, "review:1", "review:2", "review:3");
        await Assert.That(setup.Shown.Count).IsEqualTo(1);
        setup.Shown.Clear();

        // After more than 14 days its memory is no measure any more: silent, as for a new one.
        await SwitchAsync(setup, _another);
        setup.Test.Time.Advance(INotificationMemory.KeepFor + TimeSpan.FromDays(1));
        await SwitchAsync(setup, SampleConnection.ProjectId);
        await RaiseAsync(setup, "review:1", "review:4", "review:5");
        await Assert.That(setup.Shown).IsEmpty();
    }

    /// <summary>With one project: the one left refuses the kind, the one that comes does not.</summary>
    [Test]
    public async Task A_kind_the_project_left_refuses_is_checked_in_the_next_one()
    {
        using var setup = new Setup(area: AccessArea.PullRequests);
        await RefusedInTheFirstAsync(setup);
        var made = setup.Subscriptions.Count;

        await SwitchAsync(setup, _another);

        // One feed, so nothing is asked of the one left on the way.
        await Assert.That(setup.Subscriptions.Count).IsEqualTo(made + 1);
        await Assert.That(setup.Service.Subscribed).IsEquivalentTo([NotificationKind.ReviewRequested]);
        await RaiseAsync(setup, "review:7");
        await RaiseAsync(setup, "review:7", "review:8");
        await Assert.That(setup.Shown.Single().Item!.Value.Id).IsEqualTo("8");
    }

    /// <summary>With one project: back in the one that refuses the kind nothing is checked, and the other's memory stays.</summary>
    [Test]
    public async Task A_kind_the_next_project_refuses_is_not_checked_there_and_the_one_left_keeps_its_memory()
    {
        using var setup = new Setup(area: AccessArea.PullRequests);
        await RefusedInTheFirstAsync(setup);
        await SwitchAsync(setup, _another);
        await RaiseAsync(setup, "review:7");
        var made = setup.Subscriptions.Count;

        await SwitchAsync(setup, SampleConnection.ProjectId);
        await Assert.That(setup.Service.Subscribed).IsEmpty();
        await Assert.That(setup.Subscriptions.Count).IsEqualTo(made);

        await SwitchAsync(setup, _another);
        await RaiseAsync(setup, "review:7", "review:8");
        await Assert.That(setup.Shown.Single().Item!.Value.Id).IsEqualTo("8");
    }

    private static async Task RefusedInTheFirstAsync(Setup setup)
    {
        setup.Settings(enabled: true, workItems: false);
        setup.Service.Start();
        setup.Test.Services.Settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused([AccessArea.PullRequests], setup.Test.Time.GetUtcNow()) });
        await setup.Service.WhenIdleAsync();
        await Assert.That(setup.Service.Subscribed).IsEmpty();
    }

    /// <summary>The settings have the new project and the app closed before the memory did, or the token was gone at the start.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_change_of_project_the_service_did_not_see_is_not_checked_against_the_other_ones_memory(bool withoutToken)
    {
        using var setup = new Setup();
        setup.Settings(enabled: true, workItems: false);
        if (withoutToken)
        {
            await setup.Test.Snapshots.RecordNotificationsAsync(setup.Test.Services.Connection.Primary!.CacheKey, "review-requested", ["review:1"], setup.Test.Time.GetUtcNow());
            setup.Test.Secrets.Delete("pat/sample-org");
            var saved = setup.Test.Services.Settings.Current;
            using var next = TestServices.WithMemory(setup.Test.Snapshots);
            next.Services.Settings.Save(saved);
            await Assert.That(next.Services.Connection.LoadSaved()).IsFalse();
            FakeFeed? feed = null;
            using var service = new NotificationService([new NotificationFeed(NotificationKind.ReviewRequested, "pullrequests", (_, _, _) => feed = new FakeFeed())], next.Services, new RecordingNavigator());
            service.Start();
            await next.Services.Connection.SaveAsync(
                setup.Test.Services.Connection.Primary!.Organization, SampleJson.Token, "Another Project", _another, "Its Team", SampleConnection.TeamId, "Test User");
            feed!.Raise("review:7", "review:8");
            await service.WhenIdleAsync();
            await Assert.That(next.Notifier.Shown).IsEmpty();
        }
        else
        {
            setup.Service.Start();
            await RaiseAsync(setup, "review:1");
            setup.Service.Dispose();
            await SwitchAsync(setup, _another);
            FakeFeed? feed = null;
            using var service = new NotificationService([new NotificationFeed(NotificationKind.ReviewRequested, "pullrequests", (_, _, _) => feed = new FakeFeed())], setup.Test.Services, setup.Navigator);
            service.Start();
            feed!.Raise("review:7", "review:8");
            await service.WhenIdleAsync();
            await Assert.That(setup.Shown).IsEmpty();
        }
    }

    private static readonly Guid _another = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000109");

    private static async Task RaiseAsync(Setup setup, params string[] keys)
    {
        setup.Live(NotificationKind.ReviewRequested).Raise(keys);
        await setup.Service.WhenIdleAsync();
    }

    private static async Task SwitchAsync(Setup setup, Guid project) =>
        await Assert.That(await setup.Test.Services.Switcher.SwitchAsync(
            new ConnectOption(project, project == _another ? "Another Project" : "Sample Project"), new ConnectOption(SampleConnection.TeamId, "Its Team"), keepProfile: false)).IsTrue();

    [Test]
    public async Task The_first_check_is_a_silent_baseline_and_only_what_is_new_after_it_notifies()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true);
        setup.Service.Start();
        await Assert.That(setup.Service.Subscribed).IsEquivalentTo([NotificationKind.ReviewRequested, NotificationKind.WorkItemAssigned]);

        var feed = setup.Live(NotificationKind.ReviewRequested);
        feed.Raise("review:4821", "review:4822");
        await setup.Service.WhenIdleAsync();
        await Assert.That(setup.Shown).IsEmpty();

        feed.Raise("review:4821", "review:4822", "review:4823");
        await setup.Service.WhenIdleAsync();
        feed.Raise("review:4821", "review:4823");
        await setup.Service.WhenIdleAsync();

        var shown = setup.Shown.Single();
        await Assert.That(shown.Key).IsEqualTo("review:4823");
        await Assert.That(shown.Title).IsEqualTo("Review requested by Noor Sample");
        await Assert.That(shown.Body).IsEqualTo("!4823 Secret title · sample-repo");
        await Assert.That(shown.Item!.ToString()).IsEqualTo("pullrequest:4823");
        await Assert.That(shown.Connection).IsEqualTo(setup.Test.Services.Connection.Primary!.CacheKey);
        await Assert.That(shown.ExpiresAt).IsEqualTo(setup.Test.Time.GetUtcNow() + NotificationService.Expiry);
    }

    [Test]
    public async Task A_pause_notes_what_arrives_without_notifying_so_nothing_floods_when_it_ends()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true);
        setup.Service.Start();
        var feed = setup.Live(NotificationKind.ReviewRequested);
        feed.Raise("review:4821");

        setup.Service.Pause();
        feed.Raise("review:4821", "review:4822");
        await setup.Service.WhenIdleAsync();
        await Assert.That(setup.Shown).IsEmpty();

        setup.Test.Time.Advance(NotificationService.PauseLength);
        await Assert.That(setup.Service.PausedUntil).IsNull();
        feed.Raise("review:4821", "review:4822", "review:4823");
        await setup.Service.WhenIdleAsync();

        await Assert.That(setup.Shown.Select(t => t.Key)).IsEquivalentTo(["review:4823"]);
    }

    [Test]
    public async Task Ids_only_shows_the_other_text()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true, text: NotificationTextMode.IdsOnly);
        setup.Service.Start();
        var feed = setup.Live(NotificationKind.ReviewRequested);
        feed.Raise();
        feed.Raise("review:4821");
        await setup.Service.WhenIdleAsync();

        await Assert.That(setup.Shown.Single().Title).IsEqualTo("Review requested");
        await Assert.That(setup.Shown.Single().Body).IsEqualTo("!4821 · sample-repo");
    }

    [Test]
    public async Task More_than_three_at_once_become_one_summary_that_opens_the_page()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true);
        setup.Service.Start();
        var feed = setup.Live(NotificationKind.ReviewRequested);
        feed.Raise();
        feed.Raise("review:1", "review:2", "review:3");
        feed.Raise("review:1", "review:2", "review:3", "review:4", "review:5", "review:6", "review:7");
        await setup.Service.WhenIdleAsync();

        await Assert.That(setup.Shown).Count().IsEqualTo(4);
        var summary = setup.Shown[^1];
        await Assert.That(summary.Count).IsEqualTo(4);
        await Assert.That(summary.Item).IsNull();
        await Assert.That(summary.PageKey).IsEqualTo("pullrequests");
        await Assert.That(summary.Key).IsEqualTo("review-requested:summary");
        await Assert.That(summary.Body).IsEqualTo("Open DevOpsDeck to see them.");

        await Assert.That(setup.Service.Open(summary)).IsTrue();
        await Assert.That(setup.Navigator.CurrentPageKey).IsEqualTo("pullrequests");
    }

    [Test]
    public async Task A_failed_check_notifies_nothing_and_sets_no_baseline()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true);
        setup.Service.Start();
        var feed = setup.Live(NotificationKind.ReviewRequested);

        feed.RaiseFailing();
        await setup.Service.WhenIdleAsync();
        var connection = setup.Test.Services.Connection.Primary!.CacheKey;
        await Assert.That((await setup.Test.Snapshots.GetNotificationsAsync(connection, "review-requested")).HasBaseline).IsFalse();

        // The next good value is the baseline, so nothing shows.
        feed.Raise("review:4821");
        await setup.Service.WhenIdleAsync();
        await Assert.That(setup.Shown).IsEmpty();
    }

    [Test]
    public async Task Nothing_is_notified_twice_across_a_restart()
    {
        using var folder = new TempFolder();
        var path = folder.File("snapshots.db");
        using (var store = SqliteSnapshotStore.Open(path))
        using (var first = new Setup(store))
        {
            first.Settings(enabled: true);
            first.Service.Start();
            var feed = first.Live(NotificationKind.ReviewRequested);
            feed.Raise();
            feed.Raise("review:4821");
            await first.Service.WhenIdleAsync();
            await Assert.That(first.Shown).Count().IsEqualTo(1);
        }

        using var reopened = SqliteSnapshotStore.Open(path);
        using var second = new Setup(reopened);
        second.Settings(enabled: true);
        second.Service.Start();
        second.Live(NotificationKind.ReviewRequested).Raise("review:4821");
        await second.Service.WhenIdleAsync();

        await Assert.That(second.Shown).IsEmpty();
    }

    [Test]
    public async Task A_kind_turned_off_releases_its_feed_and_on_again_sets_a_new_baseline()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true);
        setup.Service.Start();
        var feed = setup.Live(NotificationKind.ReviewRequested);
        feed.Raise("review:1");
        await setup.Service.WhenIdleAsync();

        setup.Settings(enabled: true, reviews: false);
        await Assert.That(feed.Disposed).IsTrue();
        await Assert.That(setup.Service.Subscribed).IsEquivalentTo([NotificationKind.WorkItemAssigned]);

        setup.Settings(enabled: true);
        var again = setup.Live(NotificationKind.ReviewRequested);
        again.Raise("review:1", "review:2");
        await setup.Service.WhenIdleAsync();
        await Assert.That(setup.Shown).IsEmpty();

        // A value of the released feed arriving late is ignored.
        feed.Raise("review:1", "review:2", "review:3");
        await setup.Service.WhenIdleAsync();
        await Assert.That(setup.Shown).IsEmpty();
    }

    [Test]
    public async Task The_master_switch_off_releases_every_feed()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true);
        setup.Service.Start();

        setup.Settings(enabled: false);

        await Assert.That(setup.Service.Subscribed).IsEmpty();
        await Assert.That(setup.Subscriptions.All(s => s.Feed.Disposed)).IsTrue();
    }

    [Test]
    public async Task Clear_cached_data_drops_the_memory_and_the_next_check_is_a_baseline()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true);
        setup.Service.Start();
        var feed = setup.Live(NotificationKind.ReviewRequested);
        feed.Raise("review:1");
        await setup.Service.WhenIdleAsync();

        await setup.Test.Services.Connection.ClearCachedDataAsync();

        await Assert.That(feed.Disposed).IsTrue();
        var fresh = setup.Live(NotificationKind.ReviewRequested);
        fresh.Raise("review:1", "review:2");
        await setup.Service.WhenIdleAsync();
        await Assert.That(setup.Shown).IsEmpty();
    }

    [Test]
    public async Task Not_connected_means_no_feed_until_a_connection()
    {
        using var setup = new Setup(connected: false);
        setup.Settings(enabled: true);
        setup.Service.Start();

        await Assert.That(setup.Service.Subscribed).IsEmpty();
        await Assert.That(setup.Service.StatusText).IsEqualTo("Not connected: nothing is checked until you connect.");
    }

    [Test]
    public async Task A_click_opens_the_item_beside_and_nothing_for_a_test_or_another_connection()
    {
        using var setup = new Setup();
        setup.Service.Start();
        var connection = setup.Test.Services.Connection.Primary!.CacheKey;
        var toast = new NotificationToast(
            NotificationKind.WorkItemAssigned, "workitem:4150", "Assigned to you", "Task 4150", new ItemRef("workitem", "4150"), null, connection, 1, DateTimeOffset.MaxValue);

        setup.Service.Open(toast);
        await Assert.That(setup.Navigator.OpenedBeside.Select(i => i.ToString())).IsEquivalentTo(["workitem:4150"]);

        await Assert.That(setup.Service.Open(toast with { Connection = "https://dev.azure.com/other-org/" })).IsFalse();
        await Assert.That(setup.Service.Open(toast with { IsTest = true })).IsFalse();
        await Assert.That(setup.Navigator.OpenedBeside).Count().IsEqualTo(1);
    }

    [Test]
    public async Task A_test_notification_goes_to_the_notifier_in_the_chosen_text()
    {
        using var setup = new Setup();
        setup.Settings(enabled: false, text: NotificationTextMode.IdsOnly);
        setup.Service.Start();

        var status = setup.Service.SendTest();

        await Assert.That(status.ShowsNative).IsFalse();
        var shown = setup.Shown.Single();
        await Assert.That(shown.IsTest).IsTrue();
        await Assert.That(shown.Body).IsEqualTo("!1234 · sample-repository");
    }
    [Test]
    public async Task Nothing_is_registered_until_notifications_are_turned_on()
    {
        using var setup = new Setup();
        setup.Service.Start();
        await Assert.That(setup.Test.Registrar.Registrations).IsEqualTo(0);

        setup.Settings(enabled: true);
        await Assert.That(setup.Test.Registrar.Registrations).IsEqualTo(1);
        await Assert.That(setup.Test.Notifier.Refreshes).IsGreaterThanOrEqualTo(1);

        // Turning it off clears what was shown and keeps the registration.
        setup.Settings(enabled: false);
        await Assert.That(setup.Test.Notifier.Clears).IsEqualTo(1);
        await Assert.That(setup.Test.Registrar.Unregistrations).IsEqualTo(0);
    }

    [Test]
    public async Task A_start_with_notifications_on_registers_again()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true);
        setup.Service.Start();

        await Assert.That(setup.Test.Registrar.Registrations).IsEqualTo(1);
    }

    [Test]
    public async Task Another_instance_shows_nothing_and_says_so()
    {
        using var setup = new Setup();
        setup.Test.Registrar.Next = RegistrationOutcome.OtherInstance;
        setup.Settings(enabled: true);
        setup.Service.Start();
        var feed = setup.Live(NotificationKind.ReviewRequested);
        feed.Raise("review:1");
        await setup.Service.WhenIdleAsync();
        feed.Raise("review:1", "review:2");
        await setup.Service.WhenIdleAsync();

        await Assert.That(setup.Shown).IsEmpty();
        await Assert.That(setup.Service.StatusText).IsEqualTo(NotificationService.OtherInstanceText);
        await Assert.That(setup.Service.SendTest().Text).IsEqualTo(NotificationService.OtherInstanceText);
        await Assert.That(setup.Shown).IsEmpty();

        // Once the other instance is gone, the next one is shown.
        setup.Test.Registrar.Next = RegistrationOutcome.Unchanged;
        feed.Raise("review:1", "review:2", "review:3");
        await setup.Service.WhenIdleAsync();
        await Assert.That(setup.Shown.Single().Key).IsEqualTo("review:3");
    }

    [Test]
    public async Task Removing_the_registration_turns_notifications_off_and_unregisters()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true);
        setup.Service.Start();

        var removed = setup.Service.RemoveRegistration();

        await Assert.That(removed).IsNotEmpty();
        await Assert.That(setup.Test.Registrar.Unregistrations).IsEqualTo(1);
        await Assert.That(setup.Test.Services.Settings.Current.NotificationOptions.Enabled).IsFalse();
        await Assert.That(setup.Service.Subscribed).IsEmpty();
    }

    [Test]
    public async Task Disconnecting_clears_what_was_shown()
    {
        using var setup = new Setup();
        setup.Settings(enabled: true);
        setup.Service.Start();
        var clears = setup.Test.Notifier.Clears;

        await setup.Test.Services.Connection.DisconnectAsync();

        await Assert.That(setup.Test.Notifier.Clears).IsEqualTo(clears + 1);
    }

    [Test]
    public async Task A_click_opens_its_item_or_its_kinds_page_and_a_test_opens_nothing()
    {
        using var setup = new Setup();
        setup.Service.Start();

        setup.Service.Open(new NotificationActivation(NotificationKind.WorkItemAssigned, new ItemRef("workitem", "4150")));
        await Assert.That(setup.Navigator.OpenedBeside.Select(i => i.ToString())).IsEquivalentTo(["workitem:4150"]);

        await Assert.That(setup.Service.Open(new NotificationActivation(NotificationKind.ReviewRequested, null))).IsTrue();
        await Assert.That(setup.Navigator.CurrentPageKey).IsEqualTo("pullrequests");

        await Assert.That(setup.Service.Open(new NotificationActivation(null, null))).IsFalse();
        await Assert.That(setup.Navigator.OpenedBeside).Count().IsEqualTo(1);
    }
}
