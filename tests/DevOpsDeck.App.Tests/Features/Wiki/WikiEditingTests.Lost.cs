using System.Net;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Wiki;

// A save of mine arrived, or not, and nobody said: what somebody did to it meanwhile is never overwritten without a question.
public sealed partial class WikiEditingTests
{
    // They put back the very text from before mine.
    [Test]
    [Arguments("known at once")]
    [Arguments("known at the next save")]
    [Arguments("closed and opened again")]
    [Arguments("after a new start")]
    public async Task A_page_put_back_after_a_lost_answer_is_not_written_over_before_the_person_says_so(string when)
    {
        await using var wiki = await Writing.OnAsync(Alert);
        var before = (await wiki.TextOfAsync(Alert))!;
        wiki.Editor.Text += Line;
        await wiki.LoseSaveAsync(when == "known at once" ? () => wiki.SomebodyElseSavesAsync(Alert, before) : null);
        if (when != "known at once")
        {
            await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("It is not known whether this was saved");
            await wiki.SomebodyElseSavesAsync(Alert, before);
            if (when != "known at the next save")
            {
                await wiki.CloseAndEditAsync(Alert);
                await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("It is not known whether your last save arrived");
                await Assert.That((when == "after a new start" ? wiki.Later() : wiki.Drafts).All.Single().Sent).IsNotNull();
            }

            await wiki.SaveAsync();
        }

        var sent = wiki.Puts.Count;
        var asked = await wiki.AskedAsync();
        await Assert.That(asked.Name).IsEqualTo("wiki-page-as-before");
        await Assert.That(asked.Consequence).Contains("did not say whether it arrived");
        await Assert.That(((WikiChangesForm)asked.Form!).Lines).IsNotEmpty();
        await Assert.That(wiki.Services.Actions.LastResult?.Message ?? string.Empty).DoesNotContain("as it was");
        await wiki.KeepWritingAsync();
        await Assert.That(await wiki.TextOfAsync(Alert)).IsEqualTo(before);
        await Assert.That(wiki.Drafts.All.Single().Sent).IsNotNull();

        // Not settled, so the next save asks as well; then it is the person's word.
        await wiki.SaveAsync();
        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("wiki-page-as-before");
        await Assert.That(wiki.Puts.Count).IsEqualTo(sent);
        await wiki.ConfirmAsync();
        await wiki.ConfirmAsync();
        await Assert.That(await wiki.TextOfAsync(Alert)).EndsWith(Line);
    }

    [Test]
    public async Task Each_change_can_be_chosen_after_a_page_was_put_back()
    {
        await using var wiki = await Writing.OnAsync(Alert, "one\n\ntwo\n\nthree");
        wiki.Editor.Text = "one mine\n\ntwo\n\nthree mine";
        await wiki.LoseSaveAsync(() => wiki.SomebodyElseSavesAsync(Alert, "one\n\ntwo\n\nthree"));

        await (await wiki.AskedAsync()).Offer!.Run();
        await Wait.UntilAsync(() => wiki.Services.Actions.Pending?.Name == "wiki-compare");
        var compare = (WikiCompareForm)wiki.Services.Actions.Pending!.Form!;
        var places = compare.Places.Where(p => p.IsToChoose).ToList();
        await Assert.That(places.Count).IsEqualTo(2);
        (places[0].Choice, places[1].Choice) = (MergeChoice.Mine, MergeChoice.Theirs);
        await wiki.ConfirmAsync();

        await Assert.That(wiki.Editor.Text).IsEqualTo("one mine\n\ntwo\n\nthree");
        await wiki.SaveAsync();
        await Assert.That(await wiki.TextOfAsync(Alert)).IsEqualTo("one mine\n\ntwo\n\nthree");
    }

    [Test]
    [Arguments("known at once")]
    [Arguments("known at the next save")]
    [Arguments("closed and opened again")]
    public async Task A_page_I_made_and_somebody_deleted_is_not_made_again_before_the_person_says_so(string when)
    {
        await using var wiki = await Writing.OnAsync(null);
        await wiki.NewPageAsync("/Orders", "Returns");
        wiki.Editor.Text = "Sent back within a month.";
        await wiki.LoseSaveAsync(when == "known at once" ? Delete : null);
        if (when != "known at once")
        {
            await Delete();
            if (when != "known at the next save")
            {
                await wiki.CloseAndEditAsync("/Orders/Returns");
                await Assert.That(wiki.Editor.Note!.Title).IsEqualTo("It is not known whether your last save arrived");
            }

            await wiki.SaveAsync();
        }

        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("wiki-page-made-or-not");
        var sent = wiki.Puts.Count;
        await wiki.KeepWritingAsync();
        await Assert.That(wiki.Drafts.All.Single().Sent).IsNotNull();
        await wiki.SaveAsync();
        await wiki.ConfirmAsync();
        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("save-wiki-page");
        await Assert.That(wiki.Puts.Count).IsEqualTo(sent);

        Task Delete()
        {
            wiki.Fixtures.Capture.Status = (method, uri) => IsRead(method, uri, "Returns") ? HttpStatusCode.NotFound : null;
            return Task.CompletedTask;
        }
    }

    // It is gone, comes back with the text from before mine, and nothing said meanwhile that mine never arrived.
    [Test]
    public async Task A_page_that_was_gone_for_a_while_does_not_settle_a_lost_answer()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        var before = (await wiki.TextOfAsync(Alert))!;
        wiki.Editor.Text += Line;
        await wiki.LoseSaveAsync(null);
        wiki.Fixtures.Capture.Status = (method, uri) => IsRead(method, uri, "When") ? HttpStatusCode.NotFound : null;
        await wiki.SaveAsync();
        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("wiki-page-gone");
        await wiki.KeepWritingAsync();

        wiki.Fixtures.Capture.Status = null;
        await wiki.SomebodyElseSavesAsync(Alert, before);
        await wiki.SaveAsync();

        await Assert.That((await wiki.AskedAsync()).Name).IsEqualTo("wiki-page-as-before");
    }

    [Test]
    public async Task A_save_refused_while_its_page_was_closed_is_known_not_to_have_arrived()
    {
        await using var wiki = await Writing.OnAsync(Alert);
        wiki.Editor.Text += Line;
        var put = new Held(wiki, uri => wiki.Puts.Count == 1 && uri == wiki.Puts[0]);
        wiki.Fixtures.Capture.Status = (method, _) => method == "PUT" ? HttpStatusCode.Forbidden : null;
        wiki.Page.StartAction("save-wiki-page");
        await wiki.AskedAsync();
        wiki.Services.Actions.Confirm();
        await put.Reached;
        await Assert.That(wiki.Drafts.All.Single().Sent).IsNotNull();
        var saving = wiki.Page.Board.Editing.Work;
        wiki.Page.StartAction("close-wiki-editor");
        put.Release();
        await Wait.UntilAsync(() => saving.IsCompleted);

        await Assert.That(wiki.Drafts.All.Single().Sent).IsNull();
        await Assert.That(wiki.Drafts.All.Single().Text).EndsWith(Line);
    }
}
