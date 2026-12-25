using System.Net;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Images in a comment on a work item: when they leave the phone, what is said, and what is left of them.</summary>
public sealed class CommentImagesTests
{
    private const string Uploaded = "https://dev.azure.com/fabrikam-sample/_apis/wit/attachments/5a3c1e00-0000-4000-8000-000000004101?fileName=";

    private static readonly CommentScreen _onItem = new(CommentOn.WorkItem, 4101);

    [Test]
    public async Task Nothing_leaves_before_the_tap_and_then_the_image_goes_before_the_text()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await PageAsync(phone);
        page.Write("Look:\n\nand below", caret: 5);
        phone.App.BeginImage(_onItem);
        wire.Clear();
        phone.App.ChooseImage("Ledger import.png", SampleImages.Png());
        await AddedAsync(page);
        await Assert.That(page.Text).IsEqualTo("Look:\n\n![Ledger-import](Ledger-import.png)\n\nand below");
        await Assert.That(page.Caret).IsEqualTo(page.Text.IndexOf("\n\nand", StringComparison.Ordinal));
        await Assert.That(page.Images.All).HasSingleItem();
        await Assert.That(page.Images.All[0]).Satisfies(i => i is { IsInText: true, HasFailed: false, RemoveName: "Remove Ledger-import.png" });
        await Assert.That(page.Images.All[0].Line).EndsWith(", uploaded when you send");
        await Assert.That(page.Text.Substring(page.Images.Ranges[0].Start, page.Images.Ranges[0].Length)).IsEqualTo("![Ledger-import](Ledger-import.png)");

        // The preview has it from the phone, and no other picture.
        var shown = page.Pictures.Resolve("Ledger-import.png", isImage: true);
        await using (var picture = await page.Pictures.OpenAsync(new Uri(shown!), CancellationToken.None))
        {
            await Assert.That(picture.Length).IsEqualTo(SampleImages.Png().Length);
        }

        await Assert.That(page.Pictures.Resolve("other.png", isImage: true)).IsNull();
        await Assert.That(page.Pictures.Resolve("Ledger-import.png", isImage: false)).IsNull();
        await Assert.That(async () => await page.Pictures.OpenAsync(new Uri(Uploaded + "a.png"), CancellationToken.None)).Throws<NotSupportedException>();
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(wire.Read).IsEmpty();

        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(wire.Written[0]).StartsWith("POST /fabrikam-sample/Sample%20Project/_apis/wit/attachments?fileName=Ledger-import.png&api-version=7.1 ");
        await Assert.That(wire.Written[1]).Contains(Uploaded + "Ledger-import.png)").And.DoesNotContain("(Ledger-import.png)");
        await Assert.That(page.Text).IsEmpty();
        await Assert.That(page.Images.All).IsEmpty();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Commented on 4101.");
        await Assert.That(ImageFiles(phone)).IsEmpty();
    }

    /// <summary>The first that does not go through ends it. The next try goes on with it, and sends none a second time.</summary>
    [Test]
    [Arguments(403, "Not uploaded")]
    [Arguments(400, "Not uploaded")]
    [Arguments(500, "No clear answer, so it may not be uploaded")]
    public async Task An_upload_that_fails_sends_nothing_more_and_what_went_through_is_used_again(int status, string line)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await PageAsync(phone);
        await AddAsync(phone, page, "one.png");
        await AddAsync(phone, page, "two.png", 5);
        var text = page.Text;
        wire.Answer = r => r.RequestUri!.Query.Contains("two", StringComparison.Ordinal) ? Wire.Answered(status) : Accepted(r);
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(page.Text).IsEqualTo(text);
        await Assert.That(page.NotSent!.Text).Contains("two.png").And.DoesNotContain("one.png");
        await Assert.That(page.MayHaveBeenSent).IsNull();
        await Assert.That(page.Images.All[0].Line).EndsWith(", in Azure DevOps already");
        await Assert.That(page.Images.All[1].Line).IsEqualTo(line);
        await Assert.That(page.Images.All[1].HasFailed).IsTrue();

        // Also after a restart.
        page = await AgainAsync(phone);
        await Assert.That(page.MayHaveBeenSent).IsNull();
        await Assert.That(page.Images.All.Select(i => i.Kept.Upload is ImageUploaded)).IsEquivalentTo([true, false]);
        wire.Written.Clear();
        wire.Answer = null;
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(wire.Written[0]).Contains("fileName=two.png");
        await Assert.That(wire.Written[1]).Contains(Uploaded + "one.png").And.Contains(Uploaded + "two.png");
        await Assert.That(page.Text).IsEmpty();
    }

    /// <summary>The images went through, and the text did not: they are in Azure DevOps, and the next try sends the text alone.</summary>
    [Test]
    [Arguments(400, false)]
    [Arguments(500, true)]
    public async Task A_comment_that_did_not_go_uses_its_images_again(int status, bool isUnsure)
    {
        var wire = new Wire { Answer = r => IsUpload(r) ? Accepted(r) : Wire.Answered(status) };
        using var phone = await OpenAsync(wire);
        var page = await PageAsync(phone);
        await AddAsync(phone, page, "one.png");
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(page.MayHaveBeenSent is not null).IsEqualTo(isUnsure);
        page = await AgainAsync(phone);
        await Assert.That(page.MayHaveBeenSent is not null).IsEqualTo(isUnsure);
        wire.Written.Clear();
        wire.Answer = null;
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(wire.Written[0]).Contains("/comments?").And.Contains(Uploaded + "one.png");
    }

    /// <summary>Android stops the app while an image is on its way: it may be there, the comment is not, and nothing goes by itself.</summary>
    [Test]
    public async Task Stopped_during_an_upload_the_comment_was_not_sent()
    {
        var never = new TaskCompletionSource();
        var wire = new Wire { Until = never.Task };
        using var phone = await OpenAsync(wire);
        var page = await PageAsync(phone);
        await AddAsync(phone, page, "one.png");
        var sending = page.SendAsync();
        await wire.Arrived;
        await Assert.That(page.Images.All[0].Line).EndsWith(", uploading");
        var before = page.Text;
        page.RemoveImage(page.Images.All[0]);
        await Assert.That(page.Text).IsEqualTo(before);

        var next = await AgainAsync(phone);
        await Assert.That(next.MayHaveBeenSent).IsNull();
        await Assert.That(next.Images.All[0].Line).IsEqualTo("No clear answer, so it may not be uploaded");
        await Assert.That(next.CanSend).IsTrue();
        await Assert.That(wire.Written).HasSingleItem();
        never.SetResult();
        await sending;
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>The answered address is data from outside: another host's, organisation's or file's never comes into a text.</summary>
    [Test]
    [Arguments("https://images.example.com/fabrikam-sample/_apis/wit/attachments/5a3c1e00-0000-4000-8000-000000004101?fileName=one.png")]
    [Arguments("https://dev.azure.com/another/_apis/wit/attachments/5a3c1e00-0000-4000-8000-000000004101?fileName=one.png")]
    [Arguments(Uploaded + "two.png")]
    [Arguments("javascript:alert(1)")]
    [Arguments("")]
    public async Task An_address_that_is_not_the_files_own_is_not_used(string address)
    {
        var wire = new Wire { Answer = _ => Json($$"""{"id":"5a3c1e00-0000-4000-8000-000000004101","url":"{{address}}"}""") };
        using var phone = await OpenAsync(wire);
        var page = await PageAsync(phone);
        page.Write("Text");
        await AddAsync(phone, page, "one.png");
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(page.NotSent!.Text).IsEqualTo("Azure DevOps took one.png and answered without an address the text can show it by, so the comment was not sent. Remove it to go on.");
        await Assert.That(page.CanSend).IsFalse();
        await Assert.That(page.Images.Problem).IsEqualTo("Remove one.png first.");
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();

        page.RemoveImage(page.Images.All[0]);
        await Assert.That(page.Text.Trim()).IsEqualTo("Text");
        await Assert.That(page.CanSend).IsTrue();
        wire.Answer = null;
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
    }

    [Test]
    public async Task What_the_text_does_not_show_is_not_uploaded()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await PageAsync(phone);
        await AddAsync(phone, page, "one.png");
        await AddAsync(phone, page, "two.png", 5);
        page.Write("`![one](one.png)` and ![three](three.png)");
        await Assert.That(page.Images.All.Select(i => i.Line)).All(l => l.EndsWith(", not in the text, so not uploaded", StringComparison.Ordinal));
        await Assert.That(page.Images.Missing).IsEqualTo("three.png is in the text but not among its images, so no picture shows there.");

        // A name that stands in the text is given to no other image.
        await AddAsync(phone, page, "three.png", 6);
        await Assert.That(page.Images.All[^1].Name).IsNotEqualTo("three.png");
        page.RemoveImage(page.Images.All[^1]);
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(wire.Written[0]).Contains("/comments?");
    }

    /// <summary>Encrypted beside the text, and gone with it: removed, emptied, disconnected, or another person's token.</summary>
    [Test]
    public async Task They_are_kept_encrypted_and_live_as_long_as_the_text()
    {
        const string Mark = "an invented colour profile";
        var image = SampleImages.Png(extra: SampleImages.Chunk("sRGB", System.Text.Encoding.ASCII.GetBytes(Mark)));
        (string What, Action<InventedApp, CommentPage> End)[] ends =
        [
            ("removed", (_, page) => page.RemoveImage(page.Images.All[0])),
            ("emptied", (_, page) => page.Write(string.Empty)),
            ("given up", (_, page) => page.Remove()),
            ("disconnected", (phone, _) => phone.App.Disconnect()),
            ("another person", (phone, _) => phone.App.Texts.KeepOnlyOf(phone.Invented.Connection.Organisation, Guid.NewGuid())),
            ("lists off", (phone, _) => phone.App.Set(s => s with { RememberLists = false })),
        ];
        foreach (var (what, end) in ends)
        {
            using var phone = await OpenAsync(new Wire());
            var page = await PageAsync(phone);
            page.Write("Text");
            phone.App.BeginImage(_onItem);
            phone.App.ChooseImage("one.png", image);
            await AddedAsync(page);
            _ = phone.App.Texts.Flush();
            await Assert.That(ImageFiles(phone)).HasSingleItem().Because(what);
            await Assert.That(PlainText.Find(phone.Folder, Mark).Found).IsEmpty().Because(what);
            page = await AgainAsync(phone);
            await Assert.That(page.Images.All[0].Content!.Value.ToArray()).IsEquivalentTo(image).Because(what);

            end(phone, page);
            _ = phone.App.Texts.Flush();
            await Assert.That(ImageFiles(phone)).IsEmpty().Because(what);
            await Assert.That(phone.Keys.Names.Where(n => n.Contains("image", StringComparison.Ordinal))).IsEmpty().Because(what);
            if (what == "lists off")
            {
                await Assert.That(page.Images.All[0].Content).IsNotNull();
                await Assert.That(phone.App.Texts.ReadImage(page.Images.All[0].Kept.Id)).Satisfies(s => s is ImageContent);
            }
        }
    }

    /// <summary>The picker is another app: the lock may be there when the answer comes, or the comment may be closed.</summary>
    [Test]
    public async Task One_that_was_chosen_waits_for_the_lock_and_goes_into_no_other_text()
    {
        using var phone = await OpenAsync(new Wire());
        phone.App.Set(s => s with { AskFingerprint = true });
        var page = await PageAsync(phone);
        page.Write("Text");
        phone.App.BeginImage(_onItem);
        phone.App.Left();
        phone.Wait(600);
        phone.App.ChooseImage("one.png", SampleImages.Png());
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsTrue();
        await Assert.That(page.Images.IsAdding).IsFalse();
        await phone.App.UnlockAsync();
        await AddedAsync(page);
        await Assert.That(page.Images.All).HasSingleItem();

        phone.App.BeginImage(_onItem);
        phone.App.Navigation.Back();
        phone.App.ChooseImage("two.png", SampleImages.Png());
        await Assert.That(page.Images.IsAdding).IsFalse();
        await Assert.That(page.Images.All).HasSingleItem();
    }

    [Test]
    public async Task There_is_a_limit_and_a_refusal_changes_nothing()
    {
        using var phone = await OpenAsync(new Wire());
        var page = await PageAsync(phone);
        for (var i = 0; i < PrepareImage.MaxImages; i++)
        {
            await AddAsync(phone, page, "one.png", i + 1);
        }

        await Assert.That(page.Images.All.Select(i => i.Name).Distinct().Count()).IsEqualTo(PrepareImage.MaxImages);
        var text = page.Text;
        await AddAsync(phone, page, "more.png");
        await Assert.That(page.Images.Refusal).IsEqualTo("A comment can have 10 images, so this one was not added.");
        page.RemoveImage(page.Images.All[^1]);
        phone.App.BeginImage(_onItem);
        phone.App.ChooseImage("words.png", "words"u8.ToArray());
        await AddedAsync(page);
        await Assert.That(page.Images.Refusal).Contains("words.png is not an image");
        await Assert.That(text).StartsWith(page.Text);
        page.Write(page.Text + " more");
        await Assert.That(page.Images.Refusal).IsNull();
    }

    /// <summary>Its file needs a permission that the phone never asks for.</summary>
    [Test]
    public async Task A_pull_requests_comment_has_none()
    {
        var wire = new Wire();
        var screen = new CommentScreen(CommentOn.PullRequest, 4821);
        using var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        phone.App.Navigation.Push(screen);
        var page = phone.App.Session!.Comment(screen);
        await page.OpenAsync();
        page.Write("![a](a.png)");
        phone.App.BeginImage(screen);
        phone.App.ChooseImage("a.png", SampleImages.Png());
        await Assert.That(page.TakesImages).IsFalse();
        await Assert.That(page.Images.IsAdding).IsFalse();
        await Assert.That(page.Images.All).IsEmpty();
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(wire.Written[0]).Contains("(a.png)");
    }

    private static async Task<InventedApp> OpenAsync(Wire wire)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        phone.App.Navigation.Push(new WorkItemScreen(4101) { Tab = WorkItemTab.Discussion });
        phone.App.Navigation.Push(_onItem);
        return phone;
    }

    private static async Task<CommentPage> PageAsync(InventedApp phone)
    {
        var page = phone.App.Session!.Comment(_onItem);
        await page.OpenAsync();
        return page;
    }

    // Android stopped the app, and the comment is opened again.
    private static async Task<CommentPage> AgainAsync(InventedApp phone)
    {
        var app = phone.Again();
        await app.StartAsync();
        app.Navigation.Push(_onItem);
        return await PageAsync(phone);
    }

    private static async Task AddAsync(InventedApp phone, CommentPage page, string name, int width = 4)
    {
        phone.App.BeginImage(_onItem);
        phone.App.ChooseImage(name, SampleImages.Png(width));
        await AddedAsync(page);
    }

    private static async Task AddedAsync(CommentPage page)
    {
        var added = new TaskCompletionSource();
        void Look()
        {
            if (!page.Images.IsAdding)
            {
                _ = added.TrySetResult();
            }
        }

        page.Changed += Look;
        Look();
        await added.Task.WaitAsync(TimeSpan.FromSeconds(30));
        page.Changed -= Look;
    }

    private static string[] ImageFiles(InventedApp phone) =>
        Path.Combine(phone.Folder, "comments-images") is var folder && Directory.Exists(folder) ? Directory.GetFiles(folder) : [];

    private static bool IsUpload(HttpRequestMessage request) => request.RequestUri!.AbsolutePath.EndsWith("/attachments", StringComparison.Ordinal);

    private static HttpResponseMessage Accepted(HttpRequestMessage request) =>
        Json($$"""{"id":"5a3c1e00-0000-4000-8000-000000004101","url":"{{Uploaded}}{{System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["fileName"]}}"}""");

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.Created) { Content = new StringContent(text, System.Text.Encoding.UTF8, "application/json") };
}
