using System.Text;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Storage;

public sealed class ListStoreTests
{
    [Test]
    public async Task What_was_read_is_there_at_the_next_start()
    {
        using var phone = new InventedPhone();
        await phone.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);

        using var next = Again(phone);
        await next.Lists.ShowStoredAsync();
        await Assert.That(next.Lists.ToReview.Value!.Select(r => r.Id)).IsEquivalentTo(phone.Session.Lists.ToReview.Value!.Select(r => r.Id));
        await Assert.That(next.Lists.Created.Value!.Count).IsEqualTo(phone.Session.Lists.Created.Value!.Count);
        await Assert.That(next.Lists.WorkItems.Value!).IsEquivalentTo(phone.Session.Lists.WorkItems.Value!);
        await Assert.That(next.Lists.ReadAt(Place.MyWork)).IsEqualTo(phone.Session.Lists.ReadAt(Place.MyWork));
    }

    /// <summary>Only lists are kept: opening a pull request and its files leaves no word of them on the phone.</summary>
    [Test]
    public async Task No_description_comment_or_file_is_kept()
    {
        using var phone = new InventedPhone();
        await phone.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        var file = phone.Session.File(4821, page.Files.Value!.Shown[0].Path);
        await file.OpenAsync();
        var description = page.Details.Value!.Snapshot.Description!;
        var said = page.Threads.SelectMany(t => t.Comments).Select(c => c.Content).ToList();
        var code = file.Rows.OfType<CodeRow>().Select(r => r.Text.Trim()).Where(t => t.Length > 12).ToList();
        await Assert.That(said.Count).IsGreaterThan(3);
        await Assert.That(code.Count).IsGreaterThan(3);

        var kept = string.Concat(Directory.GetFiles(phone.Folder).Select(f => Encoding.UTF8.GetString(File.ReadAllBytes(f))));
        await Assert.That(kept).Contains("\"Title\"");
        foreach (var text in said.Concat(code).Append(description))
        {
            await Assert.That(kept).DoesNotContain(text.Split('\n')[0].Trim()[..Math.Min(12, text.Split('\n')[0].Trim().Length)]);
        }

        await Assert.That(kept).DoesNotContain("escription");
        await Assert.That(kept).DoesNotContain(Fixtures.InventedAzureDevOps.Token);
    }

    [Test]
    public async Task Turned_off_it_deletes_what_it_had_and_keeps_nothing()
    {
        using var phone = new InventedPhone();
        await phone.Session.Lists.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(Directory.GetFiles(phone.Folder)).IsNotEmpty();
        phone.Store.Turn(on: false);
        await Assert.That(Directory.Exists(phone.Folder)).IsFalse();
        await phone.Session.Lists.RefreshAsync(Place.PullRequests, pulled: true);
        await Assert.That(Directory.Exists(phone.Folder)).IsFalse();
    }

    /// <summary>Not awaited, as the app's own writes are not: the thread that began them can wait for them.</summary>
    [Test]
    public async Task What_is_being_written_can_be_waited_for_on_the_same_thread()
    {
        using var phone = new InventedPhone();
        var written = Enumerable.Range(0, 20).Select(n => phone.Store.SetAsync("c", $"k{n}", "text", phone.Time.GetUtcNow(), ListStoreTestsJson.Default.String)).ToList();
        phone.Store.InUse.Wait();
        await Assert.That(written.TrueForAll(w => w.IsCompletedSuccessfully)).IsTrue();
        await Assert.That(Directory.GetFiles(phone.Folder).Length).IsEqualTo(20);
        phone.Store.DeleteAll();
        await Assert.That(Directory.Exists(phone.Folder)).IsFalse();
    }

    [Test]
    public async Task A_file_it_cannot_read_is_as_none()
    {
        using var phone = new InventedPhone();
        await phone.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);
        foreach (var (file, i) in Directory.GetFiles(phone.Folder).Select((f, i) => (f, i)))
        {
            await File.WriteAllBytesAsync(file, i % 2 == 0 ? [1, 2] : [.. new byte[8], .. "{ not json"u8]);
        }

        using var next = Again(phone);
        await next.Lists.ShowStoredAsync();
        await Assert.That(next.Lists.ToReview.Value).IsNull();
        await Assert.That(next.Lists.ReadAt(Place.MyWork)).IsNull();
    }

    private static DevOpsDeck.Phone.Connection.PhoneSession Again(InventedPhone phone) => DevOpsDeck.Phone.Connection.PhoneSession.Open(
        phone.Session.Saved, "x", new StubNetwork(_ => throw new HttpRequestException()), new ListStore(phone.Folder, isOn: true), phone.Time);
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class ListStoreTestsJson : System.Text.Json.Serialization.JsonSerializerContext;
