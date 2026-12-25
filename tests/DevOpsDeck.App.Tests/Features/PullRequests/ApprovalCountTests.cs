using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>Whether my approval counts: from the policies of the pull request alone, and never assumed.</summary>
public sealed class ApprovalCountTests
{
    private static readonly Guid _me = new("5a3c1e00-0000-4000-8000-000000000001");
    private static readonly VotePolicy _counts = new(VotePolicyKind.Minimum, 2, CreatorCounts: true, BlocksLastPusher: false, EveryPush: false, IsMet: false);
    private static readonly VotePolicy _refuses = _counts with { CreatorCounts = false };
    private static readonly Pushes _unread = new Pushes.NotRead();

    [Test]
    public async Task Two_repositories_with_opposite_policies_each_say_their_own()
    {
        await Assert.That(Mine(_counts)).IsEqualTo(new ApprovalCount.Counts(2));
        await Assert.That(Mine(_refuses)).IsEqualTo(No(VotePolicyKind.Minimum, WhyNotCounted.Creator));
        await Assert.That(ApprovalCountRules.Of([_refuses], createdByMe: false, _unread)).IsEqualTo(new ApprovalCount.Counts(2));
        await Assert.That(Words(_counts)).IsEqualTo(("shows on the pull request, and counts toward the 2 approvals that main needs.", null));
        await Assert.That(Words(_refuses)).IsEqualTo(("shows on the pull request.", "It will not count on main"));
    }

    [Test]
    public async Task No_policy_unread_ones_and_a_setting_that_is_left_out_are_told_apart()
    {
        await Assert.That(Mine()).IsEqualTo(new ApprovalCount.NoPolicy());
        await Assert.That(ApprovalCountRules.Of(null, createdByMe: true, _unread)).IsEqualTo(new ApprovalCount.NotRead());
        await Assert.That(Mine(_counts with { CreatorCounts = null })).IsEqualTo(new ApprovalCount.NotKnown());
        await Assert.That(Mine(_counts, _counts with { Kind = VotePolicyKind.Included, CreatorCounts = null })).IsEqualTo(new ApprovalCount.NotKnown());
        await Assert.That(Words()).IsEqualTo(("shows on the pull request.", null));
        await Assert.That(Words(_counts with { CreatorCounts = null })).IsEqualTo(("shows on the pull request.", null));
        await Assert.That(VoteRules.Note(Snapshot.Sample(mine: true), new ApprovalCount.NotRead())!.Title).IsEqualTo("Not known whether it counts");
        await Assert.That(Mine(_counts, _counts with { Needed = null })).IsEqualTo(new ApprovalCount.Counts(null));
        await Assert.That(Mine(_counts, _refuses)).IsEqualTo(No(VotePolicyKind.Minimum, WhyNotCounted.Creator));
    }

    /// <summary>Each policy's setting is about itself: the one that does not count it is named.</summary>
    [Test]
    public async Task Both_kinds_that_disagree_name_the_one_that_says_no()
    {
        var included = _counts with { Kind = VotePolicyKind.Included, AsksMe = true };
        await Assert.That(Mine(_counts, included with { CreatorCounts = false })).IsEqualTo(No(VotePolicyKind.Included, WhyNotCounted.Creator, OtherPolicy.CountsIt));
        await Assert.That(Mine(_refuses, included)).IsEqualTo(No(VotePolicyKind.Minimum, WhyNotCounted.Creator, OtherPolicy.CountsIt));
        await Assert.That(Mine(_refuses, included with { AsksMe = null })).IsEqualTo(No(VotePolicyKind.Minimum, WhyNotCounted.Creator));
        await Assert.That(Mine(_refuses, included with { CreatorCounts = false })).IsEqualTo(No(VotePolicyKind.Minimum, WhyNotCounted.Creator, OtherPolicy.DoesNotCountIt));
        await Assert.That(Mine(_counts with { CreatorCounts = null }, included with { CreatorCounts = false })).IsEqualTo(No(VotePolicyKind.Included, WhyNotCounted.Creator));
        await Assert.That(Words(_counts, included with { CreatorCounts = false }).Note).IsEqualTo("It will not count for the added reviewers");

        // Somebody else's: the setting is about its creator, who is not me.
        await Assert.That(ApprovalCountRules.Of([_counts, included with { CreatorCounts = false }], createdByMe: false, _unread)).IsEqualTo(new ApprovalCount.Counts(2));
    }

    /// <summary>A policy that adds others has nothing to do with me: said only when it is certain that no group with me in it is meant.</summary>
    [Test]
    public async Task Added_reviewers_that_are_others_say_nothing()
    {
        var (tove, team) = (Guid.NewGuid(), Guid.NewGuid());
        await Assert.That(OfAdded([tove], [tove.ToString()])).IsEqualTo((false, new ApprovalCount.Counts(2)));
        await Assert.That(OfAdded([_me], [tove.ToString()])).IsEqualTo((true, No(VotePolicyKind.Included, WhyNotCounted.Creator, OtherPolicy.CountsIt)));

        // A group among its reviewers, or one that is not there: I may be in it.
        await Assert.That(OfAdded([tove, team], [tove.ToString()])).IsEqualTo((null, new ApprovalCount.NotKnown()));
        await Assert.That(OfAdded([tove], [])).IsEqualTo((null, new ApprovalCount.NotKnown()));
        await Assert.That(VoteRules.Note(Snapshot.Sample(mine: true), new ApprovalCount.NotKnown())).IsNull();

        // The desktop's text beside the buttons rests on the same.
        var pr = Snapshot.Sample(mine: true);
        await Assert.That(PullRequestPresenter.OwnNote(pr with { VotePolicies = Added([tove], [tove.ToString()]) })).IsNull();
        await Assert.That(PullRequestPresenter.OwnNote(pr with { VotePolicies = Added([_me], []) })).IsEqualTo("your own vote does not count for the added reviewers");
    }

    /// <summary>That my approval moves nothing is said only when every policy refuses it and nothing else of mine can hold it.</summary>
    [Test]
    public async Task It_counts_nowhere_only_when_that_is_certain()
    {
        var pr = Snapshot.Sample(mine: true) with { MyVote = 0, Reviewers = [] };
        var refuses = Minimum(creatorCounts: false);
        ReviewerSnapshot team = new("Sample team", 0, true, true, false, Guid.NewGuid().ToString());
        await Assert.That(Nowhere(pr, refuses)).IsTrue();
        await Assert.That(Nowhere(pr with { Reviewers = [team with { IsRequired = false }] }, refuses)).IsTrue();
        await Assert.That(Nowhere(pr with { CreatedByMe = false }, new Pushes.Read(true, true), Minimum(creatorCounts: true, blocksLast: true))).IsTrue();
        (string Why, bool Is)[] open =
        [
            ("it counts", Nowhere(pr, Minimum(creatorCounts: true))),
            ("one of two counts it", Nowhere(pr, refuses, Minimum(creatorCounts: true))),
            ("not said", Nowhere(pr, Minimum(creatorCounts: null))),
            ("optional, and waited for", Nowhere(pr, refuses, Minimum(creatorCounts: true) is var one ? one with { Configuration = one.Configuration! with { IsBlocking = false } } : refuses)),
            ("my vote holds it", Nowhere(pr with { MyVote = -5 }, refuses)),
            ("I am required", Nowhere(pr with { Reviewers = [team with { IsGroup = false, IsMe = true }] }, refuses)),
            ("a required group", Nowhere(pr with { Reviewers = [team] }, refuses)),
            ("who pushed is not read", Nowhere(pr with { CreatedByMe = false }, Minimum(creatorCounts: true, blocksLast: true))),
        ];
        await Assert.That(open.Where(o => o.Is).Select(o => o.Why)).IsEmpty();
    }

    /// <summary>Also on somebody else's pull request: whoever pushed last is asked about there too.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task The_last_pusher_does_not_count_where_the_policy_says_so(bool createdByMe)
    {
        var blocks = _counts with { BlocksLastPusher = true };
        await Assert.That(ApprovalCountRules.Of([blocks], createdByMe, Pushed(last: true))).IsEqualTo(No(VotePolicyKind.Minimum, WhyNotCounted.LastPusher));
        await Assert.That(ApprovalCountRules.Of([blocks], createdByMe, Pushed(last: false))).IsEqualTo(new ApprovalCount.Counts(2));
        await Assert.That(ApprovalCountRules.Of([blocks], createdByMe, _unread)).IsEqualTo(new ApprovalCount.PushesNotRead());

        await Assert.That(ApprovalCountRules.Of([blocks], createdByMe, new Pushes.NotSaid())).IsEqualTo(new ApprovalCount.NotKnown());

        // Left out: it only matters when it was me.
        var silent = _counts with { BlocksLastPusher = null };
        await Assert.That(ApprovalCountRules.Of([silent], createdByMe, Pushed(last: true))).IsEqualTo(new ApprovalCount.NotKnown());
        await Assert.That(ApprovalCountRules.Of([silent], createdByMe, Pushed(last: false))).IsEqualTo(new ApprovalCount.Counts(2));
    }

    [Test]
    public async Task An_approval_of_every_push_may_need_another_when_I_pushed()
    {
        var every = _counts with { EveryPush = true };
        await Assert.That(ApprovalCountRules.Of([every], createdByMe: false, Pushed(last: false, any: true))).IsEqualTo(new ApprovalCount.MayNeedAnother());
        await Assert.That(ApprovalCountRules.Of([every], createdByMe: false, Pushed(last: false))).IsEqualTo(new ApprovalCount.Counts(2));
        await Assert.That(ApprovalCountRules.Of([every], createdByMe: false, _unread)).IsEqualTo(new ApprovalCount.PushesNotRead());
        await Assert.That(ApprovalCountRules.Of([every with { EveryPush = null }], createdByMe: false, Pushed(last: false, any: true))).IsEqualTo(new ApprovalCount.NotKnown());
    }

    /// <summary>The last iteration, whatever order they come in; and one without its author makes it not known.</summary>
    [Test]
    public async Task Who_pushed_last_is_the_last_iterations_author()
    {
        await Assert.That(Pushes.Of([Iteration(2, _me), Iteration(1, Guid.NewGuid())], _me)).IsEqualTo(new Pushes.Read(IsLastMine: true, IsAnyMine: true));
        await Assert.That(Pushes.Of([Iteration(2, Guid.NewGuid()), Iteration(1, _me)], _me)).IsEqualTo(new Pushes.Read(IsLastMine: false, IsAnyMine: true));
        await Assert.That(Pushes.Of([Iteration(1, null), Iteration(2, _me)], _me)).IsEqualTo(new Pushes.NotSaid());
        await Assert.That(Pushes.Of([], _me)).IsEqualTo(new Pushes.NotSaid());
    }

    /// <summary>One that is off, does not apply or does not block says nothing.</summary>
    [Test]
    public async Task Only_policies_that_hold_the_pull_request_are_asked()
    {
        var one = Dto.MinimumReviewers(false);
        await Assert.That(ApprovalCountRules.Policies([one], _me, [])).IsEquivalentTo([new VotePolicy(VotePolicyKind.Minimum, null, false, null, null, false)]);
        await Assert.That(ApprovalCountRules.Policies(
        [
            Dto.MinimumReviewers(false, enabled: false),
            Dto.MinimumReviewers(false, status: PolicyEvaluationStatus.NotApplicable),
            one with { Configuration = one.Configuration! with { IsBlocking = false } },
            Dto.Policy(PolicyTypes.Build, PolicyEvaluationStatus.Approved),
            one with { Configuration = one.Configuration! with { IsDeleted = true } },
        ], _me, [])).IsEmpty();

        // It does not say whether it blocks: then it may be the one that says no.
        await Assert.That(ApprovalCountRules.Policies([one with { Configuration = one.Configuration! with { IsBlocking = null } }], _me, []).Single().CreatorCounts).IsNull();
        await Assert.That(ApprovalCountRules.AsksWhoPushed([_counts], true)).IsFalse();
        await Assert.That(ApprovalCountRules.AsksWhoPushed([_counts with { EveryPush = null }], true)).IsTrue();
        await Assert.That(ApprovalCountRules.AsksWhoPushed([_counts with { Kind = VotePolicyKind.Included, BlocksLastPusher = null }], true)).IsFalse();
        await Assert.That(ApprovalCountRules.AsksWhoPushed(null, true)).IsFalse();

        // Mine does not count anyway there, whoever pushed; on somebody else's it matters.
        VotePolicy[] refuses = [_refuses with { BlocksLastPusher = true }];
        await Assert.That((ApprovalCountRules.AsksWhoPushed(refuses, true), ApprovalCountRules.AsksWhoPushed(refuses, false))).IsEqualTo((false, true));
    }

    /// <summary>"The last approval it waits for" is said only when nothing about it is open.</summary>
    [Test]
    public async Task Mine_is_the_last_approval_only_when_that_is_certain()
    {
        var author = Guid.NewGuid().ToString();
        ReviewerSnapshot approved = new("Tove Sample", 10, false, false, false, Guid.NewGuid().ToString());
        var pr = Snapshot.Sample() with { AuthorId = author, MyVote = 0, Reviewers = [approved], VotePolicies = [_counts] };
        ApprovalCount mine = new ApprovalCount.Counts(2);
        await Assert.That(ApprovalCountRules.IsLastApproval(pr, mine, true)).IsTrue();
        await Assert.That(ApprovalCountRules.IsLastApproval(pr with { Reviewers = [], VotePolicies = [_counts with { Needed = 1, BlocksLastPusher = null }] }, mine, true)).IsTrue();
        await Assert.That(ApprovalCountRules.IsLastApproval(pr, new ApprovalCount.NotKnown(), true)).IsFalse();
        (string Why, PullRequestSnapshot Pr)[] open =
        [
            ("two are missing", pr with { Reviewers = [] }),
            ("it is met", pr with { VotePolicies = [_counts with { IsMet = true }] }),
            ("not read", pr with { VotePolicies = null }),
            ("no number", pr with { VotePolicies = [_counts with { Needed = null }] }),
            ("I approved already", pr with { MyVote = 5 }),
            ("a required one has not voted", pr with { Reviewers = [approved, approved with { Vote = 0, IsRequired = true }] }),
            ("one is against it", pr with { Reviewers = [approved, approved with { Vote = -5 }] }),
            ("only a group's", pr with { Reviewers = [approved with { IsGroup = true }] }),
            ("the other may have pushed last", pr with { VotePolicies = [_counts with { BlocksLastPusher = null }] }),
            ("the other is its creator", pr with { Reviewers = [approved with { Id = author }], VotePolicies = [_refuses] }),
            ("the added reviewers are missing", pr with { VotePolicies = [_counts, _counts with { Kind = VotePolicyKind.Included }] }),
        ];
        foreach (var (why, other) in open)
        {
            await Assert.That(ApprovalCountRules.IsLastApproval(other, mine, true)).IsFalse().Because(why);
        }
    }

    /// <summary>Auto-complete waits for more than approvals: a check, a conflict, and an optional policy that it was not told to skip.</summary>
    [Test]
    public async Task Something_else_that_holds_it_makes_mine_not_the_last()
    {
        var pr = Snapshot.Sample() with { HasConflicts = false, Completion = null };
        var minimum = Dto.MinimumReviewers(false);
        PolicyEvaluationRecord Build(PolicyEvaluationStatus status, bool? blocks = true) =>
            Dto.Policy(PolicyTypes.Build, status) is var build ? build with { Configuration = build.Configuration! with { Id = 7, IsBlocking = blocks } } : throw new InvalidOperationException();
        var skips = pr with { Completion = CompletionSettings.From(new() { AutoCompleteIgnoreConfigIds = [7] }) };
        await Assert.That(ApprovalCountRules.OnlyWaitsForApprovals(pr, [minimum, Build(PolicyEvaluationStatus.Approved)])).IsTrue();
        await Assert.That(ApprovalCountRules.OnlyWaitsForApprovals(pr with { HasConflicts = true }, [minimum])).IsFalse();
        await Assert.That(ApprovalCountRules.OnlyWaitsForApprovals(skips, [minimum, Build(PolicyEvaluationStatus.Running)])).IsFalse();
        await Assert.That(ApprovalCountRules.OnlyWaitsForApprovals(pr, [minimum, Build(PolicyEvaluationStatus.Queued, blocks: false)])).IsFalse();
        await Assert.That(ApprovalCountRules.OnlyWaitsForApprovals(skips, [minimum, Build(PolicyEvaluationStatus.Queued, blocks: false)])).IsTrue();
        await Assert.That(ApprovalCountRules.OnlyWaitsForApprovals(skips, [minimum with { Configuration = minimum.Configuration! with { Id = 8, IsBlocking = false } }])).IsFalse();
        await Assert.That(ApprovalCountRules.IsLastApproval(pr with { MyVote = 0, Reviewers = [], VotePolicies = [_counts with { Needed = 1 }] }, new ApprovalCount.Counts(1), onlyApprovals: false)).IsFalse();
    }

    private static ApprovalCount Mine(params VotePolicy[] policies) => ApprovalCountRules.Of(policies, createdByMe: true, _unread);

    private static ApprovalCount.DoesNotCount No(VotePolicyKind policy, WhyNotCounted why, OtherPolicy other = OtherPolicy.SaysNothing) => new(policy, why, other);

    private static Pushes.Read Pushed(bool last, bool any = false) => new(last, last || any);

    private static (string Effect, string? Note) Words(params VotePolicy[] policies)
    {
        var pr = Snapshot.Sample(mine: true) with { TargetBranch = "main" };
        return (VoteRules.EffectOfApproval(pr, Mine(policies)), VoteRules.Note(pr, Mine(policies))?.Title);
    }

    private static GitPullRequestIteration Iteration(int id, Guid? author) => new(id, null) { Author = author is { } a ? new IdentityRef(a.ToString(), null, null, null, null) : null };

    private static bool Nowhere(PullRequestSnapshot pr, params PolicyEvaluationRecord[] all) => Nowhere(pr, _unread, all);

    private static bool Nowhere(PullRequestSnapshot pr, Pushes pushes, params PolicyEvaluationRecord[] all) => ApprovalCountRules.CountsNowhere(pr, all, _me, pushes);

    private static PolicyEvaluationRecord Minimum(bool? creatorCounts, bool blocksLast = false) =>
        WithSettings(PolicyTypes.MinimumReviewers, $$"""{"minimumApproverCount":2,{{(creatorCounts is { } counts ? $"\"creatorVoteCounts\":{(counts ? "true" : "false")}," : null)}}"blockLastPusherVote":{{(blocksLast ? "true" : "false")}},"requireVoteOnEachIteration":false}""");

    private static IReadOnlyList<VotePolicy> Added(Guid[] ids, string[] people) => ApprovalCountRules.Policies(
        [
            Minimum(creatorCounts: true),
            WithSettings(PolicyTypes.RequiredReviewers, $$"""{"creatorVoteCounts":false,"requiredReviewerIds":[{{string.Join(',', ids.Select(id => $"\"{id}\""))}}]}"""),
        ], _me, people);

    private static (bool? AsksMe, ApprovalCount Count) OfAdded(Guid[] ids, string[] people)
    {
        var policies = Added(ids, people);
        return (policies.Single(p => p.Kind == VotePolicyKind.Included).AsksMe, ApprovalCountRules.Of(policies, createdByMe: true, _unread));
    }

    private static PolicyEvaluationRecord WithSettings(Guid type, string settings)
    {
        var one = Dto.Policy(type, PolicyEvaluationStatus.Queued);
        return one with { Configuration = one.Configuration! with { IsBlocking = true, Settings = System.Text.Json.JsonSerializer.Deserialize<PolicySettings>(settings, System.Text.Json.JsonSerializerOptions.Web) } };
    }
}
