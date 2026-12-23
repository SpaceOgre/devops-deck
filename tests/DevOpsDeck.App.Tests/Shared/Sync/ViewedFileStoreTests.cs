using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Tests.Shared.Sync;

/// <summary>The viewed marks' store: both implementations keep the same rules (replace by path, age out, cap, per connection).</summary>
public class ViewedFileStoreTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    public static IEnumerable<Func<string>> Kinds() => [() => "sqlite", () => "memory"];

    private static (IViewedFileStore Store, IDisposable? Owned) Create(string kind)
    {
        if (kind == "sqlite")
        {
            var store = SqliteSnapshotStore.InMemory();
            return (store, store);
        }

        return (new InMemoryViewedFileStore(), null);
    }

    [Test]
    [MethodDataSource(nameof(Kinds))]
    public async Task Marks_round_trip_replace_by_path_and_clear(string kind)
    {
        var (store, owned) = Create(kind);
        using var disposable = owned;

        await store.SetViewedFilesAsync("org", "repo/1", [new("/a.cs", "b1", _now), new("/b.cs", "b2", _now)], _now);
        await store.SetViewedFilesAsync("org", "repo/1", [new("/a.cs", "b3", _now.AddMinutes(1))], _now);
        await store.SetViewedFilesAsync("org", "repo/2", [new("/a.cs", "x", _now)], _now);

        var marks = await store.GetViewedFilesAsync("org", "repo/1");
        await Assert.That(marks.OrderBy(m => m.Path).Select(m => (m.Path, m.Blob))).IsEquivalentTo([("/a.cs", "b3"), ("/b.cs", "b2")], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(marks.Single(m => m.Path == "/a.cs").MarkedAt).IsEqualTo(_now.AddMinutes(1));

        await store.ClearViewedFilesAsync("org", "repo/1", ["/a.cs"]);
        await Assert.That((await store.GetViewedFilesAsync("org", "repo/1")).Select(m => m.Path)).IsEquivalentTo(["/b.cs"]);
        await Assert.That((await store.GetViewedFilesAsync("org", "repo/2")).Count).IsEqualTo(1);
        await Assert.That(await store.GetViewedFilesAsync("other", "repo/1")).IsEmpty();
    }

    [Test]
    [MethodDataSource(nameof(Kinds))]
    public async Task A_write_ages_out_old_marks_and_keeps_the_newest_up_to_the_cap(string kind)
    {
        var (store, owned) = Create(kind);
        using var disposable = owned;
        var old = _now - IViewedFileStore.KeepFor - TimeSpan.FromMinutes(1);
        await store.SetViewedFilesAsync("org", "repo/1", [new("/old.cs", "b", old), new("/kept.cs", "b", _now - TimeSpan.FromDays(10))], old);
        await store.SetViewedFilesAsync("other", "repo/1", [new("/old.cs", "b", old)], old);

        await store.SetViewedFilesAsync("org", "repo/2", [new("/new.cs", "b", _now)], _now);

        await Assert.That((await store.GetViewedFilesAsync("org", "repo/1")).Select(m => m.Path)).IsEquivalentTo(["/kept.cs"]);
        // Another connection's marks are aged out by its own writes only.
        await Assert.That((await store.GetViewedFilesAsync("other", "repo/1")).Count).IsEqualTo(1);

        // Past the cap the oldest go: the cap plus 10 marks, one minute apart, leaves the newest cap.
        var many = Enumerable.Range(0, IViewedFileStore.MaxMarks + 10)
            .Select(i => new ViewedFileMark($"/f{i:D5}.cs", "b", _now.AddMinutes(-IViewedFileStore.MaxMarks - 10 + i)))
            .ToList();
        await store.SetViewedFilesAsync("org", "repo/3", many, _now);

        var all = (await store.GetViewedFilesAsync("org", "repo/1")).Count + (await store.GetViewedFilesAsync("org", "repo/2")).Count
            + (await store.GetViewedFilesAsync("org", "repo/3")).Count;
        await Assert.That(all).IsEqualTo(IViewedFileStore.MaxMarks);
        var third = await store.GetViewedFilesAsync("org", "repo/3");
        await Assert.That(third.Any(m => m.Path == "/f00000.cs")).IsFalse();
        await Assert.That(third.Any(m => m.Path == $"/f{IViewedFileStore.MaxMarks + 9:D5}.cs")).IsTrue();
        await Assert.That((await store.GetViewedFilesAsync("org", "repo/2")).Count).IsEqualTo(1);
    }

    [Test]
    public async Task Deleting_a_connections_data_deletes_its_marks_only()
    {
        using var store = SqliteSnapshotStore.InMemory();
        await store.SetViewedFilesAsync("org", "repo/1", [new("/a.cs", "b", _now)], _now);
        await store.SetViewedFilesAsync("other", "repo/1", [new("/a.cs", "b", _now)], _now);

        await store.DeleteConnectionAsync("org");

        await Assert.That(await store.GetViewedFilesAsync("org", "repo/1")).IsEmpty();
        await Assert.That((await store.GetViewedFilesAsync("other", "repo/1")).Count).IsEqualTo(1);
    }
}
