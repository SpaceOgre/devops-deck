using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Shared.Drafts;

/// <summary>A wiki text on disk: there after a crash, never written over by a version or a window that does not know it.</summary>
public sealed class WikiDraftStoreTests : IDisposable
{
    private const string Organisation = "https://dev.azure.com/sample/";
    private static readonly WikiDraftKey _page = new(Guid.NewGuid(), Guid.NewGuid(), "main", "/On call/Rota");

    private readonly TempFolder _folder = new();
    private readonly MemoryLog _log = new();

    public void Dispose() => _folder.Dispose();

    [Test]
    public async Task What_was_typed_is_there_after_the_app_died()
    {
        var drafts = Open();
        var draft = Draft("# Rota\nåäö") with { Version = "\"v1\"", Pictures = ["a.png"], Sent = "sent", At = DateTimeOffset.UnixEpoch };
        await Assert.That(await drafts.KeepAsync(draft)).IsTrue();

        await Assert.That(Open().All.Single()).IsEquivalentTo(draft);
    }

    [Test]
    public async Task The_newest_of_many_keystrokes_is_the_one_on_disk()
    {
        var drafts = Open();
        var last = Task.FromResult(true);
        for (var i = 0; i <= 500; i++)
        {
            last = drafts.KeepAsync(Draft($"text {i}"));
        }

        await Assert.That(await last).IsTrue();
        await Assert.That(Open().Find(_page)!.Text).IsEqualTo("text 500");
    }

    [Test]
    public async Task A_text_removed_does_not_come_back_by_an_earlier_keystroke()
    {
        var drafts = Open();
        var kept = drafts.KeepAsync(Draft("one"));
        drafts.Remove(_page);
        await kept;
        await drafts.KeepAsync(Draft("other") with { Page = _page with { Path = "/other" } });

        await Assert.That(Open().All.Single().Text).IsEqualTo("other");
    }

    [Test]
    public async Task One_page_on_two_branches_has_two_texts()
    {
        var drafts = Open();
        drafts.Save(Draft("main"));
        drafts.Save(Draft("release") with { Page = _page with { Branch = "release/2.8" } });

        await Assert.That(Open().Find(_page)!.Text).IsEqualTo("main");
        await Assert.That(Open().Find(_page with { Branch = "release/2.8" })!.Text).IsEqualTo("release");
    }

    [Test]
    public async Task A_page_is_written_in_one_window_and_the_next_one_gets_its_newest_text()
    {
        var (first, second) = (Open(), Open());
        second.Save(Draft("old"));
        var held = first.Open(_page);
        await Assert.That(held).IsNotNull();
        await Assert.That(second.Open(_page)).IsNull();

        first.Save(Draft("new"));
        held!.Dispose();
        using var now = second.Open(_page);

        await Assert.That(now).IsNotNull();
        await Assert.That(second.Find(_page)!.Text).IsEqualTo("new");
    }

    // Windows refuses the name while somebody still reads the deleted file: that is no other window, and passes.
    [Test]
    public async Task A_lock_file_that_is_not_quite_deleted_is_waited_for()
    {
        var drafts = Open();
        drafts.Save(Draft("mine"));
        var path = Path.ChangeExtension(File_(), ".lock");
        const FileShare All = FileShare.ReadWrite | FileShare.Delete;
        var last = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, All, 1, FileOptions.DeleteOnClose);
        await using (new FileStream(path, FileMode.Open, FileAccess.Read, All))
        {
            await last.DisposeAsync();
            if (OperatingSystem.IsWindows())
            {
                await Assert.That(drafts.Open(_page)).IsNull();
            }
        }

        // This window's own comes free after the first try was refused, which is when it is asked whether anybody still waits.
        var held = drafts.Open(_page)!;
        var hold = await drafts.OpenAsync(_page, () =>
        {
            held.Dispose();
            return false;
        });
        using var now = hold.Page;
        await Assert.That(now).IsNotNull();
    }

    [Test]
    public async Task Only_a_page_that_another_window_has_is_said_to_be_in_another_window()
    {
        var (first, second) = (Open(), Open());
        using (first.Open(_page))
        {
            await Assert.That((await second.OpenAsync(_page)).Problem).Contains("another window");
            await Assert.That((await first.OpenAsync(_page)).Problem).Contains("still being closed here");
        }

        // The disk refuses it.
        var other = _page with { Path = "/other" };
        first.Save(Draft("mine") with { Page = other });
        Directory.CreateDirectory(Path.ChangeExtension(File_(), ".lock"));
        await Assert.That((await first.OpenAsync(other)).Problem).Contains("does not let the app write").And.DoesNotContain("another window");
    }

    [Test]
    public async Task A_file_that_cannot_be_read_is_set_aside_and_said()
    {
        Open().Save(Draft("mine"));
        await File.WriteAllTextAsync(File_(), "{ broken");

        var drafts = Open();

        await Assert.That(drafts.All).IsEmpty();
        await Assert.That(drafts.Problem).Contains("could not be read");
        await Assert.That(drafts.HasSetAside).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(Directory.GetFiles(_folder.Path, "*.unreadable-*", SearchOption.AllDirectories).Single())).IsEqualTo("{ broken");
    }

    [Test]
    public async Task A_newer_versions_text_is_never_written_over()
    {
        Open().Save(Draft("mine"));
        const string Newer = """{"version":99,"draft":{"something":"else"}}""";
        await File.WriteAllTextAsync(File_(), Newer);

        var drafts = Open();
        await Assert.That(drafts.Problem).Contains("newer version");
        await Assert.That(await drafts.KeepAsync(Draft("over it"))).IsFalse();
        await Assert.That(() => drafts.Save(Draft("over it"))).Throws<DraftsNotSavedException>();

        await Assert.That(await File.ReadAllTextAsync(File_())).IsEqualTo(Newer);
        await Assert.That(drafts.Find(_page)!.Text).IsEqualTo("over it");
    }

    [Test]
    public async Task A_file_that_cannot_be_written_is_told_and_the_text_is_still_held()
    {
        var drafts = Open();
        drafts.Save(Draft("one"));
        await using (new FileStream(File_(), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.That(await drafts.KeepAsync(Draft("two"))).IsFalse();
            await Assert.That(drafts.Find(_page)!.Text).IsEqualTo("two");
        }

        await Assert.That(await drafts.KeepAsync(Draft("three"))).IsTrue();
        await Assert.That(Open().Find(_page)!.Text).IsEqualTo("three");
    }

    [Test]
    public async Task A_text_that_could_not_be_written_is_the_one_opened_again_and_is_written_then()
    {
        var drafts = Open();
        drafts.Save(Draft("one"));
        await using (new FileStream(File_(), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.That(await drafts.KeepAsync(Draft("two") with { At = DateTimeOffset.UnixEpoch })).IsFalse();
            using var locked = drafts.Open(_page);
            await Assert.That(drafts.Find(_page)!.Text).IsEqualTo("two");
            await Assert.That(drafts.IsUnwritten(_page)).IsTrue();
        }

        using var held = drafts.Open(_page);

        await Assert.That(drafts.Find(_page)!.Text).IsEqualTo("two");
        await Assert.That(drafts.IsUnwritten(_page)).IsFalse();
        await Assert.That(Open().Find(_page)!.Text).IsEqualTo("two");
    }

    [Test]
    public async Task A_later_text_of_another_window_counts_before_one_that_could_not_be_written()
    {
        var (first, second) = (Open(), Open());
        first.Save(Draft("one"));
        await using (new FileStream(File_(), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await first.KeepAsync(Draft("two") with { At = DateTimeOffset.UnixEpoch });
        }

        second.Save(Draft("three") with { At = DateTimeOffset.UnixEpoch.AddMinutes(1) });
        using var held = first.Open(_page);

        await Assert.That(first.Find(_page)!.Text).IsEqualTo("three");
        await Assert.That(Open().Find(_page)!.Text).IsEqualTo("three");
    }

    // A scanner holds the file while the page is opened and written in: that text was not made from the one in the file.
    [Test]
    [Arguments("opened again")]
    [Arguments("typed on")]
    [Arguments("closed")]
    [Arguments("the app ends")]
    public async Task A_text_never_seen_is_set_aside_and_never_written_over(string then)
    {
        Open().Save(Draft("old, never shown") with { At = DateTimeOffset.UnixEpoch, Pictures = ["old.png"] });
        Open().SavePicture(_page, "old.png", new byte[] { 1 });
        var store = new WikiDraftStore(_folder.Path, new FakeTimeProvider(), _log);
        var drafts = store.For(Organisation);
        IDisposable? held;
        await using (new FileStream(File_(), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            held = drafts.Open(_page);
            await Assert.That(await drafts.KeepAsync(Draft("new") with { At = DateTimeOffset.UnixEpoch.AddDays(1) })).IsFalse();
        }

        switch (then)
        {
            case "opened again":
                held!.Dispose();
                held = drafts.Open(_page);
                break;
            case "typed on":
                await Assert.That(await drafts.KeepAsync(Draft("new") with { At = DateTimeOffset.UnixEpoch.AddDays(2) })).IsTrue();
                break;
            case "closed":
                await Assert.That(drafts.TryAgain(_page)).IsTrue();
                break;
            default:
                held!.Dispose();
                store.Unwritten.TryAgain();
                break;
        }

        held!.Dispose();
        await Assert.That(Open().Find(_page)!.Text).IsEqualTo("new");
        var aside = Directory.GetFiles(_folder.Path, "*.unreadable-*.json", SearchOption.AllDirectories).Single();
        await Assert.That(await File.ReadAllTextAsync(aside)).Contains("old, never shown");
        await Assert.That(drafts.AsideOf(_page)).Contains(aside);
        await Assert.That(drafts.Problem).Contains(aside);

        // The new text goes with its own pictures, not with those of the other.
        await Assert.That(drafts.Remove(_page)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(Path.ChangeExtension(aside, null), "old.png"))).IsTrue();
    }

    [Test]
    public async Task A_text_that_was_read_before_its_file_was_blocked_is_written_there_and_nothing_is_set_aside()
    {
        Open().Save(Draft("one"));
        var drafts = Open();
        await Assert.That(drafts.Find(_page)!.Text).IsEqualTo("one");
        using var held = await BlockedAsync();
        await Assert.That(await drafts.KeepAsync(Draft("two") with { At = DateTimeOffset.UnixEpoch.AddDays(1) })).IsTrue();

        await Assert.That(Open().Find(_page)!.Text).IsEqualTo("two");
        await Assert.That(drafts.HasSetAside).IsFalse();

        async Task<IDisposable?> BlockedAsync()
        {
            await using var file = new FileStream(File_(), FileMode.Open, FileAccess.Read, FileShare.None);
            return drafts.Open(_page);
        }
    }

    [Test]
    public async Task A_text_whose_file_cannot_be_deleted_stays_and_can_be_removed_later()
    {
        var drafts = Open();
        drafts.Save(Draft("mine"));
        await using (new FileStream(File_(), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.That(drafts.Remove(_page)).IsFalse();
            await Assert.That(drafts.Find(_page)!.Text).IsEqualTo("mine");
        }

        await Assert.That(drafts.Remove(_page)).IsTrue();
        await Assert.That(drafts.All).IsEmpty();
        await Assert.That(Open().All).IsEmpty();
    }

    [Test]
    public async Task What_cannot_be_shown_is_said_for_its_page_with_where_its_file_is()
    {
        Open().Save(Draft("mine"));
        var file = File_();
        await File.WriteAllTextAsync(file, """{"version":99,"draft":{}}""");
        await Assert.That(Open().ProblemOf(_page)).Contains("newer version").And.Contains(file);

        await File.WriteAllTextAsync(file, "{ broken");
        _ = Open().All;
        var aside = Directory.GetFiles(_folder.Path, "*.unreadable-*", SearchOption.AllDirectories).Single();

        // Also in a later start, which finds only the file set aside.
        await Assert.That(Open().ProblemOf(_page)).Contains(aside);
        await Assert.That(Open().ProblemOf(_page with { Path = "/other" })).IsNull();
    }

    [Test]
    public async Task Its_pictures_are_kept_with_it_and_go_with_it()
    {
        var drafts = Open();
        drafts.Save(Draft("text"));
        drafts.SavePicture(_page, "a.png", new byte[] { 1, 2, 3 });

        await Assert.That(Open().ReadPicture(_page, "a.png")!).IsEquivalentTo(new byte[] { 1, 2, 3 });
        await Assert.That(drafts.ReadPicture(_page, "..\\..\\a.png")).IsNotNull();
        await Assert.That(drafts.ReadPicture(_page, "b.png")).IsNull();

        drafts.Remove(_page);

        await Assert.That(Directory.GetFiles(_folder.Path, "*", SearchOption.AllDirectories)).IsEmpty();
        await Assert.That(Open().ReadPicture(_page, "a.png")).IsNull();
    }

    [Test]
    public async Task Disconnect_leaves_nothing_of_this_connection_and_everything_of_another()
    {
        var store = new WikiDraftStore(_folder.Path, new FakeTimeProvider(), _log);
        var (mine, other) = (store.For(Organisation), store.For("https://dev.azure.com/other/"));
        mine.Save(Draft("mine"));
        mine.SavePicture(_page, "a.png", new byte[] { 1 });
        other.Save(Draft("other"));

        await Assert.That(mine.DeleteAll()).IsTrue();

        await Assert.That(mine.All).IsEmpty();
        await Assert.That(Open().All).IsEmpty();
        await Assert.That(new WikiDraftStore(_folder.Path, new FakeTimeProvider(), _log).For("https://dev.azure.com/other/").All.Single().Text).IsEqualTo("other");
    }

    [Test]
    public async Task Nothing_of_a_text_is_in_the_log()
    {
        Open().Save(Draft("secret words"));
        await File.WriteAllTextAsync(File_(), "{ broken secret");
        _ = Open().All;

        await Assert.That(string.Join('\n', _log.Lines)).DoesNotContain("secret");
        await Assert.That(string.Join('\n', _log.Lines)).DoesNotContain("Rota");
        await Assert.That(_log.Lines).IsNotEmpty();
    }

    [Test]
    public async Task Typing_and_looking_never_wait_for_the_disk()
    {
        var drafts = Open();
        drafts.Save(Draft("one"));
        var other = _page with { Path = "/other" };
        drafts.Save(Draft("other") with { Page = other });
        var disk = await HeldDisk.OfAsync(drafts);

        var typed = Task.Run(() =>
        {
            var kept = drafts.KeepAsync(Draft("two"));
            var gone = drafts.ForgetAsync(other);
            return (kept, gone, All: drafts.All.Count, drafts.Find(_page)!.Text, drafts.Problem, IsHeld: drafts.IsUnwritten(_page, "a.png") || drafts.IsUnwritten(other));
        });
        var opened = Task.Run(() => (Opening: drafts.OpenAsync(_page), 0));
        try
        {
            await Wait.UntilAsync(() => typed.IsCompleted && opened.IsCompleted);
        }
        finally
        {
            await disk.ReleaseAsync();
        }

        var (keeping, forgetting, count, text, problem, isHeld) = await typed;
        await Assert.That((count, text, problem, isHeld)).IsEqualTo((1, "two", null, false));
        await Assert.That(await keeping && await forgetting).IsTrue();
        using var held = (await (await opened).Opening).Page;
        await Assert.That(held).IsNotNull();
        await Assert.That(Open().All.Single().Text).IsEqualTo("two");
    }

    [Test]
    public async Task Every_file_that_is_wrong_is_said_with_where_it_is()
    {
        var other = _page with { Path = "/other" };
        Open().Save(Draft("mine"));
        await File.WriteAllTextAsync(File_(), """{"version":99,"draft":{}}""");
        var newer = File_();
        Open().Save(Draft("other") with { Page = other });
        await File.WriteAllTextAsync(Directory.GetFiles(_folder.Path, "*.json", SearchOption.AllDirectories).Single(f => f != newer), "{ broken");

        var problem = Open().Problem!;

        await Assert.That(problem.Split('\n').Length).IsEqualTo(2);
        await Assert.That(problem).Contains(newer).And.Contains(".unreadable-");
    }

    private ConnectionWikiDrafts Open() => new WikiDraftStore(_folder.Path, new FakeTimeProvider(), _log).For(Organisation);

    private string File_() => Directory.GetFiles(_folder.Path, "*.json", SearchOption.AllDirectories).Single();

    private static WikiDraft Draft(string text) => new() { Page = _page, Base = "before", Text = text };
}
