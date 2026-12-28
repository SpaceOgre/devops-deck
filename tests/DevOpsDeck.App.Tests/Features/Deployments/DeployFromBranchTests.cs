using System.Globalization;
using System.Net;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;
using static DevOpsDeck.App.Tests.Features.Deployments.DeploymentActionsTests;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// Deploy from a branch (a mode whose profile offers branches), on the default fixture's mode Trial and on profiles of the
/// tests' own: what is offered and refused, the requests that read the branches, the commit named in the dry run and the run,
/// and everything that stops a send: a branch that moved, went away or cannot be read, one the mode no longer allows, a
/// profile applied meanwhile, and production's name.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DeployFromBranchTests
{
    private const string Repository = "5a3c1e00-0000-4000-8000-000000000501";
    internal const string Main = "5d1e7a20b3c4d5e6f708192a3b4c5d6e7f8091a2";
    private const string Retry = "3f9c2ab4d5e6f70819203a4b5c6d7e8f90a1b2c3";
    internal const string Moved = "8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3";
    private const string Runs51 = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/pipelines/51/runs?api-version=7.1";

    private static readonly string[] _allowed = ["main", "release/*", "feature/*"];

    [Test]
    public async Task A_branch_is_read_checked_and_sent_with_the_commit_the_dialog_shows()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        // A mode of versions reads no branch.
        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await Assert.That(form.Source.IsVisible).IsFalse();
        await Assert.That(form.Version.IsVisible).IsTrue();
        await Assert.That(BranchReads(fixtures)).IsEmpty();

        await Assert.That(form.Fill("mode:Trial")).IsTrue();
        await Assert.That(form.Version.IsVisible).IsFalse();
        await Assert.That(form.Source.IsVisible).IsTrue();
        await Assert.That(form.Source.Label).IsEqualTo("Branch");
        await Assert.That(form.Source.Text).IsEqualTo("main");
        await form.WhenCheckedAsync();

        // One read of the pipeline, one of the branches per start of a name, one batch of commits: none per branch.
        await Assert.That(BranchReads(fixtures)).IsEquivalentTo(
            [
                "GET Sample%20Project/_apis/build/definitions/51",
                $"GET {Refs("main")}",
                $"GET {Refs("release/")}",
                $"GET {Refs("feature/")}",
                $"POST Sample%20Project/_apis/git/repositories/{Repository}/commitsbatch",
            ],
            CollectionOrdering.Any);
        await Assert.That(form.Problem).IsNull();

        await Assert.That(form.Fill("branch:feature/export-retry")).IsTrue();
        await Assert.That(form.Problem).IsNull();
        const string body = $$$$$"""{"resources":{"repositories":{"self":{"refName":"refs/heads/feature/export-retry","version":"{{{{{Retry}}}}}"}}},"templateParameters":{"environment":"Trial","deployApi":"true","deployWeb":"true","includeDocs":"false"}}""";
        await Assert.That(pipeline.PendingDetails!).StartsWith($"POST {Runs51}\n{body}");
        await Assert.That(pipeline.PendingSubject).IsEqualTo("orders-api · feature/export-retry @ 3f9c2ab · Test");

        // In words, whatever Show technical details says: the title, the commit, who and when, and that it cannot be compared.
        var commit = form.Facts.Single(f => f.StartsWith("Latest commit of ", StringComparison.Ordinal));
        await Assert.That(commit).StartsWith("Latest commit of feature/export-retry: Keep the budget per tenant (3f9c2ab) by Alex Example, 14 Dec ");
        await Assert.That(commit).EndsWith("This commit is what is deployed.");
        await Assert.That(form.Facts).Contains("Whether the branch is older or newer than what runs now cannot be told: a branch has no version.");
        // Where it deploys is decided by the branch's own YAML, not by the mode's environments.
        await Assert.That(form.Facts).Contains("The run uses this branch's own pipeline file: its stages decide where it deploys.");
        await Assert.That(form.Facts[0]).EndsWith("→ feature/export-retry @ 3f9c2ab");
        await Assert.That(pipeline.PendingRequiredName).IsNull();

        // The dry run reads that one branch again first.
        var before = BranchReads(fixtures).Count;
        await CheckAsync(form);
        await Assert.That(form.State).IsEqualTo(DryRunState.Passed);
        await Assert.That(BranchReads(fixtures).Skip(before)).IsEquivalentTo([$"GET {Refs("feature/export-retry")}"]);
        await Assert.That(pipeline.CanConfirm).IsTrue();

        // Another branch asks for another dry run.
        await Assert.That(form.Fill("branch:main")).IsTrue();
        await Assert.That(form.State).IsEqualTo(DryRunState.Changed);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(form.Fill("branch:feature/export-retry")).IsTrue();
        await CheckAsync(form);

        // The send reads it once more, then sends what was checked.
        AnswerCommit(fixtures, Retry);
        before = BranchReads(fixtures).Count;
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(BranchReads(fixtures).Skip(before)).IsEquivalentTo([$"GET {Refs("feature/export-retry")}"]);
        var preview = "{\"previewRun\":true," + body[1..];
        await Assert.That(Sent(fixtures).Select(b => (b.Method, b.Uri, b.Body))).IsEquivalentTo(
            [("POST", Runs51, preview), ("POST", Runs51, preview), ("POST", Runs51, body)], CollectionOrdering.Matching);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(
            "Started orders-api Deploy run 20261214.4 (run 9150): feature/export-retry @ 3f9c2ab to Test.");

        // The page names it by its branch and commit from the answer on.
        var sent = StartedRuns.For(test.Services.Connection.Primary!).Sent.Single();
        await Assert.That(sent.Run.SourceBranch).IsEqualTo("refs/heads/feature/export-retry");
        await Assert.That(sent.Run.Commit).IsEqualTo(Retry);
    }

    [Test]
    public async Task Only_allowed_branches_are_listed_and_a_typed_one_outside_them_says_why()
    {
        using var fixtures = new DefaultFixtures();
        // A branch's name is text from others: one the patterns do not allow never shows, however it was read.
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("filter=heads%2Frelease%2F&", StringComparison.Ordinal)
            ? text.Replace("refs/heads/release/2.7", "refs/heads/hotfix/2.7", StringComparison.Ordinal) : text;
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await TrialAsync(test, page);
        var source = form.Source;

        // Suggested first, then the newest commit first, each with its age and author.
        await Assert.That(source.Matches.Select(m => m.Label)).IsEquivalentTo(
            ["main", "feature/export-retry", "feature/export-csv", "release/2.8", "feature/order-notes"], CollectionOrdering.Matching);
        await Assert.That(source.Matches[0].EndDetail!).StartsWith("latest commit ");
        await Assert.That(source.Matches[0].EndDetail!).EndsWith(", Noor Sample");
        await Assert.That(source.Matches[2].EndDetail!).EndsWith(", Robin Sample");
        await Assert.That(source.Matches[2].EndDetail!).DoesNotContain("latest commit");
        await Assert.That(source.Note).IsEqualTo("This mode allows the branches main, release/* and feature/*.");

        source.Query = "EXP";
        await Assert.That(source.Matches.Select(m => m.Label)).IsEquivalentTo(["feature/export-retry", "feature/export-csv"], CollectionOrdering.Matching);
        source.Query = string.Empty;

        var reads = BranchReads(fixtures).Count;
        foreach (var (typed, warning) in new[]
        {
            ("hotfix/2.7", "The mode Trial does not deploy the branch hotfix/2.7. It allows main, release/* and feature/*."),
            ("Main", "The mode Trial does not deploy the branch Main. It allows main, release/* and feature/*."),
            ("feature/*", "The mode Trial does not deploy the branch feature/*. It allows main, release/* and feature/*."),
            ("feature/Export-retry", "There is no branch feature/Export-retry in orders-api. A branch's name is matched exactly, capitals too."),
            ("refs/tags/v2.8.0", "The mode Trial deploys branches only, and v2.8.0 is given as a version."),
        })
        {
            source.Text = typed;
            await Assert.That(source.Warning).IsEqualTo(warning);
            await Assert.That(form.Problem).IsNotNull();
            await Assert.That(form.Body).IsNull();
            await Assert.That(form.CheckCommand.CanExecute(null)).IsFalse();
            await Assert.That(test.Services.Actions.CanConfirm).IsFalse();
        }

        // The whole list was read, so none of these asked Azure DevOps.
        await Assert.That(BranchReads(fixtures).Count).IsEqualTo(reads);
        source.Text = "refs/heads/main";
        await Assert.That(source.Warning).IsNull();
        await Assert.That(form.ChosenBranch!.Commit).IsEqualTo(Main);
        await CancelAsync(test);
        await Assert.That(Sent(fixtures)).IsEmpty();
    }

    [Test]
    public async Task A_mode_with_both_offers_two_named_groups_and_sends_what_was_picked()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, Mode("any", ["Test"]));
        var form = await TrialAsync(test, page);

        await Assert.That(form.Source.Label).IsEqualTo("Version or branch");
        await Assert.That(form.Source.Matches.Where(m => m.IsHeading && !m.Label.EndsWith("more: type more of the name", StringComparison.Ordinal)).Select(m => m.Label))
            .IsEquivalentTo(["Versions", "Branches"], CollectionOrdering.Matching);
        await Assert.That(form.Source.Matches[0].IsHeading).IsTrue();
        await Assert.That(form.Source.Matches[1].Label).IsEqualTo("v2.8.0");
        await Assert.That(form.Source.Matches.SkipWhile(m => m.Label != "Branches").Skip(1).First().Label).IsEqualTo("main");
        await Assert.That(form.Source.Matches.TakeWhile(m => m.Label != "Branches").Count(m => m.IsOption)).IsEqualTo(DeploySourceField.MaxListedVersions);

        // A version: its tag, no commit, no branch read again, and the older-version rule as ever.
        await Assert.That(form.Fill("version:v2.7.0")).IsTrue();
        await Assert.That(form.Warning!).Contains("v2.7.0 is older than what Test runs now");
        await Assert.That(form.Details).Contains("""{"refName":"refs/tags/v2.7.0"}""");
        var reads = BranchReads(fixtures).Count;
        await CheckAsync(form);
        test.Services.Actions.Confirm();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(BranchReads(fixtures).Skip(reads).Count(r => r.Contains("filter=heads", StringComparison.Ordinal))).IsEqualTo(0);

        form = await TrialAsync(test, page);
        await Assert.That(form.Fill("branch:main")).IsTrue();
        await Assert.That(form.Details).Contains($$"""{"refName":"refs/heads/main","version":"{{Main}}"}""");
        form.Source.Text = "v9.9.9";
        await Assert.That(form.Source.Warning).IsEqualTo(
            "v9.9.9 is not one of the versions. As a branch: The mode Trial does not deploy the branch v9.9.9. It allows main, release/* and feature/*.");
        await CancelAsync(test);
    }

    [Test]
    public async Task A_name_that_is_both_a_version_and_a_branch_must_be_picked_from_the_list()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("filter=heads%2Fv", StringComparison.Ordinal)
            ? $$"""{"value":[{"name":"refs/heads/v2.8.0","objectId":"{{Main}}"}],"count":1}""" : text;
        fixtures.Capture.MapUri = uri => uri.Replace("filter=heads%2Fv&", "filter=heads%2Fmain&", StringComparison.Ordinal);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, Mode("any", ["Test"], ["v*"], defaultBranch: null));
        var form = await TrialAsync(test, page);

        form.Source.Text = "v2.8.0";
        await Assert.That(form.Source.Warning).IsEqualTo("There is both a version and a branch called v2.8.0: pick the one you mean from the list.");
        await Assert.That(form.Body).IsNull();
        form.Source.Text = form.Source.Matches[1].Value;
        await Assert.That(form.Details).Contains("""{"refName":"refs/tags/v2.8.0"}""");
        form.Source.Text = form.Source.Matches[^1].Value;
        await Assert.That(form.Details).Contains($$"""{"refName":"refs/heads/v2.8.0","version":"{{Main}}"}""");
        await CancelAsync(test);
    }

    [Test]
    public async Task A_branch_to_production_always_needs_the_environments_name()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, Mode("branch", ["Test", "Prod"]));
        var pipeline = test.Services.Actions;
        var form = await TrialAsync(test, page);

        await Assert.That(pipeline.PendingConfirmsOnEnter).IsFalse();
        await Assert.That(pipeline.PendingIsDestructive).IsTrue();
        await Assert.That(pipeline.PendingRequiredName).IsEqualTo("Prod");
        await Assert.That(pipeline.PendingWarning!).StartsWith(
            "Prod is production. It runs v2.7.1 (run 9119), which the branch main replaces. Whether that is older or newer cannot be told: a branch has no version.");
        await CheckAsync(form);
        await Assert.That(form.State).IsEqualTo(DryRunState.Passed);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        foreach (var wrong in new[] { "prod", "main", "Test" })
        {
            pipeline.TypedName = wrong;
            await Assert.That(pipeline.CanConfirm).IsFalse();
        }

        pipeline.TypedName = "Prod";
        await Assert.That(pipeline.CanConfirm).IsTrue();
        await CancelAsync(test);

        // Also where nothing is known to run: the rule is the branch's, not what it replaces.
        var other = page.Targets.Lists!.Target("orders-api/Test")!;
        var prod = page.Targets.Lists!.Target("orders-api/Prod")! with { Now = new NoSuccessRead(), History = [] };
        using var alone = new DeployForm(test.Services.Connection.Primary!, other, [other, prod], [], () => null);
        await alone.WhenCheckedAsync();
        await Assert.That(alone.RequiredName).IsEqualTo("Prod");
        await Assert.That(alone.Warning!).StartsWith("Prod is production. What it runs now is not known, so the branch main may be older.");

        // And over the very same commit, which is the one case that is not unknown.
        var same = prod with { Now = new RunsThere(other.Deployments[0] with { RunId = 9300, Label = "main @ 5d1e7a2", Version = null, SourceRef = "refs/heads/main", Commit = Main }) };
        using var again = new DeployForm(test.Services.Connection.Primary!, other, [other, same], [], () => null);
        await again.WhenCheckedAsync();
        await Assert.That(again.RequiredName).IsEqualTo("Prod");
        await Assert.That(again.ConfirmsOnEnter).IsFalse();
        await Assert.That(again.Warning!).StartsWith("Prod is production. It runs this same commit of main already: main @ 5d1e7a2 (run 9300).");
    }

    [Test]
    public async Task A_branch_that_moved_before_the_dry_run_is_checked_at_its_new_commit_and_says_so()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await TrialAsync(test, page);
        MoveMain(fixtures);

        await CheckAsync(form);

        await Assert.That(form.State).IsEqualTo(DryRunState.Passed);
        await Assert.That(form.ChosenBranch!.Commit).IsEqualTo(Moved);
        await Assert.That(form.Facts.Single(f => f.StartsWith("Latest commit of ", StringComparison.Ordinal)))
            .StartsWith("Latest commit of main: Release 2.8: raise the import limit (8a0b1c2) by Robin Sample");
        await Assert.That(form.Facts).Contains("main has moved since this dialog first read it, from 5d1e7a2 to 8a0b1c2.");
        await Assert.That(Sent(fixtures).Single().Body).Contains($"\"version\":\"{Moved}\"");
        test.Services.Actions.Confirm();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(Sent(fixtures)[^1].Body).Contains($"\"version\":\"{Moved}\"");
    }

    [Test]
    [Arguments("moved", "Nothing was sent: main has moved since the dry run, from 5d1e7a2 to 8a0b1c2. Start Deploy again to see the new commit and check it.")]
    [Arguments("gone", "Nothing was sent: there is no branch main any more.")]
    [Arguments("refused", "Nothing was sent: main could not be read again just before the send. ")]
    [Arguments("no answer", "Nothing was sent: main could not be read again just before the send. ")]
    [Arguments("profile", "Nothing was sent: the connection or its profile changed since this dialog opened. Start Deploy again.")]
    public async Task Whatever_changed_between_the_dry_run_and_the_send_sends_nothing(string change, string message)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;
        var form = await TrialAsync(test, page);
        await CheckAsync(form);
        await Assert.That(pipeline.CanConfirm).IsTrue();
        switch (change)
        {
            case "moved":
                MoveMain(fixtures);
                break;
            case "gone":
                fixtures.Capture.EmptyList = uri => uri.Contains("filter=heads", StringComparison.Ordinal);
                break;
            case "refused":
                fixtures.Capture.Status = (_, uri) => uri.Contains("filter=heads", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
                break;
            case "no answer":
                fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("filter=heads", StringComparison.Ordinal);
                break;
            default:
                await Assert.That(test.Services.Connection.ApplyProfile(
                    Mode("branch", ["Test"], ["release/*"], null)(test.Services.Connection.Primary!.Profile), null)).IsTrue();
                break;
        }

        pipeline.Confirm();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(pipeline.LastResult!.Message).StartsWith(message);
        await Assert.That(Sent(fixtures).Single().Body).Contains("previewRun");
        await Assert.That(form.State).IsEqualTo(DryRunState.NotChecked);
        await Assert.That(form.IsReady).IsFalse();
        await Assert.That(StartedRuns.For(test.Services.Connection.Primary!).Sent).IsEmpty();
    }

    [Test]
    public async Task A_branch_the_mode_no_longer_allows_is_not_sent_though_the_dialog_listed_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var allowed = new List<string>(_allowed);
        using var page = await OpenAsync(test, Mode("branch", ["Test"], allowed));
        var form = await TrialAsync(test, page);
        await CheckAsync(form);
        await Assert.That(form.IsReady).IsTrue();

        allowed.Remove("main");

        await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionFailedException>();
        await Assert.That(Sent(fixtures).Single().Body).Contains("previewRun");
        await CancelAsync(test);
    }

    [Test]
    public async Task A_branch_gone_or_unreadable_at_the_check_sends_no_dry_run()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await TrialAsync(test, page);

        fixtures.Capture.Status = (_, uri) => uri.Contains("filter=heads", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        await CheckAsync(form);
        await Assert.That(form.State).IsEqualTo(DryRunState.NotChecked);
        await Assert.That(form.CheckMessage!).StartsWith("Nothing was checked: main could not be read again. ");
        await Assert.That(form.CheckCommand.CanExecute(null)).IsTrue();

        fixtures.Capture.Status = null;
        fixtures.Capture.EmptyList = uri => uri.Contains("filter=heads", StringComparison.Ordinal);
        await CheckAsync(form);
        await Assert.That(form.CheckMessage).IsEqualTo("Nothing was checked: there is no branch main any more.");
        await Assert.That(form.Problem).IsEqualTo("Pick a branch that exists.");
        await Assert.That(form.Source.Matches.Select(m => m.Label)).DoesNotContain("main");
        await Assert.That(Sent(fixtures)).IsEmpty();

        // Another branch clears what was said about the first.
        await Assert.That(form.Fill("branch:release/2.8")).IsTrue();
        await Assert.That(form.CheckMessage).IsNull();
        await CancelAsync(test);
    }

    [Test]
    public async Task A_cut_list_reads_the_typed_branch_alone_once_typing_pauses()
    {
        using var fixtures = new DefaultFixtures();
        // The features' page is full: not all are in it.
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("filter=heads%2Ffeature%2F&", StringComparison.Ordinal) ? FullPage() : text;
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var target = page.Targets.Lists!.Target("orders-api/Test")!;
        using var form = new DeployForm(test.Services.Connection.Primary!, target, [target], [], () => null, time: fixtures.Time);
        await Assert.That(form.Fill("mode:Trial")).IsTrue();
        await UntilAsync(form.Source, () => form.Source.Matches.Count > 0, "the branches");

        await Assert.That(form.Source.Note!).EndsWith("There are more than the list holds: type the whole name of one it does not show.");
        await Assert.That(form.Source.Matches.Count).IsEqualTo(DeploySourceField.MaxListed + 1);
        await Assert.That(form.Source.Matches[^1].Label).IsEqualTo("803 more: type more of the name");
        // Too many to read every commit: only the chosen one's is.
        await Assert.That(BranchReads(fixtures).Count(r => r.Contains("commitsbatch", StringComparison.Ordinal))).IsEqualTo(0);
        fixtures.Time.Advance(DeploySourceField.Pause);
        await form.WhenCheckedAsync();
        await Assert.That(form.ChosenBranch!.Title).IsEqualTo("Round order totals per line");

        var reads = BranchReads(fixtures).Count;
        foreach (var typed in new[] { "feature/e", "feature/exp", "feature/export-r", "feature/export-retry" })
        {
            form.Source.Text = typed;
            fixtures.Time.Advance(DeploySourceField.Pause / 2);
        }

        await Assert.That(form.Problem).IsEqualTo("Reading the latest commit of feature/export-retry…");
        await Assert.That(BranchReads(fixtures).Count).IsEqualTo(reads);
        fixtures.Time.Advance(DeploySourceField.Pause);
        await form.WhenCheckedAsync();
        await Assert.That(form.ChosenBranch!.Commit).IsEqualTo(Retry);

        // One for the branch, one for its commit; none for what was typed on the way.
        await Assert.That(BranchReads(fixtures).Skip(reads)).IsEquivalentTo(
            [$"GET {Refs("feature/export-retry")}", $"POST Sample%20Project/_apis/git/repositories/{Repository}/commitsbatch"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_list_that_cannot_be_read_says_so_and_a_typed_name_is_still_read()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (_, uri) => uri.Contains("filter=heads%2Frelease%2F&", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await Assert.That(form.Fill("mode:Trial")).IsTrue();
        await UntilAsync(form.Source, () => form.Source.Note!.Contains("Could not", StringComparison.Ordinal), "a read that failed");

        await Assert.That(form.Source.Note!).Contains("Could not read the branches of orders-api: ");
        await Assert.That(form.Source.Matches).IsEmpty();
        test.Time.Advance(DeploySourceField.Pause);
        await form.WhenCheckedAsync();
        await Assert.That(form.ChosenBranch!.Commit).IsEqualTo(Main);
        await CancelAsync(test);
    }

    [Test]
    public async Task A_pipeline_whose_repository_is_not_in_azure_repos_deploys_no_branch()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("/_apis/build/definitions/51", StringComparison.Ordinal)
            ? text.Replace("\"TfsGit\"", "\"GitHub\"", StringComparison.Ordinal) : text;
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await TrialAsync(test, page);

        await Assert.That(form.Source.Warning).IsEqualTo(
            "The pipeline builds orders-api, which is not in Azure Repos: the app cannot read its branches, so it deploys none.");
        await Assert.That(form.CheckCommand.CanExecute(null)).IsFalse();
        await Assert.That(BranchReads(fixtures).Count).IsEqualTo(1);
        await CancelAsync(test);
    }

    [Test]
    public async Task A_run_that_builds_another_commit_than_the_one_sent_says_so()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await TrialAsync(test, page);
        await CheckAsync(form);
        AnswerCommit(fixtures, Moved);
        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message)
            .EndsWith("main @ 5d1e7a2 to Test. Azure DevOps says it builds 8a0b1c2, not the commit checked (5d1e7a2): look at the run before anyone approves it.");

        // The page shows the commit that is built, not the one asked for.
        await Assert.That(StartedRuns.For(test.Services.Connection.Primary!).Sent.Single().Run.Commit).IsEqualTo(Moved);
        await Assert.That(page.Targets.Lists!.Target("orders-api/Test")!.Incoming.Single(d => d.RunId == 9150).Label).IsEqualTo("main @ 8a0b1c2");
    }

    [Test]
    public async Task An_answer_that_names_no_commit_says_so()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await TrialAsync(test, page);
        await CheckAsync(form);
        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).EndsWith("main @ 5d1e7a2 to Test. Azure DevOps did not say which commit it builds.");
        await Assert.That(StartedRuns.For(test.Services.Connection.Primary!).Sent.Single().Run.Commit).IsEqualTo(Main);
    }

    [Test]
    public async Task A_version_that_cannot_be_compared_with_what_production_runs_needs_the_environments_name()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var lists = page.Targets.Lists!;
        var testTarget = lists.Target("orders-api/Test")!;
        var prod = lists.Target("orders-api/Prod")!;
        DeployForm OpenOn(TargetDeployments shown, DeployVersion? version = null) => new(
            test.Services.Connection.Primary!, testTarget, [testTarget, shown], [version ?? new DeployVersion("v2.8.0", new VersionNumber(2, 8, 0))], () => null);
        DeployForm Open(Deployment? current) => OpenOn(prod with { Now = RunsNowOf.Known(current) });

        using var versioned = Open(prod.Current);
        await Assert.That(versioned.RequiredName).IsNull();
        await Assert.That(versioned.IsDestructive).IsFalse();

        using var over = Open(prod.Current! with { Label = "feature/export-retry @ 3f9c2ab", Version = null });
        await Assert.That(over.RequiredName).IsEqualTo("Prod");
        await Assert.That(over.IsDestructive).IsTrue();
        await Assert.That(over.ConfirmsOnEnter).IsFalse();
        await Assert.That(over.Warning!).Contains(
            "Prod is production. It runs feature/export-retry @ 3f9c2ab (run 9119), which v2.8.0 replaces. Whether that is older or newer cannot be told: what runs there has no version.");

        // As a rerun and an approval: nothing known to run there, or a run there that could not be read, is not known either.
        using var empty = Open(null);
        await Assert.That(empty.RequiredName).IsEqualTo("Prod");
        await Assert.That(empty.Warning!).Contains("Prod is production. What it runs now is not known, so v2.8.0 may be older.");
        using var unread = OpenOn(prod with { UnknownRuns = [new UnknownRun(9200, "no", IsFinished: true)] });
        await Assert.That(unread.RequiredName).IsEqualTo("Prod");
        await Assert.That(unread.Warning!).Contains("Whether that is older or newer cannot be told: the stages of another run there could not be read.");
        using var unnumbered = OpenOn(prod, new DeployVersion("nightly", null));
        await Assert.That(unnumbered.RequiredName).IsEqualTo("Prod");
        await Assert.That(unnumbered.Warning!).Contains("cannot be told: nightly has no version number the profile's versioning reads.");
    }

    [Test]
    public async Task A_run_whose_stages_could_not_be_read_is_named_and_one_that_may_go_there_is_not_said_to_be_there()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var target = page.Targets.Lists!.Target("orders-api/Test")!;
        DeployForm Open(TargetDeployments shown) => new(test.Services.Connection.Primary!, shown, [shown], [], () => null);
        var some = target.Deployments[0];

        using var unknown = Open(target with { Incoming = [], UnknownRuns = [new UnknownRun(9200, "no")] });
        await Assert.That(unknown.Warning!).Contains("Whether run 9200 deploys Test is not known (its stages could not be read): this run is queued as well.");
        using var two = Open(target with { Incoming = [], UnknownRuns = [new UnknownRun(9200, "no"), new UnknownRun(9201, "no")] });
        await Assert.That(two.Warning!).Contains("Whether runs 9200 and 9201 deploy Test is not known (their stages could not be read): this run is queued as well.");

        // One that has finished is not on its way: what it deployed is what is not known.
        using var finished = Open(target with { Incoming = [], UnknownRuns = [new UnknownRun(9200, "no", IsFinished: true)] });
        await Assert.That(finished.Warning!).Contains("Whether run 9200 deployed Test is not known (its stages could not be read).");
        await Assert.That(finished.Warning!).DoesNotContain("queued as well");
        using var mixed = Open(target with { Incoming = [], UnknownRuns = [new UnknownRun(9200, "no", IsFinished: true), new UnknownRun(9201, "no")] });
        await Assert.That(mixed.Warning!).Contains("Whether run 9201 deploys Test is not known (its stages could not be read): this run is queued as well.");
        await Assert.That(mixed.Warning!).Contains("Whether run 9200 deployed Test is not known (its stages could not be read).");

        var unsure = some with { RunId = 9202, Label = "v2.8.1", State = DeployStageState.Queued, MayGoTo = "Test" };
        using var may = Open(target with { Incoming = [unsure], UnknownRuns = [] });
        await Assert.That(may.Warning!).Contains("v2.8.1 (run 9202) may go to Test: this run is queued as well.");

        // One that is there for sure is named before one that only may come.
        using var both = Open(target with { Incoming = [unsure, unsure with { RunId = 9203, Label = "v2.8.0", MayGoTo = null }], UnknownRuns = [] });
        await Assert.That(both.Warning!).Contains("Test has v2.8.0 queued (run 9203) already: this run is queued as well.");
    }

    [Test]
    public async Task A_profile_applied_while_the_branch_is_read_for_the_send_sends_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var connection = test.Services.Connection.Primary!;
        var target = page.Targets.Lists!.Target("orders-api/Test")!;
        ActiveConnection? now = connection;
        using var form = new DeployForm(connection, target, [target], [], () => null, () => now);
        await Assert.That(form.Fill("mode:Trial")).IsTrue();
        await form.WhenCheckedAsync();
        await CheckAsync(form);
        await Assert.That(form.IsReady).IsTrue();

        // The connection is there when the send starts, and gone when the branch was read.
        fixtures.Capture.MapBody = (uri, text) =>
        {
            now = uri.Contains("filter=heads", StringComparison.Ordinal) ? null : now;
            return text;
        };

        var stopped = await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionNotSentException>();
        await Assert.That(stopped!.Message).IsEqualTo("Nothing was sent: the connection or its profile changed since this dialog opened. Start Deploy again.");
        await Assert.That(now).IsNull();
        await Assert.That(Sent(fixtures).Single().Body).Contains("previewRun");
    }

    [Test]
    [Arguments("Release")]
    [Arguments("Trial")]
    public async Task A_version_is_not_sent_once_the_connection_or_its_profile_changed(string mode)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = mode == "Trial" ? await OpenAsync(test, Mode("any", ["Test"])) : await OpenAsync(test);
        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await Assert.That(form.Fill($"mode:{mode}")).IsTrue();
        await Assert.That(form.Fill("version:v2.8.0")).IsTrue();
        await form.WhenCheckedAsync();
        await CheckAsync(form);
        await Assert.That(form.IsReady).IsTrue();
        await Assert.That(test.Services.Connection.ApplyProfile(
            Mode("branch", ["Test"], ["release/*"], null)(test.Services.Connection.Primary!.Profile), null)).IsTrue();

        var stopped = await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionNotSentException>();

        await Assert.That(stopped!.Message).IsEqualTo("Nothing was sent: the connection or its profile changed since this dialog opened. Start Deploy again.");
        await Assert.That(Sent(fixtures).Single().Body).Contains("previewRun");
        await Assert.That(form.IsReady).IsFalse();
        await CancelAsync(test);
    }

    [Test]
    [Arguments("search-indexer/Test", "deploy", "Deploy")]
    [Arguments("orders-api/Test", "redeploy", "Redeploy")]
    public async Task An_apps_own_pipeline_and_a_redeploy_are_not_sent_either_once_the_profile_changed(string key, string action, string name)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await StartAsync<QueuedRunForm>(test, page, key, action);
        await CheckAsync(form);
        await Assert.That(form.IsReady).IsTrue();
        await Assert.That(test.Services.Connection.ApplyProfile(
            Mode("branch", ["Test"], ["release/*"], null)(test.Services.Connection.Primary!.Profile), null)).IsTrue();

        var stopped = await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionNotSentException>();

        await Assert.That(stopped!.Message).IsEqualTo($"Nothing was sent: the connection or its profile changed since this dialog opened. Start {name} again.");
        await Assert.That(Sent(fixtures).Single().Body).Contains("previewRun");
        await Assert.That(form.IsReady).IsFalse();
        await CancelAsync(test);
    }

    [Test]
    public async Task A_default_branch_with_a_versions_name_starts_as_the_branch()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("filter=heads%2Fv", StringComparison.Ordinal)
            ? $$"""{"value":[{"name":"refs/heads/v2.8.0","objectId":"{{Main}}"}],"count":1}""" : text;
        fixtures.Capture.MapUri = uri => uri.Replace("filter=heads%2Fv&", "filter=heads%2Fmain&", StringComparison.Ordinal);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, Mode("any", ["Test"], ["v*"], defaultBranch: "v2.8.0"));
        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");

        // Before the branches are read, and after.
        await Assert.That(form.Source.Text).IsEqualTo("refs/heads/v2.8.0");
        await Assert.That(form.Source.Version).IsNull();
        await form.WhenCheckedAsync();
        await Assert.That(form.Source.Version).IsNull();
        await Assert.That(form.ChosenBranch!.Name).IsEqualTo("v2.8.0");
        await Assert.That(form.Details).Contains($$"""{"refName":"refs/heads/v2.8.0","version":"{{Main}}"}""");
        await CancelAsync(test);
    }

    [Test]
    [Arguments("/_apis/build/definitions/51", "Could not read which repository the pipeline builds: ")]
    [Arguments("filter=heads%2Frelease%2F&", "Could not read the branches of orders-api: ")]
    public async Task A_failed_read_of_the_branches_can_be_tried_again(string failing, string said)
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (_, uri) => uri.Contains(failing, StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await Assert.That(form.Source.CanReadAgain).IsFalse();
        await Assert.That(form.Fill("mode:Trial")).IsTrue();
        await UntilAsync(form.Source, () => form.Source.CanReadAgain, "a read that failed");
        await Assert.That($"{form.Source.Note} {form.Source.Warning}").Contains(said);
        await Assert.That(form.Source.Matches).IsEmpty();

        // It fails again: still offered.
        form.Source.ReadAgainCommand.Execute(null);
        await UntilAsync(form.Source, () => form.Source.CanReadAgain, "a read that failed");

        fixtures.Capture.Status = null;
        form.Source.ReadAgainCommand.Execute(null);
        await UntilAsync(form.Source, () => form.Source.Matches.Count > 0, "the branches");
        await form.WhenCheckedAsync();

        await Assert.That(form.Source.CanReadAgain).IsFalse();
        await Assert.That(form.Source.ReadAgainCommand.CanExecute(null)).IsFalse();
        await Assert.That(form.Source.Note).IsEqualTo("This mode allows the branches main, release/* and feature/*.");
        await Assert.That(form.ChosenBranch!.Commit).IsEqualTo(Main);
        await Assert.That(form.Problem).IsNull();
        await CancelAsync(test);
    }

    [Test]
    [Arguments("tag", "refs/tags/v2.8.0", true)]
    [Arguments("tag", "refs/heads/main", false)]
    [Arguments("branch", "refs/heads/main", true)]
    [Arguments("branch", "refs/heads/feature/a/b", true)]
    [Arguments("branch", "refs/heads/hotfix/1", false)]
    [Arguments("branch", "refs/tags/v2.8.0", false)]
    [Arguments("branch", "refs/pull/7/merge", false)]
    [Arguments("branch", null, false)]
    [Arguments("any", "refs/tags/v2.8.0", true)]
    [Arguments("any", "refs/heads/release/2.8", true)]
    [Arguments("any", "refs/heads/Main", false)]
    [Arguments("refs/heads/main", "refs/heads/main", true)]
    [Arguments("refs/heads/main", "refs/heads/feature/a", false)]
    public async Task What_a_run_of_a_mode_can_be_queued_from(string mode, string? sourceBranch, bool expected) =>
        await Assert.That(DeploymentRules.DeploysFrom(new DeployMode("Trial", mode, Branches: _allowed), sourceBranch)).IsEqualTo(expected);

    private static string FullPage() =>
        "{\"value\":["
        + string.Join(",", Enumerable.Range(0, 1000).Select(i =>
            $"{{\"name\":\"refs/heads/feature/n{i.ToString("0000", CultureInfo.InvariantCulture)}\",\"objectId\":\"{i.ToString("x40", CultureInfo.InvariantCulture)}\"}}"))
        + "],\"count\":1000}";

    private static string Refs(string prefix) =>
        $"Sample%20Project/_apis/git/repositories/{Repository}/refs?filter=heads%2F{Uri.EscapeDataString(prefix)}&$top=1000&api-version=7.1";

    // The reads only a deploy from a branch sends: the pipeline's definition, and the repository by its id.
    private static List<string> BranchReads(DefaultFixtures fixtures) =>
        [.. fixtures.Capture.Sent
            .Select(r => (r.Method, Path: r.Uri.Replace("https://dev.azure.com/fabrikam-sample/", string.Empty, StringComparison.Ordinal)))
            .Where(r => r.Path.Contains("/_apis/build/definitions/51?", StringComparison.Ordinal) || r.Path.Contains(Repository, StringComparison.Ordinal))
            .Select(r => $"{r.Method} {(r.Path.Contains("/refs?", StringComparison.Ordinal) ? r.Path : r.Path.Split('?')[0])}")];

    // The run started says it builds this commit.
    private static void AnswerCommit(DefaultFixtures fixtures, string commit) =>
        fixtures.Capture.MapBody = (uri, text) => uri == Runs51
            ? $$$$$"""{"id":9150,"name":"20261214.4","state":"inProgress","pipeline":{"id":51,"name":"orders-api Deploy"},"resources":{"repositories":{"self":{"version":"{{{{{commit}}}}}"}}}}""" : text;

    // main's one ref answers another branch's commit from now on.
    internal static void MoveMain(DefaultFixtures fixtures) =>
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("filter=heads%2Fmain&", StringComparison.Ordinal)
            ? text.Replace(Main, Moved, StringComparison.Ordinal) : text;

    internal static Func<ConnectionProfile, ConnectionProfile> Mode(
        string from,
        string[] environments,
        IReadOnlyList<string>? branches = null,
        string? defaultBranch = "main") => profile => profile with
        {
            Deployments = profile.Deployments! with
            {
                Deploy = profile.Deployments.Deploy! with
                {
                    Modes = [new DeployMode("Trial", from, new Dictionary<string, string> { ["environment"] = "Trial" }, environments, null, branches ?? _allowed, defaultBranch)],
                },
            },
        };

    internal static async Task<DeploymentsViewModel> OpenAsync(TestServices test, Func<ConnectionProfile, ConnectionProfile> profile)
    {
        test.Services.Connection.LoadSaved();
        test.Services.Connection.ApplyProfile(profile(test.Services.Connection.Primary!.Profile), null);
        var page = new DeploymentsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }

    private static Task<DeploymentsViewModel> OpenAsync(TestServices test) => DeploymentActionsTests.OpenAsync(test);

    internal static async Task<DeployForm> TrialAsync(TestServices test, DeploymentsViewModel page)
    {
        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await Assert.That(form.Fill("mode:Trial")).IsTrue();
        await form.WhenCheckedAsync();
        return form;
    }

    private static async Task CancelAsync(TestServices test)
    {
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;
    }

    // The field's list alone: its WhenLoadedAsync also waits for the chosen branch's own read, which waits for the test's clock.
    private static async Task UntilAsync(DeploySourceField source, Func<bool> done, string what)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Look(object? sender, EventArgs e)
        {
            if (done())
            {
                changed.TrySetResult();
            }
        }

        source.PropertyChanged += Look;
        Look(null, EventArgs.Empty);
        try
        {
            await changed.Task.WaitAsync(TimeSpan.FromMinutes(1));
        }
        catch (TimeoutException)
        {
            Assert.Fail($"The field never showed {what}.");
        }
        finally
        {
            source.PropertyChanged -= Look;
        }
    }
}
