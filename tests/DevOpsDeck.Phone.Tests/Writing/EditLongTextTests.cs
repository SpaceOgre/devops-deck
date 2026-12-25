using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>
/// Changing one long text of a work item, over the whole app without its screens. What it shares with an own comment is in
/// <see cref="EditCommentTests"/>; here is what differs: the revision, the format, and that the text is everybody's.
/// </summary>
public sealed class EditLongTextTests
{
    private const string Mine = "My new text, *invented*: \"å\" 👍";
    private const string Theirs = "Changed on another device";
    private const string Noor = "5a3c1e00-0000-4000-8000-000000000011";
    private const string Me = "5a3c1e00-0000-4000-8000-000000000001";
    private const string Patch = "PATCH /fabrikam-sample/_apis/wit/workitems/4101?$expand=all&api-version=7.2-preview.3 ";
    private const string Details = "/_apis/wit/workitemsbatch?api-version=7.2-preview.1";

    private static readonly CommentScreen _description = new(CommentOn.WorkItem, 4101, Field: WorkItem.DescriptionField);
    private static readonly CommentScreen _criteria = new(CommentOn.WorkItem, 4101, Field: WorkItem.AcceptanceCriteriaField);

    public static IEnumerable<Func<CommentScreen>> Both() => [() => _description, () => _criteria];

    // ---- What is sent ----

    /// <summary>The whole request, byte for byte, with the revision of the read right before it.</summary>
    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task One_request_changes_one_text_and_tests_the_revision(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        page.Write(Mine);
        await Assert.That(wire.Written).IsEmpty();
        wire.Clear();
        List<string> before = [];
        wire.Answer = _ =>
        {
            before = [.. wire.Read];
            return Said(screen, Mine);
        };
        await page.SendAsync();
        await Assert.That(wire.Written).IsEquivalentTo([Patch + Body(9, screen.Field!, Mine)]);

        // The text, then the client's own check of the project: whatever happens between them, the revision is tested.
        await Assert.That(before.Count).IsEqualTo(2);
        await Assert.That(before[0]).Contains(Details);
        await Assert.That(before[1]).Contains("/_apis/wit/workitemsbatch");
        await Assert.That(phone.App.TakeWords()).IsEqualTo(screen == _description ? "Saved the description of 4101." : "Saved the acceptance criteria of 4101.");
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4101));
        await Assert.That(IsKept(phone, screen)).IsFalse();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "comments"))).IsFalse();
    }

    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task What_was_saved_is_on_the_items_screen_and_the_other_text_is_as_it_was(CommentScreen screen)
    {
        using var phone = await OpenAsync(new Wire(), screen);
        var item = phone.App.Session!.WorkItem(4101);
        await item.OpenAsync();
        var other = WorkItemLongText.Of(item.Read.Value!.Details).Single(t => t.Field != screen.Field).Text;
        var page = await PageAsync(phone, screen);
        page.Write(Mine);
        await page.SendAsync();
        var texts = WorkItemLongText.Of(item.Read.Value!.Details);
        await Assert.That(texts.Single(t => t.Field == screen.Field).Text.Markdown).IsEqualTo(Mine);
        await Assert.That(texts.Single(t => t.Field != screen.Field).Text).IsEqualTo(other);
        phone.App.Navigation.Push(screen);
        page = await PageAsync(phone, screen);
        page.Write(Mine + ", again");
        await page.SendAsync();
        await Assert.That(phone.App.TakeWords()).StartsWith("Saved the ");
    }

    /// <summary>Only what is typed is changed: a mention goes back as the same id, and lines nobody touched end as they did.</summary>
    [Test]
    public async Task The_rest_of_the_text_goes_back_to_the_character()
    {
        var wire = new Wire();
        var before = $"Ask @<{Noor.ToUpperInvariant()}> first.\r\nAnd @<5A3C1E00-0000-4000-8000-0000000000FF>.\r\n\tThe end";
        SaysInstead(wire, _description, before);
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        await Assert.That(page.Text).DoesNotContain(Noor.ToUpperInvariant()).And.Contains("@<5A3C1E00-0000-4000-8000-0000000000FF>");
        await Assert.That(page.CanSend).IsFalse();
        page.Write(page.Text.ReplaceLineEndings("\n") + ", really");
        await Assert.That(page.Notified).IsEqualTo("The text is the whole team's.");
        page.Write(page.Text + " @<5A3C1E00-0000-4000-8000-0000000000FE>");
        await Assert.That(page.Notified).IsEqualTo("A person known only by id may be notified. The text is the whole team's.");
        await page.SendAsync();
        await Assert.That(wire.Written.Single()).IsEqualTo(Patch + Body(9, WorkItem.DescriptionField, before + ", really @<5A3C1E00-0000-4000-8000-0000000000FE>"));
    }

    [Test]
    public async Task Nothing_but_the_button_sends_and_an_empty_or_unchanged_text_does_not_go()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        var there = page.Text;
        foreach (var text in new[] { there, there + "x", there + " \n", string.Empty, " \n\t " })
        {
            page.Write(text);
            await Assert.That(page.CanSend).IsEqualTo(text == there + "x");
        }

        await page.SendAsync();
        page.Write(Mine);
        phone.App.Left();
        phone.App.Returned();
        phone.App.Back();
        phone.App.Navigation.Push(_description);
        SaysInstead(wire, _description, Theirs);
        page = await AgainAsync(phone, _description);
        page.UseTheirs();
        page.BringBack();
        page.KeepMine();
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>The write's body can be nothing but this, whatever asks for it.</summary>
    [Test]
    [Arguments("as it is", true)]
    [Arguments("another field", false)]
    [Arguments("html", false)]
    [Arguments("the format of another text", false)]
    [Arguments("no format", false)]
    [Arguments("no revision", false)]
    [Arguments("revision 0", false)]
    [Arguments("an empty text", false)]
    [Arguments("a fourth operation", false)]
    [Arguments("the query of a check", false)]
    [Arguments("the query of a state", false)]
    public async Task Only_a_long_text_that_stays_markdown_can_leave(string what, bool isWrite)
    {
        const string F = WorkItem.DescriptionField;
        var body = what switch
        {
            "another field" => Body(9, WorkItem.TitleField, Mine),
            "html" => Body(9, F, Mine).Replace("\"Markdown\"", "\"Html\"", StringComparison.Ordinal),
            "the format of another text" => Body(9, F, Mine).Replace($"Format/{F}", $"Format/{WorkItem.AcceptanceCriteriaField}", StringComparison.Ordinal),
            "no format" => Without(Body(9, F, Mine), 2),
            "no revision" => Without(Body(9, F, Mine), 0),
            "revision 0" => Body(0, F, Mine),
            "an empty text" => Body(9, F, " "),
            "a fourth operation" => Body(9, F, Mine)[..^1] + ",{\"op\":\"add\",\"path\":\"/fields/System.Title\",\"value\":\"x\"}]",
            _ => Body(9, F, Mine),
        };
        var query = what switch
        {
            "the query of a check" => "validateOnly=true&$expand=all&api-version=7.2-preview.3",
            "the query of a state" => "api-version=7.1",
            _ => "$expand=all&api-version=7.2-preview.3",
        };
        _ = AzureDevOps.AdoOrganization.TryParse("https://dev.azure.com/fabrikam-sample", out var organisation, out _);
        var found = PhoneWrites.Find(organisation!, "Sample Project", "PATCH", new Uri($"https://dev.azure.com/fabrikam-sample/_apis/wit/workitems/4101?{query}"), Encoding.UTF8.GetBytes(body));
        await Assert.That(found is not null).IsEqualTo(isWrite);

        static string Without(string body, int at)
        {
            var all = JsonNode.Parse(body)!.AsArray();
            all.RemoveAt(at);
            return all.ToJsonString();
        }
    }

    // ---- Somebody was faster ----

    /// <summary>The read before the save finds another text: nothing goes out, and who changed it is said only when that is known.</summary>
    [Test]
    [Arguments(10, Noor, "Noor Sample changed it meanwhile")]
    [Arguments(11, Noor, "It was changed meanwhile")]
    [Arguments(10, Me, "It was changed meanwhile")]
    public async Task Another_text_there_is_not_overwritten(int rev, string by, string title)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        SaysInstead(wire, _description, Theirs, rev, by);
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        var overtaken = page.Edit!.Stage is EditOvertaken now ? now : null;
        await Assert.That((overtaken!.Theirs, overtaken.Text, overtaken.Title)).IsEqualTo((Theirs, "Your text is still here. Nothing was saved.", title));
        await Assert.That(page.Text).IsEqualTo(Mine);

        // Decided, it goes over the revision that was looked at.
        page.KeepMine();
        wire.Answer = _ => Said(_description, Mine);
        await page.SendAsync();
        await Assert.That(wire.Written.Single()).IsEqualTo(Patch + Body(rev, WorkItem.DescriptionField, Mine));
    }

    /// <summary>Something else of the item was changed since the opening: that is nobody's conflict, and is not overwritten either.</summary>
    [Test]
    public async Task A_change_of_something_else_is_no_question()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        Item(wire, item => item["rev"] = 14);
        wire.Answer = _ => Said(_description, Mine);
        await page.SendAsync();
        await Assert.That(wire.Written.Single()).IsEqualTo(Patch + Body(14, WorkItem.DescriptionField, Mine));
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Saved the description of 4101.");
    }

    /// <summary>Between the last read and the save: Azure DevOps refuses the revision, whatever it answers with, and what is there is read again.</summary>
    [Test]
    [Arguments(412)]
    [Arguments(409)]
    [Arguments(400)]
    public async Task A_refused_revision_shows_both_texts(int status)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        wire.Answer = _ =>
        {
            SaysInstead(wire, _description, Theirs, 10, Noor);
            return Wire.Answered(status);
        };
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOvertaken(Theirs, "Your text is still here. Nothing was saved.", "Noor Sample"));
        await Assert.That(page.NotSent).IsNull();
        await Assert.That(page.CanSend).IsFalse();
        await Assert.That(IsKept(phone, _description)).IsTrue();
        page.UseTheirs();
        await Assert.That(page.Text).IsEqualTo(Theirs);
        page.BringBack();
        await Assert.That(page.Text).IsEqualTo(Mine);
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    [Arguments("the same text", 412, "Azure DevOps refused it, although the work item is as it was. Your text is kept.")]
    [Arguments("the same text", 409, "Azure DevOps refused it, although the work item is as it was. Your text is kept.")]
    [Arguments("a newer revision", 412, "Something else of the work item was changed at the same moment, so nothing was saved. Your text can still be saved: try again.")]
    [Arguments("the same text", 400, "Azure DevOps did not change it: a server's own words")]
    [Arguments("no read", 412, "Azure DevOps refused it, so nothing was saved, and the work item could not be read again. Your text is kept.")]
    [Arguments("no read", 400, "Azure DevOps did not change it: a server's own words")]
    [Arguments("my text", 412, null)]
    [Arguments("html", 412, WorkItemLongText.NotMarkdown)]
    [Arguments("gone", 412, "The work item was deleted, or cannot be read any more.")]
    public async Task After_a_no_what_is_there_says_what_to_do(string there, int status, string? words)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        wire.Answer = _ =>
        {
            switch (there)
            {
                case "a newer revision":
                    Item(wire, item => item["rev"] = 10);
                    break;
                case "no read":
                    wire.OnRead = (Details, () => throw new HttpRequestException("The network went away."));
                    break;
                case "my text":
                    SaysInstead(wire, _description, Mine, 10, Noor);
                    break;
                case "html":
                    Item(wire, item => item["multilineFieldsFormat"]![WorkItem.DescriptionField] = "html");
                    break;
                case "gone":
                    wire.OnRead = (Details, () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"count":0,"value":[]}""", Encoding.UTF8, "application/json") }));
                    break;
            }

            return Wire.Answered(status);
        };
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        if (words is null)
        {
            await Assert.That(phone.App.TakeWords()).IsEqualTo("Saved the description of 4101.");
            return;
        }

        await Assert.That(page.Edit!.Stage is EditOver over ? over.Reason : page.NotSent!.Text).StartsWith(words);
        await Assert.That(page.Text).IsEqualTo(Mine);
        await Assert.That(IsKept(phone, _description)).IsTrue();
        if (page.Edit.Stage is EditOpen)
        {
            // Nothing is in doubt: Azure DevOps said no.
            await Assert.That(phone.App.Texts.Find(KeptFor(phone, _description))!.MayHaveBeenSent).IsFalse();
        }
    }

    /// <summary>Not known is not saved: a yes without the text, or with another, is looked at, and what was typed stays until then.</summary>
    [Test]
    [Arguments(null, "Azure DevOps did not say what it saved")]
    [Arguments("Something else", "Azure DevOps answered with another text than was sent")]
    public async Task A_yes_without_the_text_that_was_sent_is_looked_at(string? answered, string why)
    {
        foreach (var there in new[] { "as before", Mine, Theirs })
        {
            var wire = new Wire();
            using var phone = await OpenAsync(wire, _description);
            var page = await PageAsync(phone, _description);
            page.Write(Mine);
            wire.Answer = _ =>
            {
                if (there != "as before")
                {
                    SaysInstead(wire, _description, there, 10, Noor);
                }

                return answered is null ? Said(_criteria, "Another field") : Said(_description, answered);
            };
            await page.SendAsync();
            await Assert.That(wire.Written).HasSingleItem();
            if (there == Mine)
            {
                await Assert.That(phone.App.TakeWords()).IsEqualTo("Saved the description of 4101.");
                continue;
            }

            await Assert.That(page.Edit!.Stage).IsEqualTo(there == Theirs
                ? new EditOvertaken(Theirs, $"{why}, and the text is now neither the old one nor yours. Your text is still here.", "Noor Sample")
                : new EditOpen(new EditNote("There was no clear answer", "Azure DevOps still has the old text. Yours was not sent again: it may arrive late, or Save sends it.")));
            await Assert.That(page.Text).IsEqualTo(Mine);
            await Assert.That(phone.App.TakeWords()).IsNull();
            await Assert.That(phone.App.Texts.Find(KeptFor(phone, _description))!.MayHaveBeenSent).IsTrue();
        }
    }

    /// <summary>The item's screen never keeps a text that is known to be old: it is read again when it is shown next, or as soon as that is allowed.</summary>
    [Test]
    [Arguments("somebody was faster")]
    [Arguments("no clear answer")]
    [Arguments("saved while the app has to wait")]
    [Arguments("closed during the save")]
    public async Task The_items_screen_does_not_keep_the_old_text(string what)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var item = phone.App.Session!.WorkItem(4101);
        await item.OpenAsync();
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        wire.Answer = _ =>
        {
            SaysInstead(wire, _description, what == "saved while the app has to wait" ? Mine : Theirs, 10, Noor);
            if (what == "closed during the save")
            {
                // As the shell does it after each step.
                phone.App.Back();
                phone.App.Session!.Keep(phone.App.Navigation.Stack);
            }

            return what switch
            {
                "no clear answer" => throw new HttpRequestException(HttpRequestError.ResponseEnded, "The connection broke."),
                "saved while the app has to wait" => Said(_description, Mine),
                _ => Wire.Answered(412),
            };
        };
        if (what == "saved while the app has to wait")
        {
            wire.OnRead = ("/_apis/wit/workItems/4101/comments", () => Task.FromResult(Wire.Answered(429)));
            await item.RefreshAsync();
            await Assert.That(item.Stops).IsNotNull();
        }

        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(item.Read.IsOutdated).IsEqualTo(what != "closed during the save");
        wire.OnRead = null;
        await (what == "saved while the app has to wait" ? item.RefreshAsync() : item.OpenAsync());
        await Assert.That(item.Read.IsOutdated).IsFalse();
        await Assert.That(item.Read.Value!.Details.Description.Markdown).IsEqualTo(what == "saved while the app has to wait" ? Mine : Theirs);
    }

    [Test]
    public async Task Without_an_answer_it_is_read_and_only_a_tap_sends_again()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        wire.Answer = _ => throw new HttpRequestException(HttpRequestError.ResponseEnded, "The connection broke.");
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(page.Edit!.Stage is EditOpen { Note.Title: "There was no clear answer" }).IsTrue();
        await Assert.That(page.CanSend).IsTrue();

        // It arrived late: Save finds it there and sends nothing.
        SaysInstead(wire, _description, Mine, 10, Me);
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Saved the description of 4101.");
    }

    // ---- What can be changed ----

    [Test]
    [Arguments("html", "words", WorkItemLongText.NotMarkdown)]
    [Arguments(null, "words", WorkItemLongText.NotMarkdown)]
    [Arguments("html", "<div><br></div>", "The text was removed, and a new one is written on the computer or in the browser.")]
    public async Task A_text_in_another_form_is_never_written_over(string? format, string text, string reason)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        Item(wire, item =>
        {
            item["fields"]![WorkItem.DescriptionField] = text;
            item["multilineFieldsFormat"]!.AsObject().Remove(WorkItem.DescriptionField);
            if (format is not null)
            {
                item["multilineFieldsFormat"]![WorkItem.DescriptionField] = format;
            }
        });
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOver(reason));
        await Assert.That(page.Text).IsEqualTo(Mine);
    }

    [Test]
    public async Task An_item_that_went_to_another_project_is_not_written_to()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        page.Write(Mine);
        wire.Project = "Other Project";
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOver("It is in another project, so it can only be changed in the browser."));
    }

    /// <summary>On the item's screen: what is Markdown and has words can be changed, of the rest it is said where, and an empty one says nothing.</summary>
    [Test]
    public async Task The_way_to_it_stands_beside_markdown_only()
    {
        using var phone = await OpenAsync(new Wire(), _description);
        var session = phone.App.Session!;
        var item = session.WorkItem(4101);
        await item.OpenAsync();
        await Assert.That(WorkItemLongText.Of(item.Read.Value!.Details).Select(t => session.OwnComments.Of(item, t.Field, t.Text) is OwnEdit edit ? edit : null).OfType<OwnEdit>())
            .IsEquivalentTo([new OwnEdit(_description, IsBegun: false), new OwnEdit(_criteria, IsBegun: false)]);
        await Assert.That(new OwnEdit(_criteria, IsBegun: false).Name).IsEqualTo("Edit the acceptance criteria");
        await Assert.That(new OwnEdit(_criteria, IsBegun: true).Name).IsEqualTo("Go on editing the acceptance criteria, it is not saved");
        await Assert.That(session.OwnComments.Of(item, WorkItem.DescriptionField, WorkItemText.Of(null, "markdown")).Value).IsEqualTo(new OwnOnly());
        foreach (var other in new[] { WorkItemText.Of("<p>Words</p>", "html"), WorkItemText.Of("Words", null) })
        {
            await Assert.That(session.OwnComments.Of(item, WorkItem.DescriptionField, other).Value).IsEqualTo(new OwnInBrowser(WorkItemLongText.NotMarkdown));
        }
    }

    // ---- What is kept ----

    /// <summary>Each text of the item apart, and all of them apart from a comment.</summary>
    [Test]
    public async Task What_was_typed_is_kept_apart_and_stays_in_reach()
    {
        using var phone = await OpenAsync(new Wire(), _description);
        (await PageAsync(phone, _description)).Write(Mine);
        (await PageAsync(phone, _criteria)).Write("Other words");
        var item = new CommentScreen(CommentOn.WorkItem, 4101);
        (await PageAsync(phone, item)).Write("A comment");
        await AgainAsync(phone, _description);
        var session = phone.App.Session!;
        await Assert.That((await PageAsync(phone, _description)).Text).IsEqualTo(Mine);
        await Assert.That((await PageAsync(phone, _criteria)).Text).IsEqualTo("Other words");
        await Assert.That(session.Comment(item).Text).IsEqualTo("A comment");
        await Assert.That(session.OwnComments.NotInSight(item, [])).IsEmpty();
        await Assert.That(session.OwnComments.TextsNotInSight(item, [WorkItem.DescriptionField])).IsEquivalentTo([new OwnEdit(_criteria, IsBegun: true)]);
        await Assert.That(OwnComments.NotInSightText(session.OwnComments.TextsNotInSight(item, []))).IsEqualTo("You began to change 2 texts that are not shown here.");
        await Assert.That(Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(phone.Folder, "comments")))).DoesNotContain("Other words");
        var page = session.Comment(_criteria);
        page.Remove();
        await Assert.That(session.OwnComments.TextsNotInSight(item, [])).IsEquivalentTo([new OwnEdit(_description, IsBegun: true)]);
    }

    /// <summary>An image goes in the same tap, before the text that shows it, and only for a text that can still be saved.</summary>
    [Test]
    public async Task An_image_goes_before_the_text()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _description);
        var page = await PageAsync(phone, _description);
        phone.App.BeginImage(_description);
        phone.App.ChooseImage(_ => new ChosenFile("Ledger import.png", SampleImages.Png()));
        await CommentImagesTests.AddedAsync(page);
        await Assert.That(page.Images.Refusal).IsNull();
        await Assert.That(page.Images.All).HasSingleItem();
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(wire.Written[0]).Contains("/_apis/wit/attachments?fileName=");
        await Assert.That(wire.Written[1]).StartsWith(Patch).And.Contains("https://dev.azure.com/fabrikam-sample/");
    }

    [Test]
    public async Task The_screen_is_saved_with_the_text_it_changes()
    {
        var navigation = new Navigation();
        navigation.Push(_criteria);
        var next = new Navigation();
        next.Restore(navigation.Save());
        await Assert.That(next.Top).IsEqualTo(_criteria);
    }

    private static string Body(int rev, string field, string text) =>
        $$"""[{"op":"test","path":"/rev","value":{{rev}}},{"op":"add","path":"/fields/{{field}}","value":{{Json(text)}}},{"op":"add","path":"/multilineFieldsFormat/{{field}}","value":"Markdown"}]""";

    private static HttpResponseMessage Said(CommentScreen screen, string text) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($$$"""{"id":4101,"rev":10,"fields":{"{{{screen.Field}}}":{{{Json(text)}}}}}""", Encoding.UTF8, "application/json"),
    };

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    /// <summary>The text is this from now on, whatever was sent.</summary>
    private static void SaysInstead(Wire wire, CommentScreen screen, string there, int rev = 9, string by = Noor) => Item(wire, item =>
    {
        item["rev"] = rev;
        item["fields"]![screen.Field!] = there;
        item["fields"]!["System.ChangedBy"] = new JsonObject { ["id"] = by, ["displayName"] = by == Noor ? "Noor Sample" : "Alex Example" };
    });

    private static void Item(Wire wire, Action<JsonObject> change) => wire.Item = item =>
    {
        if ((int)item["id"]! == 4101)
        {
            change(item);
        }
    };

    private static KeptFor KeptFor(InventedApp phone, CommentScreen screen) =>
        new(phone.Invented.Connection.Organisation, phone.Invented.Connection.UserId, phone.Invented.Connection.ProjectId, screen.On, screen.Id, Field: screen.Field);

    private static bool IsKept(InventedApp phone, CommentScreen screen) =>
        phone.App.Session!.OwnComments.TextsNotInSight(screen with { Field = null }, []).Any(e => e.Screen == screen);

    private static async Task<InventedApp> OpenAsync(Wire wire, CommentScreen screen)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        Push(phone, screen);
        return phone;
    }

    private static void Push(InventedApp phone, CommentScreen screen)
    {
        phone.App.Navigation.Push(new WorkItemScreen(screen.Id));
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
