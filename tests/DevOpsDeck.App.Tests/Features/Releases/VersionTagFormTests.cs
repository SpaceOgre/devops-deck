using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Actions;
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
            ["orders-api · Test", "orders-api · Prod", "orders-api · Demo"], CollectionOrdering.Matching);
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
            "v2.9.0 was not created. Azure DevOps refused a tag with a message: that needs the token scope Code (Read, write & manage). Without the message Code (Read & write) is enough.");
        await Assert.That(open.Writes.Count).IsEqualTo(1);

        // Its own button, and then the plain tag.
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
            open.Test.Time.Advance(TagCommitPicker.Pause);
            open.Fixtures.Time.Advance(TagCommitPicker.Pause);
            await picker.WhenLoadedAsync();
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
        await Assert.That(open.Form.StartsText).IsEqualTo("Pipelines that start on a new tag will start.");
        open.Form.Fill("version:v0.1.0");
        await open.SettleAsync();
        await Assert.That((open.Form.Message, open.Actions.CanConfirm)).IsEqualTo(("Version 0.1.0", true));
    }

    [Test]
    public async Task A_version_that_was_tagged_meanwhile_is_said_and_the_next_one_offered()
    {
        using var open = await Opened.OnAsync("v2.9.0", f => f.Capture.MapBody = (uri, body) => uri.Contains(Refs + "filter=tags%2Fv&", StringComparison.Ordinal)
            ? body.Replace("\"value\": [", $"\"value\": [{{\"name\":\"refs/tags/v2.9.0\",\"objectId\":\"{MainTip}\"}},", StringComparison.Ordinal)
            : body);
        await Assert.That(open.Form.TagName).IsEqualTo("v2.10.0");
        await Assert.That(open.Actions.PendingWarning).IsEqualTo("v2.9.0 was created meanwhile, on 5d1e7a20.");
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
                await Form.WhenCheckedAsync();
            }
        }

        /// <summary>What was asked for since the dialog opened.</summary>
        public IReadOnlyList<string> Asked => [.. Fixtures.Requests.Skip(Before)];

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
