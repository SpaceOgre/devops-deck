using Avalonia.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Tests.Shared.Actions;

public class ActionDescriptorTests
{
    [Test]
    public async Task The_tooltip_names_the_action_and_its_keys()
    {
        await Assert.That(PullRequestActions.Approve.ToolTip).IsEqualTo("Approve (A)");
        await Assert.That(PullRequestActions.ResetVote.ToolTip).IsEqualTo("Reset your vote (U)");
        await Assert.That(PullRequestActions.Open.ToolTip).IsEqualTo("Open in the browser (O)");
        await Assert.That(WorkItemActions.AssignToMe.ToolTip).IsEqualTo("Assign to me (M)");
        await Assert.That(new ActionDescriptor("x", "X", "Do", "D").Is("X")).IsTrue();
    }

    [Test]
    public async Task Every_pull_request_key_starts_a_listed_action_and_the_names_are_unique()
    {
        var names = PullRequestActions.All.Select(a => a.Name).ToList();
        Key[] keys = [Key.A, Key.S, Key.W, Key.X, Key.U, Key.C, Key.P, Key.D, Key.O];

        await Assert.That(names.Distinct().Count()).IsEqualTo(names.Count);
        foreach (var key in keys)
        {
            await Assert.That(names).Contains(PullRequestKeyboard.ActionFor(key, KeyModifiers.None)!);
        }

        await Assert.That(PullRequestKeyboard.ActionFor(Key.C, KeyModifiers.Shift)).IsEqualTo(PullRequestActions.CancelAutoComplete.Name);
        await Assert.That(PullRequestKeyboard.ActionFor(Key.P, KeyModifiers.None)).IsEqualTo(PullRequestActions.Publish.Name);
        await Assert.That(PullRequestKeyboard.ActionFor(Key.D, KeyModifiers.None)).IsEqualTo(PullRequestActions.MarkAsDraft.Name);
        await Assert.That(PullRequestActions.ForVote(PullRequestVote.Reject)).IsSameReferenceAs(PullRequestActions.Reject);
    }
}
