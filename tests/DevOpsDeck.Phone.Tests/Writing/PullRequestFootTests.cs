using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;
using static DevOpsDeck.Phone.Tests.Writing.AutoCompleteTests;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>What stands under a pull request: which buttons, in which order, and why there are none.</summary>
public sealed class PullRequestFootTests
{
    private const int Own = 4821;
    private const int Theirs = 4830;
    private const int TheirsWithIt = 4826;
    private const int OwnDraft = 4802;
    private const int TheirDraft = 4824;

    /// <summary>A draft has nothing to vote on or to merge: mine is published, another's says who does that. Auto-complete that is set can be cancelled all the same.</summary>
    [Test]
    [Arguments(OwnDraft, Pretend.Nothing, "Publish", "It is a draft: publish it before it can have votes or auto-complete.")]
    [Arguments(OwnDraft, Pretend.DraftHasAutoComplete, "Publish, CancelAutoComplete", "It is a draft: publish it before it can have votes.")]
    [Arguments(TheirDraft, Pretend.Nothing, "", "It is a draft. Tove Sample publishes it before it can have votes or auto-complete.")]
    public async Task A_draft_says_why(int id, Pretend pretend, string buttons, string words)
    {
        using var phone = await OpenAsync(new Wire(), id, pretend);
        var foot = Foot(phone, id)!;
        await Assert.That(Names(foot)).IsEqualTo(buttons);
        await Assert.That((foot.Under, foot.Above)).IsEqualTo((words, null));
        await Assert.That(foot.Buttons.OfType<FootButton.Publish>().All(p => p.IsOn)).IsTrue();
    }

    /// <summary>On another's the approval is the first and the filled one; on my own auto-complete is, as it was.</summary>
    [Test]
    public async Task One_button_is_filled()
    {
        using var phone = await OpenAsync(new Wire(), Own, Pretend.NoAutoComplete);
        await Assert.That(Foot(phone, Own)!.Buttons).IsEquivalentTo((FootButton[])[new FootButton.SetAutoComplete(true, IsFilled: true), new FootButton.Vote(true, true, 0, IsFilled: false)]);
        await Assert.That(Names(Foot(phone, Own)!)).IsEqualTo("SetAutoComplete, Vote");

        await Page(phone, Theirs).OpenAsync();
        await Assert.That(Foot(phone, Theirs)!.Buttons).IsEquivalentTo((FootButton[])[new FootButton.Vote(true, true, 0, IsFilled: true), new FootButton.SetAutoComplete(true, IsFilled: false)]);
        await Assert.That(Names(Foot(phone, Theirs)!)).IsEqualTo("Vote, SetAutoComplete");
        await Assert.That((Foot(phone, Theirs)!.Above, Foot(phone, Theirs)!.Under)).IsEqualTo((null, null));

        await Page(phone, TheirsWithIt).OpenAsync();
        await Assert.That(Names(Foot(phone, TheirsWithIt)!)).IsEqualTo("Vote, CancelAutoComplete");
    }

    /// <summary>Off there is nothing at all, on a draft neither; nor on one that is closed, or not read.</summary>
    [Test]
    [Arguments(OwnDraft)]
    [Arguments(TheirDraft)]
    [Arguments(Theirs)]
    public async Task Off_there_is_nothing(int id)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, id, isOn: false);
        await Assert.That(Foot(phone, id)).IsNull();
        phone.App.Set(s => s with { ChangePullRequests = true });
        await Assert.That(Foot(phone, id)).IsNotNull();
        await Assert.That(Foot(phone, Own)).IsNull();
        Change(wire, "closed", id);
        await Page(phone, id).RefreshAsync();
        await Assert.That(Page(phone, id).Details.Value!.Snapshot.State).IsEqualTo(PullRequestState.Abandoned);
        await Assert.That(Foot(phone, id)).IsNull();
    }

    /// <summary>One that is off says why, once: here a draft whose auto-complete merges past its policies.</summary>
    [Test]
    public async Task One_that_is_off_says_why()
    {
        var wire = new Wire();
        Change(wire, "bypass", OwnDraft);
        using var phone = await OpenAsync(wire, OwnDraft, Pretend.DraftHasAutoComplete);
        var foot = Foot(phone, OwnDraft)!;
        await Assert.That(foot.Buttons[0]).IsEqualTo(new FootButton.Publish(IsOn: false));
        await Assert.That(foot.Above).EndsWith("publish it in the browser.");
    }

    private static PullRequestFoot? Foot(InventedApp phone, int id) => PullRequestFoot.Of(phone.App.Session!, Page(phone, id));

    private static string Names(PullRequestFoot foot) => string.Join(", ", foot.Buttons.Select(b => b.GetType().Name));
}
