using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Sync;

public class SqliteSnapshotStoreTests
{
    private static readonly DateTimeOffset _fetched = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    [Test]
    public async Task Missing_snapshot_is_null()
    {
        using var store = SqliteSnapshotStore.InMemory();

        await Assert.That(await store.GetAsync("org", "key", SyncTestJsonContext.Default.ItemList)).IsNull();
    }

    [Test]
    public async Task Round_trips_value_and_fetch_time()
    {
        using var store = SqliteSnapshotStore.InMemory();
        var value = new ItemList([new("1", "One"), new("2", "Två")]);

        await store.SetAsync("org", "key", value, _fetched, SyncTestJsonContext.Default.ItemList);
        var read = await store.GetAsync("org", "key", SyncTestJsonContext.Default.ItemList);

        await Assert.That(read!.FetchedAt).IsEqualTo(_fetched);
        await Assert.That(read.Value.Items).IsEquivalentTo(value.Items);
    }

    /// <summary>The version before is put back after an update that did not start, over a cache that the new one has opened.</summary>
    [Test]
    public async Task What_a_newer_version_added_does_not_stop_an_older_one()
    {
        using var folder = new TempFolder();
        var file = folder.File("snapshots.db");
        using (var store = SqliteSnapshotStore.Open(file))
        {
            await store.SetAsync("org", "key", new ItemList([new("1", "One")]), _fetched, SyncTestJsonContext.Default.ItemList);
        }

        using (var newer = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"))
        {
            newer.Open();
            using var command = newer.CreateCommand();
            command.CommandText =
                """
                CREATE TABLE later (id TEXT NOT NULL PRIMARY KEY);
                ALTER TABLE snapshots ADD COLUMN later TEXT;
                INSERT INTO snapshots (connection, source_key, payload, fetched_at, later) VALUES ('org', 'reshaped', '[1, 2]', 0, 'x');
                PRAGMA user_version = 7;
                """;
            command.ExecuteNonQuery();
        }

        using var older = SqliteSnapshotStore.Open(file);
        await Assert.That((await older.GetAsync("org", "key", SyncTestJsonContext.Default.ItemList))!.Value.Items[0].Title).IsEqualTo("One");
        await Assert.That(await older.GetAsync("org", "reshaped", SyncTestJsonContext.Default.ItemList)).IsNull();
        await older.SetAsync("org", "reshaped", new ItemList([new("2", "Two")]), _fetched, SyncTestJsonContext.Default.ItemList);
        await Assert.That((await older.GetAsync("org", "reshaped", SyncTestJsonContext.Default.ItemList))!.Value.Items[0].Title).IsEqualTo("Two");
    }

    [Test]
    public async Task A_new_snapshot_replaces_the_old_one()
    {
        using var store = SqliteSnapshotStore.InMemory();

        await store.SetAsync("org", "key", new ItemList([new("1", "Old")]), _fetched, SyncTestJsonContext.Default.ItemList);
        await store.SetAsync("org", "key", new ItemList([new("1", "New")]), _fetched.AddMinutes(1), SyncTestJsonContext.Default.ItemList);
        var read = await store.GetAsync("org", "key", SyncTestJsonContext.Default.ItemList);

        await Assert.That(read!.Value.Items[0].Title).IsEqualTo("New");
        await Assert.That(read.FetchedAt).IsEqualTo(_fetched.AddMinutes(1));
    }

    [Test]
    public async Task Connections_are_kept_apart_and_deleted_alone()
    {
        using var store = SqliteSnapshotStore.InMemory();
        await store.SetAsync("org-a", "key", new ItemList([new("a", "A")]), _fetched, SyncTestJsonContext.Default.ItemList);
        await store.SetAsync("org-b", "key", new ItemList([new("b", "B")]), _fetched, SyncTestJsonContext.Default.ItemList);

        await store.DeleteConnectionAsync("org-a");

        await Assert.That(await store.GetAsync("org-a", "key", SyncTestJsonContext.Default.ItemList)).IsNull();
        await Assert.That((await store.GetAsync("org-b", "key", SyncTestJsonContext.Default.ItemList))!.Value.Items[0].Id).IsEqualTo("b");
    }

    [Test]
    public async Task A_file_store_keeps_snapshots_across_instances()
    {
        using var folder = new TempFolder();
        var path = folder.File("cache/snapshots.db");
        using (var first = SqliteSnapshotStore.Open(path))
        {
            await first.SetAsync("org", "key", new ItemList([new("1", "One")]), _fetched, SyncTestJsonContext.Default.ItemList);
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using var second = SqliteSnapshotStore.Open(path);

        await Assert.That((await second.GetAsync("org", "key", SyncTestJsonContext.Default.ItemList))!.Value.Items).Count().IsEqualTo(1);
    }

    [Test]
    public async Task Opening_touches_no_file_until_the_first_read()
    {
        // The start-up path (docs/agents/platform.md, "Start-up path"): the store is created on the UI thread before the
        // first frame, so it must not load SQLite or create the database there; the first read does it on the thread pool.
        using var folder = new TempFolder();
        var path = folder.File("cache/snapshots.db");
        using var store = SqliteSnapshotStore.Open(path);

        await Assert.That(File.Exists(path)).IsFalse();
        await Assert.That(Directory.Exists(Path.GetDirectoryName(path))).IsFalse();

        await store.GetAsync("org", "key", SyncTestJsonContext.Default.ItemList);

        await Assert.That(File.Exists(path)).IsTrue();
    }

    [Test]
    public async Task A_payload_of_another_shape_reads_as_no_snapshot()
    {
        using var store = SqliteSnapshotStore.InMemory();
        await store.SetAsync("org", "key", new Item("1", "One"), _fetched, SyncTestJsonContext.Default.Item);

        await Assert.That(await store.GetAsync("org", "key", SyncTestJsonContext.Default.NumberedItem)).IsNull();
    }
}
