using System.Net;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Wiki;

// Every text kept on this computer can be seen, opened, put elsewhere and discarded, whatever became of its page.
public sealed partial class WikiEditingTests
{
    [Test]
    public async Task A_new_page_below_a_new_page_has_its_row_and_is_still_seen_when_the_one_above_is_discarded()
    {
        await using var wiki = await Writing.OnAsync(null);
        await wiki.WriteNewAsync("/Orders", "Returns", "Above.");
        await wiki.WriteNewAsync("/Orders/Returns", "Refunds", "Below.");
        await Assert.That(wiki.Page.Board.Rows.Single(r => r.Page.Path == "/Orders/Returns/Refunds").IsUnsaved).IsTrue();
        await Assert.That(wiki.Page.Board.NotSaved).IsEmpty();

        // F5 asks for no level below a page that is only here, and does not close it.
        var asked = wiki.Fixtures.Capture.Sent.Count;
        wiki.Page.Refresh();
        await wiki.Page.WhenLoadedAsync();
        await Assert.That(wiki.Fixtures.Capture.Sent.Skip(asked).Any(s => s.Uri.Contains("Returns", StringComparison.Ordinal))).IsFalse();
        await Assert.That(wiki.Page.Board.Rows.Any(r => r.Page.Path == "/Orders/Returns/Refunds")).IsTrue();

        await wiki.OpenAsync("/Orders/Returns");
        await wiki.DiscardAsync();

        await Assert.That(wiki.Page.Board.Rows.Any(r => r.Page.Path.StartsWith("/Orders/Returns", StringComparison.Ordinal))).IsFalse();
        var left = wiki.Page.Board.NotSaved.Single();
        await Assert.That((left.Page.Path, left.Where, left.IsUnsaved)).IsEqualTo(("/Orders/Returns/Refunds", "Orders / Returns", true));

        // Its parent is nowhere, so the other page is not offered below it.
        wiki.Page.Board.Selection.SelectRow(left);
        await wiki.Page.WhenLoadedAsync();
        await Assert.That(wiki.Page.Board.Detail.IsHomeless).IsTrue();
        wiki.Page.StartAction("put-wiki-text-elsewhere");
        await Assert.That(((WikiNewPageForm)(await wiki.AskedAsync()).Form!).Under!.Path).IsEqualTo("/");
        await wiki.ConfirmAsync();
        await Assert.That((wiki.Editor.Page.Path, wiki.Editor.Text)).IsEqualTo(("/Refunds", "Below."));
        await Assert.That(wiki.Drafts.All.Single().Page.Path).IsEqualTo("/Refunds");
        await Assert.That(wiki.Puts).IsEmpty();
    }

    [Test]
    public async Task A_text_of_a_page_that_was_renamed_is_seen_opens_and_can_be_discarded()
    {
        await using var wiki = await Writing.OnAsync(null);
        wiki.Keep(new(wiki.Connection.ProjectId, wiki.Page.Board.Place!.Wiki.Id, wiki.Page.Board.Place.Branch, "/Orders/Old name"));
        var row = wiki.Page.Board.NotSaved.Single();
        await Assert.That(wiki.Page.Board.HasNotSaved).IsTrue();

        wiki.Page.Board.Selection.SelectRow(row);
        await wiki.Page.WhenLoadedAsync();
        await Assert.That(wiki.Page.Board.Detail.UnsavedTitle).IsEqualTo("Your text is of a page that is no longer in the wiki");
        await Assert.That(wiki.Page.Board.Detail.IsHomeless).IsTrue();
        wiki.Page.StartAction("edit-wiki-page");
        await wiki.Page.WhenLoadedAsync();
        await Assert.That(wiki.Editor.Text).IsEqualTo("Mine.");
        await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("This page is no longer in the wiki");
        wiki.Page.StartAction("close-wiki-editor");
        await wiki.Page.WhenLoadedAsync();

        await wiki.DiscardAsync();

        await Assert.That(wiki.Page.Board.NotSaved).IsEmpty();
        await Assert.That(wiki.Page.Board.Selection.Selected).IsNotSameReferenceAs(row);
    }

    [Test]
    public async Task A_text_below_a_closed_page_is_among_those_without_a_row_until_the_page_is_opened()
    {
        await using var wiki = await Writing.OnAsync(null);
        var place = wiki.Page.Board.Place!;
        wiki.Keep(new(wiki.Connection.ProjectId, place.Wiki.Id, place.Branch, States));
        await Assert.That(wiki.Page.Board.NotSaved.Single().Page.Path).IsEqualTo(States);

        wiki.Page.Board.Toggle(wiki.Page.Board.Rows.Single(r => r.Page.Path == "/Orders"));
        await wiki.Page.WhenLoadedAsync();

        await Assert.That(wiki.Page.Board.Rows.Single(r => r.Page.Path == States).IsUnsaved).IsTrue();
        await Assert.That(wiki.Page.Board.NotSaved).IsEmpty();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_text_of_a_branch_or_wiki_that_is_not_shown_any_more_goes_into_the_one_shown_and_never_back(bool isBranch)
    {
        await using var wiki = await Writing.OnAsync(null);
        if (isBranch)
        {
            wiki.Page.StartAction("wiki:Orders handbook · release/2.8");
            await wiki.Page.WhenLoadedAsync();
        }

        var place = wiki.Page.Board.Place!;
        var asked = wiki.Fixtures.Capture.Sent.Count;
        wiki.Keep(new(wiki.Connection.ProjectId, isBranch ? place.Wiki.Id : Guid.NewGuid(), "release/2.7", "/Packing"));
        var row = wiki.Page.Board.NotSaved.Single();
        await Assert.That(row.Where).IsEqualTo(isBranch ? "branch release/2.7" : "A wiki that is not shown");
        wiki.Page.Board.Selection.SelectRow(row);
        await wiki.Page.WhenLoadedAsync();
        await Assert.That(wiki.Page.Board.Detail.UnsavedTitle).IsEqualTo("The wiki of this text is not shown any more");
        await Assert.That(wiki.Page.Board.Detail.NewSubPageAction.CanRun).IsFalse();
        wiki.Page.StartAction("edit-wiki-page");
        await wiki.Page.WhenLoadedAsync();
        await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("The wiki of this text is not shown any more");

        // Save has no page to go to: it asks for another one.
        wiki.Page.StartAction("save-wiki-page");
        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("wiki-page-gone");
        await wiki.ConfirmAsync();
        ((WikiNewPageForm)(await wiki.AskedAsync()).Form!).Title = "Packing slips";
        await wiki.ConfirmAsync();

        await Assert.That(wiki.Editor.Place).IsEqualTo(place);
        await Assert.That((wiki.Editor.Page.Path, wiki.Editor.Text)).IsEqualTo(("/Packing slips", "Mine."));
        await Assert.That(wiki.Drafts.All.Single().Page.Branch).IsEqualTo(place.Branch);
        await Assert.That(wiki.Fixtures.Capture.Sent.Skip(asked).Any(s => s.Uri.Contains("2.7", StringComparison.Ordinal))).IsFalse();
        await Assert.That(wiki.Puts).IsEmpty();
    }

    [Test]
    public async Task Texts_are_seen_and_open_when_the_wikis_may_not_be_read()
    {
        await using var wiki = new Writing();
        wiki.Fixtures.Capture.Status = (_, uri) => uri.Contains("/_apis/wiki/", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        wiki.Keep(new(wiki.Connection.ProjectId, Guid.NewGuid(), null, "/Packing"));

        wiki.Page.OnShown();
        await wiki.Page.WhenLoadedAsync();
        wiki.Page.Board.Selection.SelectRow(wiki.Page.Board.NotSaved.Single());
        await wiki.Page.WhenLoadedAsync();
        wiki.Page.StartAction("edit-wiki-page");
        await wiki.Page.WhenLoadedAsync();

        await Assert.That(wiki.Editor.Text).IsEqualTo("Mine.");

        // Refused is not taken away: nothing says that it is gone, or offers a wiki there is not.
        await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("The wikis may not be read now");
        await Assert.That(wiki.Page.Board.Detail.UnsavedTitle).IsEqualTo("The wikis may not be read now");
        await Assert.That(wiki.Page.Board.Detail.IsHomeless).IsFalse();
        wiki.Page.StartAction("save-wiki-page");
        await Wait.UntilAsync(() => wiki.Page.Board.Editing.Work.IsCompleted);
        await Assert.That(wiki.Services.Actions.Pending).IsNull();
        await Assert.That(wiki.Editor.Note.Detail).DoesNotContain("taken away").And.Contains("can be saved once");
    }

    [Test]
    public async Task Wikis_that_did_not_answer_are_said_to_be_unread()
    {
        await using var wiki = new Writing();
        wiki.Fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("/_apis/wiki/", StringComparison.Ordinal);
        wiki.Keep(new(wiki.Connection.ProjectId, Guid.NewGuid(), null, "/Packing"));

        wiki.Page.OnShown();
        await wiki.Page.WhenLoadedAsync();
        wiki.Page.Board.Selection.SelectRow(wiki.Page.Board.NotSaved.Single());
        await wiki.Page.WhenLoadedAsync();

        await Assert.That(wiki.Page.Board.Detail.UnsavedTitle).IsEqualTo("The wikis are not read");
    }

    [Test]
    public async Task A_text_that_could_not_be_written_is_written_when_the_editor_closes()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        await wiki.Editor.WhenKeptAsync();
        await using (wiki.BlockText())
        {
            wiki.Editor.Text += Typed;
            await wiki.Editor.WhenKeptAsync();
            await Assert.That(wiki.Editor.KeepProblem).IsNotNull();
        }

        var editor = wiki.Editor;
        wiki.Page.StartAction("close-wiki-editor");
        await editor.Released;

        await Assert.That(wiki.Later().All.Single().Text).EndsWith(Typed);
    }

    [Test]
    public async Task Quitting_writes_once_more_and_asks_about_a_text_that_the_disk_does_not_take()
    {
        await using var wiki = new Writing();
        var test = wiki.Test;
        var shell = new MainWindowViewModel(new ShellBuilder().Registry, test.Services);
        var drafts = wiki.Drafts;
        var page = new WikiDraftKey(Guid.NewGuid(), Guid.NewGuid(), null, "/On call/Rota");
        drafts.Save(new WikiDraft { Page = page, Base = string.Empty, Text = "one" });
        var file = Directory.GetFiles(test.Services.Paths.DraftsDirectory, "*.json", SearchOption.AllDirectories).Single();
        var exits = 0;
        await using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await drafts.KeepAsync(drafts.Find(page)! with { Text = "two" });

            await Assert.That(shell.AskBeforeExit(() => exits++)).IsTrue();
            await Assert.That(test.Services.Actions.Pending!.Title).IsEqualTo("Exit without sending your wiki text?");
            await Assert.That(test.Services.Actions.Pending.Subject).Contains("your text of Rota");
            test.Services.Actions.Confirm();
            await test.Services.Actions.LastRun;
            await Assert.That(exits).IsEqualTo(1);
            await Assert.That(shell.AskBeforeExit(() => exits++)).IsFalse();

            // Something typed after that is another text.
            await drafts.KeepAsync(drafts.Find(page)! with { Text = "three" });
            await Assert.That(shell.AskBeforeExit(() => exits++)).IsTrue();
            test.Services.Actions.Cancel();
            await test.Services.Actions.LastRun;
        }

        await Assert.That(shell.AskBeforeExit(() => exits++)).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(file)).Contains("three");
    }

    [Test]
    public async Task A_discard_that_failed_leaves_the_row_and_the_text()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        await wiki.Editor.WhenKeptAsync();
        wiki.Page.StartAction("close-wiki-editor");
        await wiki.Page.WhenLoadedAsync();
        await using (wiki.BlockText())
        {
            wiki.Page.StartAction("discard-wiki-text");
            await wiki.AskedAsync();
            wiki.Services.Actions.Confirm();
            await wiki.Services.Actions.LastRun;
            await Assert.That(wiki.Services.Actions.LastResult!.Message).Contains("still on this computer");
            await Assert.That(wiki.Page.Board.Rows.Single(r => r.Page.Path == Alert).IsUnsaved).IsTrue();
            await Assert.That(wiki.Drafts.All.Single().Text).EndsWith(Line);
        }

        await wiki.DiscardAsync();
        await Assert.That(wiki.Page.Board.Rows.Single(r => r.Page.Path == Alert).IsUnsaved).IsFalse();
    }

    [Test]
    public async Task A_file_of_a_text_that_is_wrong_is_said_on_the_page()
    {
        await using var wiki = new Writing();
        wiki.Later().Save(new WikiDraft { Page = new(wiki.Connection.ProjectId, Guid.NewGuid(), null, "/Packing"), Base = string.Empty, Text = "Mine." });
        var file = Directory.GetFiles(wiki.Services.Paths.DraftsDirectory, "*.json", SearchOption.AllDirectories).Single();
        await File.WriteAllTextAsync(file, "{ broken");

        wiki.Page.OnShown();
        await wiki.Page.WhenLoadedAsync();

        await Assert.That(wiki.Page.Board.TextsProblem).Contains("could not be read").And.Contains(".unreadable-");
    }

    [Test]
    [Arguments("one\rtwo\r\nthree\nmine", "one\ntwo\nthree\n", "mine")]
    [Arguments("one\rmine\rthree", "one\ntwo\nthree", "mine\r")]
    [Arguments("mine\r\ntwo", "one\ntwo", "mine\r\n")]
    [Arguments("one\r", "one", "")]
    public async Task The_changed_lines_are_found_however_the_lines_end(string text, string before, string mine)
    {
        var ranges = WikiEditor.RangesOf(before, text);

        await Assert.That(string.Concat(ranges.Select(r => text.Substring(r.Start, r.Length)))).IsEqualTo(mine);
    }

    [Test]
    public async Task What_is_typed_while_the_pictures_are_read_back_is_kept_with_every_picture()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        var picture = await wiki.AddPictureAndCloseAsync();
        var draft = wiki.Drafts.All.Single();
        var disk = await HeldDisk.OfAsync(wiki.Drafts);
        using var editor = new WikiEditor(wiki.Page.Board.Editing, wiki.Services, wiki.Page.Board.Place!, draft, [], null, new MemoryStream());
        try
        {
            editor.Text += Typed;

            await Assert.That(editor.Restored.IsCompleted).IsFalse();
            await Assert.That(wiki.Drafts.Find(draft.Page)!.Text).EndsWith(Typed);
            await Assert.That(wiki.Drafts.Find(draft.Page)!.Pictures).IsEquivalentTo([picture]);
        }
        finally
        {
            await disk.ReleaseAsync();
        }

        await editor.WhenKeptAsync();
        await Assert.That(editor.Images.Rows.Single().Name).IsEqualTo(picture);
        var onDisk = wiki.Later().Find(draft.Page)!;
        await Assert.That(onDisk.Text).EndsWith(Typed);
        await Assert.That(onDisk.Pictures).IsEquivalentTo([picture]);
    }

    [Test]
    public async Task A_picture_that_cannot_be_read_now_stays_the_texts_and_the_text_is_not_moved_without_it()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        var picture = await wiki.AddPictureAndCloseAsync();
        var file = Directory.GetFiles(wiki.Services.Paths.DraftsDirectory, picture, SearchOption.AllDirectories).Single();
        await using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await wiki.EditAsync(Alert);
            await Assert.That(wiki.Editor.Images.Rows).IsEmpty();
            wiki.Editor.Text += Typed;
            await wiki.Editor.WhenKeptAsync();
            await Assert.That(wiki.Drafts.All.Single().Pictures).IsEquivalentTo([picture]);

            await wiki.PutElsewhereAsync("Alerts");
            await Assert.That(wiki.Services.Actions.LastResult!.Message).Contains("cannot be read now, so your text stays where it is");
            await Assert.That(wiki.Editor.Page.Path).IsEqualTo(Alert);
        }

        // It can be read again: it goes along.
        await wiki.PutElsewhereAsync("Alerts");
        await wiki.Editor.WhenKeptAsync();
        await Assert.That(wiki.Editor.Title).IsEqualTo("Alerts");
        await Assert.That(wiki.Editor.Images.Rows.Single().Name).IsEqualTo(picture);
        await Assert.That(wiki.Editor.Text).EndsWith(Typed);
        await Assert.That(wiki.Drafts.All.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Compare_both_says_that_theirs_takes_my_lines_out_and_copies_my_text_before()
    {
        await using var wiki = await Writing.OnAsync(States);
        wiki.Editor.Text = wiki.Editor.Text.Replace("Ready to send", "Ready to ship", StringComparison.Ordinal);
        var mine = wiki.Editor.Text;
        await wiki.SaveAsync();
        await wiki.ConfirmAsync();

        var offer = (await wiki.AskedAsync()).Offer!;
        await Assert.That(offer.Line).Contains("no Undo");
        await offer.Run();

        await Assert.That(((RecordingClipboard)wiki.Services.Clipboard).Copied).IsEquivalentTo([mine]);
        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("wiki-compare");
        await Assert.That(wiki.Services.Actions.LastResult!.Message).IsEqualTo("Copied your text.");
    }
}
