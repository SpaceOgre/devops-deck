using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Notifications;

/// <summary>What was already notified, per connection and kind: in snapshots.db and in memory, alike.</summary>
public class NotificationMemoryTests
{
    private const string Org = "https://dev.azure.com/sample-org/";
    private const string OtherOrg = "https://dev.azure.com/other-org/";
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    private static INotificationMemory Create(string kind) =>
        kind == "sqlite" ? SqliteSnapshotStore.InMemory() : new InMemoryNotificationMemory();

    [Test]
    [Arguments("sqlite")]
    [Arguments("memory")]
    public async Task A_first_record_sets_the_baseline_and_keeps_the_keys(string store)
    {
        var memory = Create(store);
        try
        {
            await Assert.That((await memory.GetNotificationsAsync(Org, "review-requested")).HasBaseline).IsFalse();

            await memory.RecordNotificationsAsync(Org, "review-requested", ["review:1", "review:2"], _now);

            var state = await memory.GetNotificationsAsync(Org, "review-requested");
            await Assert.That(state.HasBaseline).IsTrue();
            await Assert.That(state.Seen).IsEquivalentTo(["review:1", "review:2"]);
            await Assert.That((await memory.GetNotificationsAsync(Org, "work-item-assigned")).HasBaseline).IsFalse();
            await Assert.That((await memory.GetNotificationsAsync(OtherOrg, "review-requested")).HasBaseline).IsFalse();

            // An empty first check still sets the baseline: nothing existed, so what comes next is news.
            await memory.RecordNotificationsAsync(Org, "work-item-assigned", [], _now);
            await Assert.That((await memory.GetNotificationsAsync(Org, "work-item-assigned")).HasBaseline).IsTrue();
        }
        finally
        {
            (memory as IDisposable)?.Dispose();
        }
    }

    [Test]
    [Arguments("sqlite", true)]
    [Arguments("sqlite", false)]
    [Arguments("memory", true)]
    [Arguments("memory", false)]
    public async Task Another_first_project_takes_its_own_memory_along_and_the_one_before_keeps_its_own(string store, bool keepsBefore)
    {
        const string Kind = "review-requested";
        var memory = Create(store);
        var (before, after, third) = (Project(1), Project(2), Project(3));
        try
        {
            await memory.RecordNotificationsAsync(Org, Kind, ["review:1"], _now);
            await memory.RecordNotificationsAsync(after.ToString(), Kind, ["review:2"], _now);
            await memory.RecordNotificationsAsync(third.ToString(), Kind, ["review:3"], _now);

            await memory.ChangeFirstProjectAsync(before, after, keepsBefore);

            await Assert.That((await memory.GetNotificationsAsync(Org, Kind)).Seen).IsEquivalentTo(["review:2"]);
            await Assert.That((await memory.GetNotificationsAsync(after.ToString(), Kind)).HasBaseline).IsFalse();
            await Assert.That((await memory.GetNotificationsAsync(before.ToString(), Kind)).Seen).IsEquivalentTo(keepsBefore ? ["review:1"] : Array.Empty<string>());
            await Assert.That((await memory.GetNotificationsAsync(third.ToString(), Kind)).Seen).IsEquivalentTo(["review:3"]);

            // A project that remembered nothing starts without a baseline: its first check is silent.
            await memory.ChangeFirstProjectAsync(after, Project(4), keepsBefore: false);
            await Assert.That((await memory.GetNotificationsAsync(Org, Kind)).HasBaseline).IsFalse();
        }
        finally
        {
            (memory as IDisposable)?.Dispose();
        }
    }

    [Test]
    public async Task Deleting_a_project_or_its_organisation_deletes_what_was_notified_of_it()
    {
        const string Kind = "review-requested";
        using var store = SqliteSnapshotStore.InMemory();
        var other = new ProjectKey(OtherOrg, Project(1).ProjectId);
        foreach (var key in new[] { Org, Project(1).ToString(), Project(2).ToString(), other.ToString() })
        {
            await store.RecordNotificationsAsync(key, Kind, ["review:1"], _now);
        }

        await store.DeleteProjectAsync(Project(1));
        await Assert.That((await store.GetNotificationsAsync(Project(1).ToString(), Kind)).HasBaseline).IsFalse();
        await Assert.That((await store.GetNotificationsAsync(Org, Kind)).HasBaseline).IsTrue();
        await Assert.That((await store.GetNotificationsAsync(Project(2).ToString(), Kind)).HasBaseline).IsTrue();

        await store.DeleteConnectionAsync(Org);
        await Assert.That((await store.GetNotificationsAsync(Org, Kind)).HasBaseline).IsFalse();
        await Assert.That((await store.GetNotificationsAsync(Project(2).ToString(), Kind)).HasBaseline).IsFalse();
        await Assert.That((await store.GetNotificationsAsync(other.ToString(), Kind)).HasBaseline).IsTrue();
    }

    private static ProjectKey Project(int n) => new(Org, Guid.Parse($"5a3c1e00-0000-4000-8000-00000000010{n}"));

    [Test]
    [Arguments("sqlite")]
    [Arguments("memory")]
    public async Task Keys_not_seen_for_14_days_go_and_at_most_2000_stay(string store)
    {
        var memory = Create(store);
        try
        {
            await memory.RecordNotificationsAsync(Org, "my-run-failed", ["run:1"], _now);
            await memory.RecordNotificationsAsync(Org, "my-run-failed", ["run:2"], _now + INotificationMemory.KeepFor + TimeSpan.FromMinutes(1));

            var state = await memory.GetNotificationsAsync(Org, "my-run-failed");
            await Assert.That(state.Seen).IsEquivalentTo(["run:2"]);

            var many = Enumerable.Range(0, INotificationMemory.MaxKeys + 50).Select(i => $"run:{i + 10}").ToList();
            await memory.RecordNotificationsAsync(Org, "my-run-failed", many, _now + INotificationMemory.KeepFor + TimeSpan.FromMinutes(2));
            await Assert.That((await memory.GetNotificationsAsync(Org, "my-run-failed")).Seen.Count).IsEqualTo(INotificationMemory.MaxKeys);
        }
        finally
        {
            (memory as IDisposable)?.Dispose();
        }
    }

    [Test]
    [Arguments("sqlite")]
    [Arguments("memory")]
    public async Task Forgetting_a_kind_drops_its_baseline_on_every_connection(string store)
    {
        var memory = Create(store);
        try
        {
            await memory.RecordNotificationsAsync(Org, "approval-waiting", ["approval:a"], _now);
            await memory.RecordNotificationsAsync(OtherOrg, "approval-waiting", ["approval:b"], _now);
            await memory.RecordNotificationsAsync(Org, "my-run-failed", ["run:1"], _now);

            await memory.ForgetNotificationKindAsync("approval-waiting");

            var forgotten = await memory.GetNotificationsAsync(Org, "approval-waiting");
            await Assert.That(forgotten.HasBaseline).IsFalse();
            await Assert.That(forgotten.Seen).IsEmpty();
            await Assert.That((await memory.GetNotificationsAsync(OtherOrg, "approval-waiting")).HasBaseline).IsFalse();
            await Assert.That((await memory.GetNotificationsAsync(Org, "my-run-failed")).HasBaseline).IsTrue();
        }
        finally
        {
            (memory as IDisposable)?.Dispose();
        }
    }

    [Test]
    public async Task Deleting_a_connections_data_deletes_its_memory_and_leaves_others()
    {
        using var store = SqliteSnapshotStore.InMemory();
        await store.RecordNotificationsAsync(Org, "review-requested", ["review:1"], _now);
        await store.RecordNotificationsAsync(OtherOrg, "review-requested", ["review:1"], _now);

        await store.DeleteConnectionAsync(Org);

        await Assert.That((await store.GetNotificationsAsync(Org, "review-requested")).HasBaseline).IsFalse();
        await Assert.That(await store.CountNotificationKeysAsync(Org)).IsEqualTo(0);
        await Assert.That((await store.GetNotificationsAsync(OtherOrg, "review-requested")).Seen).IsEquivalentTo(["review:1"]);

        var memory = new InMemoryNotificationMemory();
        await memory.RecordNotificationsAsync(Org, "review-requested", ["review:1"], _now);
        memory.DeleteConnection(Org);
        await Assert.That((await memory.GetNotificationsAsync(Org, "review-requested")).HasBaseline).IsFalse();
    }

    [Test]
    public async Task The_memory_survives_a_restart()
    {
        using var folder = new TempFolder();
        var path = folder.File("snapshots.db");
        using (var store = SqliteSnapshotStore.Open(path))
        {
            await store.RecordNotificationsAsync(Org, "review-requested", ["review:4821"], _now);
        }

        using var reopened = SqliteSnapshotStore.Open(path);
        var state = await reopened.GetNotificationsAsync(Org, "review-requested");
        await Assert.That(state.HasBaseline).IsTrue();
        await Assert.That(state.Seen).IsEquivalentTo(["review:4821"]);
    }
}
