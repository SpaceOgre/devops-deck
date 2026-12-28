using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Features.GitTags;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>
/// Tagging a new version from the Releases page, on the default fixtures: what the dialog reads, offers and says, what is
/// looked at right before the one request, every way it ends, and that a tag that exists is never touched.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class VersionTagFormTests
{
    private const string MainTip = "5d1e7a20b3c4d5e6f708192a3b4c5d6e7f8091a2";
    private const string ReleaseTip = "8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3";
    private const string Refs = "/repositories/orders-api/refs?";

    [Test]
    public async Task The_dialog_opens_on_the_next_version_with_everything_it_will_do_said()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        var (form, actions) = (open.Form, open.Actions);

        await Assert.That(actions.PendingTitle).IsEqualTo("Tag a new version of orders-api");
        await Assert.That(form.Versions.Select(v => (v.Text, v.IsSelected))).IsEquivalentTo(
            [("v2.9.0 next", true), ("v3.0.0", false), ("Other…", false)], CollectionOrdering.Matching);
        await Assert.That((form.Branch.Text, form.Commit.Text, form.Commit.IsNewest)).IsEqualTo(("main", "5d1e7a20  Round order totals per line", true));
        await Assert.That((form.BuildText, form.CommitNote)).IsEqualTo(("Build passed 07:52", "8 work items · 10 commits since v2.8.0"));
        await Assert.That(form.Message).IsEqualTo("Version 2.9.0");
        await Assert.That(form.SummaryText).IsEqualTo(
            "Creates the tag v2.9.0 in orders-api, on commit 5d1e7a20 \"Round order totals per line\" of main, with the message \"Version 2.9.0\".");

        // What the last version started, and what runs where that deploys.
        await Assert.That(form.StartsText).IsEqualTo(
            "Pipelines that start on a new tag will start. v2.8.0 started orders-api Deploy and orders-api CI, which may deploy it to:");
        await Assert.That(form.DeployLines.Select(l => l.Split(':')[0])).IsEquivalentTo(
            ["orders-api · Test", "orders-api · Prod", "orders-api · Demo", "orders-api docs · Test"], CollectionOrdering.Matching);
        await Assert.That(form.DeployLines[1]).IsEqualTo("orders-api · Prod: runs v2.7.1 (run 9119) now, has v2.8.0 queued (run 9131)");

        // Production, but newer than what runs there: no name to type. A key alone never presses the button.
        await Assert.That((actions.PendingIsDestructive, actions.PendingRequiredName, actions.PendingWarning)).IsEqualTo((true, null, null));
        await Assert.That((actions.PendingConfirmText, actions.CanConfirm, actions.PendingConfirmsOnEnter)).IsEqualTo(("Create v2.9.0", true, false));

        // Nothing was asked for that has no answer, and nothing was sent. The count is in docs/agents/tags.md.
        await Assert.That(open.Fixtures.Handler.Unmapped).IsEmpty();
        await Assert.That(open.Writes).IsEmpty();
        await Assert.That(open.Asked.Count(r => !r.Contains("/wit/", StringComparison.Ordinal))).IsEqualTo(6);
    }

    [Test]
    public async Task New_tag_opens_on_main_and_a_release_branchs_version_on_its_branch()
    {
        using (var page = await Opened.OnAsync(null))
        {
            await Assert.That((page.Form.Branch.Text, page.Form.TagName)).IsEqualTo(("main", "v2.9.0"));
        }

        // The release branch's newest commit did not build: said above the fields, and never in the way.
        using var open = await Opened.OnAsync("v2.8.1");
        await Assert.That((open.Form.Branch.Text, open.Form.TagName, open.Form.Message)).IsEqualTo(("release/2.8", "v2.8.1", "Version 2.8.1"));
        await Assert.That(open.Form.Commit.Chosen!.Id).IsEqualTo(ReleaseTip);
        await Assert.That(open.Actions.PendingWarning).IsEqualTo("Build failed 09:14 (orders-api CI): the tag is created all the same.");
        await Assert.That(open.Actions.CanConfirm).IsTrue();
    }

    [Test]
    public async Task A_version_is_tagged_with_one_request_and_selected_once_the_page_has_it()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        // Azure DevOps lists the tag from now on.
        open.Fixtures.Capture.MapBody = (uri, body) => uri.Contains(Refs + "filter=tags%2Fv&", StringComparison.Ordinal)
            ? body.Replace("\"value\": [", $"\"value\": [{{\"name\":\"refs/tags/v2.9.0\",\"objectId\":\"{MainTip}\"}},", StringComparison.Ordinal)
            : body;
        await open.ConfirmAsync();

        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("Created v2.9.0 on 5d1e7a20. A tag is removed in the browser.");
        await Assert.That((open.Actions.LastResult.Succeeded, open.Actions.LastResult.FollowUp!.Label)).IsEqualTo((true, "Open"));
        await Assert.That(open.Writes).IsEquivalentTo([("annotatedtags", $$"""{"name":"v2.9.0","taggedObject":{"objectId":"{{MainTip}}"},"message":"Version 2.9.0"}""")]);

        // Before it: the names, the branch's tip and production's deployments again; after it: the tag.
        await Assert.That(open.Asked.Any(r => r.Contains("filter=tags%2F&", StringComparison.Ordinal))).IsTrue();
        await Assert.That(open.Asked.Any(r => r.Contains("filter=heads%2Fmain&", StringComparison.Ordinal))).IsTrue();
        await Assert.That(open.Asked.Any(r => r.Contains("tagFilters=Prod", StringComparison.Ordinal))).IsTrue();
        await Assert.That(open.Asked.Any(r => r.Contains("filter=tags%2Fv2.9.0&", StringComparison.Ordinal))).IsTrue();

        await Wait.UntilAsync(() => open.Page.Board.Detail.Selected is { Name: "v2.9.0", IsNext: false }, "the new version's row");

        // Open shows the tag in the browser.
        open.Actions.RunFollowUp();
        await Assert.That(open.Fixtures.Launcher.Opened.Concat(open.Test.Launcher.Opened).Last().ToString()).Contains("GTv2.9.0");
    }

    [Test]
    public async Task Without_a_message_it_is_a_plain_tag_that_can_only_be_new()
    {
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.MapBody = Plain);
        open.Form.Fill("message:");
        await Assert.That(open.Form.SummaryText).EndsWith("of main, without a message.");
        await open.ConfirmAsync();

        await Assert.That(open.Actions.LastResult!.Message).StartsWith("Created v2.9.0 on 5d1e7a20.");
        await Assert.That(open.Writes).IsEquivalentTo(
            [("refs", $$"""[{"name":"refs/tags/v2.9.0","oldObjectId":"0000000000000000000000000000000000000000","newObjectId":"{{MainTip}}"}]""")]);
    }

    [Test]
    public async Task A_name_that_was_taken_in_between_stops_it_whatever_its_capitals()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        open.Fixtures.Capture.MapBody = (uri, body) => uri.Contains(Refs + "filter=tags%2F&", StringComparison.Ordinal)
            ? $$"""{"count":1,"value":[{"name":"refs/tags/V2.9.0","objectId":"{{ReleaseTip}}"}]}"""
            : body;
        await open.ConfirmAsync();

        await Assert.That(open.Writes).IsEmpty();
        await Assert.That(open.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(open.Actions.LastResult.Message).Contains("V2.9.0 exists already, on 8a0b1c2d. Nothing was created or changed.");
    }

    [Test]
    public async Task A_branch_that_moved_asks_once_more_and_never_moves_along_by_itself()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        var moved = "ffee0000b3c4d5e6f708192a3b4c5d6e7f809fff";
        open.Fixtures.Capture.MapUri = uri => uri.Replace(moved, MainTip, StringComparison.Ordinal);
        open.Fixtures.Capture.MapBody = (uri, body) =>
            uri.Contains("filter=heads%2Fmain&", StringComparison.Ordinal) ? body.Replace(MainTip, moved, StringComparison.Ordinal)
            : uri.Contains("/diffs/commits", StringComparison.Ordinal) ? $$"""{"commonCommit":"{{MainTip}}","changes":[]}"""
            : body;
        open.Fixtures.Capture.AtOnce = uri => uri.Contains("/diffs/commits", StringComparison.Ordinal) ? $$"""{"commonCommit":"{{MainTip}}","changes":[]}""" : null;
        await open.ConfirmAsync();

        // Open again with what changed; the button still means the commit that was chosen.
        await Assert.That(open.Writes).IsEmpty();
        await Assert.That(open.Actions.PendingForm).IsSameReferenceAs(open.Form);
        await Assert.That(open.Actions.PendingWarning).StartsWith("main has moved: its newest commit is ffee0000 now, not 5d1e7a20. Nothing was created yet.");
        await Assert.That((open.Form.OffersNewest, open.Form.NewestText)).IsEqualTo((true, "Take the newest, ffee0000"));
        await Assert.That(open.Form.Commit.Chosen!.Id).IsEqualTo(MainTip);

        await open.ConfirmAsync();
        await Assert.That(open.Writes.Single().Body).Contains(MainTip);
        await Assert.That(open.Actions.LastResult!.Succeeded).IsTrue();
    }

    [Test]
    public async Task A_commit_that_left_the_branch_or_a_branch_that_is_gone_stops_it()
    {
        foreach (var (gone, said) in new[] { (false, "5d1e7a20 is not on main any more"), (true, "there is no branch main any more") })
        {
            using var open = await Opened.OnAsync("v2.9.0");
            open.Fixtures.Capture.AtOnce = uri =>
                uri.Contains("filter=heads%2Fmain&", StringComparison.Ordinal)
                    ? gone ? """{"count":0,"value":[]}""" : $$"""{"count":1,"value":[{"name":"refs/heads/main","objectId":"{{ReleaseTip}}"}]}"""
                : uri.Contains("/diffs/commits", StringComparison.Ordinal) ? """{"commonCommit":"10a94bb0429eaa3c54b3c4f9e15a7d5f8e761cab","changes":[]}"""
                : null;
            await open.ConfirmAsync();
            await Assert.That(open.Writes).IsEmpty();
            await Assert.That(open.Actions.LastResult!.Message).Contains(said);
        }
    }

    [Test]
    public async Task What_cannot_be_read_again_sends_nothing()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        open.Fixtures.Capture.Status = (_, uri) => uri.Contains("filter=heads%2Fmain&", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        await open.ConfirmAsync();
        await Assert.That(open.Writes).IsEmpty();
        await Assert.That(open.Actions.LastResult!.Message).Contains("Nothing was created: what is there now could not be read again.");
    }

    [Test]
    public async Task A_refused_message_keeps_the_dialog_and_is_left_out_only_when_asked()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        open.Fixtures.Capture.Status = (method, uri) => method == "POST" && uri.Contains("/annotatedtags", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        open.Fixtures.Capture.AtOnce = uri => uri.Contains("filter=tags%2Fv2.9.0&", StringComparison.Ordinal) ? """{"count":0,"value":[]}""" : null;
        open.Form.Fill("message:The second half of the year");
        await open.ConfirmAsync();

        await Assert.That(open.Actions.PendingForm).IsSameReferenceAs(open.Form);
        await Assert.That((open.Form.TagName, open.Form.Message)).IsEqualTo(("v2.9.0", "The second half of the year"));
        await Assert.That(open.Actions.PendingWarning).IsEqualTo(
            "v2.9.0 was not created. Azure DevOps refused a tag with a message and did not say why: most likely the token lacks the scope Code (Read, write & manage). Without the message Code (Read & write) is enough.");
        await Assert.That(open.Writes.Count).IsEqualTo(1);

        // Its own button, and then the plain tag. The message is still in its box when that is refused too.
        open.Fixtures.Capture.AtOnce = null;
        open.Fixtures.Capture.MapBody = Plain;
        await Assert.That(open.Form.OffersWithoutMessage).IsTrue();
        await open.RunAsync(() => open.Form.CreateWithoutMessageCommand.Execute(null));
        await Assert.That(open.Writes.Select(w => w.What)).IsEquivalentTo(["annotatedtags", "refs"], CollectionOrdering.Matching);
        await Assert.That(open.Actions.LastResult!.Succeeded).IsTrue();

        // Remembered for this token: the next dialog starts without a message, and says why.
        open.Page.StartAction(ReleasesViewModel.NewTagAction);
        var next = (VersionTagForm)(await open.Actions.WhenConfirmingAsync()).Form!;
        await next.WhenCheckedAsync();
        await Assert.That(next.Message).IsEmpty();
        await Assert.That(next.MessageNote).StartsWith("Left empty: Azure DevOps refused a message with this token before.");
    }

    [Test]
    public async Task A_missing_permission_is_never_taken_for_the_tokens_scope()
    {
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.MapBody = (uri, body) =>
            uri.Contains("filter=tags%2Fv2.9.0&", StringComparison.Ordinal) ? """{"count":0,"value":[]}"""
            : uri.EndsWith("/refs?api-version=7.1", StringComparison.Ordinal) ? """{"value":[{"name":"refs/tags/v2.9.0","success":false,"updateStatus":"createTagPermissionRequired"}]}"""
            : body);
        open.Form.Fill("message:");
        await open.ConfirmAsync();
        await Assert.That(open.Actions.LastResult!.Message).Contains("it needs the permission \"Create tag\"");
        await Assert.That((await open.Test.Services.Connection.TokenAccess.ReadWritesAsync()).Any(w => w.Refused)).IsFalse();
    }

    [Test]
    public async Task A_lost_answer_is_looked_up_and_never_sent_twice()
    {
        foreach (var there in new[] { true, false })
        {
            using var open = await Opened.OnAsync("v2.9.0");
            open.Fixtures.Capture.NoAnswer = (method, uri) => method == "POST" && uri.Contains("/annotatedtags", StringComparison.Ordinal);
            open.Fixtures.Capture.AtOnce = uri => !there && uri.Contains("filter=tags%2Fv2.9.0&", StringComparison.Ordinal) ? """{"count":0,"value":[]}""" : null;
            await open.ConfirmAsync();
            await Assert.That(open.Writes.Count).IsEqualTo(1);
            await Assert.That(open.Actions.LastResult!.Succeeded).IsEqualTo(there);
            await Assert.That(open.Actions.LastResult.Message).Contains(there ? "v2.9.0 is there, on 5d1e7a20." : "v2.9.0 is not there.");
        }
    }

    [Test]
    public async Task Another_version_is_typed_and_what_is_odd_about_it_is_said()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        var form = open.Form;
        foreach (var (name, said) in new[]
        {
            ("v2.6.9", "v2.6.9 is lower than v2.8.0, the newest version."),
            ("release-9", "release-9 does not have the form v{major}.{minor}.{patch}: the Releases page will not show it."),
            ("v2.5.0", "v2.5.0 is lower than v2.8.0, the newest version."),
        })
        {
            form.Fill($"version:{name}");
            await open.SettleAsync();
            await Assert.That((form.IsOther, form.TagName)).IsEqualTo((true, name));
            await Assert.That(form.SummaryText).Contains(name);
            await Assert.That(open.Actions.PendingWarning).Contains(said);
        }

        // Older than what production runs: the environment's name is typed.
        await Assert.That(open.Actions.PendingRequiredName).IsEqualTo("Prod");

        form.Fill("version:v2.8.0");
        await open.SettleAsync();
        await Assert.That(form.Problem).IsEqualTo("v2.8.0 exists already, on 10a94bb0: choose another name.");
        form.Fill("version:v 9");
        await Assert.That(open.Actions.CanConfirm).IsFalse();

        // A branch that is neither main nor a release branch suggests nothing.
        form.Fill("branch:feature/order-notes");
        await open.SettleAsync();
        await Assert.That(form.Versions.Select(v => v.Text)).IsEquivalentTo(["Other…"]);
        await Assert.That(form.IsOther).IsTrue();
    }

    [Test]
    public async Task A_commit_is_chosen_from_the_branch_or_by_its_id()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        var (form, picker) = (open.Form, open.Form.Commit);
        await Assert.That(form.Fill("commits")).IsTrue();
        await Assert.That((picker.IsOpen, picker.Title, picker.Rows.Count)).IsEqualTo((true, "Choose a commit on main", 12));
        // The dialog's button takes the commit meanwhile, and nothing can be sent.
        await Assert.That((open.Actions.PendingConfirmText, open.Actions.PendingIsDestructive, form.IsReady)).IsEqualTo(("Use 5d1e7a20", false, false));
        await Assert.That(picker.Rows.Take(2).Select(r => r.BuildText)).IsEquivalentTo(["build passed", "build failed"], CollectionOrdering.Matching);
        await Assert.That(picker.Rows[10].TagsText).IsEqualTo("v2.8.0");

        // Esc goes back to the fields, not out of the dialog.
        open.Actions.Escape();
        await Assert.That((picker.IsOpen, open.Actions.Pending is not null)).IsEqualTo((false, true));

        form.Fill("commits");
        picker.Search = "cache";
        await Assert.That(picker.Rows.Single().Title).IsEqualTo("Try another cache for the price list");
        open.Actions.Confirm();
        await Assert.That((picker.IsOpen, open.Writes.Count, open.Actions.PendingConfirmText)).IsEqualTo((false, 0, "Create v2.9.0"));
        await open.SettleAsync();
        await Assert.That((picker.IsNewest, picker.FollowsTip)).IsEqualTo((false, false));
        await Assert.That(open.Actions.PendingWarning).IsEqualTo("Build failed 07:31 (orders-api CI): the tag is created all the same.");

        // Pasted: read once typing pauses, and only one that is on the branch is offered.
        foreach (var (id, isOn) in new[] { ("b28c3d4e", false), (Old[..8], true) })
        {
            form.Fill("commits");
            picker.Search = id;
            await open.LookUpAsync();
            await Assert.That(picker.Rows.Count).IsEqualTo(isOn ? 1 : 0);
            await Assert.That(isOn || picker.Note == "b28c3d4e is not on main.").IsTrue();
        }

        picker.UseCommand.Execute(null);
        await open.SettleAsync();
        await Assert.That(form.NewTag!.CommitId).IsEqualTo(Old);
        // Every run of the branch was read, so it is known to have none.
        await Assert.That(form.BuildText).IsEqualTo("No build of this branch");
    }

    [Test]
    public async Task A_repository_without_versions_starts_with_a_typed_one()
    {
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.EmptyList = uri => uri.Contains(Refs + "filter=tags%2F", StringComparison.Ordinal));
        await Assert.That((open.Form.IsOther, open.Form.CommitNote)).IsEqualTo((true, "There is no version yet to count from."));
        open.Form.Fill("version:v0.1.0");
        await open.SettleAsync();
        // No earlier tag tells what one starts, and the profile deploys tags to production: guarded as production.
        await Assert.That(open.Form.StartsText).IsEqualTo(
            "Pipelines that start on a new tag will start. There is no earlier tag to tell which. It is not known what it deploys. By the profile it may be:");
        await Assert.That((open.Form.Message, open.Form.Problem, open.Actions.PendingRequiredName)).IsEqualTo(("Version 0.1.0", null, "Prod"));
    }

    [Test]
    public async Task A_version_that_was_tagged_meanwhile_is_said_and_the_next_one_offered()
    {
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.MapBody = (uri, body) => uri.Contains(Refs + "filter=tags%2F&", StringComparison.Ordinal)
            ? body.Replace("\"value\": [", $"\"value\": [{{\"name\":\"refs/tags/v2.9.0\",\"objectId\":\"{MainTip}\"}},", StringComparison.Ordinal)
            : body);
        await Assert.That(open.Form.TagName).IsEqualTo("v2.10.0");
        await Assert.That(open.Actions.PendingWarning).IsEqualTo("5d1e7a20 has the tag v2.9.0 already.\nv2.9.0 was created meanwhile, on 5d1e7a20.");
    }

    [Test]
    public async Task A_tagged_version_has_no_button_and_nothing_of_a_tag_is_logged()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        await open.ConfirmAsync();
        await Assert.That(open.Page.Board.Select("v2.8.0")).IsTrue();
        await Assert.That(open.Page.Board.Detail.TagAction.UnavailableReason).IsEqualTo("v2.8.0 is tagged already.");
        await Assert.That(open.Page.Board.Detail.Top.OffersTag).IsFalse();
        foreach (var secret in new[] { "v2.9.0", "Version 2.9.0", "Round order totals", "5d1e7a20" })
        {
            await Assert.That(open.Test.ReadLog()).DoesNotContain(secret);
        }
    }

    [Test]
    public async Task Without_the_message_waits_for_productions_name_and_keeps_the_message_until_it_is_sent()
    {
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.Status = Refuse(System.Net.HttpStatusCode.Forbidden));
        open.Form.Fill("version:v2.5.9");
        await open.SettleAsync();
        open.Actions.TypedName = "Prod";
        open.Fixtures.Capture.AtOnce = uri => uri.Contains("filter=tags%2Fv2.5.9&", StringComparison.Ordinal) ? Nothing : null;
        await open.ConfirmAsync();

        // Open again: the name is not typed any more, so neither button sends, and the message is as it was.
        var button = open.Form.CreateWithoutMessageCommand;
        await Assert.That((open.Form.OffersWithoutMessage, button.CanExecute(null), open.Form.WithoutMessageNote)).IsEqualTo((true, false, "Type Prod below first."));
        button.Execute(null);
        await Assert.That((open.Form.Message, open.Writes.Count)).IsEqualTo(("Version 2.5.9", 1));

        open.Actions.TypedName = "Prod";
        await Assert.That((button.CanExecute(null), open.Form.WithoutMessageNote)).IsEqualTo((true, null));

        // The branch moves right then: asked again, with the message still there and nothing left out yet.
        open.Fixtures.Capture.AtOnce = Moved;
        await open.RunAsync(() => button.Execute(null));
        await Assert.That((open.Form.Message, open.Form.NewTag!.Message, open.Writes.Count)).IsEqualTo(("Version 2.5.9", "Version 2.5.9", 1));
    }

    [Test]
    public async Task A_message_refused_with_401_is_most_likely_the_scope_and_is_remembered()
    {
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.Status = Refuse(System.Net.HttpStatusCode.Unauthorized));
        open.Fixtures.Capture.AtOnce = uri => uri.Contains("filter=tags%2Fv2.9.0&", StringComparison.Ordinal) ? Nothing : null;
        await open.ConfirmAsync();
        await Assert.That(open.Actions.PendingWarning).Contains("most likely the token lacks the scope");
        await Assert.That(open.Form.OffersWithoutMessage).IsTrue();
        await Assert.That((await open.Test.Services.Connection.TokenAccess.ReadWritesAsync()).Single(w => w.Refused).Scope).IsEqualTo(TokenScopes.TagMessages.Scope);
    }

    [Test]
    public async Task A_plain_tag_refused_with_401_says_nothing_about_a_scope()
    {
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.Status = (method, uri) =>
            method == "POST" && uri.Contains(Refs, StringComparison.Ordinal) ? System.Net.HttpStatusCode.Unauthorized : null);
        open.Fixtures.Capture.AtOnce = uri => uri.Contains("filter=tags%2Fv2.9.0&", StringComparison.Ordinal) ? Nothing : null;
        open.Form.Fill("message:");
        await open.ConfirmAsync();
        await Assert.That(open.Actions.LastResult!.Message).Contains("did not accept your credentials (HTTP 401)");
        await Assert.That(open.Form.OffersWithoutMessage).IsFalse();
        await Assert.That((await open.Test.Services.Connection.TokenAccess.ReadWritesAsync()).Any(w => w.Refused)).IsFalse();
    }

    [Test]
    public async Task A_message_is_never_cut_and_its_lines_end_the_same_way()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        open.Form.Message = new string('a', NewTag.MaxMessage + 1);
        await Assert.That(open.Form.Problem).IsEqualTo("The message has 4,001 characters, and it may have 4,000: shorten it.");
        await Assert.That((open.Actions.CanConfirm, open.Form.Message.Length)).IsEqualTo((false, NewTag.MaxMessage + 1));

        open.Form.Message = "One\r\ntwo\rthree\n";
        await open.ConfirmAsync();
        await Assert.That(open.Writes.Single().Body).Contains("\"message\":\"One\\ntwo\\nthree\"");
    }

    [Test]
    public async Task What_a_tag_deploys_is_found_through_another_pipeline_and_on_an_earlier_tag()
    {
        // Started by the CI pipeline, not by the push.
        using (var open = await Opened.OnAsync("v2.9.0", f => f.Capture.MapBody = (uri, body) =>
            uri.Contains(TagRuns + "v2.8.0", StringComparison.Ordinal) ? body.Replace("individualCI", "resourceTrigger", StringComparison.Ordinal) : body))
        {
            await Assert.That(open.Form.StartsText).Contains("v2.8.0 started orders-api Deploy and orders-api CI, which may deploy it to:");
            await Assert.That(open.Actions.PendingIsDestructive).IsTrue();
        }

        // The newest tag has no run yet: the one before it tells.
        using (var open = await Opened.OnAsync("v2.9.0", f =>
        {
            f.Capture.EmptyList = uri => uri.Contains(TagRuns + "v2.8.0", StringComparison.Ordinal);
            f.Capture.MapUri = uri => uri.Replace(TagRuns + "v2.7.1", TagRuns + "v2.8.0", StringComparison.Ordinal);
        }))
        {
            await Assert.That(open.Form.StartsText).Contains("v2.7.1 started orders-api Deploy and orders-api CI, which may deploy it to:");
            await Assert.That(open.TagRunReads).IsEqualTo(2);
        }
    }

    [Test]
    public async Task What_is_not_known_to_deploy_is_guarded_as_production_and_never_blocks()
    {
        // No run of the last three tags: what the profile deploys tags to is named, and compared.
        using (var open = await Opened.OnAsync("v2.9.0", f => f.Capture.EmptyList = uri => uri.Contains(TagRuns, StringComparison.Ordinal)))
        {
            await Assert.That(open.TagRunReads).IsEqualTo(TagReads.EarlierTags);
            await Assert.That(open.Form.StartsText).EndsWith("v2.8.0, v2.7.1 and v2.7.0 started nothing. It is not known what it deploys. By the profile it may be:");
            await Assert.That(open.Form.DeployLines.Select(l => l.Split(':')[0])).IsEquivalentTo(["orders-api · Test", "orders-api · Prod", "orders-api · Demo", "orders-api docs · Test"]);
            await Assert.That((open.Actions.PendingIsDestructive, open.Actions.PendingRequiredName, open.Actions.CanConfirm)).IsEqualTo((true, null, true));
        }

        // The runs cannot be read, not right before sending either: still production, read again, and it can be created.
        using (var open = await Opened.OnAsync("v2.9.0", f => f.Capture.Status = (_, uri) => uri.Contains(TagRuns, StringComparison.Ordinal) ? System.Net.HttpStatusCode.InternalServerError : null))
        {
            await Assert.That(open.Form.StartsText).Contains("What v2.8.0 started could not be read. It is not known what it deploys. By the profile it may be:");
            await Assert.That(open.Actions.PendingIsDestructive).IsTrue();
            var before = open.TagRunReads;
            await open.ConfirmAsync();
            await Assert.That(open.TagRunReads).IsGreaterThan(before);
            await Assert.That(open.Asked.Any(r => r.Contains("tagFilters=Prod", StringComparison.Ordinal))).IsTrue();
            await Assert.That((open.Writes.Count, open.Actions.LastResult!.Succeeded)).IsEqualTo((1, true));
        }
    }

    [Test]
    public async Task Tags_that_started_nothing_lately_ask_for_no_name()
    {
        // An older version than production runs: a name is asked for unless the earlier tags started nothing.
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.EmptyList = uri => uri.Contains(TagRuns, StringComparison.Ordinal));
        await open.PickAsync("version:v2.0.0");
        await Assert.That((open.Actions.PendingRequiredName, open.Form.RequiredNameWhy, open.Actions.PendingIsDestructive, open.Actions.CanConfirm))
            .IsEqualTo(((string?)null, (string?)null, true, true));
        await Assert.That(open.Actions.PendingWarning).Contains("v2.0.0 is older than what orders-api · Prod runs now");
        await Assert.That(open.Actions.PendingWarning).Contains("v2.8.0, v2.7.1 and v2.7.0 started nothing, so no name is asked for.");

        // Another branch works it out again, and a commit too: still nothing to type.
        open.Form.Branch.Text = "release/2.8";
        await open.SettleAsync();
        await Assert.That(open.Actions.PendingRequiredName).IsNull();

        // The deployments are read again right before sending, and here they differ: asked again, still without a name.
        await open.ConfirmAsync();
        await Assert.That((open.Writes.Count, open.Actions.PendingRequiredName)).IsEqualTo((0, (string?)null));
        await open.ConfirmAsync();
        await Assert.That((open.Writes.Count, open.Actions.LastResult!.Succeeded)).IsEqualTo((1, true));
    }

    [Test]
    public async Task A_name_is_asked_for_and_why_when_the_earlier_tags_do_not_show_it()
    {
        static void NoRuns(DefaultFixtures f) => f.Capture.EmptyList = uri => uri.Contains(TagRuns, StringComparison.Ordinal);

        // The newest of the three is two weeks old.
        using (var open = await Opened.OnAsync("v2.9.0", f =>
        {
            NoRuns(f);
            f.Capture.MapBody = (uri, body) => uri.Contains("/annotatedtags/", StringComparison.Ordinal) || uri.Contains("/commits/1dcb83f2", StringComparison.Ordinal)
                ? body.Replace("2026-12", "2026-11", StringComparison.Ordinal) : body;
        }))
        {
            await open.PickAsync("version:v2.0.0");
            await Assert.That((open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(
                ("Prod", "Asked because it is not known what it deploys: the newest earlier tag is two weeks old or more, so its runs may be gone."));
        }

        // The date of one of them cannot be read.
        using (var open = await Opened.OnAsync("v2.9.0", f =>
        {
            NoRuns(f);
            f.Capture.Status = (_, uri) => uri.Contains("/commits/1dcb83f2", StringComparison.Ordinal) ? System.Net.HttpStatusCode.InternalServerError : null;
        }))
        {
            await open.PickAsync("version:v2.0.0");
            await Assert.That((open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(
                ("Prod", "Asked because it is not known what it deploys: when the earlier tags were made is not known."));
        }

        // Their runs cannot be read.
        using (var open = await Opened.OnAsync("v2.9.0", f => f.Capture.Status = (_, uri) => uri.Contains(TagRuns, StringComparison.Ordinal) ? System.Net.HttpStatusCode.InternalServerError : null))
        {
            await open.PickAsync("version:v2.0.0");
            await Assert.That((open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(
                ("Prod", "Asked because it is not known what it deploys: what earlier tags started could not be read."));
        }

        // Somebody started a run on one of them by hand: the tag did not start it.
        using (var open = await Opened.OnAsync("v2.9.0", f =>
        {
            f.Capture.MapBody = (uri, body) => uri.Contains(TagRuns + "v2.8.0", StringComparison.Ordinal) ? body.Replace("individualCI", "manual", StringComparison.Ordinal) : body;
            f.Capture.EmptyList = uri => uri.Contains(TagRuns, StringComparison.Ordinal) && !uri.Contains(TagRuns + "v2.8.0", StringComparison.Ordinal);
        }))
        {
            await open.PickAsync("version:v2.0.0");
            await Assert.That((open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(((string?)null, (string?)null));
        }

        // Known to deploy.
        using (var open = await Opened.OnAsync("v2.9.0"))
        {
            await open.PickAsync("version:v2.0.0");
            await Assert.That((open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(
                ("Prod", "Asked because v2.8.0's pipelines may deploy it there."));
        }
    }

    [Test]
    public async Task A_list_of_all_tags_that_was_cut_never_hides_what_the_newest_version_started()
    {
        // All tags are more than are read, and the ones that are lack the highest versions; the versions' own list has them.
        var many = $$"""{"value":[{{string.Join(',', Enumerable.Range(0, DevOpsDeck.AzureDevOps.GitClient.MaxTags).Select(i => $$"""{"name":"refs/tags/v1.{{i}}.0","objectId":"{{i + 1:x40}}"}"""))}}]}""";
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.AtOnce = uri => uri.Contains("filter=tags%2F&", StringComparison.Ordinal) ? many : null);
        await Assert.That(open.Form.StartsText).Contains("v2.8.0 started orders-api Deploy and orders-api CI, which may deploy it to:");
        await Assert.That(open.Form.DeployLines.Any(l => l.StartsWith("orders-api · Prod", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task A_typed_name_is_compared_with_the_tags_of_its_own_kind()
    {
        // The first of its kind, over versions that started nothing.
        using (var open = await Opened.OnAsync("v2.9.0", f => RunsOfTags.Are(f, _ => RunsOfTags.None)))
        {
            await open.PickAsync("version:Test");
            await Assert.That((open.Actions.PendingRequiredName, open.Actions.PendingIsDestructive, open.Form.Problem)).IsEqualTo(((string?)null, true, null));
            await Assert.That(open.Form.StartsText).Contains("v2.8.0, v2.7.1 and v2.7.0 started nothing.");
        }

        // Another kind that started something, though the versions did not: deploy-1 is not a version, and is still read.
        foreach (var (reason, asks) in new[] { ("individualCI", true), (RunsOfTags.None, false) })
        {
            using var open = await Opened.OnAsync("v2.9.0", f => RunsOfTags.Are(f, tag => tag == "deploy-1" ? reason : RunsOfTags.None, "deploy-1"));
            await open.PickAsync("version:deploy-2");
            await Assert.That((reason, open.Actions.PendingRequiredName)).IsEqualTo((reason, asks ? "Prod" : null));
        }

        // A hotfix, whose own line's last version started something.
        using (var open = await Opened.OnAsync("v2.9.0", f => RunsOfTags.Are(f, tag => tag == "v2.6.8" ? "individualCI" : RunsOfTags.None)))
        {
            await open.PickAsync("version:v2.6.9");
            await Assert.That((open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(
                ("Prod", "Asked because it is not known what it deploys: v2.6.8 has a run that was not started by hand."));
            await open.PickAsync("version:v2.0.0");
            await Assert.That(open.Actions.PendingRequiredName).IsNull();
        }
    }

    [Test]
    public async Task Deploys_that_changed_are_shown_and_asked_again()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        // Only the CI pipeline is known at first; right before sending, production's list says another version.
        open.Fixtures.Capture.MapBody = (uri, body) => uri.Contains("/build/builds", StringComparison.Ordinal) ? body.Replace("v2.7.1", "v2.7.0", StringComparison.Ordinal) : body;
        await open.ConfirmAsync();
        await Assert.That(open.Writes).IsEmpty();
        await Assert.That(open.Actions.PendingForm).IsSameReferenceAs(open.Form);
        await Assert.That(open.Actions.PendingWarning).StartsWith("Nothing was created yet: what v2.9.0 deploys, or what runs there, is not what this dialog said before.");
        await Assert.That(open.Form.DeployLines[1]).StartsWith("orders-api · Prod: runs v2.7.0 ");
        await open.ConfirmAsync();
        await Assert.That(open.Writes.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_name_typed_where_the_dialog_chose_other_stays_on_another_branch()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        var form = open.Form;
        form.Branch.Text = "feature/order-notes";
        await open.SettleAsync();
        await Assert.That((form.IsOther, form.TagName)).IsEqualTo((true, ""));

        // Typed in the box, a letter at a time.
        foreach (var length in Enumerable.Range(1, "v2.8.9".Length))
        {
            form.OtherName = "v2.8.9"[..length];
        }

        form.Branch.Text = "main";
        await open.SettleAsync();
        await Assert.That((form.IsOther, form.TagName, open.Actions.PendingConfirmText)).IsEqualTo((true, "v2.8.9", "Create v2.8.9"));

        // Nothing typed: the branch's own next version is offered.
        using var other = await Opened.OnAsync("v2.9.0");
        other.Form.Branch.Text = "feature/order-notes";
        await other.SettleAsync();
        other.Form.Branch.Text = "main";
        await other.SettleAsync();
        await Assert.That((other.Form.IsOther, other.Form.TagName)).IsEqualTo((false, "v2.9.0"));
    }

    [Test]
    public async Task What_was_said_of_a_commit_or_a_version_goes_when_another_is_chosen()
    {
        using (var open = await Opened.OnAsync("v2.9.0"))
        {
            open.Fixtures.Capture.AtOnce = Moved;
            await open.ConfirmAsync();
            await open.SettleAsync();
            await Assert.That(open.Actions.PendingWarning).Contains("The button below still puts the tag on 5d1e7a20.");

            // A third commit: neither the one it was said of nor the newest.
            open.Fixtures.Capture.AtOnce = null;
            var third = open.Form.Commit.Rows.First(r => r.Id != MainTip[..8] && r.Id != NewTip[..8]);
            await Assert.That(open.Form.Commit.Choose(third.Id)).IsTrue();
            await open.SettleAsync();
            await Assert.That(open.Actions.PendingWarning ?? string.Empty).DoesNotContain("has moved");
            await Assert.That((open.Form.OffersNewest, open.Form.SummaryText.Contains(third.Id, StringComparison.Ordinal))).IsEqualTo((false, true));
        }

        using (var open = await Opened.OnAsync("v2.9.0"))
        {
            open.Fixtures.Capture.MapBody = (uri, body) => uri.Contains("/build/builds", StringComparison.Ordinal) ? body.Replace("v2.7.1", "v2.7.0", StringComparison.Ordinal) : body;
            await open.ConfirmAsync();
            await Assert.That(open.Actions.PendingWarning).Contains("what v2.9.0 deploys");
            open.Form.Versions.Single(v => v.Name == "v3.0.0").Command.Execute(null);
            await open.SettleAsync();
            await Assert.That(open.Form.TagName).IsEqualTo("v3.0.0");
            await Assert.That(open.Actions.PendingWarning ?? string.Empty).DoesNotContain("v2.9.0");
        }
    }

    [Test]
    public async Task A_deploy_started_by_hand_does_not_say_what_a_tag_starts()
    {
        // The newest tag's build still runs, and somebody started the deploy by hand: the tag before it tells.
        static string ByHand(string uri, string body) => uri.Contains(TagRuns + "v2.8.0", StringComparison.Ordinal)
            ? body.Replace("individualCI", "manual", StringComparison.Ordinal) : body;
        using (var open = await Opened.OnAsync("v2.9.0", f =>
        {
            f.Capture.MapBody = ByHand;
            f.Capture.EmptyList = uri => uri.Contains(TagRuns, StringComparison.Ordinal) && !uri.Contains(TagRuns + "v2.8.0", StringComparison.Ordinal);
        }))
        {
            await Assert.That(open.TagRunReads).IsEqualTo(TagReads.EarlierTags);
            await Assert.That(open.Form.StartsText).Contains("It is not known what it deploys. By the profile it may be:");
            await Assert.That((open.Actions.PendingIsDestructive, open.Form.DeployLines.Any(l => l.StartsWith("orders-api · Prod", StringComparison.Ordinal)))).IsEqualTo((true, true));
        }
    }

    [Test]
    public async Task A_form_that_was_sent_no_longer_follows_the_next_dialog()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        await open.ConfirmAsync();
        await Assert.That(open.Actions.LastResult!.Succeeded).IsTrue();
        await open.Page.WhenLoadedAsync();
        var told = new List<string?>();
        open.Form.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        await Assert.That(open.Page.StartAction(ReleasesViewModel.NewTagAction)).IsTrue();
        var next = (VersionTagForm)(await open.Actions.WhenConfirmingAsync()).Form!;
        await next.WhenCheckedAsync();
        await next.WhenCheckedAsync();
        next.Fill("version:v 9");
        next.Fill("version:v2.8.9");
        await Assert.That(told).IsEmpty();
    }

    [Test]
    public async Task A_connection_that_changed_sends_nothing()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        // Between the last look and the press: while the names are read again.
        open.Fixtures.Capture.AtOnce = uri =>
        {
            if (uri.Contains("filter=heads%2Fmain&", StringComparison.Ordinal))
            {
                open.Test.Services.Connection.LoadSaved();
            }

            return null;
        };
        await open.ConfirmAsync();
        await Assert.That(open.Writes).IsEmpty();
        await Assert.That(open.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(open.Actions.LastResult.Message).Contains("The connection or its profile changed since this dialog opened.");
    }

    [Test]
    public async Task A_plain_tag_that_is_refused_or_lost_is_said_and_never_sent_twice()
    {
        foreach (var (lost, said) in new[] { (false, "v2.9.0 was not created. A rule of the repository or the organisation refused it."), (true, "v2.9.0 is not there.") })
        {
            using var open = await Opened.OnAsync("v2.9.0");
            open.Form.Fill("message:");
            open.Fixtures.Capture.NoAnswer = (method, uri) => lost && method == "POST" && uri.Contains("/refs?", StringComparison.Ordinal);
            open.Fixtures.Capture.MapBody = (uri, body) => uri.EndsWith("/refs?api-version=7.1", StringComparison.Ordinal)
                ? """{"value":[{"name":"refs/tags/v2.9.0","success":false,"updateStatus":"rejectedByPolicy"}]}""" : body;
            open.Fixtures.Capture.AtOnce = uri => uri.Contains("filter=tags%2Fv2.9.0&", StringComparison.Ordinal) ? Nothing : null;
            await open.ConfirmAsync();
            await Assert.That((open.Writes.Count, open.Actions.LastResult!.Succeeded)).IsEqualTo((1, false));
            await Assert.That(open.Actions.LastResult.Message).Contains(said);
            foreach (var secret in new[] { "v2.9.0", "Round order totals", "5d1e7a20", "refs/tags" })
            {
                await Assert.That(open.Test.ReadLog()).DoesNotContain(secret);
            }
        }
    }

    [Test]
    public async Task A_pasted_id_is_that_commit_and_never_one_whose_title_names_it()
    {
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.MapBody = (uri, body) => uri.Contains("/commits?", StringComparison.Ordinal)
            ? body.Replace("Try another cache for the price list", $"Revert the change of {Old[..8]}", StringComparison.Ordinal) : body);
        open.Form.Fill("branch:release/2.8");
        await open.SettleAsync();
        open.Form.Fill("branch:main");
        await open.SettleAsync();
        var picker = open.Form.Commit;
        open.Form.Fill("commits");
        picker.Search = Old[..8];

        // Shown, but not taken for it while the commit is looked up.
        await Assert.That((picker.Rows.Count, picker.Highlighted, picker.UseCommand.CanExecute(null), picker.Note)).IsEqualTo((1, null, false, "Looking the commit up…"));
        await open.LookUpAsync();
        await Assert.That((picker.Rows.Count, picker.Rows[0].Commit.Id, picker.Highlighted!.Commit.Id)).IsEqualTo((2, Old, Old));

        // One that is read already comes first without a request, and is named whole for a screen reader.
        picker.Search = "10a94bb0";
        await Assert.That(picker.Highlighted!.Name).StartsWith("10a94bb0, Bump the version to 2.8.0, tag v2.8.0, Robin Sample · ");
        await Assert.That(picker.Highlighted.Name).EndsWith(", build passed");
    }

    [Test]
    public async Task After_the_branch_moved_the_list_has_the_new_commits_and_the_old_one_is_not_the_newest()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        await Assert.That(open.Form.Commit.FieldName).IsEqualTo("5d1e7a20  Round order totals per line, newest");
        open.Fixtures.Capture.AtOnce = uri => Moved(uri)
            ?? (uri.Contains($"itemVersion.version={NewTip}", StringComparison.Ordinal)
                ? $$"""{"value":[{"commitId":"{{NewTip}}","comment":"One more"},{"commitId":"{{MainTip}}","comment":"Round order totals per line"}]}""" : null);
        await open.ConfirmAsync();
        await open.SettleAsync();
        var picker = open.Form.Commit;
        await Assert.That((picker.Chosen!.Id, picker.IsNewest, picker.FieldName)).IsEqualTo((MainTip, false, "5d1e7a20  Round order totals per line"));
        await Assert.That(picker.Rows.Select(r => r.Title)).IsEquivalentTo(["One more", "Round order totals per line"], CollectionOrdering.Matching);

        open.Form.TakeNewestCommand.Execute(null);
        await open.SettleAsync();
        await Assert.That((picker.Chosen!.Id, picker.IsNewest, open.Form.OffersNewest)).IsEqualTo((NewTip, true, false));
    }

    [Test]
    public async Task A_commit_that_is_tagged_already_or_has_nothing_new_is_said()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        open.Form.Fill("commit:10a94bb0");
        await open.SettleAsync();
        await Assert.That(open.Actions.PendingWarning).IsEqualTo("10a94bb0 has the tag v2.8.0 already.");
        await Assert.That(open.Actions.CanConfirm).IsTrue();

        open.Fixtures.Capture.AtOnce = uri => uri.Contains("/commitsbatch", StringComparison.Ordinal) ? Nothing : null;
        open.Form.Fill($"commit:{open.Form.Commit.Rows[11].Id}");
        await open.SettleAsync();
        await Assert.That(open.Actions.PendingWarning).IsEqualTo($"There is nothing new since v2.8.0: {open.Form.Commit.Rows[11].Id} is in it already.");
        await Assert.That(open.Actions.CanConfirm).IsTrue();
    }

    [Test]
    public async Task Another_branch_keeps_what_was_chosen_when_it_fits_and_says_what_it_replaced()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        var form = open.Form;

        // Typed: it stays. The commit is on both branches: it stays too, and the branch may be retyped letter by letter.
        form.Fill("version:v2.8.9");
        form.Fill("commit:10a94bb0");
        form.Branch.Text = "release/";
        form.Branch.Text = "release/2.8";
        await open.SettleAsync();
        await Assert.That((form.TagName, form.Commit.Chosen!.ShortId, form.Commit.Notice)).IsEqualTo(("v2.8.9", "10a94bb0", null));

        // A picked version and commit that do not fit: replaced, and said.
        form.Fill("branch:main");
        await open.SettleAsync();
        form.Fill("version:v3.0.0");
        form.Fill("commit:5d1e7a20");
        form.Fill($"commit:{form.Commit.Rows[1].Id}");
        var tried = form.Commit.Chosen!.ShortId;
        open.Fixtures.Capture.AtOnce = uri => uri.Contains("/diffs/commits", StringComparison.Ordinal) ? $$"""{"commonCommit":"{{V280}}","changes":[]}""" : null;
        form.Fill("branch:release/2.8");
        await open.SettleAsync();
        await Assert.That((form.TagName, form.Commit.Chosen!.Id, form.Commit.FollowsTip)).IsEqualTo(("v2.8.1", ReleaseTip, true));
        await Assert.That(open.Actions.PendingWarning).Contains($"{tried} is not on release/2.8: its newest commit is chosen instead.");
        await Assert.That(open.Actions.PendingWarning).Contains("v3.0.0 is not a version that comes next on release/2.8: v2.8.1 is chosen instead.");
    }

    [Test]
    public async Task A_late_answer_of_the_branch_before_is_not_shown()
    {
        using var open = await Opened.OnAsync("v2.9.0");
        var late = new TaskCompletionSource();
        open.Fixtures.Capture.Hold = uri => uri.Contains($"itemVersion.version={ReleaseTip}", StringComparison.Ordinal) ? late.Task : Task.CompletedTask;
        open.Form.Fill("branch:release/2.8");
        var first = open.Form.Commit.WhenLoadedAsync();
        open.Form.Fill("branch:main");
        await open.SettleAsync();
        late.SetResult();
        await first;
        await open.SettleAsync();
        await Assert.That((open.Form.Commit.Branch, open.Form.Commit.Chosen!.Id, open.Form.TagName)).IsEqualTo(("main", MainTip, "v2.9.0"));
    }

    [Test]
    public async Task More_commits_are_read_from_where_the_list_ends()
    {
        string Page(int from) => $$"""{"value":[{{string.Join(',', Enumerable.Range(from, TagReads.PageSize).Select(i => $$"""{"commitId":"{{(i == 0 ? MainTip : $"{i:x40}")}}","comment":"Commit {{i}}"}"""))}}]}""";
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.AtOnce = uri => !uri.Contains("/commits?", StringComparison.Ordinal) ? null
            : uri.Contains("skip=50", StringComparison.OrdinalIgnoreCase) ? Page(50) : Page(0));
        var picker = open.Form.Commit;
        open.Form.Fill("commits");
        await Assert.That((picker.Rows.Count, picker.CanShowMore)).IsEqualTo((50, true));
        picker.ShowMoreCommand.Execute(null);
        await picker.WhenLoadedAsync();
        await Assert.That((picker.Rows.Count, picker.Rows[50].Title, picker.Highlighted!.Commit.Id)).IsEqualTo((100, "Commit 50", MainTip));
    }

    [Test]
    public async Task A_version_whose_branch_is_gone_keeps_its_name_for_the_branch_that_is_chosen()
    {
        using var open = await Opened.OnAsync("v2.8.1", f => f.Capture.MapBody = (uri, body) =>
            uri.Contains("filter=heads%2F&", StringComparison.Ordinal) ? body.Replace("refs/heads/release/2.8", "refs/heads/release/gone", StringComparison.Ordinal) : body);
        await Assert.That((open.Form.TagName, open.Form.Problem)).IsEqualTo(("v2.8.1", "There is no branch release/2.8. A branch's name is matched exactly, capitals too."));
        open.Form.Fill("branch:main");
        await open.SettleAsync();
        await Assert.That((open.Form.TagName, open.Form.Message, open.Form.Commit.Chosen!.Id)).IsEqualTo(("v2.8.1", "Version 2.8.1", MainTip));
    }

    [Test]
    public async Task A_line_with_a_branch_of_its_own_and_a_list_that_was_cut_are_said()
    {
        using (var open = await Opened.OnAsync("v2.9.0", f => f.Capture.MapBody = (uri, body) =>
            uri.Contains("filter=heads%2F&", StringComparison.Ordinal) ? body.Replace("refs/heads/feature/order-notes", "refs/heads/release/2.9", StringComparison.Ordinal) : body))
        {
            await Assert.That((open.Form.TagName, open.Actions.PendingWarning)).IsEqualTo(("v2.9.0", "release/2.9 is there already: v2.9.0 is usually tagged on it."));
        }

        var many = $$"""{"value":[{{string.Join(',', Enumerable.Range(0, DevOpsDeck.AzureDevOps.GitClient.MaxTags).Select(i => $$"""{"name":"refs/tags/v1.{{i}}.0","objectId":"{{i + 1:x40}}"}"""))}}]}""";
        using (var open = await Opened.OnAsync("v2.9.0", f => f.Capture.AtOnce = uri => uri.Contains("filter=tags%2F&", StringComparison.Ordinal) || uri.Contains("filter=tags%2Fv&", StringComparison.Ordinal) ? many : null))
        {
            await Assert.That(open.Actions.PendingWarning).Contains("Only 2000 tags were read, and there may be more: check that v1.2000.0 is the version that comes next.");
        }
    }

    private const string TagRuns = "branchName=refs%2Ftags%2F";
    private const string Nothing = """{"count":0,"value":[]}""";
    private const string V280 = "10a94bb0429eaa3c54b3c4f9e15a7d5f8e761cab";
    private const string NewTip = "ffee0000b3c4d5e6f708192a3b4c5d6e7f809fff";

    // main has a newer commit than was read.
    private static string? Moved(string uri) =>
        uri.Contains("filter=heads%2Fmain&", StringComparison.Ordinal) ? $$"""{"value":[{"name":"refs/heads/main","objectId":"{{NewTip}}"}]}"""
        : uri.Contains("/diffs/commits", StringComparison.Ordinal) ? $$"""{"commonCommit":"{{MainTip}}","changes":[]}"""
        : null;

    private static Func<string, string, System.Net.HttpStatusCode?> Refuse(System.Net.HttpStatusCode status) =>
        (method, uri) => method == "POST" && uri.Contains("/annotatedtags", StringComparison.Ordinal) ? status : null;

    // An older commit of main, not among those read (tools/fixtures/make_tags.py).
    private const string Old = "8b68d32acfd13dd0e351ae05583f7d74caf21193";

    // The tag read back as one without a message: it is the commit itself.
    private static string Plain(string uri, string body) => uri.Contains("filter=tags%2Fv2.9.0&", StringComparison.Ordinal)
        ? $$"""{"count":1,"value":[{"name":"refs/tags/v2.9.0","objectId":"{{MainTip}}"}]}"""
        : body;

    /// <summary>The Releases page with a tag dialog open and its reads done.</summary>
    private sealed class Opened : IDisposable
    {
        private Opened(DefaultFixtures fixtures, TestServices test, ReleasesViewModel page) => (Fixtures, Test, Page) = (fixtures, test, page);

        public DefaultFixtures Fixtures { get; }

        public TestServices Test { get; }

        public ReleasesViewModel Page { get; }

        public ActionPipeline Actions => Test.Services.Actions;

        public VersionTagForm Form { get; private set; } = null!;

        /// <summary>The requests there were before the dialog.</summary>
        public int Before { get; private set; }

        /// <param name="version">The version not tagged yet whose button is pressed; null for "New tag…".</param>
        /// <param name="setup">What the connection answers otherwise.</param>
        public static async Task<Opened> OnAsync(string? version, Action<DefaultFixtures>? setup = null, bool withDeployments = true)
        {
            var fixtures = new DefaultFixtures(withApprovals: false, withDeployments: withDeployments);
            var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services);
            var opened = new Opened(fixtures, test, page);
            page.OnShown();
            await page.WhenLoadedAsync();
            if (version is not null)
            {
                await Assert.That(page.Board.Select(version)).IsTrue();
                await page.WhenLoadedAsync();
            }

            setup?.Invoke(fixtures);
            opened.Before = fixtures.Requests.Count;
            await Assert.That(page.StartAction(version is null ? ReleasesViewModel.NewTagAction : ReleaseActions.Tag.Name)).IsTrue();
            opened.Form = (VersionTagForm)(await opened.Actions.WhenConfirmingAsync()).Form!;
            await opened.SettleAsync();
            return opened;
        }

        /// <summary>Waits for everything the dialog reads, also what a read started.</summary>
        public async Task SettleAsync()
        {
            for (var i = 0; i < 3; i++)
            {
                Test.Time.Advance(TagCommitPicker.Pause);
                await Form.WhenCheckedAsync();
            }
        }

        public async Task PickAsync(string what)
        {
            await Assert.That(Form.Fill(what)).IsTrue();
            await SettleAsync();
        }

        /// <summary>Lets the pause after typing an id pass, and the commit be looked up.</summary>
        public async Task LookUpAsync()
        {
            Test.Time.Advance(TagCommitPicker.Pause);
            Fixtures.Time.Advance(TagCommitPicker.Pause);
            await Form.Commit.WhenLoadedAsync();
        }

        /// <summary>What was asked for since the dialog opened.</summary>
        public IReadOnlyList<string> Asked => [.. Fixtures.Requests.Skip(Before)];

        /// <summary>How often the runs of a tag were asked for since the dialog opened.</summary>
        public int TagRunReads => Fixtures.Capture.Sent.Skip(Before).Count(r => r.Uri.Contains(TagRuns, StringComparison.Ordinal));

        /// <summary>What was sent to create a tag: the last part of its address, and the body.</summary>
        public IReadOnlyList<(string What, string Body)> Writes =>
            [.. Fixtures.Bodies.Where(b => b.Uri.Contains("/annotatedtags", StringComparison.Ordinal) || b.Uri.Contains("/refs", StringComparison.Ordinal))
                .Select(b => (new Uri(b.Uri).Segments[^1], b.Body))];

        public async Task ConfirmAsync()
        {
            await Assert.That(Form.Problem).IsNull();
            await Assert.That(Actions.CanConfirm).IsTrue();
            await RunAsync(Actions.Confirm);
        }

        /// <summary>Presses a button that sends, and waits until it was sent: a toast, or the dialog again.</summary>
        public async Task RunAsync(Action press)
        {
            var (began, ended) = (false, false);
            void Follow(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(ActionPipeline.IsSending))
                {
                    began |= Actions.IsSending;
                    ended |= began && !Actions.IsSending;
                }
            }

            Actions.PropertyChanged += Follow;
            press();
            await Wait.UntilAsync(() => ended && (Actions.LastResult is not null || Actions.Pending is not null), "the tag's outcome");
            Actions.PropertyChanged -= Follow;
        }

        public void Dispose()
        {
            Page.Dispose();
            Test.Dispose();
            Fixtures.Dispose();
        }
    }
}
