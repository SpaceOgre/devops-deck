using System.Net;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.GitTags;

/// <summary>
/// "New tag…" of any repository, on the default fixtures: from the palette, a run and a completed pull request. What it shares
/// with a version's dialog (what is looked at before sending, the message, the refusals) is in <c>VersionTagFormTests</c>.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class GitTagFormTests
{
    private const string DocsTip = "f489b601ea798eb27f2211102404de3e68641af1";
    private const string MainTip = "5d1e7a20b3c4d5e6f708192a3b4c5d6e7f8091a2";
    private const string Run9124 = "6d7e8f9a0b1c2d3e4f5a6b7c8d9e0f1a2b3c4d5e";

    [Test]
    public async Task A_tag_is_created_in_the_repository_that_is_chosen()
    {
        using var open = await Opened.EmptyAsync();
        var form = open.Form;
        await Assert.That((open.Actions.PendingTitle, form.Problem, open.Actions.CanConfirm)).IsEqualTo(("New tag", "Choose a repository.", false));
        await Assert.That(form.Repository.Matches.Select(m => m.Value)).IsEquivalentTo(
            ["billing-web", "docs-site", "orders-api", "scratch", "search-indexer"], CollectionOrdering.Matching);
        // One request: the repositories. Nothing of one that is not chosen.
        await Assert.That(open.Asked.Count).IsEqualTo(1);

        await open.FillAsync("repository:docs-site");
        await Assert.That((form.Branch.Text, form.Commit.Text, form.Commit.IsNewest, form.BuildText)).IsEqualTo(
            ("main", "f489b601  Say where the operations guide went", true, "Build passed 10 Dec 09:16"));
        await Assert.That((form.Problem, form.Message)).IsEqualTo(("Give the tag a name.", ""));
        // The branches, the commits, the branch's runs and the tags. The count is in docs/agents/tags.md.
        await Assert.That(open.Asked.Count).IsEqualTo(5);

        await open.FillAsync("name:docs-2026.12");
        await Assert.That(form.Problem).IsNull();
        await Assert.That(form.SummaryText).IsEqualTo(
            "Creates the tag docs-2026.12 in docs-site, on commit f489b601 \"Say where the operations guide went\" of main, without a message.");
        // The last tag called so tells what starts, and the profile's deploy pipelines build another repository.
        await Assert.That(form.StartsText).IsEqualTo("Pipelines that start on a new tag will start. docs-2026.11 started docs-site CI.");
        await Assert.That((form.DeployLines.Count, open.Actions.PendingIsDestructive, open.Actions.PendingRequiredName)).IsEqualTo((0, false, null));
        await Assert.That(open.Fixtures.Handler.Unmapped).IsEmpty();
        await Assert.That(open.Writes).IsEmpty();

        await open.ConfirmAsync();
        await Assert.That(open.Actions.LastResult!.Succeeded).IsTrue();
        var (uri, body) = open.Writes.Single();
        await Assert.That(uri).Contains("/repositories/docs-site/refs?");
        await Assert.That(body).Contains("\"name\":\"refs/tags/docs-2026.12\"").And.Contains(DocsTip);
        open.Actions.LastResult.FollowUp!.Run();
        await Assert.That(open.Test.Launcher.Opened[^1].AbsoluteUri).EndsWith("/_git/docs-site?version=GTdocs-2026.12");
    }

    [Test]
    public async Task Another_repository_leaves_nothing_of_the_one_before()
    {
        using var open = await Opened.EmptyAsync();
        await open.FillAsync("repository:docs-site");
        await open.FillAsync("name:docs-2026.11");
        await Assert.That(open.Form.Problem).StartsWith("docs-2026.11 exists already, on ");

        await open.FillAsync("repository:orders-api");
        await Assert.That((open.Form.TagName, open.Form.Problem, open.Form.Commit.Chosen!.Id)).IsEqualTo(("docs-2026.11", null, MainTip));

        await open.FillAsync("repository:orders-ap");
        await Assert.That((open.Form.Problem, open.Form.NewTag, open.Form.Requests.Count)).IsEqualTo(("There is no repository orders-ap in Sample Project.", null, 0));
        await Assert.That(open.Writes).IsEmpty();
    }

    [Test]
    public async Task A_tag_that_may_deploy_is_guarded_as_production()
    {
        using var open = await Opened.EmptyAsync();
        await open.FillAsync("repository:orders-api");

        // Named as the versions are: what the newest of them started is known.
        await open.FillAsync("name:v2.9.0");
        await Assert.That(open.Form.StartsText).Contains("v2.8.0 started orders-api Deploy and orders-api CI, which may deploy it to:");
        await Assert.That(open.Actions.PendingIsDestructive).IsTrue();

        // Named as none is, in the repository the versions are of: not known, so all the profile deploys tags to.
        await open.FillAsync("name:nightly");
        await Assert.That(open.Form.StartsText).Contains("There is no earlier tag to tell which. It is not known what it deploys. By the profile it may be:");
        await Assert.That((open.Actions.PendingIsDestructive, open.Form.DeployLines.Any(l => l.StartsWith("orders-api · Prod", StringComparison.Ordinal)))).IsEqualTo((true, true));
        await Assert.That(open.Asked.Any(r => r.Contains("/build/definitions/", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task Fewer_than_three_tags_of_its_kind_are_filled_up_with_the_versions()
    {
        // No tag is named like it: the versions are looked at, and the newest of them started a deploy.
        using var open = await Opened.EmptyAsync();
        await open.FillAsync("repository:orders-api");
        await open.FillAsync("name:nightly");
        await Assert.That((open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(
            ("Prod", "Asked because it is not known what it deploys: v2.8.0 has a run that was not started by hand."));

        // Fewer than three other tags in the repository at all.
        using var few = await Opened.EmptyAsync(f =>
        {
            f.Capture.EmptyList = uri => uri.Contains("branchName=refs%2Ftags%2F", StringComparison.Ordinal);
            f.Capture.AtOnce = uri => uri.Contains("/repositories/orders-api/refs?filter=tags%2F&", StringComparison.Ordinal)
                ? $$"""{"value":[{"name":"refs/tags/one","objectId":"{{MainTip}}"},{"name":"refs/tags/two","objectId":"{{MainTip}}"}]}""" : null;
        });
        await few.FillAsync("repository:orders-api");
        await few.FillAsync("name:nightly");
        await Assert.That((few.Actions.PendingRequiredName, few.Form.RequiredNameWhy)).IsEqualTo(
            ("Prod", "Asked because it is not known what it deploys: there are not three earlier tags to go by."));
    }

    [Test]
    public async Task The_first_tag_of_its_kind_over_quiet_versions_asks_for_no_name()
    {
        using var open = await Opened.EmptyAsync(f => RunsOfTags.Are(f, _ => RunsOfTags.None));
        await open.FillAsync("repository:orders-api");
        await open.FillAsync("name:Test");
        await Assert.That((open.Actions.PendingRequiredName, open.Actions.PendingIsDestructive, open.Form.Problem)).IsEqualTo(((string?)null, true, null));
        await Assert.That(open.Form.StartsText).Contains("v2.8.0, v2.7.1 and v2.7.0 started nothing.");
        await Assert.That(open.Actions.PendingWarning).Contains("v2.8.0, v2.7.1 and v2.7.0 started nothing, so no name is asked for.");
    }

    [Test]
    public async Task A_name_of_another_kind_asks_when_the_one_tag_like_it_started_something()
    {
        foreach (var (reason, asks) in new[] { ("individualCI", true), (RunsOfTags.None, false) })
        {
            using var open = await Opened.EmptyAsync(f => RunsOfTags.Are(f, tag => tag == "deploy-1" ? reason : RunsOfTags.None, "deploy-1"));
            await open.FillAsync("repository:orders-api");
            await open.FillAsync("name:deploy-2");
            await Assert.That((reason, open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(
                asks ? (reason, "Prod", (string?)"Asked because it is not known what it deploys: deploy-1 has a run that was not started by hand.") : (reason, (string?)null, (string?)null));
            if (!asks)
            {
                await Assert.That(open.Form.StartsText).Contains("deploy-1, v2.8.0 and v2.7.1 started nothing.");
            }
        }
    }

    [Test]
    public async Task Tags_of_another_kind_never_make_up_for_old_ones_of_its_own()
    {
        // deploy-1 is a year old and its runs are gone; the versions that fill up to three were made lately.
        using var open = await Opened.EmptyAsync(f =>
        {
            RunsOfTags.Are(f, _ => RunsOfTags.None, "deploy-1");
            var others = f.Capture.AtOnce!;
            f.Capture.AtOnce = uri => uri.Contains($"/repositories/orders-api/commits/{MainTip}?", StringComparison.Ordinal)
                ? $$$"""{"commitId":"{{{MainTip}}}","comment":"One","committer":{"name":"Alex Example","date":"2025-12-10T06:00:00Z"}}"""
                : others(uri);
        });
        await open.FillAsync("repository:orders-api");
        await open.FillAsync("name:deploy-2");
        await Assert.That((open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(
            ("Prod", "Asked because it is not known what it deploys: the newest tag like it is two weeks old or more, so its runs may be gone."));
    }

    [Test]
    public async Task A_hotfix_is_compared_with_its_own_line_too()
    {
        foreach (var (reason, asks) in new[] { ("individualCI", true), (RunsOfTags.None, false) })
        {
            using var open = await Opened.EmptyAsync(f => RunsOfTags.Are(f, tag => tag == "v2.6.8" ? reason : RunsOfTags.None));
            await open.FillAsync("repository:orders-api");
            await open.FillAsync("name:v2.6.9");
            await Assert.That((reason, open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(
                asks ? (reason, "Prod", (string?)"Asked because it is not known what it deploys: v2.6.8 has a run that was not started by hand.") : (reason, (string?)null, (string?)null));
            if (!asks)
            {
                await Assert.That(open.Actions.PendingWarning).Contains("v2.8.0, v2.7.1, v2.7.0 and v2.6.8 started nothing, so no name is asked for.");
            }
        }
    }

    [Test]
    public async Task Only_a_run_that_was_started_by_hand_leaves_the_name_out()
    {
        // "" is a run without a reason.
        foreach (var (reason, asks) in new[]
        {
            ("manual", false), ("userCreated", false),
            ("schedule", true), ("scheduleForced", true), ("pullRequest", true), ("somethingNew", true), ("none", true), ("", true),
        })
        {
            using var open = await Opened.EmptyAsync(f => RunsOfTags.Are(f, tag => tag == "v2.7.1" ? reason : RunsOfTags.None));
            await open.FillAsync("repository:orders-api");
            await open.FillAsync("name:v2.9.0");
            await open.FillAsync("name:v2.0.0");
            await Assert.That((reason, open.Actions.PendingRequiredName)).IsEqualTo((reason, asks ? "Prod" : null));
        }
    }

    [Test]
    public async Task One_kind_and_then_another_typed_quickly_never_skips_on_the_old_answer()
    {
        using var open = await Opened.EmptyAsync(f => RunsOfTags.Are(f, tag => tag == "web-1.0.0" ? "individualCI" : RunsOfTags.None, "docs-1", "web-1.0.0"));
        await open.FillAsync("repository:orders-api");
        await open.FillAsync("name:docs-2");
        await Assert.That(open.Actions.PendingRequiredName).IsNull();

        open.Form.Name = "web-2";
        await Assert.That((open.Form.Problem, open.Actions.CanConfirm)).IsEqualTo(("Reading what the tag may start…", false));

        // Back and forth before anything is read.
        foreach (var name in new[] { "docs-2", "web-2" })
        {
            open.Form.Name = name;
            await Assert.That((open.Form.Problem, open.Actions.CanConfirm)).IsEqualTo(("Reading what the tag may start…", false));
        }

        await open.SettleAsync();
        await Assert.That((open.Actions.PendingRequiredName, open.Form.RequiredNameWhy)).IsEqualTo(
            ("Prod", "Asked because it is not known what it deploys: web-1.0.0 has a run that was not started by hand."));

        open.Form.Name = "docs-2";
        await Assert.That(open.Form.Problem).IsEqualTo("Reading what the tag may start…");
        await open.SettleAsync();
        await Assert.That((open.Actions.PendingRequiredName, open.Form.Problem)).IsEqualTo(((string?)null, null));
    }

    [Test]
    public async Task A_deploy_pipeline_that_cannot_be_read_may_be_this_repositorys()
    {
        foreach (var pipeline in new[] { 51, 53 })
        {
            using var open = await Opened.EmptyAsync(f => f.Capture.Status = (_, uri) =>
                uri.Contains($"/build/definitions/{pipeline}", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null);
            await open.FillAsync("repository:docs-site");
            await open.FillAsync("name:docs-2026.12");
            await Assert.That(open.Actions.PendingIsDestructive).IsTrue();
            await Assert.That(open.Form.StartsText).Contains("It is not known what it deploys.");
        }

        // One that builds this repository is.
        using var own = await Opened.EmptyAsync(f => f.Capture.MapBody = (uri, body) =>
            uri.Contains("/build/definitions/53", StringComparison.Ordinal) ? body.Replace("0000000501", "0000000504", StringComparison.Ordinal) : body);
        await own.FillAsync("repository:docs-site");
        await own.FillAsync("name:docs-2026.12");
        await Assert.That(own.Actions.PendingIsDestructive).IsTrue();
    }

    [Test]
    public async Task A_pipeline_of_another_repository_that_a_tag_here_started_is_guarded()
    {
        // The newest tag like it has started only its build yet; the one before it a deploy pipeline too, through that build.
        using var open = await Opened.EmptyAsync(f => f.Capture.MapBody = (uri, body) =>
            uri.Contains("refs%2Ftags%2Fdocs-2026.10", StringComparison.Ordinal)
                ? """{"count":1,"value":[{"id":9001,"definition":{"id":51,"name":"orders-api Deploy"},"reason":"resourceTrigger","status":"completed","result":"succeeded","sourceBranch":"refs/tags/docs-2026.10"}]}"""
                : body);
        await open.FillAsync("repository:docs-site");
        await open.FillAsync("name:docs-2026.12");
        await Assert.That(open.Form.StartsText).Contains("docs-2026.10 started orders-api Deploy, which may deploy it to:");
        await Assert.That(open.Actions.PendingIsDestructive).IsTrue();
    }

    [Test]
    public async Task What_a_name_of_another_kind_deploys_is_never_what_the_one_before_did()
    {
        using var open = await Opened.EmptyAsync(TwoKinds);
        await open.FillAsync("repository:orders-api");
        open.Form.Name = "int-2";
        await open.SettleAsync();
        await Assert.That((open.Form.DeployLines.Count, open.Actions.PendingIsDestructive, open.Form.Problem)).IsEqualTo((1, false, null));
        await Assert.That(open.Form.DeployLines[0]).StartsWith("orders-api docs · Test");

        // Pasted: nothing of the other kind is said meanwhile, and what is said then is of this one.
        open.Form.Name = "web-2.0.0";
        await Assert.That((open.Form.DeployLines.Count, open.Form.Problem)).IsEqualTo((0, "Reading what the tag may start…"));
        await Assert.That(open.Form.StartsText).IsEqualTo("Pipelines that start on a new tag will start. Reading what the tag may start…");
        await open.SettleAsync();
        await Assert.That(open.Form.StartsText).Contains("web-1.0.0 started orders-api Deploy, which may deploy it to:");
        await Assert.That((open.Form.DeployLines.Any(l => l.StartsWith("orders-api · Prod", StringComparison.Ordinal)), open.Actions.PendingIsDestructive, open.Form.Problem))
            .IsEqualTo((true, true, null));
        await Assert.That(open.Actions.PendingRequiredName).IsEqualTo("Prod");
    }

    [Test]
    public async Task A_pause_on_a_shorter_name_leaves_nothing_of_it()
    {
        using var open = await Opened.EmptyAsync(TwoKinds);
        await open.FillAsync("repository:orders-api");
        open.Form.Name = "web";
        await open.SettleAsync();
        await Assert.That(open.Form.StartsText).Contains("There is no earlier tag to tell which.");
        await Assert.That(open.Actions.PendingIsDestructive).IsTrue();

        foreach (var name in new[] { "int", "int-", "int-2" })
        {
            open.Form.Name = name;
        }

        await Assert.That((open.Form.DeployLines.Count, open.Form.Problem)).IsEqualTo((0, "Reading what the tag may start…"));
        await open.SettleAsync();
        await Assert.That(open.Form.StartsText).Contains("int-1 started orders-api Deploy, which may deploy it to:");
        await Assert.That((open.Form.DeployLines.Count, open.Actions.PendingIsDestructive)).IsEqualTo((1, false));
    }

    [Test]
    public async Task The_deployment_lists_are_read_once_however_the_name_is_typed()
    {
        using var open = await Opened.EmptyAsync();
        await open.FillAsync("repository:orders-api");

        // The lists read by themselves when they start, and the dialog asks beside that: counted once both have ended.
        open.Form.Name = "v2.9.0-rc1";
        await open.SettleAsync();
        await open.Test.Sync.WhenSettledAsync();
        var before = ListReads(open);
        await Assert.That(before).IsGreaterThan(0);
        foreach (var isPausing in new[] { true, false })
        {
            foreach (var length in Enumerable.Range(1, 10))
            {
                open.Form.Name = "v2.9.0-rc1"[..length];
                if (isPausing)
                {
                    await open.SettleAsync();
                }
            }
        }

        await open.SettleAsync();
        await Assert.That((open.Form.DeployLines.Count > 0, ListReads(open) - before)).IsEqualTo((true, 0));

        // The dialog lets them go: the next one reads them again.
        open.Actions.Cancel();
        await open.Actions.LastRun!;
        await Assert.That(DeploymentLists.Peek(open.Test.Services.Connection.Primary!)).IsNull();

        static int ListReads(Opened open) => open.Asked.Count(r => r.Contains("tagFilters=Prod", StringComparison.Ordinal));
    }

    [Test]
    public async Task A_name_that_another_begins_with_is_read_once_typing_pauses()
    {
        using var open = await Opened.EmptyAsync(f => f.Capture.MapBody = (uri, body) =>
            uri.Contains("/_apis/git/repositories?", StringComparison.Ordinal) ? body.Replace("\"docs-site\"", "\"orders\"", StringComparison.Ordinal)
            : uri.Contains("filter=heads%2F&", StringComparison.Ordinal) ? body.Replace("refs/heads/release/2.7", "refs/heads/main-old", StringComparison.Ordinal)
            : body);
        var before = open.Asked.Count;
        foreach (var length in Enumerable.Range(1, "orders-api".Length))
        {
            open.Form.Repository.Text = "orders-api"[..length];
            await Assert.That(open.Form.Repository.Chosen?.Name).IsEqualTo(length == "orders-api".Length ? "orders-api" : null);
        }

        await open.SettleAsync();
        await Assert.That(open.Asked.Skip(before).Any(r => r.Contains("/repositories/orders/", StringComparison.Ordinal))).IsFalse();
        await Assert.That(open.Form.Branch.Branch).IsEqualTo("main");

        // Back to the shorter one: meant once typing pauses. The same for a branch.
        open.Form.Repository.Text = "orders";
        await Assert.That((open.Form.Repository.Chosen, open.Form.Problem)).IsEqualTo((null, "Reading the repositories…"));
        open.Form.Repository.Text = "orders-api";
        await open.SettleAsync();
        var branches = open.Form.Branch;
        branches.Text = "main-old";
        await Assert.That(branches.Branch).IsEqualTo("main-old");
        branches.Text = "main";
        await Assert.That((branches.Branch, branches.Problem)).IsEqualTo((null, "Reading the branches…"));
        await open.SettleAsync();
        await Assert.That((branches.Branch, branches.Problem)).IsEqualTo(("main", null));

        open.Form.Repository.Text = "orders";
        await open.SettleAsync();
        await Assert.That(open.Form.Repository.Chosen?.Name).IsEqualTo("orders");
    }

    [Test]
    public async Task A_refused_message_empties_the_box_in_its_own_project_only()
    {
        using var projects = new TwoProjects();
        using var test = projects.Services();
        var connections = test.Services.Connection;
        var second = connections.Projects.Single(c => c.Project == "Billing Engine");
        connections.TokenAccess.Track(CreateGitTag.MessageScopeKey, second)!(
            new AdoApiException(AdoErrorKind.Forbidden, "Refused.", HttpStatusCode.Forbidden, "POST x"));
        await connections.TokenAccess.Saved;

        foreach (var (connection, isRefused) in new[] { (connections.Primary!, false), (second, true) })
        {
            var context = await TagContext.For(test.Services, connection).FormAsync(new TagReads(connection, "x", null), "x", () => true);
            await Assert.That((connection.Project, context.MessageWasRefused)).IsEqualTo((connection.Project, isRefused));
        }
    }

    [Test]
    public async Task A_dialog_refused_while_something_is_sent_is_not_waited_for()
    {
        using var open = await Opened.EmptyAsync();
        open.Actions.Cancel();
        await open.Actions.LastRun!;
        var sending = new TaskCompletionSource();
        var other = open.Actions.RunAsync(ActionRequest.ForWrite(
            "Do it?", "It is done.", new WriteRequest("PUT", new Uri("https://dev.azure.com/x"), "{}"), "subject", "Do it", _ => sending.Task) with
        { Name = "approve" });
        open.Actions.Confirm();

        var connection = open.Test.Services.Connection.Primary!;
        var request = await NewGitTag.CreateAsync(TagContext.For(open.Test.Services, connection), connection, null);
        await Assert.That(await open.Actions.RunAsync(request!.On(connection))).IsEqualTo(ActionOutcome.Busy);
        await open.Test.Services.DialogOpening.WaitAsync(TimeSpan.FromSeconds(30));
        sending.SetResult();
        await other;
    }

    // Tags whose runs deploy only the documentation to Test, and tags whose runs deploy to production.
    private static void TwoKinds(DefaultFixtures fixtures)
    {
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/repositories/orders-api/refs?filter=tags%2F&", StringComparison.Ordinal)
            ? body.Replace("\"value\": [", $$"""
                "value": [{"name":"refs/tags/int-1","objectId":"{{MainTip}}"},{"name":"refs/tags/web-1.0.0","objectId":"{{MainTip}}"},
                """, StringComparison.Ordinal)
            : body;
        fixtures.Capture.AtOnce = uri => uri.Contains("branchName=refs%2Ftags%2Fint-1", StringComparison.Ordinal) ? Run("int-1", """{"environment":"Docs","deployApi":"false"}""")
            : uri.Contains("branchName=refs%2Ftags%2Fweb-1.0.0", StringComparison.Ordinal) ? Run("web-1.0.0", "{}")
            : null;

        static string Run(string tag, string parameters) =>
            $$"""{"count":1,"value":[{"id":9001,"definition":{"id":51,"name":"orders-api Deploy"},"reason":"individualCI","status":"completed","result":"succeeded","sourceBranch":"refs/tags/{{tag}}","templateParameters":{{parameters}}}]}""";
    }

    [Test]
    public async Task What_the_tags_like_it_started_is_read_once_when_typing_pauses()
    {
        using var open = await Opened.EmptyAsync();
        await open.FillAsync("repository:docs-site");
        var before = open.TagRunReads;
        foreach (var name in new[] { "d", "do", "docs-", "docs-2", "docs-20", "docs-2026.12" })
        {
            open.Form.Name = name;
        }

        await Assert.That((open.Form.Problem, open.TagRunReads)).IsEqualTo(("Reading what the tag may start…", before));
        await open.SettleAsync();
        await Assert.That((open.Form.Problem, open.TagRunReads)).IsEqualTo((null, before + TagReads.EarlierTags));
        await open.FillAsync("name:docs-2026.13");
        await Assert.That((open.Form.Problem, open.TagRunReads)).IsEqualTo((null, before + TagReads.EarlierTags));
    }

    [Test]
    public async Task A_runs_commit_is_meant_itself_and_does_not_follow_its_branch()
    {
        using var open = await Opened.OfRunAsync(9124);
        var form = open.Form;
        await Assert.That((form.RepositoryName, form.Branch.Text, form.Commit.Chosen!.Id, form.Commit.FollowsTip, form.StartsAtName)).IsEqualTo(
            ("orders-api", "main", Run9124, false, true));

        await open.FillAsync("name:v2.9.0");
        await open.ConfirmAsync();
        await Assert.That(open.Writes.Single().Body).Contains(Run9124);
    }

    [Test]
    public async Task A_commit_that_is_not_on_the_branch_gives_way_to_no_other()
    {
        // The branch does not hold what the run built.
        using var open = await Opened.OfRunAsync(9124, f => f.Capture.MapBody = (uri, body) =>
            uri.Contains("/diffs/commits", StringComparison.Ordinal) && uri.Contains(Run9124, StringComparison.Ordinal)
                ? body.Replace(Run9124, new string('a', 40), StringComparison.Ordinal) : body);
        await open.FillAsync("name:v2.9.0");
        await Assert.That((open.Form.Commit.Chosen, open.Form.Problem, open.Form.Commit.Text)).IsEqualTo((null, "Choose a commit.", "Choose a commit"));
        await Assert.That(open.Actions.PendingWarning).IsEqualTo("6d7e8f9a is not on main. Choose a branch that has it, or another commit.");

        // Another one is taken only when the person does.
        await Assert.That(open.Form.Commit.Choose(MainTip[..8])).IsTrue();
        await open.SettleAsync();
        await Assert.That((open.Form.Problem, open.Actions.PendingWarning)).IsEqualTo((null, null));
    }

    [Test]
    public async Task Only_a_run_of_a_commit_on_a_branch_here_can_be_tagged()
    {
        using var open = await Opened.OfRunAsync(9124);
        var run = open.RunTab!.Detail.Selected!.Snapshot!;
        await Assert.That(TagPipelineRun.StartOf(run)).IsEqualTo(new TagStart(run.Repository is { Id: { } id } ? Guid.Parse(id) : default, "main", Run9124));
        // A tag's run names no branch.
        await Assert.That(TagPipelineRun.StartOf(run with { SourceBranch = "refs/tags/v2.8.0" })!.Branch).IsNull();
        foreach (var other in new[]
        {
            run with { SourceBranch = "refs/pull/4821/merge" },
            run with { PullRequestId = 4821 },
            run with { Commit = null },
            run with { Repository = null },
            run with { Repository = new BuildRunRepository("fabrikam/orders", "fabrikam/orders", "GitHub") },
        })
        {
            await Assert.That(TagPipelineRun.Check(other).Reason).IsNotNull();
        }
    }

    [Test]
    public async Task A_completed_pull_request_is_tagged_on_its_merge_commit()
    {
        using var open = await Opened.OfPullRequestAsync(4760);
        var form = open.Form;
        await Assert.That((form.RepositoryName, form.Branch.Text, form.Commit.Chosen!.Title, form.Commit.IsNewest, form.Commit.FollowsTip)).IsEqualTo(
            ("docs-site", "main", "Merged PR 4760: Move the deployment guide under docs/operations", false, false));

        var pr = open.PullRequestTab!.Detail.Selected!.Snapshot!;
        await Assert.That(TagMergeCommit.Check(pr).Reason).IsNull();
        await Assert.That(TagMergeCommit.Check(pr with { State = PullRequestState.Active }).Reason).IsNotNull();
        await Assert.That(TagMergeCommit.Check(pr with { State = PullRequestState.Abandoned }).Reason).IsNotNull();
        await Assert.That(TagMergeCommit.Check(pr with { MergeCommit = null }).Reason).IsNotNull();
    }

    [Test]
    public async Task Each_project_has_its_command_and_its_own_connection()
    {
        using var projects = new TwoProjects();
        using var test = projects.Services();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.OpenPalette();
        shell.Palette.Filter = "New tag";
        var commands = shell.Palette.Items.Where(c => c.Title.StartsWith("New tag", StringComparison.Ordinal)).ToList();
        await Assert.That(commands.Select(c => c.Title)).IsEquivalentTo(["New tag in Sample Project…", "New tag in Billing Engine…"], CollectionOrdering.Matching);

        var before = projects.SecondCapture.Sent.Count;
        commands[1].Run();
        var request = await test.Services.Actions.WhenConfirmingAsync();
        var form = (GitTagForm)request.Form!;
        await form.WhenCheckedAsync();
        await Assert.That(request.Connection!.Project).IsEqualTo("Billing Engine");
        await Assert.That(form.Repository.Matches.Select(m => m.Value)).IsEquivalentTo(["ledger-service", "orders-api"], CollectionOrdering.Matching);
        form.Fill("repository:ledger-service");
        form.Fill("name:ship/2026.50");
        await SettleAsync(form, test);
        await Assert.That((form.Problem, form.Commit.IsNewest)).IsEqualTo((null, true));
        await Assert.That(form.StartsText).IsEqualTo("Pipelines that start on a new tag will start. ship/2026.49 started ledger-service ship.");
        await Assert.That(form.DeployLines).IsEmpty();
        await Assert.That(form.Requests.Single().ToString()).Contains("Billing");
        await Assert.That(projects.SecondCapture.Sent.Count).IsGreaterThan(before);

        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task Tags_of_a_kind_are_told_by_what_their_names_begin_with()
    {
        string[] tags = ["v2.9.0", "v2.10.0", "V2.1", "web-1.2", "web-1.10", "release/one", "release/two", "nightly", "2026.1", "2026.12", "2026.9"];
        await Assert.That(TagsAlike.Of("v3", tags)).IsEquivalentTo(["v2.10.0", "v2.9.0", "V2.1"], CollectionOrdering.Matching);
        await Assert.That(TagsAlike.Of("web-1.2", tags)).IsEquivalentTo(["web-1.10"], CollectionOrdering.Matching);
        await Assert.That(TagsAlike.Of("release/three", tags)).IsEquivalentTo(["release/two", "release/one"], CollectionOrdering.Matching);
        await Assert.That(TagsAlike.Of("2027.1", tags)).IsEquivalentTo(["2026.12", "2026.9", "2026.1"], CollectionOrdering.Matching);
        await Assert.That(TagsAlike.Of("nightly", tags)).IsEmpty();
        await Assert.That(TagsAlike.Of("weekly", tags)).IsEmpty();
    }

    // Lets the pause after typing pass, and everything the dialog reads be read, also what a read started.
    private static async Task SettleAsync(GitTagForm form, TestServices test)
    {
        for (var i = 0; i < 4; i++)
        {
            test.Time.Advance(TagCommitPicker.Pause);
            await form.WhenCheckedAsync();
        }
    }

    private sealed class Opened : IDisposable
    {
        private readonly int _before;

        private Opened(DefaultFixtures fixtures, TestServices test, IDisposable? tab, int before) => (Fixtures, Test, Tab, _before) = (fixtures, test, tab, before);

        public DefaultFixtures Fixtures { get; }

        public TestServices Test { get; }

        private IDisposable? Tab { get; }

        public PipelineRunItemTab? RunTab => Tab as PipelineRunItemTab;

        public PullRequestItemTab? PullRequestTab => Tab as PullRequestItemTab;

        public GitTagForm Form { get; private set; } = null!;

        public ActionPipeline Actions => Test.Services.Actions;

        /// <summary>What was asked for since the dialog opened, without what the tab beside it reads.</summary>
        public IReadOnlyList<string> Asked => [.. Fixtures.Requests.Skip(_before)];

        public int TagRunReads => Fixtures.Capture.Sent.Count(r => r.Uri.Contains("branchName=refs%2Ftags%2F", StringComparison.Ordinal));

        public IReadOnlyList<(string Uri, string Body)> Writes =>
            [.. Fixtures.Bodies.Where(b => b.Uri.Contains("/annotatedtags", StringComparison.Ordinal) || b.Uri.Contains("/refs", StringComparison.Ordinal)).Select(b => (b.Uri, b.Body))];

        /// <summary>As from the palette.</summary>
        public static Task<Opened> EmptyAsync(Action<DefaultFixtures>? setup = null) => OpenAsync(setup, async (test, connection) =>
        {
            var request = await NewGitTag.CreateAsync(TagContext.For(test.Services, connection), connection, null);
            _ = test.Services.Actions.RunAsync(request!.On(connection));
            return null;
        });

        public static Task<Opened> OfRunAsync(int id, Action<DefaultFixtures>? setup = null) => OpenAsync(setup, async (test, connection) =>
        {
            var tab = new PipelineRunItemTab(id, connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await Assert.That(tab.StartAction(NewGitTag.Name)).IsTrue();
            return tab;
        });

        public static Task<Opened> OfPullRequestAsync(int id) => OpenAsync(null, async (test, connection) =>
        {
            var tab = new PullRequestItemTab(id, connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await Assert.That(tab.StartAction(NewGitTag.Name)).IsTrue();
            return tab;
        });

        public async Task FillAsync(string what)
        {
            await Assert.That(Form.Fill(what)).IsTrue();
            await SettleAsync();
        }

        public Task SettleAsync() => GitTagFormTests.SettleAsync(Form, Test);

        public async Task ConfirmAsync()
        {
            await Assert.That(Form.Problem).IsNull();
            Actions.TypedName = Actions.PendingRequiredName ?? string.Empty;
            await Assert.That(Actions.CanConfirm).IsTrue();
            Actions.Confirm();
            await Actions.LastRun!;
        }

        public void Dispose()
        {
            Tab?.Dispose();
            Test.Dispose();
            Fixtures.Dispose();
        }

        private static async Task<Opened> OpenAsync(Action<DefaultFixtures>? setup, Func<TestServices, ActiveConnection, Task<IDisposable?>> open)
        {
            var fixtures = new DefaultFixtures(withApprovals: false);
            var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            setup?.Invoke(fixtures);
            var before = fixtures.Requests.Count;
            var opened = new Opened(fixtures, test, await open(test, test.Services.Connection.Primary!), before);
            opened.Form = (GitTagForm)(await opened.Actions.WhenConfirmingAsync()).Form!;
            await opened.SettleAsync();
            return opened;
        }
    }
}
