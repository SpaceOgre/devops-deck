using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>What auto-complete would wait for: "at once" only when it is certain that nothing is open.</summary>
public sealed class AutoCompleteWaitTests
{
    private static readonly PullRequestSnapshot _clean = Snapshot.Sample(mine: true) with { MergesCleanly = true };

    [Test]
    public async Task Nothing_open_is_at_once()
    {
        await Assert.That(Of(_clean)).IsEqualTo(new AutoCompleteWait.AtOnce());
        await Assert.That(Of(_clean,
            Policy(PolicyTypes.Build, PolicyEvaluationStatus.Approved), Policy(PolicyTypes.MinimumReviewers, PolicyEvaluationStatus.NotApplicable),
            Policy(PolicyTypes.Build, PolicyEvaluationStatus.Rejected, isEnabled: false), Policy(PolicyTypes.Build, PolicyEvaluationStatus.Rejected, isDeleted: true))).IsEqualTo(new AutoCompleteWait.AtOnce());
    }

    /// <summary>Not tried yet, a vote against it, a required reviewer who declined, a policy without a name: none of them is "at once".</summary>
    [Test]
    public async Task What_is_not_certain_is_not_said()
    {
        await Assert.That(Why(_clean with { MergesCleanly = null })).IsEquivalentTo([AutoCompleteDoubt.MergeStatus]);
        await Assert.That(Why(With(vote: -5))).IsEquivalentTo([AutoCompleteDoubt.VoteAgainst]);
        await Assert.That(Why(With(vote: 0, isRequired: true, hasDeclined: true))).IsEquivalentTo([AutoCompleteDoubt.Declined]);
        await Assert.That(Why(_clean, new PolicyEvaluationRecord(Guid.NewGuid(), PolicyEvaluationStatus.Queued))).IsEquivalentTo([AutoCompleteDoubt.Policy]);
        await Assert.That(Why(With(vote: -10) with { MergesCleanly = null }, Policy(PolicyTypes.MergeStrategy, PolicyEvaluationStatus.Rejected)))
            .IsEquivalentTo([AutoCompleteDoubt.Policy, AutoCompleteDoubt.MergeStatus, AutoCompleteDoubt.VoteAgainst]);
        await Assert.That(Of(With(vote: 0))).IsEqualTo(new AutoCompleteWait.AtOnce());
    }

    [Test]
    public async Task What_is_open_is_named_once()
    {
        await Assert.That(Open(With(vote: 0, isRequired: true),
            Policy(PolicyTypes.Build, PolicyEvaluationStatus.Running), Policy(PolicyTypes.Build, PolicyEvaluationStatus.Queued),
            Policy(PolicyTypes.MinimumReviewers, PolicyEvaluationStatus.Rejected), Policy(PolicyTypes.CommentRequirements, PolicyEvaluationStatus.Broken)))
            .IsEquivalentTo(["Noor Sample", "sample CI", "At least 2 approvals", "The comments to be resolved"]);
        await Assert.That(Open(_clean with { HasConflicts = true, MergesCleanly = false })).IsEquivalentTo(["The merge conflicts to be solved"]);
    }

    /// <summary>A required reviewer whom no open policy asks for is named, and it is not said that it waits.</summary>
    [Test]
    public async Task A_reviewer_alone_does_not_make_it_sure()
    {
        var pr = With(vote: 0, isRequired: true);
        await Assert.That(Of(pr) is AutoCompleteWait.NotKnown { Why: [AutoCompleteDoubt.NotVoted], NotVoted: ["Noor Sample"] }).IsTrue();
        await Assert.That(Open(pr, Policy(PolicyTypes.Build, PolicyEvaluationStatus.Running))).IsEquivalentTo(["Noor Sample", "sample CI"]);
        await Assert.That(Open(pr with { HasConflicts = true, MergesCleanly = false })).IsEquivalentTo(["Noor Sample", "The merge conflicts to be solved"]);
    }

    /// <summary>One whom an open policy names is there once; another required one beside them.</summary>
    [Test]
    public async Task A_reviewer_a_policy_names_is_not_named_twice()
    {
        var noor = Guid.NewGuid();
        var policy = new PolicyEvaluationRecord(Guid.NewGuid(), PolicyEvaluationStatus.Queued, new PolicyConfiguration(8, true, true, new(PolicyTypes.RequiredReviewers, "Policy"),
            new PolicySettings(null, null, null, RequiredReviewerIds: [noor.ToString()])));
        var pr = _clean with
        {
            Reviewers = [new ReviewerSnapshot("Noor Sample", 0, true, false, false, noor.ToString()), new ReviewerSnapshot("Ivo Sample", 0, true, false, false, Guid.NewGuid().ToString())],
        };
        var wait = AutoCompleteRules.WaitsFor(pr, [policy], [new IdentityRefWithVote(noor.ToString(), "Noor Sample", null, 0, true, false, false)]);
        await Assert.That(((AutoCompleteWait.Open)wait).What).IsEquivalentTo(["Ivo Sample", "Required reviewers added automatically: Noor Sample"]);
    }

    /// <summary>Azure DevOps waits for an optional policy too, unless the pull request's options leave it out.</summary>
    [Test]
    public async Task An_optional_policy_is_waited_for_unless_it_is_left_out()
    {
        var optional = Policy(PolicyTypes.Build, PolicyEvaluationStatus.Running, isBlocking: false);
        await Assert.That(Open(_clean, optional)).IsEquivalentTo(["sample CI"]);
        var left = _clean with { Completion = new(null, true, false) { AutoCompleteIgnoreConfigIds = [7] } };
        await Assert.That(Of(left, optional)).IsEqualTo(new AutoCompleteWait.AtOnce());

        // One that blocks is waited for, whatever the options say.
        await Assert.That(Open(left, Policy(PolicyTypes.Build, PolicyEvaluationStatus.Running))).IsEquivalentTo(["sample CI"]);
    }

    private static PullRequestSnapshot With(int vote, bool isRequired = false, bool hasDeclined = false) =>
        _clean with { Reviewers = [new ReviewerSnapshot("Noor Sample", vote, isRequired, false, false, HasDeclined: hasDeclined)] };

    private static AutoCompleteWait Of(PullRequestSnapshot pr, params PolicyEvaluationRecord[] evaluations) => AutoCompleteRules.WaitsFor(pr, evaluations, []);

    private static IReadOnlyList<AutoCompleteDoubt> Why(PullRequestSnapshot pr, params PolicyEvaluationRecord[] evaluations) => ((AutoCompleteWait.NotKnown)Of(pr, evaluations)).Why;

    private static IReadOnlyList<string> Open(PullRequestSnapshot pr, params PolicyEvaluationRecord[] evaluations) =>
        Of(pr, evaluations) is AutoCompleteWait.Open { What: var what } ? what : [];

    private static PolicyEvaluationRecord Policy(Guid type, PolicyEvaluationStatus status, bool isBlocking = true, bool isEnabled = true, bool isDeleted = false) =>
        new(Guid.NewGuid(), status, new PolicyConfiguration(7, isBlocking, isEnabled, new(type, "Policy"), new PolicySettings("sample CI", null, null, MinimumApproverCount: 2), isDeleted));
}
