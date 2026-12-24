using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

public class MergeStrategyRulesTests
{
    private static readonly MergeStrategyPolicy _squashOnly = new(true, false, false, false);
    private static readonly MergeStrategyPolicy _nothing = new(false, false, false, false);

    [Test]
    public async Task The_pull_requests_own_strategy_is_kept_over_the_default_and_a_policy_that_allows_it()
    {
        var rebaseOrSquash = new MergeStrategyPolicy(true, false, true, false);

        await Assert.That(MergeStrategyRules.Decided(PullRequestMergeStrategy.Rebase, null, PullRequestMergeStrategy.NoFastForward))
            .IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Rebase, MergeStrategySource.PullRequest));
        await Assert.That(MergeStrategyRules.Decided(PullRequestMergeStrategy.Rebase, rebaseOrSquash, PullRequestMergeStrategy.NoFastForward))
            .IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Rebase, MergeStrategySource.PullRequest));
    }

    [Test]
    public async Task The_pull_requests_own_strategy_gives_way_to_a_policy_that_forbids_it()
    {
        var choice = MergeStrategyRules.Decided(PullRequestMergeStrategy.Rebase, _squashOnly, PullRequestMergeStrategy.NoFastForward);

        await Assert.That(choice).IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Squash, MergeStrategySource.BranchPolicy));
    }

    [Test]
    public async Task A_policy_that_allows_nothing_keeps_the_pull_requests_own_strategy()
    {
        var choice = MergeStrategyRules.Decided(PullRequestMergeStrategy.NoFastForward, _nothing, null);

        await Assert.That(choice).IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.NoFastForward, MergeStrategySource.PullRequest));
    }

    [Test]
    [Arguments(true, false, false, false, PullRequestMergeStrategy.Squash)]
    [Arguments(false, true, false, false, PullRequestMergeStrategy.NoFastForward)]
    [Arguments(false, false, true, false, PullRequestMergeStrategy.Rebase)]
    [Arguments(false, false, false, true, PullRequestMergeStrategy.RebaseMerge)]
    public async Task A_policy_that_allows_exactly_one_decides(
        bool squash, bool noFastForward, bool rebase, bool rebaseMerge, PullRequestMergeStrategy expected)
    {
        var policy = new MergeStrategyPolicy(squash, noFastForward, rebase, rebaseMerge);

        await Assert.That(MergeStrategyRules.Decided(null, policy, null)).IsEqualTo(new MergeStrategyChoice(expected, MergeStrategySource.BranchPolicy));
        await Assert.That(MergeStrategyRules.Decided(PullRequestMergeStrategy.Unknown, policy, PullRequestMergeStrategy.Unknown))
            .IsEqualTo(new MergeStrategyChoice(expected, MergeStrategySource.BranchPolicy));
    }

    [Test]
    public async Task The_profiles_default_decides_without_a_policy_and_among_several_when_it_is_one_of_them()
    {
        var expected = new MergeStrategyChoice(PullRequestMergeStrategy.RebaseMerge, MergeStrategySource.ProfileDefault);

        await Assert.That(MergeStrategyRules.Decided(null, null, PullRequestMergeStrategy.RebaseMerge)).IsEqualTo(expected);
        await Assert.That(MergeStrategyRules.Decided(null, new MergeStrategyPolicy(true, false, false, true), PullRequestMergeStrategy.RebaseMerge)).IsEqualTo(expected);
        await Assert.That(MergeStrategyRules.Decided(null, _nothing, PullRequestMergeStrategy.RebaseMerge)).IsEqualTo(expected);
    }

    [Test]
    public async Task Nothing_is_decided_when_nobody_said_it()
    {
        var squashOrRebase = new MergeStrategyPolicy(true, false, true, false);

        await Assert.That(MergeStrategyRules.Decided(null, null, null)).IsNull();
        await Assert.That(MergeStrategyRules.Decided(PullRequestMergeStrategy.Unknown, null, PullRequestMergeStrategy.Unknown)).IsNull();
        await Assert.That(MergeStrategyRules.Decided(null, _nothing, null)).IsNull();
        await Assert.That(MergeStrategyRules.Decided(null, squashOrRebase, null)).IsNull();
        // One the policy forbids, the pull request's own or the profile's, does not decide between the others.
        await Assert.That(MergeStrategyRules.Decided(PullRequestMergeStrategy.NoFastForward, squashOrRebase, PullRequestMergeStrategy.RebaseMerge)).IsNull();
    }

    [Test]
    public async Task What_can_be_chosen_is_what_the_policy_allows_else_all_four()
    {
        PullRequestMergeStrategy[] all =
            [PullRequestMergeStrategy.NoFastForward, PullRequestMergeStrategy.Squash, PullRequestMergeStrategy.Rebase, PullRequestMergeStrategy.RebaseMerge];

        await Assert.That(MergeStrategyRules.Allowed(null)).IsEquivalentTo(all, CollectionOrdering.Matching);
        await Assert.That(MergeStrategyRules.Allowed(_nothing)).IsEquivalentTo(all, CollectionOrdering.Matching);
        await Assert.That(MergeStrategyRules.Allowed(new MergeStrategyPolicy(true, false, true, false)))
            .IsEquivalentTo([PullRequestMergeStrategy.Squash, PullRequestMergeStrategy.Rebase], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Why_it_is_asked_names_what_does_not_decide()
    {
        var squashOrRebase = new MergeStrategyPolicy(true, false, true, false);

        await Assert.That(MergeStrategyRules.WhyAsked(null, null, null, "main"))
            .IsEqualTo("Neither the pull request, a policy on main nor a team profile says how to merge it.");
        await Assert.That(MergeStrategyRules.WhyAsked(null, squashOrRebase, null, "main"))
            .IsEqualTo("The merge strategy policy on main allows these. Neither the pull request nor a team profile says which.");
        await Assert.That(MergeStrategyRules.WhyAsked(PullRequestMergeStrategy.NoFastForward, squashOrRebase, null, "main"))
            .IsEqualTo("The merge strategy policy on main allows these. The pull request's own, Merge (no fast-forward), is not one of them.");
        await Assert.That(MergeStrategyRules.WhyAsked(null, squashOrRebase, PullRequestMergeStrategy.RebaseMerge, "main"))
            .IsEqualTo("The merge strategy policy on main allows these. The team profile's default, Semi-linear merge, is not one of them.");
        await Assert.That(MergeStrategyRules.WhyAsked(null, _nothing, null, "main"))
            .IsEqualTo("The merge strategy policies on main allow no strategy in common, so it may not complete with any of these.");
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
    public async Task An_optional_policy_narrows_the_required_ones_and_never_empties_them()
    {
        var required = Dto.MergePolicy(Dto.Allow(squash: true, rebase: true));
        PolicyEvaluationRecord Optional(PolicySettings settings) => Dto.MergePolicy(settings, blocking: false);
        var onlyNoFastForward = Optional(Dto.Allow(noFastForward: true));
        var onlySquash = Optional(Dto.Allow(squash: true));
        var onlyRebase = Optional(Dto.Allow(rebase: true));
        var both = new MergeStrategyPolicy(true, false, true, false);

        await Assert.That(MergeStrategyRules.FindPolicy([required, onlyNoFastForward])).IsEqualTo(both);
        await Assert.That(MergeStrategyRules.FindPolicy([onlyNoFastForward, required])).IsEqualTo(both);
        await Assert.That(MergeStrategyRules.FindPolicy([onlyNoFastForward, required, onlySquash])).IsEqualTo(_squashOnly);
        // Two that cannot both be met: the order they come in does not choose one.
        await Assert.That(MergeStrategyRules.FindPolicy([onlySquash, required, onlyRebase])).IsEqualTo(both);
        await Assert.That(MergeStrategyRules.FindPolicy([onlySquash, onlyRebase])).IsNull();
        await Assert.That(MergeStrategyRules.FindPolicy([onlySquash])).IsEqualTo(_squashOnly);
        // One that does not say whether it blocks counts as required.
        await Assert.That(MergeStrategyRules.FindPolicy([required, Dto.MergePolicy(Dto.Allow(noFastForward: true), blocking: null)])).IsEqualTo(_nothing);
    }

    [Test]
    public async Task The_older_squash_field_is_the_pull_requests_own_only_without_a_strategy_and_a_policy()
    {
        var older = new CompletionSettings(null, null, null) { SquashMerge = true };
        var squashOrRebase = new MergeStrategyPolicy(true, false, true, false);

        await Assert.That(MergeStrategyRules.Own(older, null)).IsEqualTo(PullRequestMergeStrategy.Squash);
        await Assert.That(MergeStrategyRules.Own(older, squashOrRebase)).IsNull();
        await Assert.That(MergeStrategyRules.Own(older with { MergeStrategy = PullRequestMergeStrategy.Rebase }, null)).IsEqualTo(PullRequestMergeStrategy.Rebase);
        await Assert.That(MergeStrategyRules.Own(older with { SquashMerge = false }, null)).IsNull();
        await Assert.That(MergeStrategyRules.Own(null, null)).IsNull();
        await Assert.That(SetAutoComplete.Strategy(Snapshot.Sample(mine: true) with { Completion = older }, PullRequestMergeStrategy.Rebase))
            .IsEqualTo(new MergeStrategyChoice(PullRequestMergeStrategy.Squash, MergeStrategySource.PullRequest));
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
