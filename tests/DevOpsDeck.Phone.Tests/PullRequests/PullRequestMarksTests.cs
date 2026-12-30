using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.PullRequests;

public class PullRequestMarksTests
{
    [Test]
    public async Task A_marked_file_is_still_marked_after_a_restart_and_can_be_unmarked()
    {
        using var phone = new InventedApp(startsConnected: true);
        var page = await OpenAsync(phone);
        var marks = page.Marks!;
        var files = page.Files.Value!.Shown;

        marks.Set(files[0], viewed: true);
        await marks.Written;
        await Assert.That((marks.CountViewed(files), marks.StateOf(files[0]))).IsEqualTo((1, FileViewedState.Viewed));
        await Assert.That(marks.NextNotViewed(files, files[^1].Path)).IsEqualTo(files[1]);

        phone.Again();
        var again = await OpenAsync(phone);
        await Assert.That(again.Marks!.StateOf(again.Files.Value!.Shown[0])).IsEqualTo(FileViewedState.Viewed);

        again.Marks.Set(again.Files.Value.Shown[0], viewed: false);
        await again.Marks.Written;
        phone.Again();
        var last = await OpenAsync(phone);
        await Assert.That(last.Marks!.CountViewed(last.Files.Value!.Shown)).IsEqualTo(0);
    }

    [Test]
    public async Task A_file_that_is_another_than_when_it_was_marked_says_so_and_is_not_counted()
    {
        using var phone = new InventedApp(startsConnected: true);
        var page = await OpenAsync(phone);
        var file = page.Files.Value!.Shown[0];
        var saved = phone.App.Session!.Saved;
        var now = phone.Invented.Time.GetUtcNow();
        await phone.App.Marks.SetViewedFilesAsync(
            PhoneViewedMarks.ConnectionKey(saved.Organisation, saved.ProjectId),
            ViewedMarkWrites.Key(page.Shown!.RepositoryId, page.Id),
            [new ViewedFileMark(file.Path, "an-older-blob", now)],
            now);

        phone.Again();
        var again = await OpenAsync(phone);
        var shown = again.Files.Value!.Shown;
        await Assert.That((again.Marks!.StateOf(shown[0]), again.Marks.CountViewed(shown))).IsEqualTo((FileViewedState.ChangedSinceViewed, 0));
    }

    [Test]
    public async Task With_the_lists_off_the_marks_are_in_memory_only()
    {
        using var phone = new InventedApp(startsConnected: true);
        var page = await OpenAsync(phone);
        var file = page.Files.Value!.Shown[0];
        page.Marks!.Set(file, viewed: true);
        await page.Marks.Written;
        await Assert.That(Directory.Exists(Path.Combine(phone.Folder, "viewed"))).IsTrue();

        phone.App.Set(s => s with { RememberLists = false });
        await Assert.That(Directory.Exists(Path.Combine(phone.Folder, "viewed"))).IsFalse();

        page.Marks.Set(file, viewed: true);
        await page.Marks.Written;
        await Assert.That(Directory.Exists(Path.Combine(phone.Folder, "viewed"))).IsFalse();
    }

    [Test]
    public async Task Disconnecting_deletes_the_marks()
    {
        using var phone = new InventedApp(startsConnected: true);
        var page = await OpenAsync(phone);
        page.Marks!.Set(page.Files.Value!.Shown[0], viewed: true);
        await page.Marks.Written;

        phone.App.Disconnect();
        await Assert.That(Directory.Exists(Path.Combine(phone.Folder, "viewed"))).IsFalse();
    }

    [Test]
    public async Task Removing_a_project_deletes_its_marks_and_no_others()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        var saved = phone.App.Session!.Saved;
        var (kept, gone) = (PhoneViewedMarks.ConnectionKey(saved.Organisation, saved.ProjectId), PhoneViewedMarks.ConnectionKey(saved.Organisation, Guid.NewGuid()));
        var now = phone.Invented.Time.GetUtcNow();
        foreach (var connection in (string[])[kept, gone])
        {
            await phone.App.Marks.SetViewedFilesAsync(connection, "repository/1", [new ViewedFileMark("/a", "b", now)], now);
        }

        phone.App.Marks.KeepOnly(phone.App.MarkKeys());
        await phone.App.Marks.Removal;

        await Assert.That((await phone.App.Marks.GetViewedFilesAsync(kept, "repository/1")).Count).IsEqualTo(1);
        await Assert.That(await phone.App.Marks.GetViewedFilesAsync(gone, "repository/1")).IsEmpty();
    }

    private static async Task<PullRequestPage> OpenAsync(InventedApp phone)
    {
        await phone.App.StartAsync();
        if (phone.App.IsLocked)
        {
            await phone.App.UnlockAsync();
        }

        var page = phone.App.Session!.PullRequest(4821);
        await page.OpenAsync();
        await page.Marks!.Reading;
        return page;
    }
}
