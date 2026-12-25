using System.Net;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Wiki;

/// <summary>
/// Writing in the wiki over the default fixtures, whose wiki keeps what is saved and takes a save only with the version the page
/// has. What must never happen: a text is lost, or another person's work is written over.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public sealed partial class WikiEditingTests
{
    private const string Alert = "/How we work/On call/When an alert comes";
    private const string States = "/Orders/Order states";
    private const string Line = "\nWrite in the channel every 30 minutes.";

    [Test]
    public async Task Nothing_is_sent_before_Save_is_confirmed_and_then_only_what_was_changed()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        var before = wiki.Editor.Text;
        wiki.Editor.Text += Line;
        await wiki.Editor.WhenIdleAsync();
        await Assert.That(wiki.Editor.StateText).IsEqualTo("Not saved. Kept on this computer as you write.");

        wiki.Page.StartAction("save-wiki-page");
        var request = await wiki.AskedAsync();
        await Assert.That(request.Consequence).IsEqualTo("Everyone who reads the wiki sees it at once.");
        await Assert.That(request.Form!.Requests.Single().IfMatch).IsNotNull();
        await Assert.That(ActionRequest.Show(request.Form.Requests)).Contains($"\nIf-Match: {request.Form.Requests.Single().IfMatch}\n");
        await Assert.That(((WikiSaveForm)request.Form).Lines.Select(l => (l.IsAdded, l.Text))).IsEquivalentTo([(true, Line.Trim())]);
        await Assert.That(wiki.Puts).IsEmpty();

        await wiki.ConfirmAsync();

        await Assert.That(wiki.Page.Board.Editing.IsOpen).IsFalse();
        await Assert.That(await wiki.TextOfAsync(Alert)).IsEqualTo(before + Line);
        await Assert.That(wiki.Drafts.All).IsEmpty();
        await Assert.That(wiki.Puts.Count).IsEqualTo(1);
        await Assert.That(wiki.Page.SubjectName).IsEqualTo("When an alert comes");
        await Assert.That(wiki.Page.Board.Detail.Markdown).Contains(Line.Trim());
    }

    [Test]
    public async Task Line_ends_a_byte_order_mark_and_the_last_line_stay_as_they_were()
    {
        await using var wiki = await Writing.OnAsync("/Welcome", content: "\uFEFFOne\r\nTwo\r\nThree");
        await Assert.That(wiki.Editor.Text).DoesNotContain("\r");
        wiki.Editor.Text = wiki.Editor.Text.Replace("Two", "2", StringComparison.Ordinal);

        await wiki.SaveAsync();

        await Assert.That(await wiki.TextOfAsync("/Welcome")).IsEqualTo("\uFEFFOne\r\n2\r\nThree");
    }

    [Test]
    public async Task A_text_not_saved_is_there_after_closing_refreshing_and_a_new_start()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        var text = wiki.Editor.Text;
        await wiki.Editor.Kept;
        wiki.Page.StartAction("close-wiki-editor");

        await Assert.That(wiki.Page.Board.Rows.Single(r => r.Page.Path == Alert).IsUnsaved).IsTrue();
        await Assert.That(wiki.Page.Board.Detail.UnsavedTitle).IsNotNull();
        wiki.Page.Refresh();
        await wiki.Page.WhenLoadedAsync();

        // Another start reads what is on disk.
        var again = new WikiDraftStore(wiki.Services.Paths.DraftsDirectory, wiki.Services.Time, wiki.Services.Log).For(wiki.Connection.CacheKey);
        await Assert.That(again.All.Single().Text).IsEqualTo(text);

        await wiki.EditAsync(Alert);
        await Assert.That(wiki.Editor.Text).IsEqualTo(text);
        await Assert.That(wiki.Editor.Note).IsNull();
        await Assert.That(wiki.Puts).IsEmpty();
    }

    [Test]
    public async Task A_box_that_is_taken_away_does_not_empty_the_text()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        await wiki.Editor.Kept;
        var editor = wiki.Editor;
        wiki.Page.StartAction("close-wiki-editor");

        editor.Text = null!;
        editor.Text = "something else";

        await Assert.That(wiki.Drafts.All.Single().Text).EndsWith(Line);
    }

    [Test]
    public async Task The_text_as_it_was_again_leaves_nothing_kept()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        var before = wiki.Editor.Text;
        wiki.Editor.Text += Line;
        await wiki.Editor.Kept;
        wiki.Editor.Text = before;
        await wiki.Editor.WhenIdleAsync();

        await Assert.That(wiki.Drafts.All).IsEmpty();
        await Assert.That(wiki.Editor.IsUnsaved).IsFalse();
        wiki.Page.StartAction("save-wiki-page");
        await wiki.Page.Board.Editing.Work;
        await Assert.That(wiki.Page.Board.Editing.Notice).IsEqualTo("Nothing is changed.");
        await Assert.That(wiki.Services.Actions.Pending).IsNull();
    }

    [Test]
    public async Task Changed_meanwhile_in_another_place_both_are_kept_and_the_next_save_names_the_new_version()
    {
        // The fixtures' other person saves right before this save arrives.
        await using var wiki = await Writing.OnAsync(States);
        wiki.Editor.Text += "\nMine.";

        await wiki.SaveAsync();

        var request = await wiki.AskedAsync();
        await Assert.That(request.Title).IsEqualTo("Someone changed the page while you wrote");
        await Assert.That(request.Consequence).StartsWith("Ivo Sample saved it ");
        await Assert.That(request.ConfirmText).IsEqualTo("Put mine into the new version");
        await Assert.That(await wiki.TextOfAsync(States)).DoesNotContain("Mine.");
        await Assert.That(wiki.Editor.Text).EndsWith("Mine.");
        await wiki.ConfirmAsync();

        // Nothing is sent by that: the person sees both first.
        await Assert.That(wiki.Editor.Text).Contains("Ready to pack");
        await Assert.That(wiki.Editor.Text).EndsWith("Mine.");
        await Assert.That(wiki.Puts.Count).IsEqualTo(1);
        await wiki.SaveAsync();

        var saved = await wiki.TextOfAsync(States);
        await Assert.That(saved).Contains("Ready to pack");
        await Assert.That(saved).EndsWith("Mine.");
        await Assert.That(wiki.Puts.Count).IsEqualTo(2);
        await Assert.That(wiki.Drafts.All).IsEmpty();
    }

    [Test]
    public async Task Changed_in_the_same_place_the_person_chooses_and_nothing_is_put_together_before()
    {
        await using var wiki = await Writing.OnAsync(States);
        wiki.Editor.Text = wiki.Editor.Text.Replace("Ready to send", "Ready to ship", StringComparison.Ordinal);
        await wiki.SaveAsync();

        await Assert.That((await wiki.AskedAsync()).ConfirmText).IsEqualTo("Compare both");
        await wiki.ConfirmAsync();
        var compare = (WikiCompareForm)(await wiki.AskedAsync()).Form!;
        await Assert.That(compare.Problem).IsEqualTo("Choose what to keep in one place.");
        await Assert.That(wiki.Services.Actions.CanConfirm).IsFalse();
        compare.Places.Single(p => p.IsToChoose).KeepsBoth = true;
        await wiki.ConfirmAsync();

        await Assert.That(wiki.Editor.Text).Contains("Ready to pack");
        await Assert.That(wiki.Editor.Text).Contains("Ready to ship");
        await Assert.That(wiki.Puts.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Changed_before_the_save_is_seen_by_the_read_before_it_and_nothing_is_sent()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        await wiki.SomebodyElseSavesAsync(Alert, "Theirs.");
        var sent = wiki.Puts.Count;

        await wiki.SaveAsync();

        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("wiki-page-changed");
        wiki.Services.Actions.Cancel();
        await wiki.Page.Board.Editing.Work;
        await Assert.That(wiki.Puts.Count).IsEqualTo(sent);
        await Assert.That(await wiki.TextOfAsync(Alert)).IsEqualTo("Theirs.");
        await Assert.That(wiki.Editor.Text).EndsWith(Line);
        await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("Someone changed the page while you wrote");
        await Assert.That(wiki.Drafts.All.Single().Text).EndsWith(Line);
    }

    [Test]
    public async Task A_save_that_arrived_without_an_answer_is_found_by_reading_and_not_sent_again()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        wiki.LoseAnswers = true;

        await wiki.SaveAsync();

        await Assert.That(wiki.Page.Board.Editing.IsOpen).IsFalse();
        await Assert.That(wiki.Puts.Count).IsEqualTo(1);
        await Assert.That(await wiki.TextOfAsync(Alert)).EndsWith(Line);
        await Assert.That(wiki.Drafts.All).IsEmpty();
    }

    [Test]
    public async Task A_save_that_did_not_arrive_is_sent_again_once_the_person_says_so()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        wiki.Fixtures.Capture.NoAnswer = (method, _) => method == "PUT";

        await wiki.SaveAsync();

        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("wiki-page-as-before");
        await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("It is not known whether your last save arrived");
        await Assert.That(wiki.Drafts.All.Single().Sent).IsNotNull();
        wiki.Fixtures.Capture.NoAnswer = null;
        await wiki.ConfirmAsync();
        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("save-wiki-page");
        await Assert.That(wiki.Drafts.All.Single().Sent).IsNull();
        await wiki.ConfirmAsync();
        await Assert.That(await wiki.TextOfAsync(Alert)).EndsWith(Line);
    }

    [Test]
    public async Task A_save_nobody_can_say_anything_about_keeps_what_was_sent_and_the_next_one_looks_first()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        wiki.LoseAnswers = true;
        var isSent = false;
        wiki.Fixtures.Capture.NoAnswer = (method, uri) =>
        {
            var was = isSent;
            isSent |= method == "PUT";
            return was && uri.Contains("/pages?", StringComparison.Ordinal);
        };

        await wiki.SaveAsync();
        await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("It is not known whether this was saved");
        await Assert.That(wiki.Drafts.All.Single().Sent).IsNotNull();

        // Another try that cannot even look at the page still knows what was sent.
        await wiki.SaveAsync();
        await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("Not saved");
        await Assert.That(wiki.Drafts.All.Single().Sent).IsNotNull();
        await Assert.That(wiki.Puts.Count).IsEqualTo(1);

        // It had arrived. More is written, and that goes on from it without a question.
        wiki.Fixtures.Capture.NoAnswer = null;
        wiki.LoseAnswers = false;
        wiki.Editor.Text += "\nMore.";
        await wiki.SaveAsync();
        await Assert.That(wiki.Page.Board.Editing.IsOpen).IsFalse();
        await Assert.That(await wiki.TextOfAsync(Alert)).EndsWith(Line + "\nMore.");
    }

    [Test]
    public async Task A_page_that_is_gone_is_not_made_again_and_the_text_goes_on_another()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        wiki.Fixtures.Capture.Status = (method, uri) => IsRead(method, uri, "When") ? HttpStatusCode.NotFound : null;

        await wiki.SaveAsync();
        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("wiki-page-gone");
        await wiki.ConfirmAsync();
        var form = (WikiNewPageForm)(await wiki.AskedAsync()).Form!;
        form.Title = "Alerts";
        await wiki.ConfirmAsync();

        await Assert.That(wiki.Editor.Page.Path).IsEqualTo("/How we work/On call/Alerts");
        await Assert.That(wiki.Editor.Text).EndsWith(Line);
        await Assert.That(wiki.Drafts.All.Single().Page.Path).IsEqualTo("/How we work/On call/Alerts");
        await Assert.That(wiki.Puts).IsEmpty();
        await wiki.SaveAsync();
        await Assert.That(await wiki.TextOfAsync("/How we work/On call/Alerts")).EndsWith(Line);
    }

    [Test]
    public async Task Without_a_version_the_page_is_not_opened_to_be_written_in()
    {
        await using var wiki = await Writing.OnAsync(null);
        wiki.HideVersions = true;

        await wiki.Page.Board.EditAsync(new WikiLink("Sample-Project.wiki", Alert, null, null, null));

        await Assert.That(wiki.Page.Board.Editing.IsOpen).IsFalse();
        await Assert.That(wiki.Puts).IsEmpty();
    }

    [Test]
    public async Task A_new_page_is_made_where_it_was_asked_for_and_stands_in_the_tree_before_it_is_saved()
    {
        await using var wiki = await Writing.OnAsync(null);
        await wiki.NewPageAsync("/Orders", "Returns");
        await Assert.That(wiki.Editor.IsNew).IsTrue();
        wiki.Editor.Text = "Sent back within a month.";
        await wiki.Editor.WhenIdleAsync();
        await Assert.That(wiki.Puts).IsEmpty();
        wiki.Page.StartAction("close-wiki-editor");
        await wiki.Page.WhenLoadedAsync();
        await Assert.That(wiki.Page.Board.Rows.Single(r => r.Page.Path == "/Orders/Returns").IsUnsaved).IsTrue();

        await wiki.EditAsync("/Orders/Returns");
        await wiki.SaveAsync();

        await Assert.That(await wiki.TextOfAsync("/Orders/Returns")).IsEqualTo("Sent back within a month.");
        await Assert.That(wiki.Page.SubjectName).IsEqualTo("Returns");
        await Assert.That(wiki.Page.Board.Rows.Single(r => r.Page.Path == "/Orders/Returns").IsUnsaved).IsFalse();
    }

    [Test]
    public async Task A_title_that_is_taken_is_refused_before_anything_is_sent()
    {
        await using var wiki = await Writing.OnAsync(null);
        wiki.Page.StartAction("new-below:Sample-Project.wiki//" + Uri.EscapeDataString("/Orders"));
        var form = (WikiNewPageForm)(await wiki.AskedAsync()).Form!;
        await Wait.UntilAsync(() => form.Parents.All.Count > 5);
        foreach (var title in new[] { "Order states", "order STATES", "", ".hidden", "a/b", "a#b" })
        {
            form.Title = title;
            await Assert.That(form.Problem).IsNotNull();
            await Assert.That(wiki.Services.Actions.CanConfirm).IsFalse();
        }

        form.Title = "Returns";
        await Assert.That(form.Problem).IsNull();
        wiki.Services.Actions.Cancel();
        await Assert.That(wiki.Puts).IsEmpty();
    }

    [Test]
    public async Task A_new_page_somebody_else_made_meanwhile_is_not_written_over()
    {
        await using var wiki = await Writing.OnAsync(null);
        await wiki.NewPageAsync("/Orders", "Returns");
        wiki.Editor.Text = "Mine.";
        await wiki.SomebodyElseSavesAsync("/Orders/Returns", "Theirs.");
        var sent = wiki.Puts.Count;

        await wiki.SaveAsync();

        await Assert.That((await wiki.AskedAsync()).Title).IsEqualTo("Someone made this page while you wrote");
        await Assert.That(wiki.Puts.Count).IsEqualTo(sent);
        await Assert.That(await wiki.TextOfAsync("/Orders/Returns")).IsEqualTo("Theirs.");
        await Assert.That(wiki.Editor.Text).IsEqualTo("Mine.");
        await wiki.ConfirmAsync();
        var form = (WikiNewPageForm)(await wiki.AskedAsync()).Form!;
        await Assert.That(form.Problem).IsNotNull();
        form.Title = "Returns and refunds";
        await wiki.ConfirmAsync();
        await wiki.SaveAsync();
        await Assert.That(await wiki.TextOfAsync("/Orders/Returns and refunds")).IsEqualTo("Mine.");
        await Assert.That(await wiki.TextOfAsync("/Orders/Returns")).IsEqualTo("Theirs.");
    }

    [Test]
    public async Task Pictures_go_first_and_the_page_names_them_where_they_are()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        await wiki.Editor.Images.AddAsync([Picture("board.png")]);
        await wiki.Editor.WhenIdleAsync();
        await Assert.That(wiki.Puts).IsEmpty();
        wiki.Page.StartAction("save-wiki-page");
        await Assert.That(((WikiSaveForm)(await wiki.AskedAsync()).Form!).PicturesText).Contains("board");

        await wiki.ConfirmAsync();

        await Assert.That(wiki.Puts.Count).IsEqualTo(2);
        await Assert.That(wiki.Puts[0]).Contains("/attachments?");
        await Assert.That(await wiki.TextOfAsync(Alert)).Contains("](/.attachments/board");
    }

    [Test]
    public async Task A_picture_that_is_refused_stops_the_save_and_the_text_and_picture_stay()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        await wiki.Editor.Images.AddAsync([Picture("board.png")]);
        var text = wiki.Editor.Text;
        wiki.Fixtures.Capture.Status = (method, uri) => method == "PUT" && uri.Contains("/attachments?", StringComparison.Ordinal) ? HttpStatusCode.BadRequest : null;

        await wiki.SaveAsync();

        await Assert.That(wiki.Puts.Count(p => p.Contains("/pages?", StringComparison.Ordinal))).IsEqualTo(0);
        await Assert.That(wiki.Editor.Images.Failure).IsNotNull();
        await Assert.That(wiki.Editor.Text).IsEqualTo(text);
        await wiki.Editor.Kept;
        wiki.Page.StartAction("close-wiki-editor");
        await wiki.EditAsync(Alert);
        await wiki.Editor.WhenIdleAsync();
        await Assert.That(wiki.Editor.Images.Rows.Count).IsEqualTo(1);
        await Assert.That(wiki.Editor.Text).IsEqualTo(text);
    }

    [Test]
    public async Task A_picture_that_does_not_come_back_as_it_was_is_not_named_in_the_page()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        await wiki.Editor.Images.AddAsync([Picture("board.png")]);
        wiki.Fixtures.Capture.MapBody = (uri, body) => uri.Contains("%2F.attachments%2Fboard", StringComparison.OrdinalIgnoreCase) || uri.Contains("/.attachments/board", StringComparison.Ordinal) ? "other bytes" : body;

        await wiki.SaveAsync();

        await Assert.That(wiki.Puts.Count(p => p.Contains("/pages?", StringComparison.Ordinal))).IsEqualTo(0);
        await Assert.That(wiki.Editor.Images.Failure).IsNotNull();
    }

    [Test]
    public async Task A_repositorys_wiki_says_that_a_save_is_a_commit_and_a_branch_policy_in_words()
    {
        await using var wiki = await Writing.OnAsync(null);
        wiki.Page.StartAction("wiki:Orders handbook · release/2.8");
        await wiki.Page.WhenLoadedAsync();
        wiki.Page.StartAction("edit-wiki-page");
        await wiki.Page.WhenLoadedAsync();
        wiki.Editor.Text += "\nMore.";
        wiki.Page.StartAction("save-wiki-page");

        await Assert.That((await wiki.AskedAsync()).Consequence)
            .IsEqualTo("Saving is a commit by you to the branch release/2.8 in the repository orders-api. Everyone who reads the wiki sees it at once.");
        await wiki.ConfirmAsync();

        await Assert.That(wiki.Editor.Note!.Detail).Contains("release/2.8 of orders-api takes changes only through a pull request");
        await Assert.That(wiki.Editor.Note.OffersBrowser).IsTrue();
        await Assert.That(wiki.Editor.Text).EndsWith("More.");
    }

    [Test]
    public async Task A_token_that_may_not_write_disables_Edit_with_its_reason_until_F5()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        wiki.Fixtures.Capture.Status = (method, _) => method == "PUT" ? HttpStatusCode.Forbidden : null;
        await wiki.SaveAsync();
        await Assert.That(wiki.Editor.Note!.Detail).Contains("Wiki");
        wiki.Page.StartAction("close-wiki-editor");
        await wiki.Page.WhenLoadedAsync();

        // The text kept here still opens, to be copied; nothing else is written in.
        await Assert.That(wiki.Page.Board.Detail.NewSubPageAction.CanRun).IsFalse();
        wiki.Page.StartAction("edit-wiki-page");
        await wiki.Page.WhenLoadedAsync();
        await Assert.That(wiki.Editor.Text).EndsWith(Line);
        wiki.Page.StartAction("close-wiki-editor");
        wiki.Page.StartAction("open-page:/Welcome");
        await wiki.Page.WhenLoadedAsync();
        await Assert.That(wiki.Page.Board.Detail.EditAction.CanRun).IsFalse();
        await Assert.That(wiki.Page.Board.Detail.Markdown).IsNotNull();
        wiki.Fixtures.Time.Advance(TimeSpan.FromMinutes(1));
        wiki.Test.Time.Advance(TimeSpan.FromMinutes(1));
        wiki.Page.Refresh();
        await wiki.Page.WhenLoadedAsync();
        await Assert.That(wiki.Page.Board.Detail.EditAction.CanRun).IsTrue();
        await Assert.That(wiki.Drafts.All.Single().Text).EndsWith(Line);
    }

    [Test]
    public async Task Discard_asks_first_and_takes_only_that_text()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        await wiki.Editor.Kept;
        wiki.Page.StartAction("close-wiki-editor");
        await wiki.Page.WhenLoadedAsync();
        wiki.Page.StartAction("discard-wiki-text");
        await wiki.AskedAsync();
        await Assert.That(wiki.Drafts.All.Count).IsEqualTo(1);

        wiki.Services.Actions.Confirm();
        await Wait.UntilAsync(() => wiki.Drafts.All.Count == 0);

        await Assert.That(wiki.Puts).IsEmpty();
        await Assert.That(wiki.Page.Board.Rows.Any(r => r.IsUnsaved)).IsFalse();
    }

    [Test]
    public async Task Disconnect_says_how_many_texts_go_with_it()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        await Assert.That(Disconnect.Create(wiki.Services.Connection, wiki.Connection, pages: wiki.Drafts).Consequence).DoesNotContain("wiki text");

        wiki.Editor.Text += Line;
        await wiki.Editor.Kept;

        await Assert.That(Disconnect.Create(wiki.Services.Connection, wiki.Connection, pages: wiki.Drafts).Consequence)
            .Contains("1 wiki text, never saved to the wiki, go too: this computer has the only copy.");
    }

    [Test]
    public async Task What_the_page_is_drawn_from_is_never_what_is_saved()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        const string text = "[[_TOC_]]\n\n[down](#the-end)\n\n[[_TOSP_]]\n\n## The end";
        wiki.Editor.Text = text;
        await wiki.Editor.WhenIdleAsync();
        await Assert.That(wiki.Editor.Markdown).Contains("_wiki/wikis");

        await wiki.SaveAsync();

        await Assert.That(await wiki.TextOfAsync(Alert)).IsEqualTo(text);
    }

    private static bool IsRead(string method, string uri, string title) =>
        method == "GET" && uri.Contains("/pages?", StringComparison.Ordinal) && uri.Contains(title, StringComparison.Ordinal) && uri.Contains("includeContent=true", StringComparison.OrdinalIgnoreCase);

    private static ImageFile Picture(string name) => new(name, () => Task.FromResult<byte[]?>(SampleImages.Png(4, 3)));

    private sealed class Writing : IAsyncDisposable
    {
        internal Writing()
        {
            Test = Fixtures.Services();
            Services.Connection.LoadSaved();
            Page = new WikiViewModel(Connection, Test.Services, new PaneFocus());
        }

        public DefaultFixtures Fixtures { get; } = new();

        public TestServices Test { get; }

        public WikiViewModel Page { get; }

        public DevOpsDeck.App.Shell.AppServices Services => Test.Services;

        public ActiveConnection Connection => Services.Connection.Primary!;

        public WikiEditor Editor => Page.Board.Editing.Editor ?? throw new InvalidOperationException("No page is being written.");

        public ConnectionWikiDrafts Drafts => Services.WikiDrafts.For(Connection.CacheKey);

        /// <summary>Every PUT's address, in order.</summary>
        public IReadOnlyList<string> Puts => [.. Fixtures.Capture.Sent.Where(s => s.Method == "PUT").Select(s => s.Uri)];

        /// <summary>A save arrives, and its answer does not come back.</summary>
        public bool LoseAnswers
        {
            get;
            set
            {
                field = value;
                Fixtures.Capture.MapBody = value ? (uri, body) => uri.Contains("comment=lose", StringComparison.Ordinal) ? throw new HttpRequestException("The answer is lost.") : body : null;
            }
        }

        /// <summary>Answers name no version.</summary>
        public bool HideVersions { get => Fixtures.Handler.HidesWikiVersions; set => Fixtures.Handler.HidesWikiVersions = value; }

        public static async Task<Writing> OnAsync(string? path, string? content = null)
        {
            var writing = new Writing();
            writing.Page.OnShown();
            await writing.Page.WhenLoadedAsync();
            if (content is not null)
            {
                await writing.SomebodyElseSavesAsync(path!, content);
            }

            if (path is not null)
            {
                await writing.EditAsync(path);
            }

            return writing;
        }

        public async Task EditAsync(string path)
        {
            Page.StartAction("edit-page:Sample-Project.wiki//" + Uri.EscapeDataString(path));
            await Page.WhenLoadedAsync();
        }

        /// <summary>A text of a page of this project is kept, as another time left it.</summary>
        public void Keep(WikiDraftKey page) => Drafts.Save(new WikiDraft { Page = page, Base = "before", Text = "Mine." });

        /// <summary>What another start of the app finds on disk.</summary>
        public ConnectionWikiDrafts Later() => new WikiDraftStore(Services.Paths.DraftsDirectory, Services.Time, Services.Log).For(Connection.CacheKey);

        public async Task OpenAsync(string path)
        {
            Page.StartAction("open-page:" + path);
            await Page.WhenLoadedAsync();
        }

        public async Task DiscardAsync()
        {
            var count = Drafts.All.Count;
            Page.StartAction("discard-wiki-text");
            await AskedAsync();
            Services.Actions.Confirm();
            await Wait.UntilAsync(() => Drafts.All.Count == count - 1);
            await Page.WhenLoadedAsync();
        }

        public async Task WriteNewAsync(string under, string title, string text)
        {
            await NewPageAsync(under, title);
            Editor.Text = text;
            await Editor.WhenKeptAsync();
            Page.StartAction("close-wiki-editor");
            await Page.WhenLoadedAsync();
        }

        /// <summary>A picture's name, in the text kept for the page being written, which is closed.</summary>
        public async Task<string> AddPictureAndCloseAsync()
        {
            await Editor.Images.AddAsync([Picture("board.png")]);
            await Editor.WhenKeptAsync();
            var name = Editor.Images.Rows.Single().Name;
            Page.StartAction("close-wiki-editor");
            await Page.WhenLoadedAsync();
            return name;
        }

        public async Task PutElsewhereAsync(string title)
        {
            _ = Page.Board.PutElsewhereAsync(new WikiShown(Editor.Place, Editor.Page));
            ((WikiNewPageForm)(await AskedAsync()).Form!).Title = title;
            await ConfirmAsync();
        }

        public async Task NewPageAsync(string under, string title)
        {
            Page.StartAction("new-below:Sample-Project.wiki//" + Uri.EscapeDataString(under));
            ((WikiNewPageForm)(await AskedAsync()).Form!).Title = title;
            await ConfirmAsync();
        }

        public Task<ActionRequest> AskedAsync() => Wait.ForAsync(Services.Actions.WhenConfirmingAsync());

        /// <summary>Confirms the dialog that is open, and waits for the next one or the end.</summary>
        public async Task ConfirmAsync()
        {
            var asked = await AskedAsync();
            await Wait.UntilAsync(() => Services.Actions.CanConfirm);
            Services.Actions.Confirm();
            await Wait.UntilAsync(() => Page.Board.Editing.Work.IsCompleted || (Services.Actions.Pending is { } next && next != asked));
            await Page.WhenLoadedAsync();
        }

        public async Task SaveAsync()
        {
            Page.StartAction("save-wiki-page");
            var asked = await AskedAsync();
            if (LoseAnswers)
            {
                asked.Form!.Fill("lose");
            }

            await ConfirmAsync();
        }

        /// <summary>
        /// A save arrives, and nobody says so: not known, or, with what somebody does in that moment, seen by the read after it.
        /// </summary>
        public async Task LoseSaveAsync(Func<Task>? meanwhile)
        {
            LoseAnswers = true;
            var (isSent, isDone) = (false, false);
            Fixtures.Capture.NoAnswer = (method, uri) =>
            {
                var was = isSent;
                isSent |= method == "PUT";
                return meanwhile is null && was && method == "GET" && uri.Contains("/pages?", StringComparison.Ordinal);
            };
            Fixtures.Capture.Hold = async uri =>
            {
                if (meanwhile is not null && isSent && !isDone && uri.Contains("/pages?", StringComparison.Ordinal) && !uri.Contains("comment=", StringComparison.Ordinal))
                {
                    isDone = true;
                    await meanwhile();
                }
            };
            await SaveAsync();
            (LoseAnswers, Fixtures.Capture.NoAnswer, Fixtures.Capture.Hold) = (false, null, null);
        }

        /// <summary>Another program has the one kept text open: it can be read, not written or deleted.</summary>
        public FileStream BlockText() => new(Directory.GetFiles(Services.Paths.DraftsDirectory, "*.json", SearchOption.AllDirectories).Single(), FileMode.Open, FileAccess.Read, FileShare.Read);

        public async Task KeepWritingAsync()
        {
            await AskedAsync();
            Services.Actions.Cancel();
            await Wait.UntilAsync(() => Page.Board.Editing.Work.IsCompleted);
        }

        public async Task CloseAndEditAsync(string path)
        {
            await Editor.WhenKeptAsync();
            Page.StartAction("close-wiki-editor");
            await Page.WhenLoadedAsync();
            await EditAsync(path);
        }

        public async Task SomebodyElseSavesAsync(string path, string content)
        {
            var (project, wiki) = (Connection.Project, Page.Board.Place!);
            try
            {
                var there = await Connection.Wikis.GetPageToEditAsync(project, wiki.Wiki.Id, path, wiki.Branch);
                await Connection.Wikis.SavePageAsync(project, wiki.Wiki.Id, path, wiki.Branch, content, there.Version!, null);
            }
            catch (DevOpsDeck.AzureDevOps.AdoApiException ex) when (ex.Kind == DevOpsDeck.AzureDevOps.AdoErrorKind.NotFound)
            {
                await Connection.Wikis.CreatePageAsync(project, wiki.Wiki.Id, path, wiki.Branch, content, null);
            }
        }

        public async Task<string?> TextOfAsync(string path)
        {
            var capture = (Fixtures.Capture.Status, Fixtures.Capture.NoAnswer);
            (Fixtures.Capture.Status, Fixtures.Capture.NoAnswer) = (null, null);
            var page = await Connection.Wikis.GetPageToEditAsync(Connection.Project, Page.Board.Place!.Wiki.Id, path, Page.Board.Place.Branch);
            (Fixtures.Capture.Status, Fixtures.Capture.NoAnswer) = capture;
            return page.Value.Content;
        }

        public ValueTask DisposeAsync()
        {
            Page.Dispose();
            Test.Dispose();
            Fixtures.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
