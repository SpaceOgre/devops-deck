using System.Net;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Wiki;

// What happens while something is waited for: a key pressed, a page closed, a colleague who saves or takes back.
public sealed partial class WikiEditingTests
{
    private const string Typed = "\nTyped meanwhile.";

    [Test]
    public async Task What_is_typed_while_a_conflict_is_looked_into_is_in_the_text_put_together()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        await wiki.SomebodyElseSavesAsync(Alert, "Theirs first.\n\n" + await wiki.TextOfAsync(Alert));
        var commit = new Held(wiki, uri => uri.Contains("/commits", StringComparison.Ordinal));

        wiki.Page.StartAction("save-wiki-page");
        await wiki.AskedAsync();
        wiki.Services.Actions.Confirm();
        await commit.Reached;
        wiki.Editor.Text += Typed;
        commit.Release();

        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("wiki-page-changed");
        await wiki.ConfirmAsync();

        await Assert.That(wiki.Editor.Text).StartsWith("Theirs first.").And.EndsWith(Line + Typed);
        await Assert.That(wiki.Drafts.All.Single().Text).EndsWith(Line + Typed);
    }

    [Test]
    public async Task A_text_that_is_another_than_the_one_asked_about_is_asked_about_again()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        await wiki.SomebodyElseSavesAsync(Alert, "Theirs first.\n\n" + await wiki.TextOfAsync(Alert));
        await wiki.SaveAsync();
        var first = await wiki.AskedAsync();

        wiki.Editor.Text += Typed;
        await wiki.ConfirmAsync();

        var again = await wiki.AskedAsync();
        await Assert.That(again).IsNotSameReferenceAs(first);
        await Assert.That(again.Name).IsEqualTo("wiki-page-changed");
        await wiki.ConfirmAsync();
        await Assert.That(wiki.Editor.Text).StartsWith("Theirs first.").And.EndsWith(Line + Typed);
    }

    [Test]
    public async Task What_is_typed_while_a_text_goes_to_another_page_goes_along()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        wiki.Fixtures.Capture.Status = (method, uri) => IsRead(method, uri, "When") ? HttpStatusCode.NotFound : null;
        await wiki.SaveAsync();
        await wiki.ConfirmAsync();
        ((WikiNewPageForm)(await wiki.AskedAsync()).Form!).Title = "Alerts";
        var read = new Held(wiki, uri => uri.Contains("Alerts", StringComparison.Ordinal));

        await Wait.UntilAsync(() => wiki.Services.Actions.CanConfirm);
        wiki.Services.Actions.Confirm();
        await read.Reached;
        wiki.Editor.Text += Typed;
        read.Release();
        await Wait.UntilAsync(() => wiki.Page.Board.Editing.Editor?.Title == "Alerts");

        await Assert.That(wiki.Editor.Text).EndsWith(Line + Typed);
        await Assert.That(wiki.Drafts.All.Single().Text).EndsWith(Line + Typed);
    }

    // Mine arrived, its answer did not, and they took my line back and changed another.
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_line_somebody_took_back_after_a_lost_answer_never_returns_by_itself(bool isRead)
    {
        await using var wiki = await Writing.OnAsync(Alert, "one\n\ntwo\n\nthree\n\nfour");
        wiki.Editor.Text = "one\n\ntwo mine\n\nthree\n\nfour";
        wiki.LoseAnswers = true;
        const string Theirs = "one\n\ntwo\n\nthree\n\nfour theirs";
        var isSent = false;
        wiki.Fixtures.Capture.NoAnswer = (method, uri) =>
        {
            var was = isSent;
            isSent |= method == "PUT";
            return !isRead && was && IsRead(method, uri, "When");
        };
        if (isRead)
        {
            // They are quicker than the read that looks what became of it.
            var isTheirs = false;
            wiki.Fixtures.Capture.Hold = async uri =>
            {
                if (isSent && !isTheirs && IsRead("GET", uri, "When"))
                {
                    isTheirs = true;
                    await wiki.SomebodyElseSavesAsync(Alert, Theirs);
                }
            };
        }

        await wiki.SaveAsync();
        if (!isRead)
        {
            await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("It is not known whether this was saved");
            (wiki.Fixtures.Capture.NoAnswer, wiki.LoseAnswers) = (null, false);
            await wiki.SomebodyElseSavesAsync(Alert, Theirs);
            await wiki.SaveAsync();
        }

        var asked = await wiki.AskedAsync();
        await Assert.That(asked.Consequence).Contains("did not say whether yours was saved").And.DoesNotContain("Yours was not saved");
        await Assert.That(asked.ConfirmText).IsEqualTo("Compare both");
        await Assert.That(wiki.Services.Actions.LastResult?.Message ?? string.Empty).DoesNotContain("Not saved");
        await Assert.That(wiki.Drafts.All.Single().Sent).IsNotNull();
        await wiki.ConfirmAsync();
        var compare = (WikiCompareForm)(await wiki.AskedAsync()).Form!;
        await Assert.That(compare.Problem).IsEqualTo("Choose what to keep in one place.");
        await Assert.That(compare.Places.Single(p => p.IsToChoose).TheirNote).Contains("does not have this change");
        compare.Places.Single(p => p.IsToChoose).Choice = MergeChoice.Theirs;
        await wiki.ConfirmAsync();

        await Assert.That(wiki.Editor.Text).IsEqualTo(Theirs);
    }

    [Test]
    public async Task A_page_closed_while_its_picture_is_uploaded_is_not_sent_and_writes_nothing_over_the_one_opened_again()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        await wiki.Editor.Images.AddAsync([Picture("board.png")]);
        await wiki.Editor.WhenIdleAsync();
        var upload = new Held(wiki, uri => uri.Contains("/attachments?", StringComparison.Ordinal));
        wiki.Page.StartAction("save-wiki-page");
        await wiki.AskedAsync();
        wiki.Services.Actions.Confirm();
        await upload.Reached;
        var saving = wiki.Page.Board.Editing.Work;

        wiki.Page.StartAction("close-wiki-editor");
        await wiki.EditAsync(Alert);
        wiki.Editor.Text += Typed;
        await wiki.Editor.WhenKeptAsync();
        upload.Release();
        await Wait.UntilAsync(() => saving.IsCompleted);

        await Assert.That(wiki.Drafts.All.Single().Text).EndsWith(Typed);
        await Assert.That(wiki.Puts.Any(p => p.Contains("/pages?", StringComparison.Ordinal))).IsFalse();
        await Assert.That(wiki.Services.Actions.LastResult!.Message).Contains("closed before it was sent");
    }

    [Test]
    public async Task What_is_typed_while_a_save_goes_out_stays_and_is_said_not_to_be_saved()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        var put = new Held(wiki, uri => wiki.Puts.Count == 1 && uri == wiki.Puts[0]);
        wiki.Page.StartAction("save-wiki-page");
        await wiki.AskedAsync();
        wiki.Services.Actions.Confirm();
        await put.Reached;
        wiki.Editor.Text += Typed;
        put.Release();
        await Wait.UntilAsync(() => wiki.Page.Board.Editing.Work.IsCompleted);

        await Assert.That(await wiki.TextOfAsync(Alert)).EndsWith(Line);
        await Assert.That(wiki.Editor.Text).EndsWith(Line + Typed);
        await Assert.That(wiki.Drafts.All.Single().Text).EndsWith(Line + Typed);
        await Assert.That(wiki.Services.Actions.LastResult!.Message).Contains("What you typed since is not saved.");

        // The version it goes on from is not known here, and the dialog does not hide that one is named.
        wiki.Page.StartAction("save-wiki-page");
        await Assert.That((await wiki.AskedAsync()).Form!.Requests.Single().IfMatch).Contains("the version the page has");
    }

    [Test]
    public async Task What_is_typed_while_a_save_finds_its_text_there_already_stays()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        await wiki.SomebodyElseSavesAsync(Alert, wiki.Editor.Text);
        var read = new Held(wiki, uri => IsRead("GET", uri, "When"));
        wiki.Page.StartAction("save-wiki-page");
        await wiki.AskedAsync();
        wiki.Services.Actions.Confirm();
        await read.Reached;
        wiki.Editor.Text += Typed;
        read.Release();
        await Wait.UntilAsync(() => wiki.Page.Board.Editing.Work.IsCompleted);

        await Assert.That(wiki.Editor.Text).EndsWith(Line + Typed);
        await Assert.That(wiki.Drafts.All.Single().Text).EndsWith(Line + Typed);
    }

    [Test]
    public async Task Edit_twice_while_the_page_opens_opens_it_once()
    {
        await using var wiki = await Writing.OnAsync(null);
        var read = new Held(wiki, uri => IsRead("GET", uri, "When"));
        var action = "edit-page:Sample-Project.wiki//" + Uri.EscapeDataString(Alert);
        wiki.Page.StartAction(action);
        await read.Reached;
        wiki.Page.StartAction(action);
        read.Release();
        await Wait.UntilAsync(() => wiki.Page.Board.Editing.IsOpen);
        await wiki.Page.WhenLoadedAsync();

        await Assert.That(wiki.Services.Actions.LastResult).IsNull();
        await Assert.That(wiki.Editor.Page.Path).IsEqualTo(Alert);
    }

    // The first is still taking the page when the second comes: this window is not another one.
    [Test]
    public async Task Edit_twice_while_the_page_is_taken_opens_it_and_blames_no_other_window()
    {
        await using var wiki = await Writing.OnAsync(null);
        var action = "edit-page:Sample-Project.wiki//" + Uri.EscapeDataString(Alert);
        var disk = await HeldDisk.OfAsync(wiki.Drafts);
        try
        {
            wiki.Page.StartAction(action);
            await Wait.UntilAsync(() => Directory.EnumerateFiles(wiki.Services.Paths.DraftsDirectory, "*.lock", SearchOption.AllDirectories).Any());
            wiki.Page.StartAction(action);
            await Task.Yield();
            await Assert.That(wiki.Services.Actions.LastResult?.Message).IsNull();
        }
        finally
        {
            await disk.ReleaseAsync();
        }

        await Wait.UntilAsync(() => wiki.Page.Board.Editing.IsOpen || wiki.Services.Actions.LastResult is not null);
        await wiki.Page.WhenLoadedAsync();

        await Assert.That(wiki.Services.Actions.LastResult?.Message).IsNull();
        await Assert.That(wiki.Editor.Page.Path).IsEqualTo(Alert);
    }

    [Test]
    public async Task A_kept_text_that_cannot_be_read_is_said_in_the_editor_with_its_file()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        await wiki.Editor.WhenKeptAsync();
        wiki.Page.StartAction("close-wiki-editor");
        var file = Directory.GetFiles(wiki.Services.Paths.DraftsDirectory!, "*.json", SearchOption.AllDirectories).Single();
        await File.WriteAllTextAsync(file, "{ broken");
        await wiki.EditAsync(Alert);

        await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("A text of yours is not shown here");
        await Assert.That(wiki.Editor.Note.Detail).Contains(Path.GetFileNameWithoutExtension(file) + ".unreadable-");
    }

    /// <summary>The requests a test holds on their way: the first says when it is there, and all go on when they are let.</summary>
    private sealed class Held
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Held(Writing wiki, Func<string, bool> holds) => wiki.Fixtures.Capture.Hold = uri =>
        {
            if (!holds(uri))
            {
                return Task.CompletedTask;
            }

            _reached.TrySetResult();
            return _released.Task;
        };

        public Task Reached => Wait.UntilAsync(() => _reached.Task.IsCompleted);

        public void Release() => _released.TrySetResult();
    }
}
