using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>
/// The description of a pull request, and the pictures in it and in its comments, over the whole app without its screens. What a description
/// shares with an own comment is in <see cref="EditCommentTests"/>, and the steps of an image are in <see cref="CommentImagesTests"/>.
/// </summary>
public sealed partial class PullRequestTextTests
{
    private const int Own = 4809;
    private const string Mine = "My new text, *invented*: \"å\" 👍";
    private const string Theirs = "Changed on another device";
    private const string Repository = "/fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4809";
    private const string Patch = $"PATCH {Repository}?api-version=7.1 ";
    private const string Whole = "/_apis/git/pullrequests/4809?";
    private const string Off = "Change pull requests is off in Settings.";

    private static readonly CommentScreen _description = new(CommentOn.PullRequest, Own, Field: "description");
    private static readonly CommentScreen _comment = new(CommentOn.PullRequest, Own);

    // ---- The description ----

    /// <summary>One request with the description alone, right after a read of the pull request by its own id: a list has only its beginning.</summary>
    [Test]
    public async Task The_whole_text_goes_back_with_what_was_typed()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        var there = page.Text;
        await Assert.That(there.Length).IsGreaterThan(3500);
        await Assert.That(page.Edit!.Length).IsEqualTo("3,596 of 4,000 characters");
        page.Write(there + " Mine.");
        await Assert.That(wire.Written).IsEmpty();
        wire.Clear();
        List<string> before = [];
        wire.Answer = _ =>
        {
            before = [.. wire.Read];
            return Said(there + " Mine.");
        };
        await page.SendAsync();
        await Assert.That(before).HasSingleItem();
        await Assert.That(before[0]).Contains(Whole);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(wire.Written[0]).StartsWith(Patch + "{\"description\":");
        await Assert.That(TextOf(wire.Written[0])).IsEqualTo(there + " Mine.");
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Saved the description of !4809.");
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new PullRequestScreen(Own));
        await Assert.That(IsBegun(phone)).IsFalse();
    }

    [Test]
    public async Task What_was_saved_is_on_its_screen()
    {
        using var phone = await OpenAsync(new Wire(), _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        await page.SendAsync();
        await Assert.That(phone.App.Session!.PullRequest(Own).Details.Value!.Snapshot.Description).IsEqualTo(Mine);
    }

    /// <summary>As on the desktop: one that is empty can be begun, whoever made the pull request.</summary>
    [Test]
    public async Task An_empty_one_can_be_begun()
    {
        var wire = new Wire();
        Says(wire, null);
        using var phone = await OpenAsync(wire, _description);
        var pullRequest = phone.App.Session!.PullRequest(Own);
        await pullRequest.OpenAsync();
        await Assert.That(phone.App.Session.OwnComments.Of(pullRequest) is OwnEdit { IsBegun: false, Name: "Edit the description" }).IsTrue();
        var page = await PageAsync(phone, _description);
        await Assert.That((page.Text, page.CanSend)).IsEqualTo((string.Empty, false));
        page.Write(Mine);
        await page.SendAsync();
        await Assert.That(TextOf(wire.Written.Single())).IsEqualTo(Mine);
    }

    [Test]
    public async Task Neither_an_empty_nor_an_unchanged_text_goes()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        foreach (var text in new[] { page.Text, page.Text + " \n", string.Empty, " \n\t" })
        {
            page.Write(text);
            await Assert.That(page.CanSend).IsFalse();
            await page.SendAsync();
        }

        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>As long as Azure DevOps takes it. One that is longer is said and never cut.</summary>
    [Test]
    public async Task A_text_that_is_too_long_does_not_go()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(new string('x', 4001));
        await Assert.That(page.Edit!.TooLong).IsNotNull();
        await Assert.That(page.CanSend).IsFalse();
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        page.Write(new string('x', 4000));
        await Assert.That((page.Edit.TooLong, page.CanSend)).IsEqualTo((null, true));
        await page.SendAsync();
        await Assert.That(TextOf(wire.Written.Single()).Length).IsEqualTo(4000);
    }

    /// <summary>Somebody else's text is there when it is saved: nothing goes over it before the person has seen it and decided.</summary>
    [Test]
    public async Task Another_text_there_is_shown_and_not_overwritten()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        Says(wire, Theirs);
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.Edit!.Stage is EditOvertaken { Theirs: Theirs }).IsTrue();
        await Assert.That((page.Text, page.CanSend)).IsEqualTo((Mine, false));
        page.KeepMine();
        await page.SendAsync();
        await Assert.That(TextOf(wire.Written.Single())).IsEqualTo(Mine);
    }

    /// <summary>What was typed is on the phone until it is saved, also after a restart, and not in plain text.</summary>
    [Test]
    public async Task What_was_typed_is_kept()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(400) };
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        await page.SendAsync();
        await Assert.That(page.NotSent).IsNotNull();
        page = await AgainAsync(phone, _description);
        await Assert.That(page.Text).IsEqualTo(Mine);
        await Assert.That(IsBegun(phone)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Path.Combine(phone.Folder, "comments")))).DoesNotContain("My new text");
        await Assert.That(phone.App.Session!.Comment(_comment).Text).IsEmpty();
    }

    /// <summary>The answer was lost: it is read what is there, and nothing goes a second time by itself.</summary>
    [Test]
    public async Task Without_an_answer_it_is_read_and_never_sent_again()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        phone.Invented.Pretends = Pretend.BreaksWhileSending;
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Saved the description of !4809.");

        phone.Invented.Pretends = Pretend.Nothing;
        phone.App.Navigation.Push(_description);
        page = await PageAsync(phone, _description);
        page.Write(Theirs);
        wire.Answer = _ => Wire.Answered(503);
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(page.Edit!.Stage is EditOpen { Note.Title: "There was no clear answer" }).IsTrue();
        await Assert.That(page.Text).IsEqualTo(Theirs);
    }

    /// <summary>A token without the permission: the sheet names it, and the token's page notes it.</summary>
    [Test]
    public async Task A_refusal_names_the_permission()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(403) };
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        await page.SendAsync();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WriteRefusedSheet(NeedsCode: true));
        await Assert.That(page.Text).IsEqualTo(Mine);
    }

    [Test]
    public async Task A_closed_one_is_not_changed()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        wire.IsCompleted = true;
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.Edit!.Stage is EditOver).IsTrue();
        await Assert.That(page.Text).IsEqualTo(Mine);
        page.Remove();
        var pullRequest = phone.App.Session!.PullRequest(Own);
        await pullRequest.ReadCommentsAsync();
        await Assert.That(phone.App.Session.OwnComments.Of(pullRequest) is OwnOnly).IsTrue();
    }

    // ---- The switch ----

    /// <summary>Off, and after a disconnect: no way to it on the screen, and no permit where it is sent, whatever asks.</summary>
    [Test]
    public async Task While_the_switch_is_off_nothing_goes()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description, isOn: false);
        var session = phone.App.Session!;
        var pullRequest = session.PullRequest(Own);
        await pullRequest.OpenAsync();
        await Assert.That(session.OwnComments.Of(pullRequest) is OwnOnly).IsTrue();
        await Assert.That(session.Comment(_comment).TakesImages).IsFalse();
        await SendsNothingAsync(session.Send);

        // Opened all the same, as a saved place of the app could: it says why, and does not go.
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        await Assert.That((page.CanSend, page.Waits)).IsEqualTo((false, "Change pull requests is off in Settings."));
        await page.SendAsync();
        await Assert.That(session.OwnComments.TextsNotInSight(_comment, [])).IsEmpty();

        // What was typed shows again when it is on.
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        await Assert.That(session.OwnComments.Of(pullRequest) is OwnEdit { IsBegun: true }).IsTrue();
        await Assert.That(session.OwnComments.TextsNotInSight(_comment, [])).HasSingleItem();
        phone.App.Disconnect();
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        await SendsNothingAsync(session.Send);
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>Turned off after an image was added: neither it nor the comment goes, and it can be removed.</summary>
    [Test]
    public async Task An_image_from_before_waits_for_the_switch()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _comment);
        var page = await PageAsync(phone, _comment);
        page.Write("Look:");
        await AddAsync(phone, page, _comment);
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = false }));
        await Assert.That((page.TakesImages, page.ShowsImages, page.CanSend)).IsEqualTo((false, true, false));
        await Assert.That(page.Waits).EndsWith("cannot be uploaded: Change pull requests is off in Settings. Turn it on, or remove the image.");
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        page.RemoveImage(page.Images.All[0]);
        await Assert.That(page.CanSend).IsTrue();
        await page.SendAsync();
        await Assert.That(wire.Written.Single()).Contains("/threads?");
    }

    // ---- Pictures ----

    public static IEnumerable<Func<CommentScreen>> Both() => [() => _comment, () => _description];

    /// <summary>In the same tap, the image before the text, under a name nobody else has, and the text has its address.</summary>
    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task An_image_goes_before_the_text(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        page.Write("Look:");
        await AddAsync(phone, page, screen);
        await Assert.That(wire.Written).IsEmpty();
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        var name = Uploaded().Match(wire.Written[0]);
        await Assert.That(name.Success).IsTrue().Because(wire.Written[0]);
        await Assert.That(wire.Uploaded.Single().SequenceEqual(SampleImages.Png())).IsTrue();
        await Assert.That(wire.Written[1]).Contains($"https://dev.azure.com{Repository}/attachments/{name.Groups[1].Value})").And.StartsWith(screen == _comment ? "POST " : Patch);
        await Assert.That(page.Images.All).IsEmpty();
    }

    /// <summary>The image went, and the text did not: the next try sends the text alone, with the same address.</summary>
    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task An_image_that_is_there_is_not_uploaded_again(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        page.Write("Look:");
        await AddAsync(phone, page, screen);
        wire.Answer = r => IsUpload(r) ? Accepted(r) : Wire.Answered(400);
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(page.Images.All.Single().Line).EndsWith(", in Azure DevOps already");
        var address = Uploaded().Match(wire.Written[0]).Groups[1].Value;
        page = await AgainAsync(phone, screen);
        wire.Written.Clear();
        wire.Answer = null;
        await page.SendAsync();
        await Assert.That(wire.Written.Single()).Contains(address);
    }

    /// <summary>Refused, or without a clear answer: the text stays, and the next try has a new name, so nothing can clash with the one before.</summary>
    [Test]
    [Arguments(403, "Not uploaded")]
    [Arguments(500, "No clear answer, so it may not be uploaded")]
    public async Task An_image_that_did_not_go_keeps_the_comment(int status, string line)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire, _comment);
        var page = await PageAsync(phone, _comment);
        page.Write("Look:");
        await AddAsync(phone, page, _comment);
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(page.Images.All.Single().Line).IsEqualTo(line);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(status == 403 ? new WriteRefusedSheet(NeedsCode: true) : _comment);
        wire.Answer = null;
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(3);
        await Assert.That(Uploaded().Match(wire.Written[1]).Groups[1].Value).IsNotEqualTo(Uploaded().Match(wire.Written[0]).Groups[1].Value);
    }

    /// <summary>The text alone was refused: it is the permission for comments that is missing, also when images are allowed.</summary>
    [Test]
    public async Task A_comment_that_is_refused_does_not_name_the_other_permission()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(403) };
        using var phone = await OpenAsync(wire, _comment);
        var page = await PageAsync(phone, _comment);
        page.Write(Mine);
        await page.SendAsync();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WriteRefusedSheet());
    }

    /// <summary>Its address counts: a text that fits without the image and not with it is said before anything is uploaded.</summary>
    [Test]
    public async Task The_address_of_an_image_counts()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write("Look:");
        await AddAsync(phone, page, _description);
        page.Write(page.Text + new string('x', 3990 - page.Text.Length));
        await Assert.That(page.Edit!.TooLong).IsNotNull();
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();

        // As long as it can be: with the real address it is no longer than was said.
        while (page.Edit.TooLong is not null)
        {
            page.Write(page.Text[..^1]);
        }

        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(TextOf(wire.Written[1]).Length).IsLessThanOrEqualTo(4000);
    }

    public static IEnumerable<Func<(CommentScreen, string)>> Edits() =>
        [() => (_description, "the description of !4809"), () => (new CommentScreen(CommentOn.PullRequest, 4821, new OwnComment(2, 5)), "a comment on !4821")];

    /// <summary>An image was refused after the person had left: what is said names the permission for it, and not that the token only reads.</summary>
    [Test]
    [MethodDataSource(nameof(Edits))]
    public async Task A_refused_image_of_an_edit_is_told_after_the_screen_was_left(CommentScreen screen, string what)
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task, Answer = _ => Wire.Answered(403) };
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        page.Write("Look:");
        await AddAsync(phone, page, screen);
        var sending = page.SendAsync();
        await wire.Arrived;
        phone.App.Back();
        until.SetResult();
        await sending;
        await Assert.That(phone.App.TakeWords()).IsEqualTo($"Azure DevOps refused an image of your change of {what}, so it was not saved: the token may lack Code: Read & write. The text is kept.");
    }

    /// <summary>The same for the description itself, without an image.</summary>
    [Test]
    public async Task A_refused_description_is_told_after_the_screen_was_left()
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task, Answer = _ => Wire.Answered(403) };
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        var sending = page.SendAsync();
        await wire.Arrived;
        phone.App.Back();
        until.SetResult();
        await sending;
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Azure DevOps refused your change of the description of !4809: the token may lack Code: Read & write, or you may not change it. The text is kept.");
    }

    /// <summary>The read after the upload fails: the image is in Azure DevOps, so it is not said that nothing was sent.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task What_is_said_after_an_upload_is_true(bool hasImage)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write("Look:");
        if (hasImage)
        {
            await AddAsync(phone, page, _description);
            wire.Answer = r =>
            {
                wire.OnRead = (Whole, () => throw new HttpRequestException(HttpRequestError.NameResolutionError));
                return Accepted(r);
            };
        }
        else
        {
            wire.OnRead = (Whole, () => throw new HttpRequestException(HttpRequestError.NameResolutionError));
        }

        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(hasImage ? 1 : 0);
        await Assert.That(page.NotSent!.Text).IsEqualTo(hasImage
            ? "What the description says now could not be read, so the text was not saved. Its image is in Azure DevOps already, and is used when you save again. No network."
            : "What the description says now could not be read, so nothing was sent. No network.");
        (wire.OnRead, wire.Answer) = (null, null);
        wire.Written.Clear();
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
    }

    [GeneratedRegex(@"\APOST /fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4809/attachments/(Ledger-import-[0-9a-f]{12}\.png)\?api-version=7\.1 ")]
    private static partial Regex Uploaded();

    // Straight to the step that sends: what the screens would never do.
    private static async Task SendsNothingAsync(SendStep send)
    {
        await Assert.That(await send.ChangeDescriptionAsync(Guid.NewGuid(), Own, Mine) is CommentChanged { Result: { Outcome: SendOutcome.NotSent, Text: Off } }).IsTrue();
        await Assert.That(await send.UploadPullRequestImageAsync(Guid.NewGuid(), Own, "a.png", SampleImages.Png()) is ImageNotSent { Result: { Outcome: SendOutcome.NotSent, Text: Off } }).IsTrue();
    }

    private static bool IsUpload(HttpRequestMessage request) => request.RequestUri!.AbsolutePath.Contains("/attachments/", StringComparison.Ordinal);

    private static HttpResponseMessage Accepted(HttpRequestMessage request) => new(HttpStatusCode.Created)
    {
        Content = new StringContent(new JsonObject { ["id"] = 1, ["url"] = request.RequestUri!.GetLeftPart(UriPartial.Path) }.ToJsonString(), Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Said(string text) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($$"""{"pullRequestId":{{Own}},"description":{{JsonSerializer.Serialize(text)}}}""", Encoding.UTF8, "application/json"),
    };

    private static string TextOf(string written) => (string)JsonNode.Parse(written[written.IndexOf(" {", StringComparison.Ordinal)..])!["description"]!;

    /// <summary>The description is this from now on, whatever was sent; null: Azure DevOps leaves an empty one out.</summary>
    private static void Says(Wire wire, string? there) => wire.Rewrite = (path, text) =>
    {
        if (!path.Contains(Whole, StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        var pr = JsonNode.Parse(text)!.AsObject();
        pr.Remove("description");
        if (there is not null)
        {
            pr["description"] = there;
        }

        return pr.ToJsonString();
    };

    private static bool IsBegun(InventedApp phone) => phone.App.Session!.OwnComments.TextsNotInSight(_comment, []).Any(e => e.Screen == _description);

    private static async Task AddAsync(InventedApp phone, CommentPage page, CommentScreen screen)
    {
        phone.App.BeginImage(screen);
        phone.App.ChooseImage(_ => new ChosenFile("Ledger import.png", SampleImages.Png()));
        await CommentImagesTests.AddedAsync(page);
        await Assert.That(page.Images.All).HasSingleItem();
    }

    private static async Task<InventedApp> OpenAsync(Wire wire, CommentScreen screen, bool isOn = true)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = isOn }));
        Push(phone, screen);
        return phone;
    }

    private static void Push(InventedApp phone, CommentScreen screen)
    {
        phone.App.Navigation.Push(new PullRequestScreen(screen.Id));
        phone.App.Navigation.Push(screen);
    }

    private static async Task<CommentPage> PageAsync(InventedApp phone, CommentScreen screen)
    {
        var page = phone.App.Session!.Comment(screen);
        await page.OpenAsync();
        return page;
    }

    private static async Task<CommentPage> AgainAsync(InventedApp phone, CommentScreen screen)
    {
        phone.App.Left();
        await phone.Again().StartAsync();
        Push(phone, screen);
        return await PageAsync(phone, screen);
    }
}
