using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

public class MergeStrategyRulesTests
{
    private static readonly MergeStrategyPolicy _squashOnly = new(true, false, false, false);

    [Test]
    public async Task The_pull_requests_own_strategy_is_kept_over_the_default_and_a_policy_that_allows_it()
    {
        var rebaseOrSquash = new MergeStrategyPolicy(true, false, true, false);

        await Assert.That(MergeStrategyRules.Choose(PullRequestMergeStrategy.Rebase, null, PullRequestMergeStrategy.NoFastForward))
            .IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Rebase, MergeStrategySource.PullRequest));
        await Assert.That(MergeStrategyRules.Choose(PullRequestMergeStrategy.Rebase, rebaseOrSquash, PullRequestMergeStrategy.NoFastForward))
            .IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Rebase, MergeStrategySource.PullRequest));
    }

    [Test]
    public async Task The_pull_requests_own_strategy_gives_way_to_a_policy_that_forbids_it()
    {
        var choice = MergeStrategyRules.Choose(PullRequestMergeStrategy.Rebase, _squashOnly, PullRequestMergeStrategy.NoFastForward);

        await Assert.That(choice).IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Squash, MergeStrategySource.BranchPolicy));
    }

    [Test]
    public async Task A_policy_that_allows_nothing_keeps_the_pull_requests_own_strategy()
    {
        var choice = MergeStrategyRules.Choose(PullRequestMergeStrategy.NoFastForward, new MergeStrategyPolicy(false, false, false, false), null);

        await Assert.That(choice).IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.NoFastForward, MergeStrategySource.PullRequest));
    }

    [Test]
    public async Task Without_its_own_the_policy_decides_and_squash_wins_when_allowed()
    {
        var everything = new MergeStrategyPolicy(true, true, true, true);

        await Assert.That(MergeStrategyRules.Choose(null, _squashOnly, PullRequestMergeStrategy.NoFastForward))
            .IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Squash, MergeStrategySource.BranchPolicy));
        await Assert.That(MergeStrategyRules.Choose(PullRequestMergeStrategy.Unknown, everything, PullRequestMergeStrategy.Rebase))
            .IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Squash, MergeStrategySource.BranchPolicy));
    }

    [Test]
    [Arguments(false, true, true, true, PullRequestMergeStrategy.Rebase)]
    [Arguments(false, true, false, true, PullRequestMergeStrategy.RebaseMerge)]
    [Arguments(false, true, false, false, PullRequestMergeStrategy.NoFastForward)]
    public async Task A_policy_that_disallows_squash_gives_the_first_allowed_of_rebase_rebase_merge_no_fast_forward(
        bool squash, bool noFastForward, bool rebase, bool rebaseMerge, PullRequestMergeStrategy expected)
    {
        var choice = MergeStrategyRules.Choose(null, new MergeStrategyPolicy(squash, noFastForward, rebase, rebaseMerge), PullRequestMergeStrategy.Squash);

        await Assert.That(choice).IsEqualTo(new MergeStrategyChoice(expected, MergeStrategySource.BranchPolicy));
    }

    [Test]
    public async Task Without_a_policy_the_connections_default_and_else_squash()
    {
        await Assert.That(MergeStrategyRules.Choose(null, null, PullRequestMergeStrategy.RebaseMerge))
            .IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.RebaseMerge, MergeStrategySource.ConnectionDefault));
        await Assert.That(MergeStrategyRules.Choose(null, null, null))
            .IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Squash, MergeStrategySource.ConnectionDefault));
        await Assert.That(MergeStrategyRules.Choose(null, new MergeStrategyPolicy(false, false, false, false), PullRequestMergeStrategy.Unknown))
            .IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Squash, MergeStrategySource.ConnectionDefault));
    }

    [Test]
    public async Task The_policy_is_read_from_the_evaluations()
    {
        var evaluations = new[]
        {
            Dto.Policy(PolicyTypes.Build, PolicyEvaluationStatus.Approved, "sample CI"),
            Dto.MergePolicy(Dto.Allow(squash: true, rebase: true)),
        };

        await Assert.That(MergeStrategyRules.FindPolicy(evaluations)).IsEqualTo(new MergeStrategyPolicy(true, false, true, false));
        await Assert.That(MergeStrategyRules.FindPolicy([Dto.Policy(PolicyTypes.Build, PolicyEvaluationStatus.Approved)])).IsNull();
    }

    [Test]
    public async Task A_disabled_or_not_applicable_policy_does_not_count()
    {
        await Assert.That(MergeStrategyRules.FindPolicy([Dto.MergePolicy(Dto.Allow(rebase: true), enabled: false)])).IsNull();
        await Assert.That(MergeStrategyRules.FindPolicy([Dto.MergePolicy(Dto.Allow(rebase: true), status: PolicyEvaluationStatus.NotApplicable)])).IsNull();
    }

    [Test]
    public async Task An_old_squash_only_policy_and_two_policies_together()
    {
        var legacy = Dto.MergePolicy(new PolicySettings(null, null, null, UseSquashMerge: true));
        var both = new[] { Dto.MergePolicy(Dto.Allow(squash: true, rebase: true)), Dto.MergePolicy(Dto.Allow(rebase: true, noFastForward: true)) };

        await Assert.That(MergeStrategyRules.FindPolicy([legacy])).IsEqualTo(new MergeStrategyPolicy(true, false, false, false));
        await Assert.That(MergeStrategyRules.FindPolicy(both)).IsEqualTo(new MergeStrategyPolicy(false, false, true, false));
    }

    [Test]
    public async Task The_merge_strategy_policy_is_not_a_check()
    {
        var checks = PullRequestRules.Checks([Dto.MergePolicy(Dto.Allow(squash: true), status: PolicyEvaluationStatus.Rejected)], [], null);

        await Assert.That(checks).IsEmpty();
    }

    [Test]
    [Arguments(PullRequestMergeStrategy.Squash, "Squash commit")]
    [Arguments(PullRequestMergeStrategy.NoFastForward, "Merge (no fast-forward)")]
    [Arguments(PullRequestMergeStrategy.Rebase, "Rebase and fast-forward")]
    [Arguments(PullRequestMergeStrategy.RebaseMerge, "Semi-linear merge")]
    public async Task Each_strategy_has_its_name_in_words(PullRequestMergeStrategy strategy, string expected)
    {
        await Assert.That(MergeStrategyRules.Describe(strategy)).IsEqualTo(expected);
    }
}
