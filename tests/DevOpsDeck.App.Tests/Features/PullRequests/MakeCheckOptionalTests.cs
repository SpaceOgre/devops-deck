using System.Text.Json;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

[TestExecutor<DedicatedThreadExecutor>]
public sealed class MakeCheckOptionalTests
{
    [Test]
    public async Task The_check_row_confirms_and_sends_one_pr_patch_with_the_existing_completion_preferences()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test);
        var detail = panel.Detail;
        var actions = test.Services.Actions;
        var workItems = detail.Checks.Entries.Single(c => c.Row.Name == "Work item linking");
        await Assert.That(workItems.Metadata).IsEqualTo("Failed · Auto-complete is waiting");
        await Assert.That(detail.Checks.Entries.Where(c => c.CanMakeOptional).Select(c => c.Row.Name))
            .IsEquivalentTo(["Work item linking", "API contract review"]);
        await Assert.That(detail.Checks.Entries.Single(c => c.Row.Name == "orders-api CI").Row.IsBlocking).IsTrue();

        var running = detail.Checks.MakeOptionalEntryCommand.ExecuteAsync(workItems);
        var confirmation = await actions.WhenConfirmingAsync();
        await Assert.That(confirmation.Title).IsEqualTo("Make Work item linking optional on !4826?");
        await Assert.That(confirmation.Consequence).Contains("can complete immediately");
        await Assert.That(fixtures.Bodies).IsEmpty();

        actions.Confirm();
        await running;
        var write = fixtures.Bodies.Single();
        await Assert.That(write.Method).IsEqualTo("PATCH");
        await Assert.That(write.Uri).Contains("/pullRequests/4826?api-version=7.1");
        using var body = JsonDocument.Parse(write.Body);
        var root = body.RootElement.EnumerateObject().Single();
        await Assert.That(root.Name).IsEqualTo("completionOptions");
        var options = root.Value;
        await Assert.That(options.GetProperty("autoCompleteIgnoreConfigIds").EnumerateArray().Select(e => e.GetInt32())).IsEquivalentTo([33, 31]);
        await Assert.That(options.GetProperty("mergeStrategy").GetString()).IsEqualTo("squash");
        await Assert.That(options.GetProperty("mergeCommitMessage").GetString()).IsEqualTo("Validate payment currency codes");
        await Assert.That(options.GetProperty("deleteSourceBranch").GetBoolean()).IsFalse();
        await Assert.That(options.GetProperty("transitionWorkItems").GetBoolean()).IsTrue();
        await Assert.That(options.TryGetProperty("bypassPolicy", out _)).IsFalse();
        await Assert.That(await actions.LastRun).IsEqualTo(ActionOutcome.Sent);
    }

    [Test]
    public async Task Changed_server_preferences_after_confirmation_opens_prevent_the_patch()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test);
        var detail = panel.Detail;
        var actions = test.Services.Actions;
        var entry = detail.Checks.Entries.Single(c => c.Row.Name == "API contract review");
        await Assert.That(entry.CanMakeOptional).IsTrue();

        var running = detail.Checks.MakeOptionalEntryCommand.ExecuteAsync(entry);
        await actions.WhenConfirmingAsync();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/_apis/git/pullrequests/4826?", StringComparison.Ordinal)
            ? body.Replace("[33]", "[31, 33]", StringComparison.Ordinal) : body;
        actions.Confirm();
        await running;

        await Assert.That(await actions.LastRun).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task An_optional_comment_resolution_policy_can_be_changed_from_checks_without_changing_the_comment_count()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("/policy/evaluations?", StringComparison.Ordinal) || !uri.Contains("4826", StringComparison.Ordinal))
            {
                return body;
            }

            var json = JsonNode.Parse(body)!;
            var policy = json["value"]!.AsArray().Single(e => (int)e!["configuration"]!["id"]! == 3)!;
            policy["configuration"]!["isBlocking"] = false;
            return json.ToJsonString();
        };
        using var panel = await SelectAsync(fixtures, test);
        var detail = panel.Detail;
        var actions = test.Services.Actions;
        var comments = detail.Checks.Entries.Single(c => c.Row.Name == "Comment requirements");
        await Assert.That(comments.CanMakeOptional).IsTrue();
        await Assert.That(detail.Selected!.Snapshot!.UnresolvedComments).IsEqualTo(3);
        await Assert.That(detail.Selected.ChecksSummaryText).Contains("1 optional check failed");

        var running = detail.Checks.MakeOptionalEntryCommand.ExecuteAsync(comments);
        var confirmation = await actions.WhenConfirmingAsync();
        await Assert.That(confirmation.Title).IsEqualTo("Make Comment requirements optional on !4826?");
        actions.Confirm();
        await running;

        await Assert.That(await actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        using var body = JsonDocument.Parse(fixtures.Bodies.Single().Body);
        await Assert.That(body.RootElement.GetProperty("completionOptions").GetProperty("autoCompleteIgnoreConfigIds")
            .EnumerateArray().Select(e => e.GetInt32())).IsEquivalentTo([33, 3]);
    }

    [Test]
    public async Task Policies_shown_elsewhere_surface_once_only_while_auto_complete_waits_and_stay_out_of_check_summaries()
    {
        var types = new[] { PolicyTypes.CommentRequirements, PolicyTypes.MinimumReviewers, PolicyTypes.RequiredReviewers,
            PolicyTypes.MergeStrategy, PolicyTypes.Status };
        var evaluations = types.Select((type, i) => new PolicyEvaluationRecord(
            Guid.NewGuid(), PolicyEvaluationStatus.Rejected,
            new PolicyConfiguration(i + 1, false, true, new(type, "Policy"),
                new PolicySettings(null, "release-train", "position", MinimumApproverCount: 2)))).ToArray();
        var post = new GitPullRequestStatus(1, GitStatusState.Failed, null, new("release-train", "position"), null, null);
        var checks = PullRequestRules.Checks(evaluations, [post], "release-train/position", includeAutoCompleteOnlyChecks: true);
        var pr = Snapshot.Sample(mine: true) with
        {
            IsConfirmedActive = true,
            AutoCompleteSetById = Guid.NewGuid().ToString(),
            Completion = new(null, false, false) { AutoCompleteIgnoreConfigIds = [] },
            Checks = [],
            AutoCompleteOnlyChecks = checks,
        };
        var shown = PullRequestPresenter.Checks(pr);
        await Assert.That(shown.Select(c => c.OptionalPolicyConfigurationId!.Value)).IsEquivalentTo([1, 2, 3, 4, 5]);
        await Assert.That(shown.All(c => MakeCheckOptional.CanRun(new(pr, c)))).IsTrue();
        await Assert.That(PullRequestPresenter.ChecksSummaryLine(shown, null, true)).IsNull();
        await Assert.That(PullRequestRules.ChecksSummary(checks)).IsEqualTo(CheckState.None);
        await Assert.That(PullRequestRules.OptionalFailed(checks)).IsEmpty();

        var ignored = pr with { Completion = pr.Completion! with { AutoCompleteIgnoreConfigIds = [1, 2, 3, 4, 5] } };
        await Assert.That(PullRequestPresenter.Checks(ignored)).IsEmpty();
        await Assert.That(PullRequestPresenter.Checks(pr with { AutoCompleteSetById = null })).IsEmpty();
        await Assert.That(PullRequestPresenter.Checks(pr, showAutoCompleteOnlyChecks: false)).IsEmpty();

        foreach (var blocks in new bool?[] { true, null })
        {
            var updated = evaluations.Select(e => e with { Configuration = e.Configuration! with { IsBlocking = blocks } }).ToArray();
            await Assert.That(PullRequestRules.Checks(updated, [post], "release-train/position", includeAutoCompleteOnlyChecks: true)).IsEmpty();
        }

        var inapplicable = evaluations.Select(e => e with { Status = PolicyEvaluationStatus.NotApplicable }).ToArray();
        await Assert.That(PullRequestRules.Checks(inapplicable, [post], "release-train/position", includeAutoCompleteOnlyChecks: true)).IsEmpty();
    }

    [Test]
    public async Task Eligibility_requires_an_explicit_optional_configuration_and_known_ignore_ids()
    {
        var pr = Snapshot.Sample(mine: true) with
        {
            IsConfirmedActive = true,
            AutoCompleteSetById = Guid.NewGuid().ToString(),
            Completion = new(null, false, false) { AutoCompleteIgnoreConfigIds = [] },
        };
        var configuration = new PolicyConfiguration(17, false, true, null, null);
        var evaluation = new PolicyEvaluationRecord(Guid.NewGuid(), PolicyEvaluationStatus.Rejected, configuration, null, null);
        var valid = PullRequestRules.Checks([evaluation], [], null).Single();
        var posted = new GitPullRequestStatus(1, GitStatusState.Failed, null, new("service", "scan"), null, null);
        var checks = PullRequestRules.Checks(
            [
                evaluation with { Configuration = configuration with { IsBlocking = null } },
                evaluation with { Configuration = configuration with { IsBlocking = true } },
                evaluation with { Configuration = configuration with { IsEnabled = false } },
                evaluation with { Status = PolicyEvaluationStatus.NotApplicable },
                evaluation with { Status = PolicyEvaluationStatus.Unknown },
            ],
            [posted], null);

        var rejected = PullRequestPresenter.Checks(pr with { Checks = checks });
        await Assert.That(rejected.Any(c => MakeCheckOptional.CanRun(new(pr, c)))).IsFalse();
        await Assert.That(rejected.Count).IsEqualTo(4);
        var row = PullRequestPresenter.Checks(pr with { Checks = [valid] }).Single();
        await Assert.That(MakeCheckOptional.CanRun(new(pr, row))).IsTrue();
        var unknown = pr with { Completion = pr.Completion! with { AutoCompleteIgnoreConfigIds = null } };
        await Assert.That(MakeCheckOptional.CanRun(new(unknown, row))).IsFalse();
        var ignored = pr with { Completion = pr.Completion! with { AutoCompleteIgnoreConfigIds = [17] } };
        await Assert.That(MakeCheckOptional.CanRun(new(ignored, row))).IsFalse();
        await Assert.That(SetAutoComplete.Options(ignored, PullRequestMergeStrategy.Squash, AutoCompleteDefaults.Default).AutoCompleteIgnoreConfigIds!)
            .IsEquivalentTo([17]);
    }

    private static async Task<PullRequestPanel> SelectAsync(DefaultFixtures fixtures, TestServices test)
    {
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.NeedsMyReview.Single(r => r.Id == 4826);
        await panel.Detail.AllLoaded;
        return panel;
    }
}
